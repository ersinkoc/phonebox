"""Send explicit PhoneBox replies to the corresponding local editor process."""
import json
import os
import queue
import re
import sqlite3
import subprocess
import tempfile
import threading
import time
from collections import OrderedDict
from pathlib import Path
from urllib.parse import unquote, urlsplit

from phonebox_dashboards import THREAD, agent, antigravity_index_row, launcher_settings, session_path

MAX_REPLY_LENGTH = 4000
REQUEST_ID = re.compile(r"[0-9a-f]{32}")
_lock = threading.Lock()
_replies = OrderedDict()
_working = set()


class ReplyError(Exception):
    pass


def reply_status(identifier):
    with _lock:
        return next(({k: v for k, v in entry.items() if k != "response"} for entry in reversed(_replies.values())
                     if entry["session"] == identifier), None)


def relayed_messages(identifier):
    with _lock:
        return [entry["response"].copy() for entry in _replies.values()
                if entry["session"] == identifier and entry.get("response")][-12:]


def relay_antigravity_message(entry, thread_id, event):
    params = event.get("params", {})
    update = params.get("update", {})
    if (event.get("method") != "session/update" or params.get("sessionId") != thread_id
            or update.get("sessionUpdate") != "agent_message_chunk"):
        return
    content = update.get("content", {})
    chunk = content.get("text")
    if content.get("type") != "text" or not isinstance(chunk, str) or not chunk:
        return
    with _lock:
        response = entry.setdefault("response", {"id": entry["id"], "label": "Antigravity",
                                                "at": int(time.time() * 1000), "text": "", "truncated": False})
        text = response["text"] + chunk
        response["text"] = text[:16000]
        response["truncated"] = response["truncated"] or len(text) > 16000


def submit_reply(identifier, request_id, text):
    if not isinstance(identifier, str) or not isinstance(request_id, str) or not REQUEST_ID.fullmatch(request_id):
        raise ReplyError("Invalid reply request.")
    if not isinstance(text, str) or not text.strip() or len(text) > MAX_REPLY_LENGTH:
        raise ReplyError(f"Write a message of up to {MAX_REPLY_LENGTH:,} characters.")
    with _lock:
        if request_id in _replies:
            if _replies[request_id]["session"] != identifier:
                raise ReplyError("This reply belongs to a different chat.")
            return _replies[request_id].copy()
    try:
        kind, path = session_path(identifier)
    except (OSError, ValueError, KeyError) as error:
        raise ReplyError("This chat is no longer available for replies.") from error
    match = THREAD.search(identifier)
    if not match:
        raise ReplyError("This chat has no local conversation ID.")
    thread_id = match[0].lower()
    active = next((item for item in agent("/api/work")["sessions"] if item["id"] == identifier), None)
    if (active and active.get("status") != "idle") or (not active and kind != "codex"):
        raise ReplyError("Wait until the current turn finishes before sending another reply.")
    with _lock:
        if request_id in _replies:
            if _replies[request_id]["session"] != identifier:
                raise ReplyError("This reply belongs to a different chat.")
            return _replies[request_id].copy()
        if identifier in _working or len(_working) >= 3:
            raise ReplyError("A reply is already running. Try again when it finishes.")
        _working.add(identifier)
        entry = {"id": request_id, "session": identifier, "state": "starting", "message": "Opening this chat on the PC…"}
        _replies[request_id] = entry
        for key in list(_replies)[:-64]:
            if _replies[key]["session"] not in _working:
                del _replies[key]
    threading.Thread(target=run_reply, args=(entry, kind, thread_id, path, text), daemon=True).start()
    return entry.copy()


def set_state(entry, state, message):
    with _lock:
        entry.update(state=state, message=message)


def run_reply(entry, kind, thread_id, path, text):
    try:
        if kind == "codex":
            send_codex(entry, thread_id, text)
        else:
            send_antigravity(entry, thread_id, path, text)
        set_state(entry, "finished", "Reply completed.")
    except ReplyError as error:
        set_state(entry, "failed", str(error))
    except (OSError, ValueError, KeyError, sqlite3.Error, queue.Empty):
        set_state(entry, "failed", "The local editor did not confirm the reply. Check the chat before trying again.")
    finally:
        with _lock:
            _working.discard(entry["session"])


class RpcProcess:
    def __init__(self, args, cwd, provider):
        self.provider = provider
        self.process = subprocess.Popen(args, cwd=cwd, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                        stderr=subprocess.DEVNULL, creationflags=subprocess.CREATE_NO_WINDOW)
        self.inbox = queue.SimpleQueue()
        self.sequence = 0
        self.denied = False
        self.notifications = OrderedDict()
        self.reader = threading.Thread(target=self.read, daemon=True)
        self.reader.start()

    def __enter__(self):
        return self

    def __exit__(self, *_):
        if self.process.poll() is None:
            self.process.terminate()
        self.process.wait(timeout=5)
        self.process.stdin.close()
        self.reader.join(timeout=2)
        self.process.stdout.close()

    def read(self):
        try:
            for line in self.process.stdout:
                try:
                    event = json.loads(line)
                    if isinstance(event, dict):
                        self.inbox.put(event)
                except ValueError:
                    continue
        finally:
            self.inbox.put(None)

    def send(self, message):
        self.process.stdin.write(json.dumps({"jsonrpc": "2.0", **message}).encode() + b"\n")
        self.process.stdin.flush()

    def receive(self, deadline):
        while True:
            timeout = deadline - time.monotonic()
            if timeout <= 0:
                raise queue.Empty()
            event = self.inbox.get(timeout=timeout)
            if event is None:
                raise ReplyError(f"{self.provider} closed the local connection. Check the chat on the PC.")
            if "method" not in event or "id" not in event:
                return event
            method = event["method"]
            self.denied = True
            response = {"id": event["id"]}
            if method == "session/request_permission":
                response["result"] = {"outcome": {"outcome": "cancelled"}}
            elif method in ("item/commandExecution/requestApproval", "item/fileChange/requestApproval"):
                response["result"] = {"decision": "decline"}
            else:
                response["error"] = {"code": -32601, "message": "Use the desktop app for this request."}
            self.send(response)

    def call(self, method, params, timeout=20, on_notification=None):
        self.sequence += 1
        self.send({"id": self.sequence, "method": method, "params": params})
        deadline = time.monotonic() + timeout
        while True:
            event = self.receive(deadline)
            if event.get("id") == self.sequence:
                if "error" in event:
                    reason = json.dumps(event["error"]).lower()
                    if any(word in reason for word in ("authentication", "sign in", "not authenticated", "login")):
                        raise ReplyError(f"Sign in to {self.provider} on the PC, then try again.")
                    if "active writer" in reason:
                        raise ReplyError("This chat is open in another Codex session. Reply there or close that session first.")
                    if self.denied:
                        raise ReplyError("This turn asked for permission or input. Continue in the PC app.")
                    raise ReplyError(f"{self.provider} declined the local request. Open this chat on the PC to check it.")
                return event.get("result") or {}
            if event.get("method") == "turn/completed":
                turn = event.get("params", {}).get("turn", {})
                self.notifications[turn.get("id")] = turn
            if on_notification and "method" in event:
                on_notification(event)

    def check_permission(self):
        if self.denied:
            raise ReplyError("This turn asked for permission or input. Continue in the PC app.")


def send_codex(entry, thread_id, text):
    config = launcher_settings()["apps"]["codex"]
    executable = Path(config["exe"])
    if not executable.is_file():
        raise ReplyError("Codex is unavailable on the PC.")
    with RpcProcess([str(executable), "app-server", "--listen", "stdio://"], tempfile.gettempdir(), "Codex") as rpc:
        rpc.call("initialize", {"clientInfo": {"name": "phonebox", "version": "1.0.0"}})
        rpc.send({"method": "initialized", "params": {}})
        thread = rpc.call("thread/read", {"threadId": thread_id, "includeTurns": False}).get("thread", {})
        if thread.get("id") != thread_id or thread.get("status", {}).get("type") == "active":
            raise ReplyError("The exact Codex chat is unavailable or already running.")
        source = thread.get("source")
        if isinstance(source, dict) and "subAgent" in source:
            raise ReplyError("This is a Codex subagent. Reply to its parent chat.")
        options = {"threadId": thread_id, "excludeTurns": True}
        if cwd := thread.get("cwd"):
            if not isinstance(cwd, str) or cwd.startswith(("\\", "//")) or not Path(cwd).is_dir():
                raise ReplyError("The Codex chat’s local workspace is unavailable.")
            options["cwd"] = cwd
        thread = rpc.call("thread/resume", options).get("thread", {})
        if thread.get("id") != thread_id:
            raise ReplyError("Codex could not resume the selected chat.")
        set_state(entry, "running", "Waiting for Codex…")
        turn = rpc.call("turn/start", {"threadId": thread_id, "input": [{"type": "text", "text": text}]}, 40)["turn"]
        deadline = time.monotonic() + 600
        while turn.get("status") == "inProgress":
            if completed := rpc.notifications.pop(turn["id"], None):
                turn = completed
                break
            event = rpc.receive(deadline)
            if event.get("method") == "turn/completed":
                completed = event.get("params", {}).get("turn", {})
                if completed.get("id") == turn["id"]:
                    turn = completed
        rpc.check_permission()
        if turn.get("status") != "completed":
            raise ReplyError("Codex stopped before completing the reply. Check the chat on the PC.")


def antigravity_workspace(profile, thread_id):
    row = antigravity_index_row(profile, thread_id)
    if not row or row[1] or row[2]:
        raise ReplyError("The exact Antigravity chat is unavailable or already running.")
    folders = []
    for raw in json.loads(row[0] or "[]"):
        uri = urlsplit(raw)
        if uri.scheme != "file" or uri.netloc:
            raise ReplyError("Only PC-local Antigravity projects can receive PhoneBox replies.")
        folder = Path(unquote(uri.path.lstrip("/")))
        if not folder.is_absolute() or not folder.is_dir():
            raise ReplyError("The Antigravity chat’s workspace is unavailable.")
        folders.append(str(folder))
    return folders


def send_antigravity(entry, thread_id, path, text):
    profile = "antigravity-cli" if "antigravity-cli" in path.parts else "antigravity"
    folders = antigravity_workspace(profile, thread_id)
    executables = [Path.home() / ".gemini" / "bin" / "agy.exe",
                   Path(os.environ["LOCALAPPDATA"]) / "agy" / "bin" / "agy.exe"]
    exe = next((item for item in executables if item.is_file()), None)
    if not exe:
        raise ReplyError("Antigravity CLI is unavailable on the PC.")
    cwd = folders[0] if folders else tempfile.gettempdir()
    args = [str(exe), "acp", "--disable-telemetry", "--sandbox", "--app-data-dir", profile]
    with RpcProcess(args, cwd, "Antigravity CLI") as rpc:
        auth = rpc.call("initialize", {"protocolVersion": 1, "clientCapabilities": {},
                                       "clientInfo": {"name": "phonebox", "version": "1.0.0"}})
        caps = auth.get("agentCapabilities", {}).get("sessionCapabilities", {})
        if "resume" not in caps:
            raise ReplyError("This Antigravity CLI cannot reopen existing chats.")
        options = {"sessionId": thread_id, "cwd": cwd, "mcpServers": []}
        if len(folders) > 1:
            if "additionalDirectories" not in caps:
                raise ReplyError("Open this multi-folder Antigravity chat on the PC.")
            options["additionalDirectories"] = folders[1:]
        rpc.call("session/resume", options)
        set_state(entry, "running", "Waiting for Antigravity…")
        result = rpc.call("session/prompt", {"sessionId": thread_id, "prompt": [{"type": "text", "text": text}]},
                          600, lambda event: relay_antigravity_message(entry, thread_id, event))
        rpc.check_permission()
        if result.get("stopReason") != "end_turn":
            raise ReplyError("Antigravity stopped before completing the reply. Check the chat on the PC.")
