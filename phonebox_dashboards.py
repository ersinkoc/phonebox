"""Local data for the coding and app launcher panels embedded in PhoneBox."""
import json
from hashlib import sha256
import os
import re
import secrets
import sqlite3
import subprocess
import threading
import time
from collections import deque
from contextlib import closing
from datetime import datetime
from functools import lru_cache
from html import escape
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import quote, unquote, urlsplit
from urllib.request import Request
from phonebox_local import AGENT, LOCAL, LOCAL_DIR

LAUNCH_SETTINGS = LOCAL_DIR / "project-launcher.json"
SHORTCUTS_APPS_FILE = LOCAL_DIR / "shortcuts-apps.json"
EDITOR_IDS = ("vscode", "antigravity", "antigravity-white", "codex")
THREAD = re.compile(r"[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}", re.I)
MANAGER = Path.home() / ".antigravity_tools"
ANTIGRAVITY_PROFILES = ("antigravity", "antigravity-cli")


def antigravity_index_row(profile, thread_id):
    index = Path.home() / ".gemini" / profile / "conversation_summaries.db"
    with closing(sqlite3.connect(index.as_uri() + "?mode=ro", uri=True, timeout=1)) as database:
        return database.execute(
            "SELECT workspace_uris, not_fully_idle, killed FROM conversation_summaries WHERE conversation_id = ?",
            (thread_id,),
        ).fetchone()


def project_from_path(value):
    if not isinstance(value, str) or not value:
        return {}
    path = Path(value)
    if not path.name or not path.is_absolute():
        return {}
    key = sha256(os.path.normcase(os.path.normpath(path)).encode()).hexdigest()[:16]
    return {"project": path.name, "projectKey": key}


def antigravity_project(thread_id):
    for profile in ANTIGRAVITY_PROFILES:
        try:
            row = antigravity_index_row(profile, thread_id)
            if not row:
                continue
            for raw in json.loads(row[0] or "[]"):
                uri = urlsplit(raw)
                if uri.scheme == "file" and not uri.netloc:
                    if project := project_from_path(unquote(uri.path.lstrip("/"))):
                        return project
        except (OSError, ValueError, TypeError, sqlite3.Error):
            continue
    return {}


def epoch_ms(value):
    if isinstance(value, (int, float)) and 0 < value < 10**14:
        return int(value if value > 10**11 else value * 1000)
    if isinstance(value, str):
        try:
            date = datetime.fromisoformat(value.replace("Z", "+00:00"))
            return int(date.timestamp() * 1000) if date.tzinfo else None
        except (ValueError, OverflowError):
            pass
    return None


def label(value):
    return " ".join(value.split())[:96] if isinstance(value, str) else ""


def manager_quota():
    """Project only quota fields from the active manager record."""
    try:
        index = json.loads((MANAGER / "accounts.json").read_text(encoding="utf-8-sig"))
        target = str(index.get("current_target_ide") or "").lower()
        account = index.get("current_classic_account_id") if "classic" in target else index.get("current_ide_account_id")
        active = account or index.get("current_account_id") or index.get("current_classic_account_id")
        if not isinstance(active, str) or not THREAD.fullmatch(active):
            return None
        item = json.loads((MANAGER / "accounts" / (active + ".json")).read_text(encoding="utf-8-sig"))
        quota = item.get("quota") or {}
        update = epoch_ms(quota.get("last_updated"))
        groups = []
        for group in quota.get("quota_groups") or []:
            limits = []
            for bucket in group.get("buckets") or []:
                fraction = bucket.get("remaining_fraction")
                name = label(bucket.get("display_name") or bucket.get("window"))
                if not name or not isinstance(fraction, (int, float)) or not 0 <= fraction <= 1:
                    continue
                limits.append({"label": name, "percent": round((1 - fraction) * 100, 2),
                               "resetsAt": epoch_ms(bucket.get("reset_time"))})
            if limits:
                groups.append({"name": label(group.get("display_name")), "limits": limits[:6]})
        models = []
        for model in quota.get("models") or []:
            remaining = model.get("percentage")
            name = label(model.get("display_name") or model.get("name"))
            if name and isinstance(remaining, (int, float)) and 0 <= remaining <= 100:
                models.append({"label": name, "percent": 100 - remaining,
                               "resetsAt": epoch_ms(model.get("reset_time"))})
        if not groups and not models:
            return None
        stale = not update or time.time() * 1000 - update > 20 * 60_000
        return {"id": "antigravity", "source": "manager-cache", "plan": label(quota.get("subscription_tier")),
                "updatedAt": update, "groups": groups[:8], "models": models[:30],
                "error": "Cache needs refresh" if stale or quota.get("is_forbidden") else None}
    except (OSError, ValueError, AttributeError, TypeError):
        return None


def agent(path):
    with LOCAL.open(AGENT + path, timeout=5) as response:
        return json.load(response)


def codex_titles():
    root = Path(os.getenv("CODEX_HOME") or Path.home() / ".codex")
    path = root / "session_index.jsonl"
    try:
        stat = path.stat()
        return read_codex_titles(path, (stat.st_ino, stat.st_size, stat.st_mtime_ns))
    except OSError:
        return {}


@lru_cache(maxsize=1)
def read_codex_titles(path, revision):
    with path.open("rb") as index:
        size = revision[1]
        start = max(0, size - 1024 * 1024)
        index.seek(start)
        if start:
            index.readline(size - start)
        titles = {}
        for line in index.read(max(0, size - index.tell())).splitlines():
            entry = read_json_record(line)
            if (isinstance(entry, dict) and isinstance(entry.get("id"), str)
                    and isinstance(entry.get("thread_name"), str)):
                titles[entry["id"].lower()] = entry["thread_name"][:180]
        return titles


@lru_cache(maxsize=2)
def saved_codex_chats(root, interval):
    """Offer recent desktop chats even after the live session monitor stops showing them."""
    saved = {}
    directory = Path(root) / "sessions"
    candidates = []
    for path in directory.glob("*/*/*/rollout-*.jsonl"):
        try:
            candidates.append((path.stat().st_mtime, path))
        except OSError:
            continue
    for updated, path in sorted(candidates, reverse=True)[:64]:
        match = THREAD.search(path.name)
        if not match:
            continue
        try:
            with path.open("rb") as file:
                meta = read_json_record(file.readline(1024 * 1024))
            if not isinstance(meta, dict) or meta.get("type") != "session_meta":
                continue
            payload = meta.get("payload")
            if not isinstance(payload, dict) or not isinstance(payload.get("source"), str):
                continue
            thread = match[0].lower()
            if payload.get("id") != thread:
                continue
            project = project_from_path(payload.get("cwd"))
            saved["codex:" + path.name] = (path, updated, thread, project)
        except (OSError, ValueError, TypeError):
            continue
    return saved


def recent_codex_chats():
    root = os.getenv("CODEX_HOME") or str(Path.home() / ".codex")
    return saved_codex_chats(root, int(time.monotonic() / 30))


def coding_quotas():
    quotas = agent("/api/quotas")["providers"]
    providers = [q for q in quotas if q["id"] in ("codex", "antigravity")]
    if not any(q["id"] == "antigravity" and q.get("limits") and not q.get("error") for q in providers):
        if cached := manager_quota():
            providers = [q for q in providers if q["id"] != "antigravity"] + [cached]
    return providers


def coding_sessions():
    feed = agent("/api/work")
    try:
        notices = {row["sessionId"]: row for row in agent("/api/codex/permission-notices")}
    except OSError:
        notices = {}
    titles = codex_titles()
    saved_chats = recent_codex_chats()
    result = []
    for row in feed["sessions"]:
        if row["tool"] not in ("codex", "antigravity"):
            continue
        item = {key: row.get(key) for key in ("id", "tool", "project", "title", "status", "waitingFor", "model",
                "effort", "since", "startedAt", "turnStartedAt", "outcome", "lastTool", "totalTokens",
                "inputTokens", "outputTokens", "cachedInputTokens")}
        if row["tool"] == "codex":
            if saved := saved_chats.get(row["id"]):
                item.update(saved[3])
            match = THREAD.search(row["id"])
            if match:
                thread = match[0].lower()
                item["title"] = titles.get(thread) or item["title"]
                item["thread"] = thread
                notice = notices.get(thread)
                if notice and (row.get("since") or 0) <= notice["requestedAt"]:
                    item["permission"] = notice["tool"] or "Permission request"
        elif match := THREAD.search(row["id"]):
            item.update(antigravity_project(match[0].lower()))
        result.append(item)
    current = {item["id"] for item in result}
    for identifier, (_, updated, thread, project) in list(saved_chats.items())[:16]:
        if identifier not in current and thread in titles:
            result.append({"id": identifier, "tool": "codex", "title": titles[thread], "thread": thread,
                           "status": "idle", "since": int(updated * 1000), **project})
    order = lambda row: (0 if row.get("permission") or row["status"] == "waiting" else
                         1 if row["status"] == "busy" else 2, -(row["since"] or 0))
    return sorted(result, key=order)[:30]


def recent_records(path):
    with path.open("rb") as stream:
        stream.seek(0, 2)
        start = max(0, stream.tell() - 768 * 1024)
        stream.seek(start)
        if start:
            stream.readline(768 * 1024)
        for line in stream.read(768 * 1024).splitlines():
            row = read_json_record(line)
            if isinstance(row, dict):
                yield row


def session_path(identifier):
    if not isinstance(identifier, str):
        raise ValueError("Missing session.")
    current = next((s for s in agent("/api/work")["sessions"] if s["id"] == identifier), None)
    if not current:
        saved = recent_codex_chats().get(identifier)
        if saved and saved[0].is_file() and saved[2] in codex_titles():
            return "codex", saved[0]
        raise ValueError("This session is no longer recent.")
    kind, _, key = identifier.partition(":")
    if kind == "antigravity" and THREAD.fullmatch(key):
        roots = (Path.home() / ".gemini" / name / "brain" for name in ANTIGRAVITY_PROFILES)
        paths = (root / key / ".system_generated" / "logs" / "transcript.jsonl" for root in roots)
    elif kind == "codex" and key.startswith("rollout-") and Path(key).name == key and key.endswith(".jsonl"):
        root = Path(os.getenv("CODEX_HOME") or Path.home() / ".codex") / "sessions"
        paths = root.glob("*/*/*/" + key) if re.fullmatch(r"rollout-[\w.-]+\.jsonl", key) else ()
    else:
        raise ValueError("This provider has no local viewer.")
    for path in paths:
        if path.is_file():
            return kind, path
    raise ValueError("No readable local conversation found.")


def session_detail(identifier, include_text=False):
    kind, path = session_path(identifier)
    events = deque(maxlen=32)
    for record in recent_records(path):
        if include_text:
            if message := conversation_message(kind, record):
                events.append(message)
            continue
        stamp = record.get("timestamp") if kind == "codex" else record.get("created_at")
        category = record.get("type")
        payload = record.get("payload") if kind == "codex" else record
        if not isinstance(payload, dict):
            continue
        step = payload.get("type")
        title = ""
        if kind == "codex" and category == "event_msg":
            title = {"task_started": "Turn started", "turn_aborted": "Turn stopped",
                     "task_complete": "Turn completed"}.get(step, "")
        elif kind == "codex" and category == "response_item":
            role = payload.get("role")
            if step == "message" and role in ("user", "assistant"):
                title = "You" if role == "user" else "Codex"
            elif step == "function_call":
                title = "Tool call · " + label(payload.get("name"))
        elif kind == "antigravity" and step in ("USER_INPUT", "PLANNER_RESPONSE"):
            if step == "USER_INPUT":
                title = "You"
            elif payload.get("status") == "ERROR":
                title = "Turn failed"
            elif payload.get("tool_calls"):
                title = "Tool call"
            elif isinstance(payload.get("content"), str):
                title = "Antigravity"
        if title:
            events.append({"label": title, "at": epoch_ms(stamp)})
    return list(events)


def conversation_message(kind, record):
    if kind == "codex":
        payload = record.get("payload")
        if (record.get("type") != "response_item" or not isinstance(payload, dict)
                or payload.get("type") != "message" or payload.get("phase") == "analysis"
                or payload.get("role") not in ("user", "assistant")):
            return None
        parts = payload.get("content")
        if not isinstance(parts, list):
            return None
        text = "\n".join(part["text"][:16001] for part in parts[:16]
                         if isinstance(part, dict) and part.get("type") in ("input_text", "output_text")
                         and isinstance(part.get("text"), str))
        speaker = "You" if payload["role"] == "user" else "Codex"
        stamp = record.get("timestamp")
    else:
        step = record.get("type")
        if step not in ("USER_INPUT", "PLANNER_RESPONSE") or record.get("tool_calls") or record.get("status") == "ERROR":
            return None
        text = record.get("content")
        speaker = "You" if step == "USER_INPUT" else "Antigravity"
        stamp = record.get("created_at")
    if not isinstance(text, str) or not text.strip() or text.lstrip().startswith("<environment_context>"):
        return None
    return {"label": speaker, "at": epoch_ms(stamp),
            "text": text[:16000], "truncated": len(text) > 16000}


CONVERSATION_WINDOW = 2 * 1024 * 1024
CONVERSATION_PAGE_SIZE = 16


def conversation_cursor(stream, offset):
    start = max(0, offset - 64)
    stream.seek(start)
    return f"{offset}.{sha256(stream.read(offset - start)).hexdigest()[:16]}"


def read_json_record(line):
    try:
        return json.loads(line)
    except ValueError:
        return None


def conversation_updates(stream, kind, size, after):
    match = re.fullmatch(r"(0|[1-9][0-9]{0,17})\.[0-9a-f]{16}", after)
    if not match:
        raise ValueError("Invalid conversation cursor.")
    offset = start = int(match[1])
    if offset > size or conversation_cursor(stream, offset) != after:
        return {"reset": True}
    stream.seek(offset)
    block = stream.read(CONVERSATION_WINDOW)
    messages = []
    lines = block.split(b"\n")
    for index, line in enumerate(lines):
        terminated = index < len(lines) - 1
        record = read_json_record(line)
        if not terminated and (offset + len(line) < size or record is None):
            break
        offset += len(line) + int(terminated)
        if isinstance(record, dict) and (message := conversation_message(kind, record)):
            messages.append(message)
            if len(messages) == CONVERSATION_PAGE_SIZE:
                break
    if offset == start and size - offset >= CONVERSATION_WINDOW:
        return {"reset": True}
    return {"messages": messages, "nextAfter": conversation_cursor(stream, offset),
            "more": offset < size and (len(messages) == CONVERSATION_PAGE_SIZE or len(block) == CONVERSATION_WINDOW)}


def conversation_page(identifier, before=None, after=None):
    kind, path = session_path(identifier)
    if before is not None and (type(before) is not int or before < 1):
        raise ValueError("Invalid conversation cursor.")
    if after is not None and (before is not None or not isinstance(after, str)):
        raise ValueError("Invalid conversation cursor.")
    with path.open("rb") as stream:
        stream.seek(0, 2)
        size = stream.tell()
        if after is not None:
            return conversation_updates(stream, kind, size, after)
        if before is not None and before > size:
            raise ValueError("The conversation changed. Reopen it to refresh.")
        end = size if before is None else before
        start = max(0, end - CONVERSATION_WINDOW)
        stream.seek(start)
        block = stream.read(end - start)
        next_after = None
        if before is None:
            tail = block.rsplit(b"\n", 1)[-1]
            # Wait for the writer to finish appending an incomplete last record.
            latest = end if not tail or read_json_record(tail) is not None else end - len(tail)
            next_after = conversation_cursor(stream, latest)
    messages = []
    if start:
        # The oldest line may straddle the read window. Include it in the next page.
        first_newline = block.find(b"\n")
        if first_newline < 0:
            return {"messages": [], "nextBefore": start, "nextAfter": next_after}
        start += first_newline + 1
        block = block[first_newline + 1:]
    offset = start + len(block) + 1
    next_before = start
    for line in reversed(block.split(b"\n")):
        offset -= len(line) + 1
        record = read_json_record(line)
        if isinstance(record, dict) and (message := conversation_message(kind, record)):
            messages.append(message)
            if len(messages) == CONVERSATION_PAGE_SIZE:
                next_before = offset
                break
    return {"messages": list(reversed(messages)), "nextBefore": next_before or None,
            "nextAfter": next_after}


def open_conversation(identifier):
    """Open a short-lived PC-side view, on a fresh port that is never forwarded over USB."""
    messages = session_detail(identifier, include_text=True)
    blocks = []
    for item in messages:
        stamp = datetime.fromtimestamp(item["at"] / 1000).strftime("%d %b, %I:%M %p") if item["at"] else ""
        blocks.append(f'<article><header><strong>{escape(item["label"])}</strong>{escape(stamp)}</header>'
                      f'<p>{escape(item["text"])}</p></article>')
    if not blocks:
        blocks.append("<p>No messages were available in the recent local records.</p>")
    view = """<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport"
content="width=device-width,initial-scale=1"><title>PhoneBox conversation</title>
<style>
:root{color-scheme:dark}body{margin:36px auto;padding:0 18px;max-width:760px;background:#11181d;color:#edf4f7;
font:16px/1.55 "Segoe UI",sans-serif}h1{font-size:28px}article{margin:14px 0;padding:16px 19px;
background:#17242c;border:1px solid #34444e;border-radius:12px}header{display:flex;justify-content:space-between;
gap:16px;color:#a2e2d3;font-size:13px}p{white-space:pre-wrap;overflow-wrap:anywhere;margin:8px 0 0}
</style><main><h1>Recent conversation</h1>""" + "".join(blocks) + "</main></html>"
    response = view.encode()
    key = "/" + secrets.token_urlsafe(24)

    class Conversation(BaseHTTPRequestHandler):
        def log_message(self, *args):
            pass

        def do_GET(self):
            if self.path != key or self.headers.get("Host") != f"127.0.0.1:{self.server.server_port}":
                self.send_error(404)
                return
            self.send_response(200)
            self.send_header("Content-Type", "text/html; charset=utf-8")
            self.send_header("Cache-Control", "no-store")
            self.send_header("Referrer-Policy", "no-referrer")
            self.send_header("Content-Security-Policy", "default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'")
            self.send_header("Content-Length", str(len(response)))
            self.end_headers()
            self.wfile.write(response)

    server = ThreadingHTTPServer(("127.0.0.1", 0), Conversation)
    worker = threading.Thread(target=server.serve_forever, daemon=True)
    worker.start()

    def close():
        server.shutdown()
        server.server_close()

    timer = threading.Timer(60, close)
    timer.daemon = True
    timer.start()
    try:
        os.startfile(f"http://127.0.0.1:{server.server_port}{key}")
    except OSError:
        timer.cancel()
        close()
        raise


def launcher_settings():
    return json.loads(LAUNCH_SETTINGS.read_text(encoding="utf-8-sig"))


def launcher_catalog():
    settings = launcher_settings()
    return {
        "apps": [{"id": key, "name": item["name"], "available": Path(item["exe"]).is_file(),
                  "icon": "launcher-icon?id=" + key}
                 for key, item in settings["apps"].items() if key in EDITOR_IDS]
    }


def launcher_icon(key):
    settings = launcher_settings()
    if key not in settings["apps"]:
        return None
    icon = LOCAL_DIR / "launcher-icons" / (key + ".png")
    if icon.is_file():
        return icon.read_bytes()
    return None


def launch_apps(app_ids):
    settings = launcher_settings()
    if not isinstance(app_ids, list) or not app_ids or len(app_ids) > len(EDITOR_IDS):
        raise ValueError("Select at least one app.")
    apps = settings["apps"]
    if any(key not in EDITOR_IDS or key not in apps for key in app_ids):
        raise ValueError("An app selection is invalid.")
    opened, unavailable = [], []
    for key in dict.fromkeys(app_ids):
        app = apps[key]
        try:
            exe = Path(app["exe"])
            if key == "codex":
                os.startfile("shell:AppsFolder\\" + app["appId"])
            else:
                subprocess.Popen([str(exe), "--new-window"], cwd=exe.parent, creationflags=subprocess.CREATE_NO_WINDOW)
        except OSError:
            unavailable.append(app["name"])
        else:
            opened.append(app["name"])
    return {"opened": opened, "unavailable": unavailable}


def open_codex_thread(thread):
    if not isinstance(thread, str) or not THREAD.fullmatch(thread) or thread not in codex_titles():
        raise ValueError("This Codex chat is unavailable.")
    os.startfile(f"codex://threads/{thread}")


def _scan_start_menu_apps():
    roots = [
        Path(os.environ.get("APPDATA", "")) / "Microsoft" / "Windows" / "Start Menu" / "Programs",
        Path(os.environ.get("PROGRAMDATA", r"C:\ProgramData")) / "Microsoft" / "Windows" / "Start Menu" / "Programs",
    ]
    found = {}
    skip_words = ("uninstall", "readme", "help", "manual", "license", "documentation", "release notes")
    for root in roots:
        if not root.is_dir():
            continue
        for lnk in root.rglob("*.lnk"):
            name = lnk.stem.strip()
            low = name.lower()
            if not name or any(w in low for w in skip_words):
                continue
            aid = "lnk:" + sha256(str(lnk).lower().encode()).hexdigest()[:12]
            if low not in found:
                found[low] = {"id": aid, "name": name, "kind": "lnk", "target": str(lnk)}
    return sorted(found.values(), key=lambda a: a["name"].casefold())


@lru_cache(maxsize=1)
def _cached_start_menu(bucket):
    return _scan_start_menu_apps()


def _default_pinned_apps():
    apps = []
    try:
        for item in launcher_catalog()["apps"]:
            if item["available"]:
                apps.append({"id": "ed:" + item["id"], "name": item["name"], "kind": "editor",
                             "target": item["id"], "icon": item["icon"]})
    except OSError:
        pass
    defaults = [
        ("sc:browser", "Brave", "shortcut", "browser", "globe"),
        ("sc:terminal", "Terminal", "shortcut", "terminal", "terminal"),
        ("sc:explorer", "Files", "shortcut", "explorer", "folder"),
        ("sc:discord", "Discord", "shortcut", "discord", "chat"),
        ("uri:spotify", "Spotify", "uri", "spotify:", "music"),
        ("sc:calc", "Calculator", "shortcut", "calc", "calc"),
        ("sc:settings", "Settings", "shortcut", "settings", "settings"),
    ]
    for aid, name, kind, target, glyph in defaults:
        apps.append({"id": aid, "name": name, "kind": kind, "target": target, "glyph": glyph})
    return apps


def load_pinned_apps():
    if SHORTCUTS_APPS_FILE.is_file():
        try:
            data = json.loads(SHORTCUTS_APPS_FILE.read_text(encoding="utf-8"))
            if isinstance(data, list) and data:
                return data
        except (OSError, ValueError):
            pass
    return _default_pinned_apps()


def save_pinned_apps(apps):
    LOCAL_DIR.mkdir(parents=True, exist_ok=True)
    tmp = SHORTCUTS_APPS_FILE.with_suffix(".tmp")
    tmp.write_text(json.dumps(apps, indent=2), encoding="utf-8")
    tmp.replace(SHORTCUTS_APPS_FILE)


def shortcuts_state():
    pinned = load_pinned_apps()
    pinned_ids = {a["id"] for a in pinned}
    installed = _cached_start_menu(int(time.monotonic() / 120))
    available = [{"id": a["id"], "name": a["name"]} for a in installed if a["id"] not in pinned_ids]
    audio = None
    try:
        st = agent("/api/controls/state")
        devs = (st.get("audio") or {}).get("devices") or []
        out = next((d for d in devs if d.get("direction") == "output" and d.get("default")), None)
        if not out:
            out = next((d for d in devs if d.get("direction") == "output"), None)
        if out:
            audio = {
                "id": out.get("id") or "",
                "name": out.get("name") or "PC Audio",
                "volume": int(out.get("volume") or 0),
                "muted": bool(out.get("muted")),
            }
    except (OSError, ValueError, KeyError):
        pass
    return {"apps": pinned, "available": available, "audio": audio}


def update_shortcut_apps(op, app_id):
    if not isinstance(app_id, str) or not app_id:
        raise ValueError("Missing app id.")
    pinned = load_pinned_apps()
    if op == "remove":
        updated = [a for a in pinned if a["id"] != app_id]
        if len(updated) == len(pinned):
            raise ValueError("App not found.")
        save_pinned_apps(updated)
        return {"ok": True, "apps": updated}
    if op == "add":
        if any(a["id"] == app_id for a in pinned):
            return {"ok": True, "apps": pinned}
        installed = _cached_start_menu(int(time.monotonic() / 120))
        match = next((a for a in installed if a["id"] == app_id), None)
        if not match:
            raise ValueError("Installed app not found.")
        pinned.append({"id": match["id"], "name": match["name"], "kind": "lnk",
                       "target": match["target"], "glyph": "app"})
        save_pinned_apps(pinned)
        return {"ok": True, "apps": pinned}
    raise ValueError("Invalid operation.")


def launch_shortcut_app(app_id):
    if not isinstance(app_id, str) or not app_id:
        raise ValueError("Missing app id.")
    pinned = load_pinned_apps()
    app = next((a for a in pinned if a["id"] == app_id), None)
    if not app:
        raise ValueError("App is not in shortcuts.")
    kind = app.get("kind")
    target = app.get("target") or ""
    if kind == "editor":
        return launch_apps([target])
    if kind == "shortcut":
        with LOCAL.open(Request(AGENT + "/api/run/" + quote(target, safe=""), method="POST"), timeout=8) as r:
            r.read()
        return {"opened": [app["name"]]}
    if kind == "uri":
        if target != "spotify:":
            raise ValueError("Unsupported URI.")
        os.startfile(target)
        return {"opened": [app["name"]]}
    if kind == "lnk":
        path = Path(target)
        if not path.is_file() or path.suffix.lower() != ".lnk":
            raise ValueError("Shortcut file is missing.")
        os.startfile(str(path))
        return {"opened": [app["name"]]}
    raise ValueError("Unsupported app kind.")


def pc_control(action, value=None):
    def post_agent(path):
        with LOCAL.open(Request(AGENT + path, method="POST"), timeout=8) as r:
            raw = r.read()
            return json.loads(raw.decode("utf-8")) if raw else {"ok": True}

    if action == "lock":
        return post_agent("/api/controls/command/lock")
    if action == "monitor-off":
        return post_agent("/api/controls/command/monitor-off")
    if action == "mics-off":
        return post_agent("/api/controls/command/mics-camera-off")
    if action == "mics-on":
        return post_agent("/api/controls/command/mics-on")
    if action == "media-toggle":
        return post_agent("/api/controls/command/media?op=playpause")
    if action == "desktop-prev":
        return post_agent("/api/controls/command/desktop?value=-1")
    if action == "desktop-next":
        return post_agent("/api/controls/command/desktop?value=1")
    if action == "mute-toggle":
        return post_agent("/api/run/mute")
    if action == "snip":
        return post_agent("/api/run/snip")
    if action == "settings":
        return post_agent("/api/run/settings")
    if action == "taskmgr":
        subprocess.Popen(["taskmgr.exe"], creationflags=subprocess.CREATE_NO_WINDOW)
        return {"ok": True}
    if action == "volume":
        if not isinstance(value, (int, float)) or not (0 <= value <= 100):
            raise ValueError("Invalid volume.")
        st = agent("/api/controls/state")
        devs = (st.get("audio") or {}).get("devices") or []
        out = next((d for d in devs if d.get("direction") == "output" and d.get("default")), None)
        if not out:
            raise ValueError("No default audio output.")
        did = quote(out["id"], safe="")
        return post_agent(f"/api/controls/command/device?id={did}&value={int(round(value))}")
    raise ValueError("Unknown PC control action.")
