import asyncio
import json
import os
import tempfile
import threading
import unittest
from http.client import HTTPConnection
from http.server import HTTPServer
from pathlib import Path
from unittest.mock import patch

import phonebox_dashboards as dashboards
import phonebox_local as local
import spotify_library as library
import spotify_panel as panel


class DashboardTests(unittest.TestCase):
    def test_quota_and_session_routes_only_read_their_own_data(self):
        quotas = [{"id": "codex", "limits": []}]
        responses = {"/api/quotas": {"providers": quotas}, "/api/work": {"sessions": []},
                     "/api/codex/permission-notices": []}

        servers = []

        class TestServer(HTTPServer):
            def __init__(self, address, handler):
                super().__init__((address[0], 0), handler)
                self.timeout = 3
                servers.append(self)

            def serve_forever(self):
                pass

        with (patch.object(panel, "ThreadingHTTPServer", TestServer), patch.object(panel, "panel_key", return_value="test"),
              patch.object(dashboards, "agent", side_effect=responses.__getitem__) as agent,
              patch.object(dashboards, "manager_quota", return_value=None),
              patch.object(dashboards, "codex_titles", return_value={}) as titles,
              patch.object(dashboards, "recent_codex_chats", return_value={})):
            panel.serve()
            with servers[0] as server:
                for route, expected, calls in (
                    ("coding-quotas", quotas, ["/api/quotas"]),
                    ("coding-sessions", [], ["/api/work", "/api/codex/permission-notices"]),
                    ("coding-state", {"quotas": quotas, "sessions": []}, list(responses)),
                ):
                    with self.subTest(route=route):
                        agent.reset_mock()
                        titles.reset_mock()
                        worker = threading.Thread(target=server.handle_request, daemon=True)
                        worker.start()
                        connection = HTTPConnection("127.0.0.1", server.server_port, timeout=3)
                        try:
                            connection.request("GET", f"/test/{route}", headers={"Host": "127.0.0.1:18767"})
                            result = connection.getresponse()
                            self.assertEqual(result.status, 200)
                            self.assertEqual(json.loads(result.read()), expected)
                        finally:
                            connection.close()
                            worker.join(3)
                        self.assertEqual([call.args[0] for call in agent.call_args_list], calls)
                        self.assertEqual(titles.call_count, int(route != "coding-quotas"))

    def test_chat_titles_are_reused_until_index_changes(self):
        with tempfile.TemporaryDirectory() as root, patch.dict(os.environ, {"CODEX_HOME": root}):
            path = Path(root) / "session_index.jsonl"
            path.write_text('{"id":"abc","thread_name":"First"}\n', encoding="utf-8")
            first = dashboards.codex_titles()
            self.assertEqual(first, {"abc": "First"})
            self.assertIs(dashboards.codex_titles(), first)
            with path.open("a", encoding="utf-8") as index:
                index.write('{"id":"abc","thread_name":"Renamed"}\n')
            self.assertEqual(dashboards.codex_titles(), {"abc": "Renamed"})
            path.unlink()
            self.assertEqual(dashboards.codex_titles(), {})


class SpotifyTests(unittest.TestCase):
    def test_import_and_panel_share_pagination_and_collection_keys(self):
        first = {"uri": "spotify:album:" + "a" * 22, "name": "Album"}
        second = {"uri": "spotify:album:" + "b" * 22, "name": "Another"}
        pages = {
            "me/albums?limit=50&offset=0": {"items": [{"album": first}, None], "next": True},
            "me/albums?limit=50&offset=2": {"items": [{"album": second}]},
            "me/playlists?limit=50&offset=0": {"items": []},
        }
        with patch.object(library, "spotify", side_effect=lambda path, token: pages[path]):
            actions = library.collections("albums", "test")
        with patch.object(panel, "spotify_api", side_effect=lambda method, path, timeout: pages[path]):
            metadata = panel.fetch_all_collection_meta()
        self.assertEqual([entry["id"] for entry in actions], list(metadata))
        self.assertEqual([entry["label"] for entry in actions], [entry["name"] for entry in metadata.values()])

    def test_empty_collection_snapshot_is_cached(self):
        with patch.object(panel, "_meta_cache", {"at": None, "data": {}, "retry_after": 0}), \
                patch.object(panel, "load_disk_meta", return_value=(None, {})), patch.object(panel, "save_disk_meta"), \
                patch.object(panel, "fetch_all_collection_meta", return_value={}) as fetch:
            self.assertEqual(panel.get_collection_meta(), {})
            self.assertEqual(panel.get_collection_meta(), {})
            fetch.assert_called_once()

    def test_collection_failure_backs_off_and_force_refresh_can_recover(self):
        stale = {"old": {"name": "Offline"}}
        updated = {"new": {"name": "Online"}}
        with patch.object(panel, "_meta_cache", {"at": 0, "data": stale, "retry_after": 0}), \
                patch.object(panel, "save_disk_meta"), \
                patch.object(panel, "fetch_all_collection_meta", side_effect=[OSError(), updated]) as fetch:
            self.assertEqual(panel.get_collection_meta(), stale)
            self.assertEqual(panel.get_collection_meta(), stale)
            fetch.assert_called_once()
            self.assertEqual(panel.get_collection_meta(force_refresh=True), updated)
            self.assertEqual(panel.get_collection_meta(), updated)
            self.assertEqual(fetch.call_count, 2)

    def test_playback_uses_active_device_by_default_and_supports_device_control(self):
        calls = []

        def fake_api(method, path, body=None, timeout=12):
            calls.append((method, path, body))
            if path.startswith("me/player?"):
                return {
                    "is_playing": True,
                    "device": {"id": "iphone1", "name": "iPhone", "type": "Smartphone", "is_active": True},
                    "item": {"uri": "spotify:track:" + "t" * 22, "name": "Song", "artists": [{"name": "Artist"}], "album": {"images": []}},
                }
            if path == "me/player/devices":
                return {"devices": [
                    {"id": "pc1", "name": "DESKTOP-PC", "type": "Computer", "is_active": False, "is_restricted": False},
                    {"id": "iphone1", "name": "iPhone", "type": "Smartphone", "is_active": True, "is_restricted": False},
                ]}
            return None

        with patch.object(panel, "spotify_api", side_effect=fake_api):
            state = panel.player_state()
            self.assertTrue(state["isPlaying"])
            self.assertEqual(state["activeDevice"]["name"], "iPhone")
            self.assertEqual(len(state["devices"]), 2)

            status, res = panel.play_track("pbox-collection-album-" + "a" * 22, "spotify:track:" + "b" * 22)
            self.assertEqual((status, res["ok"]), (200, True))
            self.assertEqual(calls[-1][0:2], ("PUT", "me/player/play"))

            status, res = panel.play_collection("pbox-collection-playlist-" + "c" * 22, "iphone1")
            self.assertEqual((status, res["ok"]), (200, True))
            self.assertEqual(calls[-1][0:2], ("PUT", "me/player/play?device_id=iphone1"))

            status, res = panel.player_control("next")
            self.assertEqual((status, res["ok"]), (200, True))
            self.assertEqual(calls[-1][0:2], ("POST", "me/player/next"))

            status, res = panel.player_control("shuffle", None, True)
            self.assertEqual((status, res["ok"]), (200, True))
            self.assertEqual(calls[-1][0:2], ("PUT", "me/player/shuffle?state=true"))

            status, res = panel.player_control("repeat", "iphone1", "context")
            self.assertEqual((status, res["ok"]), (200, True))
            self.assertEqual(calls[-1][0:2], ("PUT", "me/player/repeat?device_id=iphone1&state=context"))

            status, res = panel.player_control("seek", None, 42000)
            self.assertEqual((status, res["ok"]), (200, True))
            self.assertEqual(calls[-1][0:2], ("PUT", "me/player/seek?position_ms=42000"))

            status, res = panel.player_control("volume", "pc1", 65)
            self.assertEqual((status, res["ok"]), (200, True))
            self.assertEqual(calls[-1][0:2], ("PUT", "me/player/volume?device_id=pc1&volume_percent=65"))

            uri = "spotify:track:" + "d" * 22
            status, res = panel.play_uris([uri], uri)
            self.assertEqual((status, res["ok"]), (200, True))
            self.assertEqual(calls[-1], ("PUT", "me/player/play", {"uris": [uri], "offset": {"uri": uri}}))

            status, res = panel.transfer_playback("pc1", True)
            self.assertEqual((status, res["ok"]), (200, True))
            self.assertEqual(calls[-1], ("PUT", "me/player", {"device_ids": ["pc1"], "play": True}))

            self.assertEqual(panel.player_control("bad")[0], 400)
            self.assertEqual(panel.player_control("repeat", None, "invalid")[0], 400)
            self.assertEqual(panel.transfer_playback("bad/id")[0], 400)


class TunnelTests(unittest.IsolatedAsyncioTestCase):
    async def test_tunnel_closes_upstream_when_client_disconnects(self):
        upstream_closed = asyncio.Event()

        async def upstream(reader, writer):
            try:
                writer.write(await reader.readexactly(4))
                await writer.drain()
                await reader.read()
            finally:
                writer.close()
                await writer.wait_closed()
                upstream_closed.set()

        connect = asyncio.open_connection
        remote = await asyncio.start_server(upstream, "127.0.0.1", 0)
        proxy = await asyncio.start_server(local.tunnel, "127.0.0.1", 0)

        async def connect_remote(host, port):
            self.assertEqual((host, port), ("api.spotify.com", 443))
            return await connect(*remote.sockets[0].getsockname())

        with patch.object(local.asyncio, "open_connection", side_effect=connect_remote):
            async with remote, proxy:
                reader, writer = await connect(*proxy.sockets[0].getsockname())
                writer.write(b"CONNECT api.spotify.com:443 HTTP/1.1\r\n\r\n")
                await writer.drain()
                self.assertEqual(await asyncio.wait_for(reader.readuntil(b"\r\n\r\n"), 3),
                                 b"HTTP/1.1 200 Connection established\r\n\r\n")
                writer.write(b"ping")
                await writer.drain()
                self.assertEqual(await asyncio.wait_for(reader.readexactly(4), 3), b"ping")
                writer.close()
                await writer.wait_closed()
                await asyncio.wait_for(upstream_closed.wait(), 3)


class WatchdogTests(unittest.TestCase):
    def test_restarts_when_agent_stops_unexpectedly_and_on_wake(self):
        with tempfile.TemporaryDirectory() as root:
            quit_path = Path(root) / "tray-quit"
            now = [100.0]
            running = [False]
            launches = []

            class FakeProc:
                def __init__(self, code=None):
                    self.code = code
                def poll(self):
                    return self.code

            def fake_launch():
                proc = FakeProc(None)
                launches.append(proc)
                running[0] = True
                return proc

            dog = local.AgentWatchdog(
                running_fn=lambda p: running[0] if p is None else (p.poll() is None and running[0]),
                launch_fn=fake_launch,
                tray_quit_path=quit_path,
                sleep_fn=lambda _: None,
                clock_fn=lambda: now[0],
            )

            self.assertTrue(dog.ensure_running(on_startup=True))
            self.assertEqual(len(launches), 1)

            # Simulate unexpected exit (e.g., during sleep)
            launches[0].code = 1
            running[0] = False
            dog.note_wake()
            self.assertTrue(dog.ensure_running())
            self.assertEqual(len(launches), 2)

            # Clean exit while another replacement process already holds the lock (AppRestart)
            launches[1].code = 0
            running[0] = True
            self.assertFalse(dog.ensure_running())
            self.assertEqual(len(launches), 2)

    def test_respects_explicit_tray_quit(self):
        with tempfile.TemporaryDirectory() as root:
            quit_path = Path(root) / "tray-quit"
            now = [100.0]
            running = [False]
            launches = []

            class FakeProc:
                def __init__(self):
                    self.code = None
                def poll(self):
                    return self.code

            def fake_launch():
                proc = FakeProc()
                launches.append(proc)
                running[0] = True
                return proc

            dog = local.AgentWatchdog(
                running_fn=lambda p: running[0] if p is None else (p.poll() is None and running[0]),
                launch_fn=fake_launch,
                tray_quit_path=quit_path,
                sleep_fn=lambda _: None,
                clock_fn=lambda: now[0],
            )

            self.assertTrue(dog.ensure_running(on_startup=True))
            self.assertEqual(len(launches), 1)

            quit_path.write_text("12345", encoding="utf-8")
            launches[0].code = 0
            running[0] = False
            self.assertFalse(dog.ensure_running())
            self.assertEqual(len(launches), 1)
            dog.note_wake()
            self.assertFalse(dog.ensure_running())
            self.assertEqual(len(launches), 1)


if __name__ == "__main__":
    unittest.main()
