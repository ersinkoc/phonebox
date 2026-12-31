"""Serve the library view on loopback for PhoneBox's preview and the USB phone."""
import hashlib
import json
import os
import re
import secrets
import subprocess
import threading
import time
from collections import OrderedDict
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.error import HTTPError, URLError
from urllib.parse import parse_qs, quote, urlsplit
from urllib.request import HTTPRedirectHandler, ProxyHandler, Request, build_opener

from phonebox_local import AGENT, LOCAL, LOCAL_DIR

PORT = 18767
ADDRESS = f"http://127.0.0.1:{PORT}"
PHONE = os.environ.get("PHONEBOX_PHONE_SERIAL", "")
APPDATA_DIR = Path(os.environ["APPDATA"]) / "PhoneBox"
KEY_FILE = LOCAL_DIR / "spotify-panel.key"
COVER_CACHE_DIR = LOCAL_DIR / "spotify-covers"
META_CACHE_FILE = LOCAL_DIR / "spotify-library-meta.json"
SPOTIFY_CRED_FILE = APPDATA_DIR / "config.json.spotify.json"
CONFIG_FILE = APPDATA_DIR / "config.json"

COLLECTION_PREFIX = "pbox-collection-"
COLLECTION_RE = re.compile(rf"^{COLLECTION_PREFIX}(album|playlist)-([A-Za-z0-9]{{22}})$")
COLLECTION_URI_RE = re.compile(r"spotify:(album|playlist):([A-Za-z0-9]{22})")
TRACK_URI_RE = re.compile(r"^spotify:(track|episode):[A-Za-z0-9]{22}$")
DEVICE_ID_RE = re.compile(r"^[A-Za-z0-9_-]{1,128}$")
ALLOWED_IMAGE_HOSTS = ("scdn.co", "spotifycdn.com")
META_TTL_SEC = 900
META_RETRY_SEC = 30
TRACKS_TTL_SEC = 300
MAX_MEM_COVERS = 300
MAX_TRACK_CACHE = 64

_token_lock = threading.Lock()
_meta_lock = threading.Lock()
_tracks_lock = threading.Lock()
_cover_lock = threading.Lock()
_saved_lock = threading.Lock()

_meta_cache = {"at": None, "data": {}, "retry_after": 0.0}
_tracks_cache: OrderedDict[tuple, tuple[float, dict]] = OrderedDict()
_cover_mem: OrderedDict[str, tuple[str, bytes]] = OrderedDict()
_saved_cache: OrderedDict[str, tuple[float, bool]] = OrderedDict()


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, request, response, code, message, headers, target):
        return None


SPOTIFY = build_opener(ProxyHandler({}), NoRedirect())


def panel_key():
    if not KEY_FILE.exists():
        try:
            with KEY_FILE.open("x", encoding="ascii") as key:
                key.write(secrets.token_hex(24))
        except FileExistsError:
            pass
    return KEY_FILE.read_text(encoding="ascii").strip()


def usb_connection():
    adb = Path(os.environ["LOCALAPPDATA"]) / "Android/Sdk/platform-tools/adb.exe"
    args = [str(adb), "-s", PHONE, "reverse"]
    port = f"tcp:{PORT}"
    result = subprocess.run(args + ["--list"], capture_output=True, text=True, timeout=4,
                            creationflags=subprocess.CREATE_NO_WINDOW)
    if result.returncode == 0 and not any(line.split()[1:2] == [port] for line in result.stdout.splitlines()):
        subprocess.run(args + ["--no-rebind", port, port], capture_output=True, timeout=4,
                       creationflags=subprocess.CREATE_NO_WINDOW)


def is_spotify_image_url(url):
    if not isinstance(url, str) or not url or len(url) > 500:
        return False
    parts = urlsplit(url)
    if parts.scheme != "https" or parts.username or parts.password or parts.port is not None:
        return False
    host = (parts.hostname or "").lower()
    if not any(host == d or host.endswith("." + d) for d in ALLOWED_IMAGE_HOSTS):
        return False
    return parts.path.startswith("/") and ".." not in parts.path


def pick_image_url(images):
    valid = [img for img in (images or []) if isinstance(img, dict) and is_spotify_image_url(img.get("url"))]
    if not valid:
        return ""
    sized = [img for img in valid if isinstance(img.get("width"), int) and img["width"] > 0]
    if sized:
        medium = [img for img in sized if img["width"] >= 120]
        chosen = min(medium, key=lambda img: img["width"]) if medium else max(sized, key=lambda img: img["width"])
        return chosen["url"]
    return valid[0]["url"]


def cover_proxy_path(url):
    return f"cover?u={quote(url, safe='')}" if is_spotify_image_url(url) else ""


def read_spotify_auth():
    if SPOTIFY_CRED_FILE.exists():
        try:
            data = json.loads(SPOTIFY_CRED_FILE.read_text(encoding="utf-8"))
            access = data.get("Access") or ""
            expires = data.get("Expires") or 0
            if access:
                return access, int(expires)
        except (OSError, ValueError, TypeError):
            pass
    if CONFIG_FILE.exists():
        try:
            cfg = json.loads(CONFIG_FILE.read_text(encoding="utf-8"))
            token = (cfg.get("controls") or {}).get("spotifyToken") or ""
            if token:
                return token, 0
        except (OSError, ValueError, TypeError):
            pass
    return "", 0


def read_spotify_device():
    if CONFIG_FILE.exists():
        try:
            cfg = json.loads(CONFIG_FILE.read_text(encoding="utf-8"))
            return (cfg.get("controls") or {}).get("spotifyDevice") or ""
        except (OSError, ValueError, TypeError):
            pass
    return ""


def get_access_token(force_refresh=False):
    with _token_lock:
        access, expires = read_spotify_auth()
        now_ms = int(time.time() * 1000)
        if not force_refresh and access and (expires == 0 or expires - now_ms > 60_000):
            return access
        try:
            with LOCAL.open(AGENT + "/api/controls/spotify/state", timeout=10) as r:
                r.read()
        except (OSError, URLError):
            pass
        access, _ = read_spotify_auth()
        return access


def spotify_api(method, path, body=None, timeout=12):
    payload = json.dumps(body).encode("utf-8") if body is not None else None
    for attempt in range(2):
        token = get_access_token(force_refresh=(attempt > 0))
        if not token:
            raise RuntimeError("Spotify is not connected.")
        headers = {"Authorization": "Bearer " + token}
        if payload is not None:
            headers["Content-Type"] = "application/json"
        req = Request("https://api.spotify.com/v1/" + path, data=payload, method=method, headers=headers)
        try:
            with SPOTIFY.open(req, timeout=timeout) as resp:
                raw = resp.read()
                # Playback commands can return a non-JSON success acknowledgement.
                # Only reads have a response document that callers consume.
                return json.loads(raw.decode("utf-8")) if method == "GET" and raw else None
        except HTTPError as exc:
            if exc.code == 401 and attempt == 0:
                continue
            raise


def load_disk_meta():
    if META_CACHE_FILE.exists():
        try:
            obj = json.loads(META_CACHE_FILE.read_text(encoding="utf-8"))
            if isinstance(obj, dict) and isinstance(obj.get("data"), dict):
                return float(obj.get("at", 0.0)), obj["data"]
        except (OSError, ValueError, TypeError):
            pass
    return None, {}


def save_disk_meta(at, data):
    try:
        LOCAL_DIR.mkdir(parents=True, exist_ok=True)
        tmp = META_CACHE_FILE.with_suffix(".tmp")
        tmp.write_text(json.dumps({"at": at, "data": data}), encoding="utf-8")
        tmp.replace(META_CACHE_FILE)
    except OSError:
        pass


def saved_collections(kind, fetch_page):
    offset = 0
    while True:
        page = fetch_page(f"me/{kind}?limit=50&offset={offset}")
        rows = page.get("items") or []
        for row in rows:
            if not isinstance(row, dict):
                continue
            entry = row.get("album") if kind == "albums" else row
            if not isinstance(entry, dict):
                continue
            uri = entry.get("uri")
            if isinstance(uri, str) and (match := COLLECTION_URI_RE.fullmatch(uri)):
                yield f"{COLLECTION_PREFIX}{match[1]}-{match[2]}", entry
        if not page.get("next") or not rows:
            return
        offset += len(rows)


def collection_meta(entry, kind, fallback_name=""):
    if kind == "album":
        subtitle = ", ".join(a.get("name", "") for a in (entry.get("artists") or []) if a.get("name"))
        count = entry.get("total_tracks")
    else:
        subtitle = (entry.get("owner") or {}).get("display_name") or ""
        counts = entry.get("items") or entry.get("tracks") or {}
        count = counts.get("total") if isinstance(counts, dict) else 0
    return {"name": entry.get("name") or fallback_name, "subtitle": subtitle,
            "trackCount": int(count) if isinstance(count, int) else 0,
            "imageUrl": pick_image_url(entry.get("images"))}


def fetch_all_collection_meta():
    def fetch_page(path):
        return spotify_api("GET", path, timeout=15)

    meta = {}
    for kind in ("album", "playlist"):
        for key, entry in saved_collections(kind + "s", fetch_page):
            meta[key] = {**collection_meta(entry, kind), "order": len(meta)}
    return meta


def get_collection_meta(force_refresh=False):
    with _meta_lock:
        if not force_refresh and time.monotonic() < _meta_cache["retry_after"]:
            return _meta_cache["data"]
        if _meta_cache["at"] is None:
            at, data = load_disk_meta()
            if at is not None:
                _meta_cache["at"] = at
                _meta_cache["data"] = data
        at = _meta_cache["at"]
        fresh = at is not None and (time.time() - at) < META_TTL_SEC
        if fresh and not force_refresh:
            return _meta_cache["data"]
        try:
            data = fetch_all_collection_meta()
            now = time.time()
            _meta_cache["at"] = now
            _meta_cache["data"] = data
            _meta_cache["retry_after"] = 0.0
            save_disk_meta(now, data)
            return data
        except Exception:
            _meta_cache["retry_after"] = time.monotonic() + META_RETRY_SEC
            return _meta_cache["data"]


def collection_summary(key, fallback_name=""):
    match = COLLECTION_RE.fullmatch(key)
    if not match:
        return None
    meta = get_collection_meta().get(key)
    kind, sid = match.group(1), match.group(2)
    if not meta:
        try:
            if kind == "album":
                entry = spotify_api("GET", f"albums/{sid}")
            else:
                entry = spotify_api("GET", f"playlists/{sid}?fields=name,owner(display_name),images,items(total)")
            meta = collection_meta(entry, kind, fallback_name)
            with _meta_lock:
                _meta_cache["data"][key] = meta
        except Exception:
            meta = {"name": fallback_name, "subtitle": "", "trackCount": 0, "imageUrl": ""}
    return {
        "id": key,
        "kind": kind,
        "name": meta.get("name") or fallback_name,
        "subtitle": meta.get("subtitle") or "",
        "trackCount": meta.get("trackCount") or 0,
        "image": cover_proxy_path(meta.get("imageUrl") or ""),
    }


def fetch_tracks_page(key, offset, limit):
    match = COLLECTION_RE.fullmatch(key)
    if not match:
        raise ValueError("Invalid collection key")
    kind, sid = match.group(1), match.group(2)
    limit = max(1, min(limit, 50 if kind == "album" else 100))
    offset = max(0, offset)
    cache_key = (key, offset, limit)
    now = time.time()
    with _tracks_lock:
        cached = _tracks_cache.get(cache_key)
        if cached and (now - cached[0]) < TRACKS_TTL_SEC:
            _tracks_cache.move_to_end(cache_key)
            return cached[1]

    summary = collection_summary(key)
    if kind == "album":
        data = spotify_api("GET", f"albums/{sid}/tracks?limit={limit}&offset={offset}")
        raw_items = data.get("items") or []
        tracks = []
        for t in raw_items:
            if not isinstance(t, dict) or not t.get("name"):
                continue
            uri = t.get("uri") or ""
            tracks.append({
                "uri": uri,
                "name": t.get("name") or "",
                "artist": ", ".join(a.get("name", "") for a in (t.get("artists") or []) if a.get("name")),
                "durationMs": t.get("duration_ms") or 0,
                "trackNumber": t.get("track_number") or 0,
                "image": "",
                "playable": (not t.get("is_local")) and bool(TRACK_URI_RE.fullmatch(uri)),
            })
    else:
        data = spotify_api("GET", f"playlists/{sid}/items?limit={limit}&offset={offset}")
        raw_items = data.get("items") or []
        tracks = []
        for idx, row in enumerate(raw_items):
            if not isinstance(row, dict):
                continue
            entry = row.get("item") or row.get("track")
            if not isinstance(entry, dict) or not entry.get("name"):
                continue
            uri = entry.get("uri") or ""
            if entry.get("artists"):
                artist = ", ".join(a.get("name", "") for a in entry["artists"] if a.get("name"))
            else:
                artist = (entry.get("show") or {}).get("name") or ""
            imgs = (entry.get("album") or {}).get("images") or entry.get("images") or []
            tracks.append({
                "uri": uri,
                "name": entry.get("name") or "",
                "artist": artist,
                "durationMs": entry.get("duration_ms") or 0,
                "trackNumber": offset + idx + 1,
                "image": cover_proxy_path(pick_image_url(imgs)),
                "playable": (not entry.get("is_local")) and bool(TRACK_URI_RE.fullmatch(uri)),
            })

    total = data.get("total")
    if not isinstance(total, int):
        total = summary.get("trackCount") or (offset + len(raw_items))
    if summary and not summary.get("trackCount"):
        summary["trackCount"] = total
    next_offset = offset + len(raw_items) if data.get("next") and raw_items else None
    result = {
        "collection": summary,
        "items": tracks,
        "offset": offset,
        "limit": limit,
        "total": total,
        "nextOffset": next_offset,
    }
    with _tracks_lock:
        _tracks_cache[cache_key] = (now, result)
        _tracks_cache.move_to_end(cache_key)
        while len(_tracks_cache) > MAX_TRACK_CACHE:
            _tracks_cache.popitem(last=False)
    return result


def detect_image_mime(data):
    if data.startswith(b"\xff\xd8\xff"):
        return "image/jpeg"
    if data.startswith(b"\x89PNG\r\n\x1a\n"):
        return "image/png"
    if data.startswith(b"RIFF") and data[8:12] == b"WEBP":
        return "image/webp"
    if data.startswith((b"GIF87a", b"GIF89a")):
        return "image/gif"
    return "image/jpeg"


def fetch_cover_bytes(url):
    digest = hashlib.sha256(url.encode("utf-8")).hexdigest()
    with _cover_lock:
        if digest in _cover_mem:
            _cover_mem.move_to_end(digest)
            return _cover_mem[digest]

    disk_path = COVER_CACHE_DIR / digest
    if disk_path.exists():
        try:
            body = disk_path.read_bytes()
            if body:
                mime = detect_image_mime(body)
                with _cover_lock:
                    _cover_mem[digest] = (mime, body)
                    _cover_mem.move_to_end(digest)
                    while len(_cover_mem) > MAX_MEM_COVERS:
                        _cover_mem.popitem(last=False)
                return mime, body
        except OSError:
            pass

    req = Request(url, headers={"User-Agent": "PhoneBox-SpotifyPanel/1.0"})
    with SPOTIFY.open(req, timeout=12) as resp:
        ctype = (resp.headers.get("Content-Type") or "").split(";")[0].strip().lower()
        if not ctype.startswith("image/"):
            raise ValueError("Not an image")
        body = resp.read(5 * 1024 * 1024 + 1)
        if not body or len(body) > 5 * 1024 * 1024:
            raise ValueError("Image size out of range")
    mime = ctype if ctype in ("image/jpeg", "image/png", "image/webp", "image/gif") else detect_image_mime(body)
    try:
        COVER_CACHE_DIR.mkdir(parents=True, exist_ok=True)
        tmp = disk_path.with_suffix(".tmp")
        tmp.write_bytes(body)
        tmp.replace(disk_path)
    except OSError:
        pass
    with _cover_lock:
        _cover_mem[digest] = (mime, body)
        _cover_mem.move_to_end(digest)
        while len(_cover_mem) > MAX_MEM_COVERS:
            _cover_mem.popitem(last=False)
    return mime, body


def device_query(device_id=None):
    if not device_id:
        return ""
    if not isinstance(device_id, str) or not DEVICE_ID_RE.fullmatch(device_id):
        raise ValueError("Invalid device id.")
    return "?device_id=" + quote(device_id, safe="")


def is_track_saved(uri):
    if not uri or not TRACK_URI_RE.fullmatch(uri):
        return False
    now = time.time()
    with _saved_lock:
        cached = _saved_cache.get(uri)
        if cached and (now - cached[0]) < 30:
            return cached[1]
    try:
        res = spotify_api("GET", "me/library/contains?uris=" + quote(uri, safe=""), timeout=8)
        saved = bool(isinstance(res, list) and res and res[0])
    except Exception:
        return False
    with _saved_lock:
        _saved_cache[uri] = (now, saved)
        _saved_cache.move_to_end(uri)
        while len(_saved_cache) > 128:
            _saved_cache.popitem(last=False)
    return saved


def fetch_liked_tracks(offset=0, limit=50):
    limit = max(1, min(limit, 50))
    offset = max(0, offset)
    data = spotify_api("GET", f"me/tracks?limit={limit}&offset={offset}", timeout=12) or {}
    raw_items = data.get("items") or []
    tracks = []
    for idx, row in enumerate(raw_items):
        if not isinstance(row, dict):
            continue
        entry = row.get("track")
        if not isinstance(entry, dict) or not entry.get("name"):
            continue
        uri = entry.get("uri") or ""
        artist = ", ".join(a.get("name", "") for a in (entry.get("artists") or []) if a.get("name"))
        imgs = (entry.get("album") or {}).get("images") or []
        tracks.append({
            "uri": uri,
            "name": entry.get("name") or "",
            "artist": artist,
            "durationMs": entry.get("duration_ms") or 0,
            "trackNumber": offset + idx + 1,
            "image": cover_proxy_path(pick_image_url(imgs)),
            "playable": (not entry.get("is_local")) and bool(TRACK_URI_RE.fullmatch(uri)),
        })
    total = data.get("total")
    if not isinstance(total, int):
        total = offset + len(raw_items)
    next_offset = offset + len(raw_items) if data.get("next") and raw_items else None
    return {
        "items": tracks,
        "offset": offset,
        "limit": limit,
        "total": total,
        "nextOffset": next_offset,
    }


def fetch_queue():
    data = spotify_api("GET", "me/player/queue?additional_types=track,episode", timeout=10) or {}
    raw = data.get("queue") or []
    tracks = []
    for entry in raw[:25]:
        if not isinstance(entry, dict) or not entry.get("name"):
            continue
        uri = entry.get("uri") or ""
        if entry.get("artists"):
            artist = ", ".join(a.get("name", "") for a in entry["artists"] if a.get("name"))
        else:
            artist = (entry.get("show") or {}).get("name") or ""
        imgs = (entry.get("album") or {}).get("images") or entry.get("images") or []
        tracks.append({
            "uri": uri,
            "name": entry.get("name") or "",
            "artist": artist,
            "durationMs": entry.get("duration_ms") or 0,
            "image": cover_proxy_path(pick_image_url(imgs)),
            "playable": (not entry.get("is_local")) and bool(TRACK_URI_RE.fullmatch(uri)),
        })
    return {"items": tracks}


def player_state():
    playback = spotify_api("GET", "me/player?additional_types=track,episode", timeout=10) or {}
    devices_resp = spotify_api("GET", "me/player/devices", timeout=10) or {}
    devices = []
    for d in devices_resp.get("devices") or []:
        if not isinstance(d, dict) or not d.get("id"):
            continue
        devices.append({
            "id": d["id"],
            "name": d.get("name") or "Spotify device",
            "type": d.get("type") or "",
            "active": bool(d.get("is_active")),
            "restricted": bool(d.get("is_restricted")),
            "volume": d.get("volume_percent"),
            "supportsVolume": bool(d.get("supports_volume")),
        })
    raw_dev = playback.get("device") if isinstance(playback.get("device"), dict) else None
    active_device = None
    if raw_dev and raw_dev.get("id"):
        active_device = {
            "id": raw_dev["id"],
            "name": raw_dev.get("name") or "Spotify device",
            "type": raw_dev.get("type") or "",
            "active": True,
            "restricted": bool(raw_dev.get("is_restricted")),
            "volume": raw_dev.get("volume_percent"),
            "supportsVolume": bool(raw_dev.get("supports_volume")),
        }
        if not any(d["id"] == active_device["id"] for d in devices):
            devices.insert(0, active_device)
    else:
        active_device = next((d for d in devices if d["active"]), None)

    track = None
    saved = False
    duration_ms = 0
    item = playback.get("item") if isinstance(playback.get("item"), dict) else None
    if item and item.get("name"):
        if item.get("artists"):
            artist = ", ".join(a.get("name", "") for a in item["artists"] if a.get("name"))
        else:
            artist = (item.get("show") or {}).get("name") or ""
        imgs = (item.get("album") or {}).get("images") or item.get("images") or []
        uri = item.get("uri") or ""
        duration_ms = int(item.get("duration_ms") or 0)
        saved = is_track_saved(uri)
        track = {
            "uri": uri,
            "name": item.get("name") or "",
            "artist": artist,
            "image": cover_proxy_path(pick_image_url(imgs)),
            "durationMs": duration_ms,
        }
    ctx = playback.get("context") if isinstance(playback.get("context"), dict) else None
    return {
        "isPlaying": bool(playback.get("is_playing")),
        "shuffle": bool(playback.get("shuffle_state")),
        "repeat": playback.get("repeat_state") or "off",
        "progressMs": int(playback.get("progress_ms") or 0),
        "durationMs": duration_ms,
        "saved": saved,
        "activeDevice": active_device,
        "devices": devices,
        "track": track,
        "contextUri": (ctx or {}).get("uri") or "",
    }


def transfer_playback(device_id, play=None):
    if not isinstance(device_id, str) or not DEVICE_ID_RE.fullmatch(device_id):
        return 400, {"ok": False, "error": "Invalid device id."}
    body = {"device_ids": [device_id]}
    if play is not None:
        body["play"] = bool(play)
    try:
        spotify_api("PUT", "me/player", body, timeout=10)
        return 200, {"ok": True}
    except HTTPError as exc:
        if exc.code == 404:
            return 409, {"ok": False, "error": "Device is no longer available."}
        return 409, {"ok": False, "error": f"Spotify returned HTTP {exc.code}."}
    except (URLError, OSError, RuntimeError) as exc:
        return 503, {"ok": False, "error": str(exc)}


def player_control(action, device_id=None, value=None):
    try:
        query = device_query(device_id)
    except ValueError as exc:
        return 400, {"ok": False, "error": str(exc)}
    amp = "&" if query else "?"
    try:
        if action in ("play", "pause", "next", "previous"):
            routes = {
                "play": ("PUT", "me/player/play"),
                "pause": ("PUT", "me/player/pause"),
                "next": ("POST", "me/player/next"),
                "previous": ("POST", "me/player/previous"),
            }
            method, path = routes[action]
            spotify_api(method, path + query, timeout=10)
        elif action == "shuffle":
            state = "true" if bool(value) else "false"
            spotify_api("PUT", f"me/player/shuffle{query}{amp}state={state}", timeout=10)
        elif action == "repeat":
            if value not in ("off", "context", "track"):
                return 400, {"ok": False, "error": "Invalid repeat mode."}
            spotify_api("PUT", f"me/player/repeat{query}{amp}state={value}", timeout=10)
        elif action == "seek":
            if not isinstance(value, (int, float)) or value < 0:
                return 400, {"ok": False, "error": "Invalid seek position."}
            spotify_api("PUT", f"me/player/seek{query}{amp}position_ms={int(value)}", timeout=10)
        elif action == "volume":
            if not isinstance(value, (int, float)) or not (0 <= value <= 100):
                return 400, {"ok": False, "error": "Invalid volume."}
            spotify_api("PUT", f"me/player/volume{query}{amp}volume_percent={int(round(value))}", timeout=10)
        elif action in ("save", "unsave"):
            if not isinstance(value, str) or not TRACK_URI_RE.fullmatch(value):
                return 400, {"ok": False, "error": "Invalid track URI."}
            method = "PUT" if action == "save" else "DELETE"
            spotify_api(method, "me/library?uris=" + quote(value, safe=""), timeout=10)
            with _saved_lock:
                _saved_cache[value] = (time.time(), action == "save")
        else:
            return 400, {"ok": False, "error": "Invalid playback action."}
        return 200, {"ok": True}
    except HTTPError as exc:
        if exc.code == 404:
            return 409, {"ok": False, "error": "No active Spotify device. Pick a device or open Spotify."}
        if exc.code == 403:
            return 409, {"ok": False, "error": "Spotify rejected that action on this device."}
        return 409, {"ok": False, "error": f"Spotify returned HTTP {exc.code}."}
    except (URLError, OSError, RuntimeError) as exc:
        return 503, {"ok": False, "error": str(exc)}


def play_uris(uris, offset_uri=None, device_id=None):
    if not isinstance(uris, list) or not uris:
        return 400, {"ok": False, "error": "Invalid track list."}
    clean = [u for u in uris[:50] if isinstance(u, str) and TRACK_URI_RE.fullmatch(u)]
    if not clean:
        return 400, {"ok": False, "error": "No playable tracks."}
    try:
        query = device_query(device_id)
    except ValueError as exc:
        return 400, {"ok": False, "error": str(exc)}
    body = {"uris": clean}
    if offset_uri and offset_uri in clean:
        body["offset"] = {"uri": offset_uri}
    try:
        spotify_api("PUT", "me/player/play" + query, body, timeout=10)
        return 200, {"ok": True}
    except HTTPError as exc:
        if exc.code == 404:
            return 409, {"ok": False, "error": "No active Spotify device. Pick a device below or open Spotify."}
        return 409, {"ok": False, "error": f"Spotify returned HTTP {exc.code}."}
    except (URLError, OSError, RuntimeError) as exc:
        return 503, {"ok": False, "error": str(exc)}


def play_track(context_key, track_uri, device_id=None):
    match = COLLECTION_RE.fullmatch(context_key or "")
    if not match or not TRACK_URI_RE.fullmatch(track_uri or ""):
        return 400, {"ok": False, "error": "Invalid track request."}
    try:
        query = device_query(device_id)
    except ValueError as exc:
        return 400, {"ok": False, "error": str(exc)}
    kind, sid = match.group(1), match.group(2)
    context_uri = f"spotify:{kind}:{sid}"
    try:
        try:
            spotify_api("PUT", "me/player/play" + query, {"context_uri": context_uri, "offset": {"uri": track_uri}})
        except HTTPError as exc:
            if exc.code in (400, 403):
                spotify_api("PUT", "me/player/play" + query, {"uris": [track_uri]})
            else:
                raise
        return 200, {"ok": True}
    except HTTPError as exc:
        if exc.code == 404:
            return 409, {"ok": False, "error": "No active Spotify device. Pick a device below or open Spotify."}
        return 409, {"ok": False, "error": f"Spotify returned HTTP {exc.code}."}
    except (URLError, OSError, RuntimeError) as exc:
        return 503, {"ok": False, "error": str(exc)}


def play_collection(key, device_id=None):
    match = COLLECTION_RE.fullmatch(key or "")
    if not match:
        return 400, {"ok": False, "error": "Invalid collection key."}
    try:
        query = device_query(device_id)
    except ValueError as exc:
        return 400, {"ok": False, "error": str(exc)}
    try:
        spotify_api("PUT", "me/player/play" + query, {"context_uri": f"spotify:{match[1]}:{match[2]}"})
        return 200, {"ok": True}
    except HTTPError as exc:
        if exc.code == 404:
            return 409, {"ok": False, "error": "No active Spotify device. Pick a device below or open Spotify."}
        return 409, {"ok": False, "error": f"Spotify returned HTTP {exc.code}."}
    except (URLError, OSError, RuntimeError) as exc:
        return 503, {"ok": False, "error": str(exc)}


def serve():
    from phonebox_dashboards import (coding_quotas, coding_sessions, conversation_page, launch_apps, launcher_catalog,
                                    launcher_icon, open_codex_thread, open_conversation, session_detail)
    from phonebox_replies import ReplyError, relayed_messages, reply_status, submit_reply

    base = "/" + panel_key()
    page = Path(__file__).parent / "android" / "app" / "src" / "main" / "assets" / "www" / "spotify.html"
    dashboards = Path(__file__).with_name("phonebox_dashboards.html")
    swipe = Path(__file__).with_name("phonebox_swipe.js")
    data_routes = {
        base + "/coding-state": lambda: {"quotas": coding_quotas(), "sessions": coding_sessions()},
        base + "/coding-quotas": coding_quotas,
        base + "/coding-sessions": coding_sessions,
        base + "/launcher-catalog": launcher_catalog,
    }

    class Library(BaseHTTPRequestHandler):
        def log_message(self, *args):
            pass

        def reply(self, status, body=b"", mime="application/json", cache_control="no-store"):
            self.send_response(status)
            self.send_header("Content-Type", mime)
            self.send_header("Cache-Control", cache_control)
            self.send_header("Referrer-Policy", "no-referrer")
            self.send_header("X-Content-Type-Options", "nosniff")
            if mime.startswith("text/html"):
                self.send_header("Content-Security-Policy",
                                 "default-src 'none'; connect-src 'self'; img-src 'self'; font-src 'self'; "
                                 "script-src 'self' 'unsafe-inline'; style-src 'unsafe-inline'; base-uri 'none'")
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)

        def do_GET(self):
            parsed = urlsplit(self.path)
            path = parsed.path
            query = parse_qs(parsed.query)
            if self.headers.get("Host") != ADDRESS.split("//")[1]:
                return self.reply(403)
            if path == "/manifest.json":
                return self.reply(200, b"{}")
            if path == base + "/library":
                return self.reply(200, page.read_bytes(), "text/html; charset=utf-8")
            if path == base + "/swipe.js":
                return self.reply(200, swipe.read_bytes(), "text/javascript; charset=utf-8")
            if path in (base + "/coding", base + "/launcher", base + "/sessions"):
                return self.reply(200, dashboards.read_bytes(), "text/html; charset=utf-8")
            if path == base + "/session":
                try:
                    events = session_detail(query.get("id", [""])[0])
                    return self.reply(200, json.dumps(events).encode())
                except (OSError, ValueError, KeyError):
                    return self.reply(404)
            if path == base + "/launcher-icon" or path in data_routes:
                try:
                    if path.endswith("/launcher-icon"):
                        icon = launcher_icon(query.get("id", [""])[0])
                        return self.reply(200, icon, "image/png") if icon else self.reply(404)
                    data = data_routes[path]()
                    return self.reply(200, json.dumps(data).encode())
                except (OSError, ValueError, KeyError):
                    return self.reply(503)
            if path == base + "/player":
                try:
                    return self.reply(200, json.dumps(player_state()).encode("utf-8"))
                except HTTPError as exc:
                    return self.reply(502 if exc.code >= 500 else exc.code,
                                      json.dumps({"error": f"Spotify HTTP {exc.code}"}).encode("utf-8"))
                except (URLError, OSError, ValueError, RuntimeError):
                    return self.reply(503)
            if path == base + "/queue":
                try:
                    return self.reply(200, json.dumps(fetch_queue()).encode("utf-8"))
                except HTTPError as exc:
                    return self.reply(502 if exc.code >= 500 else exc.code,
                                      json.dumps({"error": f"Spotify HTTP {exc.code}"}).encode("utf-8"))
                except (URLError, OSError, ValueError, RuntimeError):
                    return self.reply(503)
            if path == base + "/liked":
                try:
                    offset = int(query.get("offset", ["0"])[0])
                    limit = int(query.get("limit", ["50"])[0])
                except ValueError:
                    return self.reply(400)
                try:
                    return self.reply(200, json.dumps(fetch_liked_tracks(offset, limit)).encode("utf-8"))
                except HTTPError as exc:
                    return self.reply(502 if exc.code >= 500 else exc.code,
                                      json.dumps({"error": f"Spotify HTTP {exc.code}"}).encode("utf-8"))
                except (URLError, OSError, ValueError, RuntimeError):
                    return self.reply(503)
            if path == base + "/items":
                force_refresh = query.get("refresh") == ["1"]
                try:
                    with LOCAL.open(AGENT + "/api/controls/state", timeout=10) as r:
                        actions = json.load(r)["actions"]
                    meta = get_collection_meta(force_refresh=force_refresh)
                    items = []
                    for a in actions:
                        aid = a.get("id", "")
                        if a.get("kind") != "playlist":
                            continue
                        m = COLLECTION_RE.fullmatch(aid)
                        if not m:
                            continue
                        info = meta.get(aid) or {}
                        items.append({
                            "id": aid,
                            "kind": m.group(1),
                            "name": a.get("name") or info.get("name") or "",
                            "subtitle": info.get("subtitle") or "",
                            "trackCount": info.get("trackCount") or 0,
                            "image": cover_proxy_path(info.get("imageUrl") or ""),
                            "order": info.get("order"),
                        })
                    return self.reply(200, json.dumps(items).encode("utf-8"))
                except (OSError, ValueError, KeyError):
                    return self.reply(503)
            if path.startswith(base + "/tracks/"):
                key = path.removeprefix(base + "/tracks/")
                if not COLLECTION_RE.fullmatch(key):
                    return self.reply(400)
                try:
                    offset = int(query.get("offset", ["0"])[0])
                    limit = int(query.get("limit", ["100"])[0])
                except ValueError:
                    return self.reply(400)
                try:
                    if query.get("refresh") == ["1"]:
                        with _tracks_lock:
                            for k in [ck for ck in _tracks_cache if ck[0] == key]:
                                _tracks_cache.pop(k, None)
                    payload = fetch_tracks_page(key, offset, limit)
                    return self.reply(200, json.dumps(payload).encode("utf-8"))
                except HTTPError as exc:
                    return self.reply(502 if exc.code >= 500 else exc.code,
                                      json.dumps({"error": f"Spotify HTTP {exc.code}"}).encode("utf-8"))
                except (OSError, ValueError, RuntimeError):
                    return self.reply(503)
            if path == base + "/cover":
                img_url = (query.get("u") or [""])[0]
                if not is_spotify_image_url(img_url):
                    return self.reply(400)
                try:
                    mime, data = fetch_cover_bytes(img_url)
                    return self.reply(200, data, mime, cache_control="public, max-age=86400")
                except (OSError, URLError, ValueError):
                    return self.reply(404, b"", "text/plain")
            return self.reply(404)

        def do_POST(self):
            if self.headers.get("Origin") != ADDRESS or self.headers.get("Host") != ADDRESS.split("//")[1]:
                return self.reply(403)
            if self.headers.get("X-PhoneBox") != "library":
                return self.reply(400)
            if self.path in (base + "/navigate/next", base + "/navigate/prev"):
                try:
                    direction = self.path.rsplit("/", 1)[1]
                    with LOCAL.open(Request(AGENT + "/api/goto/" + direction, method="POST"), timeout=5):
                        return self.reply(204)
                except OSError:
                    return self.reply(503)
            action = self.path.removeprefix(base + "/")
            if action in ("open-thread", "open-conversation", "conversation", "reply", "launch"):
                try:
                    length = int(self.headers.get("Content-Length", "0"))
                    if not 0 < length < (32768 if action == "reply" else 4096):
                        return self.reply(400)
                    payload = json.loads(self.rfile.read(length))
                    if not isinstance(payload, dict):
                        return self.reply(400)
                    if self.path.endswith("/open-thread"):
                        open_codex_thread(payload.get("thread"))
                        result = {"ok": True}
                    elif self.path.endswith("/open-conversation"):
                        open_conversation(payload.get("id"))
                        result = {"ok": True}
                    elif self.path.endswith("/conversation"):
                        result = conversation_page(payload.get("id"), payload.get("before"), payload.get("after"))
                        result["reply"] = reply_status(payload.get("id"))
                        result["relayed"] = relayed_messages(payload.get("id"))
                    elif action == "reply":
                        result = submit_reply(payload.get("id"), payload.get("requestId"), payload.get("text"))
                        return self.reply(202, json.dumps(result).encode())
                    else:
                        result = launch_apps(payload.get("apps"))
                    return self.reply(200, json.dumps(result).encode())
                except ReplyError as error:
                    return self.reply(409, json.dumps({"message": str(error)}).encode())
                except (OSError, ValueError, KeyError):
                    return self.reply(409)
            if self.path.startswith(base + "/open/"):
                match = COLLECTION_RE.fullmatch(self.path.removeprefix(base + "/open/"))
                if not match:
                    return self.reply(400)
                try:
                    os.startfile(f"https://open.spotify.com/{match[1]}/{match[2]}")
                    return self.reply(204)
                except OSError:
                    return self.reply(503)
            if self.path in (base + "/player/control", base + "/player/transfer", base + "/play-uris"):
                try:
                    length = int(self.headers.get("Content-Length") or "0")
                except ValueError:
                    return self.reply(400)
                if length <= 0 or length > 8192:
                    return self.reply(400)
                try:
                    body = json.loads(self.rfile.read(length).decode("utf-8"))
                    if not isinstance(body, dict):
                        return self.reply(400)
                except (OSError, ValueError):
                    return self.reply(400)
                if self.path.endswith("/control"):
                    status, result = player_control(body.get("action"), body.get("deviceId"), body.get("value"))
                elif self.path.endswith("/transfer"):
                    status, result = transfer_playback(body.get("deviceId"), body.get("play"))
                else:
                    status, result = play_uris(body.get("uris"), body.get("offsetUri"), body.get("deviceId"))
                return self.reply(status, json.dumps(result).encode("utf-8"))

            if self.path == base + "/play-track":
                try:
                    length = int(self.headers.get("Content-Length") or "0")
                except ValueError:
                    return self.reply(400)
                if length <= 0 or length > 4096:
                    return self.reply(400)
                try:
                    body = json.loads(self.rfile.read(length).decode("utf-8"))
                    if not isinstance(body, dict):
                        return self.reply(400)
                except (OSError, ValueError):
                    return self.reply(400)
                status, result = play_track(body.get("context"), body.get("uri"), body.get("deviceId"))
                return self.reply(status, json.dumps(result).encode("utf-8"))

            prefix = base + "/play/"
            key = self.path.removeprefix(prefix)
            if not self.path.startswith(prefix) or not COLLECTION_RE.fullmatch(key):
                return self.reply(400)
            device_id = None
            try:
                length = int(self.headers.get("Content-Length") or "0")
            except ValueError:
                return self.reply(400)
            if length > 4096:
                return self.reply(400)
            if length > 0:
                try:
                    body = json.loads(self.rfile.read(length).decode("utf-8"))
                    if not isinstance(body, dict):
                        return self.reply(400)
                    device_id = body.get("deviceId")
                except (OSError, ValueError):
                    return self.reply(400)
            try:
                status, result = play_collection(key, device_id)
                return self.reply(status, json.dumps(result).encode("utf-8"))
            except (URLError, OSError, ValueError, RuntimeError):
                return self.reply(503)

    ThreadingHTTPServer(("127.0.0.1", PORT), Library).serve_forever()


def maintain_usb():
    while True:
        try:
            usb_connection()
        except (OSError, subprocess.TimeoutExpired):
            pass
        time.sleep(15)


if __name__ == "__main__":
    threading.Thread(target=maintain_usb, daemon=True).start()
    serve()
