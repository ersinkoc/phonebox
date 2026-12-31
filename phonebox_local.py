"""Windows startup helper: filter PhoneBox HTTPS, publish local quota summaries, and keep PhoneBoxAgent running."""
import argparse
import asyncio
import ctypes
from ctypes import wintypes
import json
import os
import subprocess
import sys
import threading
import time
from datetime import datetime
from pathlib import Path
from urllib.request import ProxyHandler, Request, build_opener


PORT = 18766
CONNECT_TARGETS = {"chatgpt.com:443", "auth.openai.com:443", "api.openai.com:443", "api.spotify.com:443", "spotify-canva.vercel.app:443", "accounts.spotify.com:443", "api.github.com:443", "github.com:443",
                   "release-assets.githubusercontent.com:443", "objects.githubusercontent.com:443",
                   "raw.githubusercontent.com:443", "lrclib.net:443", "api.lyrics.ovh:443", "lyricsplus.binimum.org:443", "api.betterlyrics.org:443",
                   "daily-cloudcode-pa.googleapis.com:443", "oauth2.googleapis.com:443", "www.googleapis.com:443",
                   "api.tvmaze.com:443", "static.tvmaze.com:443",
                   "v3.sg.media-imdb.com:443", "m.media-amazon.com:443",
                   "itunes.apple.com:443", "is1-ssl.mzstatic.com:443", "is2-ssl.mzstatic.com:443",
                   "is3-ssl.mzstatic.com:443", "is4-ssl.mzstatic.com:443", "is5-ssl.mzstatic.com:443"}
LOCAL = build_opener(ProxyHandler({}))
AGENT = "http://127.0.0.1:8765"
LOCAL_DIR = Path(os.environ.get("LOCALAPPDATA", str(Path.home()))) / "PhoneBox"
TRAY_QUIT_PATH = LOCAL_DIR / "tray-quit"
SIDECAR_LOG_PATH = LOCAL_DIR / "sidecar.log"
AGENT_MUTEX = "Local\\PhoneBox.Agent"
SIDECAR_MUTEX = "Local\\PhoneBox.LocalSidecar"
WATCHDOG_INTERVAL_S = 3.0
QUOTA_INTERVAL_S = 10.0
SLEEP_JUMP_THRESHOLD_S = 15.0
MAX_LOG_BYTES = 256 * 1024

WM_POWERBROADCAST = 0x0218
PBT_APMSUSPEND = 0x0004
PBT_APMRESUMECRITICAL = 0x0006
PBT_APMRESUMESUSPEND = 0x0007
PBT_APMRESUMEAUTOMATIC = 0x0012
RESUME_EVENTS = {PBT_APMRESUMECRITICAL, PBT_APMRESUMESUSPEND, PBT_APMRESUMEAUTOMATIC}


def log_sidecar(message: str) -> None:
    try:
        LOCAL_DIR.mkdir(parents=True, exist_ok=True)
        if SIDECAR_LOG_PATH.exists() and SIDECAR_LOG_PATH.stat().st_size > MAX_LOG_BYTES:
            SIDECAR_LOG_PATH.write_text("", encoding="utf-8")
        stamp = datetime.now().strftime("%Y-%m-%d %H:%M:%S")
        with SIDECAR_LOG_PATH.open("a", encoding="utf-8") as fh:
            fh.write(f"{stamp} {message}\n")
    except OSError:
        pass


def has_mutex(name: str) -> bool:
    if os.name != "nt":
        return False
    synchronize = 0x00100000
    kernel32 = ctypes.windll.kernel32
    handle = kernel32.OpenMutexW(synchronize, False, name)
    if handle:
        kernel32.CloseHandle(handle)
        return True
    return False


def acquire_single_instance(name: str):
    if os.name != "nt":
        return object()
    kernel32 = ctypes.windll.kernel32
    kernel32.SetLastError(0)
    handle = kernel32.CreateMutexW(None, False, name)
    if not handle:
        return None
    if kernel32.GetLastError() == 183:  # ERROR_ALREADY_EXISTS
        kernel32.CloseHandle(handle)
        return None
    return handle


def is_agent_running(proc: subprocess.Popen | None = None) -> bool:
    if proc is not None and proc.poll() is None:
        return True
    if has_mutex(AGENT_MUTEX):
        return True
    try:
        with LOCAL.open(AGENT + "/api/info", timeout=1.5):
            return True
    except OSError:
        return False


def agent_env(base_env: dict[str, str] | None = None) -> dict[str, str]:
    env = dict(os.environ if base_env is None else base_env)
    proxy = f"http://127.0.0.1:{PORT}"
    env.update(HTTP_PROXY=proxy, HTTPS_PROXY=proxy, ALL_PROXY=proxy, NO_PROXY="localhost,127.0.0.1,::1")
    env["PHONEBOX_LOCAL_QUOTAS"] = "1"
    return env


def launch_agent(app_dir: Path | None = None, env: dict[str, str] | None = None) -> subprocess.Popen | None:
    app = app_dir or (LOCAL_DIR / "app")
    exe = app / "PhoneBoxAgent.exe"
    if not exe.exists():
        log_sidecar(f"PhoneBoxAgent.exe not found at {exe}")
        return None
    try:
        proc = subprocess.Popen([str(exe), "--background"], cwd=app, env=env or agent_env())
        log_sidecar(f"Started PhoneBoxAgent.exe (pid={proc.pid})")
        return proc
    except OSError as exc:
        log_sidecar(f"Failed to start PhoneBoxAgent.exe: {exc}")
        return None


class AgentWatchdog:
    """Keeps PhoneBoxAgent running unless the user explicitly clicked Quit in the tray."""

    def __init__(
        self,
        *,
        running_fn=is_agent_running,
        launch_fn=launch_agent,
        tray_quit_path: Path = TRAY_QUIT_PATH,
        sleep_fn=time.sleep,
        clock_fn=time.monotonic,
    ) -> None:
        self._running_fn = running_fn
        self._launch_fn = launch_fn
        self._tray_quit_path = tray_quit_path
        self._sleep_fn = sleep_fn
        self._clock_fn = clock_fn
        self.proc: subprocess.Popen | None = None
        self.user_quit = False
        self._started_at = 0.0
        self._backoff_s = 2.0
        self._next_retry_at = 0.0

    def note_wake(self) -> None:
        """Allows an immediate restart check on resume if the agent was not closed by tray Quit."""
        self._next_retry_at = 0.0

    def ensure_running(self, *, on_startup: bool = False) -> bool:
        if self._running_fn(self.proc):
            if self.user_quit:
                self.user_quit = False
            if self._started_at and (self._clock_fn() - self._started_at) >= 30.0:
                self._backoff_s = 2.0
            return False

        # If a tracked process exited cleanly, give an AppRestart replacement a brief moment to acquire its lock.
        if self.proc is not None:
            returncode = self.proc.poll()
            self.proc = None
            if returncode == 0 and not self._tray_quit_path.exists():
                self._sleep_fn(1.5)
                if self._running_fn(None):
                    self._started_at = self._clock_fn()
                    self._backoff_s = 2.0
                    return False
            if self._tray_quit_path.exists():
                self.user_quit = True
                log_sidecar("PhoneBoxAgent exited via tray Quit; keeping stopped")
                return False
            log_sidecar(f"PhoneBoxAgent exited unexpectedly (code={returncode}); scheduling restart")

        if self._tray_quit_path.exists():
            if on_startup:
                try:
                    self._tray_quit_path.unlink(missing_ok=True)
                except OSError:
                    pass
                self.user_quit = False
            else:
                self.user_quit = True
                return False

        if self.user_quit:
            return False

        now = self._clock_fn()
        if now < self._next_retry_at:
            return False

        launched = self._launch_fn()
        if launched is not None:
            self.proc = launched
            self._started_at = now
            self._next_retry_at = now + self._backoff_s
            self._backoff_s = min(self._backoff_s * 2.0, 30.0)
            return True

        self._next_retry_at = now + self._backoff_s
        self._backoff_s = min(self._backoff_s * 2.0, 30.0)
        return False


def start_power_monitor(on_wake) -> threading.Thread | None:
    """Listens for Windows WM_POWERBROADCAST resume events on a hidden message-only window."""
    if os.name != "nt":
        return None

    ready = threading.Event()

    def run() -> None:
        user32 = ctypes.windll.user32
        kernel32 = ctypes.windll.kernel32
        WNDPROC = ctypes.WINFUNCTYPE(ctypes.c_ssize_t, wintypes.HWND, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM)

        class WNDCLASSEXW(ctypes.Structure):
            _fields_ = [
                ("cbSize", wintypes.UINT),
                ("style", wintypes.UINT),
                ("lpfnWndProc", WNDPROC),
                ("cbClsExtra", ctypes.c_int),
                ("cbWndExtra", ctypes.c_int),
                ("hInstance", wintypes.HINSTANCE),
                ("hIcon", wintypes.HICON),
                ("hCursor", wintypes.HICON),
                ("hbrBackground", wintypes.HBRUSH),
                ("lpszMenuName", wintypes.LPCWSTR),
                ("lpszClassName", wintypes.LPCWSTR),
                ("hIconSm", wintypes.HICON),
            ]

        user32.DefWindowProcW.argtypes = [wintypes.HWND, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM]
        user32.DefWindowProcW.restype = ctypes.c_ssize_t

        def wnd_proc(hwnd, msg, wparam, lparam):
            if msg == WM_POWERBROADCAST:
                if wparam == PBT_APMSUSPEND:
                    log_sidecar("Windows entering sleep/standby")
                elif wparam in RESUME_EVENTS:
                    log_sidecar(f"Windows resumed from sleep (event={wparam})")
                    try:
                        on_wake()
                    except Exception:
                        pass
            return user32.DefWindowProcW(hwnd, msg, wparam, lparam)

        wnd_proc_cb = WNDPROC(wnd_proc)
        hinstance = kernel32.GetModuleHandleW(None)
        class_name = f"PhoneBoxSidecarPower_{os.getpid()}"
        wc = WNDCLASSEXW()
        wc.cbSize = ctypes.sizeof(WNDCLASSEXW)
        wc.lpfnWndProc = wnd_proc_cb
        wc.hInstance = hinstance
        wc.lpszClassName = class_name
        atom = user32.RegisterClassExW(ctypes.byref(wc))
        if not atom:
            ready.set()
            return
        hwnd_message = wintypes.HWND(-3)
        hwnd = user32.CreateWindowExW(0, class_name, "PhoneBoxPowerMonitor", 0, 0, 0, 0, 0, hwnd_message, None, hinstance, None)
        ready.set()
        if not hwnd:
            return
        msg = wintypes.MSG()
        while user32.GetMessageW(ctypes.byref(msg), None, 0, 0) > 0:
            user32.TranslateMessage(ctypes.byref(msg))
            user32.DispatchMessageW(ctypes.byref(msg))

    thread = threading.Thread(target=run, name="power-monitor", daemon=True)
    thread.start()
    ready.wait(timeout=2.0)
    return thread


async def relay(reader, writer):
    while chunk := await reader.read(65536):
        writer.write(chunk)
        await writer.drain()


async def tunnel(reader, writer):
    upstream = None
    tasks = []
    try:
        header = await asyncio.wait_for(reader.readuntil(b"\r\n\r\n"), 5)
        fields = header.split(b"\r\n", 1)[0].decode("ascii").split()
        if len(fields) != 3 or fields[0] != "CONNECT" or fields[1] not in CONNECT_TARGETS:
            writer.write(b"HTTP/1.1 403 Forbidden\r\nConnection: close\r\n\r\n")
            await writer.drain()
            return
        host = fields[1].split(":")[0]
        remote, upstream = await asyncio.wait_for(asyncio.open_connection(host, 443), 12)
        writer.write(b"HTTP/1.1 200 Connection established\r\n\r\n")
        await writer.drain()
        tasks = [asyncio.create_task(relay(reader, upstream)), asyncio.create_task(relay(remote, writer))]
        await asyncio.wait(tasks, return_when=asyncio.FIRST_COMPLETED)
    except (OSError, ValueError, asyncio.IncompleteReadError, asyncio.LimitOverrunError):
        pass
    finally:
        if upstream:
            upstream.close()
        writer.close()
        for task in tasks:
            task.cancel()
        closed = [writer.wait_closed()]
        if upstream:
            closed.append(upstream.wait_closed())
        try:
            await asyncio.wait_for(asyncio.gather(*tasks, *closed, return_exceptions=True), 1)
        except TimeoutError:
            writer.transport.abort()
            if upstream:
                upstream.transport.abort()


def update_quota(previous):
    with LOCAL.open(AGENT + "/api/quotas", timeout=5) as response:
        providers = {p["id"]: p for p in json.load(response)["providers"]}
    for key, name in (("codex", "Codex"), ("antigravity", "Antigravity")):
        provider = providers.get(key) or {}
        rows = []
        for limit in provider.get("limits", []):
            used = limit.get("percent")
            if isinstance(used, (int, float)) and 0 <= used <= 100:
                rows.append({"label": limit["label"], "value": f"{100-used:g}% left"})
        if not rows:
            rows.append({"label": "Status", "value": "No local quota reading"})
        if provider.get("updatedAt"):
            stamp = datetime.fromtimestamp(provider["updatedAt"] / 1000)
            rows.append({"label": "Local reading", "value": stamp.strftime("%d %b, %I:%M %p")})
        if provider.get("error") and provider.get("limits"):
            rows.append({"label": "Status", "value": "Last available reading"})
        data = json.dumps({"title": name, "items": rows}).encode()
        if previous.get(key) != data:
            req = Request(AGENT + "/api/push/remaining-" + key, data=data,
                          headers={"Content-Type": "application/json"})
            with LOCAL.open(req, timeout=5):
                previous[key] = data


async def main(start_agent=True, ensure_agent=False):
    mutex = None
    if start_agent:
        mutex = acquire_single_instance(SIDECAR_MUTEX)
        if mutex is None:
            if ensure_agent and not is_agent_running() and not TRAY_QUIT_PATH.exists():
                launch_agent()
            return

    server = await asyncio.start_server(tunnel, "127.0.0.1", PORT, limit=8192)
    env = agent_env()
    previous = {}
    loop = asyncio.get_running_loop()
    wake_event = asyncio.Event()
    watchdog = AgentWatchdog(launch_fn=lambda: launch_agent(env=env)) if start_agent else None

    if watchdog is not None:
        start_power_monitor(lambda: loop.call_soon_threadsafe(wake_event.set))

    last_wall = time.time()
    last_mono = time.monotonic()
    last_quota_at = 0.0

    async with server:
        if watchdog is not None:
            await asyncio.to_thread(watchdog.ensure_running, on_startup=True)
        while True:
            now_wall = time.time()
            now_mono = time.monotonic()
            if (now_wall - last_wall) - (now_mono - last_mono) > SLEEP_JUMP_THRESHOLD_S:
                wake_event.set()
            last_wall = now_wall
            last_mono = now_mono

            if wake_event.is_set():
                wake_event.clear()
                if watchdog is not None:
                    watchdog.note_wake()

            if watchdog is not None:
                await asyncio.to_thread(watchdog.ensure_running)

            if now_mono - last_quota_at >= QUOTA_INTERVAL_S:
                last_quota_at = now_mono
                try:
                    await asyncio.to_thread(update_quota, previous)
                except (OSError, ValueError, KeyError):
                    previous.clear()

            try:
                await asyncio.wait_for(wake_event.wait(), timeout=WATCHDOG_INTERVAL_S)
            except TimeoutError:
                pass


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--proxy-only", action="store_true", help="Use the desktop agent that is already running.")
    parser.add_argument("--ensure-agent", action="store_true", help="Ensure the sidecar and PhoneBoxAgent are running, then exit if already active.")
    args, _ = parser.parse_known_args()
    asyncio.run(main(start_agent=not args.proxy_only, ensure_agent=args.ensure_agent))
