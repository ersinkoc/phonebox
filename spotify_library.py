"""Import Spotify collections into PhoneBox and bind playback to this Windows PC."""
import argparse
import base64
import hashlib
import json
import os
import re
import secrets
import time
import webbrowser
from http.server import BaseHTTPRequestHandler, HTTPServer
from urllib.error import HTTPError
from urllib.parse import parse_qs, urlencode, urlsplit
from urllib.request import Request, urlopen
from phonebox_local import AGENT
from spotify_panel import ADDRESS, COLLECTION_PREFIX, panel_key, saved_collections


CALLBACK = "http://127.0.0.1:8766/callback"
PAGE = "spotify-library"
SCOPES = ("user-library-read playlist-read-private playlist-read-collaborative "
          "user-read-playback-state user-modify-playback-state user-read-currently-playing user-library-modify")


def authorize(client):
    verifier = secrets.token_urlsafe(64)
    state = secrets.token_urlsafe(32)
    challenge = base64.urlsafe_b64encode(hashlib.sha256(verifier.encode()).digest()).decode().rstrip("=")
    result = {}

    class Callback(BaseHTTPRequestHandler):
        def log_message(self, *args):
            pass  # The callback URL contains a short-lived credential.

        def do_GET(self):
            uri = urlsplit(self.path)
            query = parse_qs(uri.query)
            if uri.path != "/callback" or query.get("state") != [state]:
                self.send_error(400)
                return
            result.update(query)
            self.send_response(200)
            self.end_headers()
            self.wfile.write(b"Spotify responded. You can return to PhoneBox.")

    with HTTPServer(("127.0.0.1", 8766), Callback) as server:
        server.timeout = 1
        webbrowser.open("https://accounts.spotify.com/authorize?" + urlencode(dict(
            client_id=client, response_type="code", redirect_uri=CALLBACK, state=state,
            code_challenge_method="S256", code_challenge=challenge, scope=SCOPES)))
        deadline = time.monotonic() + 300
        while not result and time.monotonic() < deadline:
            server.handle_request()
    if not result.get("code"):
        raise SystemExit("Spotify authorization was cancelled or timed out.")
    fields = dict(client_id=client, grant_type="authorization_code", redirect_uri=CALLBACK,
                  code=result["code"][0], code_verifier=verifier)
    with urlopen("https://accounts.spotify.com/api/token", urlencode(fields).encode(), timeout=20) as response:
        return json.load(response)


def spotify(path, token):
    request = Request("https://api.spotify.com/v1/" + path, headers={"Authorization": "Bearer " + token})
    with urlopen(request, timeout=20) as response:
        return json.load(response)


def collections(kind, token):
    actions = {key: dict(id=key, label=entry["name"], kind="playlist", target=entry["uri"], enabled=True)
               for key, entry in saved_collections(kind, lambda path: spotify(path, token))}
    return sorted(actions.values(), key=lambda action: action["label"].casefold())


def playback_stack():
    cards = []
    for kind, title in (("media-queue", "Up next"),
                        ("media-seek", "Playback position"), ("media-modes", "Shuffle and repeat"),
                        ("media-favorites", "Save current track"), ("media-sleep", "30-minute sleep timer")):
        options = {"title": title, "player": "Spotify.exe"}
        if kind == "media-queue":
            options["covers"] = True
        cards.append(dict(id=kind, type=kind, enabled=True, options=options))
    return dict(id="spotify-player", type="stack", x=8, y=3, w=4, h=3,
                options=dict(widgets=cards, interval=0, showDots=True))


def save_page(groups, connection=None):
    with urlopen(AGENT + "/api/settings", timeout=10) as response:
        version = response.headers["X-Config-Version"]
        cfg = json.load(response)
    page = next(p for p in cfg["pages"] if p["id"] == PAGE)
    controls = cfg["controls"]
    if connection:
        controls.update(connection)
        controls["actions"] = [a for a in controls["actions"] if not a["id"].startswith(COLLECTION_PREFIX)]
        for rows in groups.values():
            controls["actions"].extend(rows)
    cfg["shortcuts"] = [s for s in cfg["shortcuts"] if s["id"] not in ("spotify-phone-albums", "spotify-phone-playlists")]
    page["widgets"] = [
        dict(id="library-browser", type="hadash", x=0, y=0, w=12, h=6,
             options=dict(address=ADDRESS, dashboard=panel_key()+"/library", kiosk=False, transparent=True)),
    ]
    request = Request(AGENT + "/api/settings", method="PUT", data=json.dumps(cfg).encode(),
                      headers={"Content-Type": "application/json", "X-Config-Version": version})
    with urlopen(request, timeout=15):
        pass
    with urlopen(Request(AGENT + "/api/goto/" + PAGE, method="POST"), timeout=10):
        pass


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--prepare", action="store_true")
    parser.add_argument("--layout", action="store_true")
    parser.add_argument("--client-id")
    parser.add_argument("--device-name", default=os.environ.get("COMPUTERNAME", ""))
    args = parser.parse_args()
    if args.layout:
        save_page(None)
        return
    if args.prepare:
        save_page({"Albums": [], "Playlists": []})
        return
    if not re.fullmatch("[A-Fa-f0-9]{32}", args.client_id or ""):
        parser.error("Supply the public Spotify app Client ID with --client-id.")
    tokens = authorize(args.client_id)
    access = tokens["access_token"]
    devices = [d for d in spotify("me/player/devices", access)["devices"]
               if d.get("type", "").lower() == "computer" and d.get("id") and not d.get("is_restricted")]
    matches = [d for d in devices if d["name"].casefold() == args.device_name.casefold()]
    if len(matches) != 1:
        raise SystemExit("Open Spotify on the PC. Available computers for --device-name: "
                         + ", ".join(d["name"] for d in devices))
    groups = {kind.title(): collections(kind, access) for kind in ("albums", "playlists")}
    save_page(groups, dict(spotifyDevice=matches[0]["id"], spotifyClientId=args.client_id,
                           spotifyToken=access, spotifyRefreshToken=tokens["refresh_token"]))
    print(f"Saved {len(groups['Albums'])} albums and {len(groups['Playlists'])} playlists for {matches[0]['name']}.")


if __name__ == "__main__":
    try:
        main()
    except HTTPError as exc:
        raise SystemExit(f"Request failed with HTTP {exc.code} at {urlsplit(exc.url).hostname}") from None
