#!/usr/bin/env python3
"""Prove native cleanup against disposable files and a loopback qBittorrent fixture.

Requires an empty, disposable Plattarr instance. Never targets production.
"""
import argparse
import json
import os
import tempfile
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import parse_qs, urlsplit

from client import ApiError, Plattarr, scrub


class TorrentFixture:
    def __init__(self, root):
        self.root = root
        self.jobs = []
        self.requests = []
        self.unavailable = False
        state = self

        class Handler(BaseHTTPRequestHandler):
            def log_message(self, *_args):
                pass

            def respond(self, value, status=200):
                data = (value if isinstance(value, str) else json.dumps(value)).encode()
                self.send_response(status)
                self.send_header("Content-Type", "text/plain" if isinstance(value, str) else "application/json")
                self.send_header("Content-Length", str(len(data)))
                self.end_headers()
                self.wfile.write(data)

            def do_GET(self):
                path = urlsplit(self.path).path
                if state.unavailable:
                    return self.respond({}, 503)
                if path.endswith("/app/webapiVersion"):
                    return self.respond("2.11.4")
                if path.endswith("/app/version"):
                    return self.respond("v5.0.4")
                if path.endswith("/app/preferences"):
                    return self.respond({"save_path": str(root), "temp_path_enabled": False,
                                         "max_ratio_enabled": False, "max_seeding_time_enabled": False})
                if path.endswith("/transfer/info"):
                    return self.respond({"connection_status": "connected"})
                if path.endswith("/torrents/categories"):
                    return self.respond({name: {"name": name, "savePath": str(root)} for name in ("fixture", "fixture-tv", "fixture-music")})
                if path.endswith("/torrents/info"):
                    return self.respond(state.jobs)
                if path.endswith("/torrents/properties"):
                    return self.respond({"private": False, "is_private": False, "seeding_time": 172800, "save_path": str(root)})
                if path.endswith("/torrents/trackers"):
                    return self.respond([{"url": "https://tracker.example.org/announce", "status": 2, "msg": ""}])
                if path.endswith("/torrents/files"):
                    return self.respond([{"name": "fixture.mkv", "size": 100, "progress": 1, "priority": 1}])
                return self.respond({}, 404)

            def do_POST(self):
                path = urlsplit(self.path).path
                fields = parse_qs(self.rfile.read(int(self.headers.get("Content-Length", 0))).decode())
                if path.endswith("/auth/login"):
                    return self.respond("Ok.")
                state.requests.append(path.rsplit("/", 1)[-1])
                hashes = fields.get("hashes", [""])[0].lower().split("|")
                if path.endswith("/torrents/stop"):
                    for job in state.jobs:
                        if job["hash"] in hashes:
                            job["state"] = "stoppedUP"
                elif path.endswith("/torrents/delete"):
                    state.jobs = [job for job in state.jobs if job["hash"] not in hashes]
                elif path.endswith("/torrents/setCategory"):
                    for job in state.jobs:
                        if job["hash"] in hashes:
                            job["category"] = fields.get("category", [""])[0]
                elif path.endswith("/torrents/addTags"):
                    for job in state.jobs:
                        if job["hash"] in hashes:
                            job["tags"] = fields.get("tags", [""])[0]
                else:
                    return self.respond({}, 404)
                return self.respond("")

        self.server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        self.thread = threading.Thread(target=self.server.serve_forever, daemon=True)
        self.thread.start()

    def add(self, path, hash_value="a" * 40, category="fixture"):
        self.jobs.append({"hash": hash_value, "name": path.name, "category": category,
                          "private": False, "progress": 1, "state": "stalledUP", "ratio": 3,
                          "seeding_time": 172800, "num_complete": 5, "last_activity": int(time.time()) - 86400,
                          "content_path": str(path), "save_path": str(self.root), "size": 100,
                          "total_size": 100, "amount_left": 0, "added_on": int(time.time()) - 200000,
                          "completion_on": int(time.time()) - 172800, "tags": "", "dlspeed": 0,
                          "ratio_limit": -2, "seeding_time_limit": -2, "inactive_seeding_time_limit": -2})

    def close(self):
        self.server.shutdown()
        self.server.server_close()
        self.thread.join(timeout=5)


def run(api):
    if urlsplit(api.base).hostname not in ("127.0.0.1", "localhost", "::1"):
        raise ValueError("Only a disposable loopback instance is supported")
    for endpoint in ("movie", "series", "artist", "downloadclient", "indexer"):
        if api.get(f"/api/v3/{endpoint}"):
            raise ValueError("The disposable instance must have no media, clients, or indexers")
    if api.get("/api/v3/hygiene/cleanup")["rules"]:
        raise ValueError("The disposable instance must have no cleanup rules")

    results = []
    def check(condition, name):
        if not condition:
            raise AssertionError(name)
        results.append(name)

    client_id = None
    rule_id = None
    with tempfile.TemporaryDirectory(prefix="plattarr-cleanup-proof-") as temp:
        root = Path(temp)
        downloads = root / "downloads"
        quarantine = root / "quarantine"
        library = root / "protected-library"
        for folder in (downloads, quarantine, library):
            folder.mkdir()
        def content(name):
            folder = downloads / name
            folder.mkdir()
            (folder / "fixture.mkv").write_bytes(b"Disposable cleanup content")
            old = time.time() - 3 * 86400
            os.utime(folder / "fixture.mkv", (old, old))
            os.utime(folder, (old, old))
            return folder
        source = content("seeding")
        to_purge = content("purge-after-review")
        changed = content("changed-in-quarantine")
        fixture = TorrentFixture(downloads)
        fixture.add(source)
        try:
            schema = next(item for item in api.get("/api/v3/downloadclient/schema") if item["implementation"] == "QBittorrent")
            schema.update({"name": "Disposable cleanup fixture", "enable": True})
            values = {"host": "127.0.0.1", "port": fixture.server.server_port, "movieCategory": "fixture",
                      "tvCategory": "fixture-tv", "musicCategory": "fixture-music", "username": "fixture", "password": "fixture"}
            for field in schema["fields"]:
                if field["name"] in values:
                    field["value"] = values[field["name"]]
            client_id = api.post("/api/v3/downloadclient", schema)["id"]
            settings = {"downloadClientId": client_id, "enabled": True, "orphanEnabled": True,
                        "scanRoots": str(downloads), "quarantineRoot": str(quarantine), "minimumAgeHours": 24}
            api.put("/api/v3/hygiene/cleanup/client", settings)
            rule = api.post("/api/v3/hygiene/cleanup/rule", {"name": "Disposable retention", "enabled": True,
                            "categories": "fixture", "maxRatio": 2, "minSeedHours": 24, "action": "stop"})
            rule_id = rule["id"]
            def preview():
                return api.get("/api/v3/hygiene/cleanup/preview")
            def candidate(operation, path=None):
                return next(item for item in preview()["candidates"] if item["operation"] == operation and
                            (path is None or item["sourcePath"] == str(path)))
            def act(operation, path=None):
                return api.post("/api/v3/hygiene/cleanup/action", {"key": candidate(operation, path)["key"]})
            check(not candidate("stop")["wouldAct"] and not fixture.requests, "disabled gates keep preview read-only")
            api.put("/api/v3/hygiene/config/1", {"id": 1, "actionsEnabled": True})
            api.put("/api/v3/hygiene/cleanup/settings", {"enabled": True, "intervalMinutes": 1440})
            check(act("stop")["status"] == "completed" and fixture.requests.count("stop") == 1, "stop is observed in the client")
            rule["action"] = "delete"
            api.put(f"/api/v3/hygiene/cleanup/rule/{rule_id}", rule)
            removed = act("delete")
            check(removed["clientRemovalStatus"] == "observed-removed" and source.exists(), "torrent removal preserves source when deletion is off")
            os.link(source / "fixture.mkv", library / "linked.mkv")
            check(not candidate("quarantine", source)["eligible"], "native hardlinks protect orphan content")
            (library / "linked.mkv").unlink()
            fixture.add(source, "b" * 40, "another-app")
            check(not candidate("quarantine", source)["eligible"], "unmonitored categories still claim their paths")
            fixture.unavailable = True
            held = preview()
            check(not held["clients"][0]["available"] and not any(item["wouldAct"] for item in held["candidates"]), "unavailable inventory holds file actions")
            fixture.unavailable = False
            fixture.jobs = []
            moved = act("quarantine", source)
            target = Path(moved["quarantinePath"])
            check(moved["status"] == "quarantined" and not source.exists() and target.is_dir(), "quarantine moves real content without deletion")
            source.mkdir()
            (source / "replacement.txt").write_text("Keep this replacement")
            status, _, _ = api.raw("POST", f"/api/v3/hygiene/cleanup/journal/{moved['id']}/restore", {})
            check(status == 400 and (source / "replacement.txt").exists() and target.exists(), "restore refuses to overwrite")
            (source / "replacement.txt").unlink()
            source.rmdir()
            restored = api.post(f"/api/v3/hygiene/cleanup/journal/{moved['id']}/restore", {})
            check(restored["status"] == "restored" and source.exists() and not target.exists(), "restore returns intact content")
            altered = act("quarantine", changed)
            altered_path = Path(altered["quarantinePath"])
            (altered_path / "unexpected.txt").write_text("Keep unexpected content")
            status, _, _ = api.raw("POST", f"/api/v3/hygiene/cleanup/journal/{altered['id']}/purge", {"confirmation": "DELETE QUARANTINED FILES"})
            check(status == 400 and (altered_path / "fixture.mkv").exists(), "changed quarantine content prevents purge")
            purgable = act("quarantine", to_purge)
            status, _, _ = api.raw("POST", f"/api/v3/hygiene/cleanup/journal/{purgable['id']}/purge", {})
            check(status == 400, "permanent purge requires explicit confirmation")
            purged = api.post(f"/api/v3/hygiene/cleanup/journal/{purgable['id']}/purge", {"confirmation": "DELETE QUARANTINED FILES"})
            check(purged["status"] == "purged" and not Path(purgable["quarantinePath"]).exists(), "verified quarantine purge removes only its own content")
            check(source.exists() and altered_path.exists(), "purge preserves other restored and quarantined content")
            return {"passed": len(results), "checks": results, "clientRequests": fixture.requests}
        finally:
            api.put("/api/v3/hygiene/cleanup/settings", {"enabled": False, "intervalMinutes": 60})
            api.put("/api/v3/hygiene/config/1", {"id": 1, "actionsEnabled": False})
            if rule_id:
                api.delete(f"/api/v3/hygiene/cleanup/rule/{rule_id}")
            if client_id:
                api.delete(f"/api/v3/downloadclient/{client_id}")
                assert not any(item["downloadClientId"] == client_id for item in api.get("/api/v3/hygiene/cleanup")["clients"]), "Deleted clients must not leave cleanup settings behind"
            fixture.close()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base-url", required=True)
    parser.add_argument("--config-xml", required=True)
    parser.add_argument("--output", required=True)
    args = parser.parse_args()
    try:
        report = run(Plattarr(args.base_url, config_xml=args.config_xml))
    except (ApiError, AssertionError, ValueError) as error:
        report = {"error": scrub(str(error))}
    Path(args.output).write_text(json.dumps(report, indent=2) + "\n")
    print(json.dumps(report))
    raise SystemExit(1 if "error" in report else 0)
