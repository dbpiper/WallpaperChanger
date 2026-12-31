"""P1 cloud wallpaper core: prefetch, cache, budget, offline, hidden store."""
import shutil
import tempfile
import time
import unittest
from pathlib import Path

from tests import wc_test_harness as h


class CloudCoreTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.fixture_root = Path(tempfile.mkdtemp(prefix="wc-cloud-fixtures-"))
        cls.imgs = []
        colors = [(200, 80, 40), (40, 120, 200), (60, 180, 90), (180, 100, 190),
                  (220, 180, 40), (80, 160, 170)]
        for i, color in enumerate(colors):
            p = cls.fixture_root / f"pic{i + 1}.png"
            h.make_png(p, 1920, 1080, color)
            cls.imgs.append(p)

    @classmethod
    def tearDownClass(cls):
        shutil.rmtree(cls.fixture_root, ignore_errors=True)

    def _items(self, count, start=1, prefix="w"):
        out = []
        for i in range(start, start + count):
            out.append({
                "id": f"{prefix}{i}",
                "title": f"Test Photo {i}",
                "author": "Tester",
                "licenseName": "CC0",
                "path": str(self.imgs[(i - 1) % len(self.imgs)]),
                "width": 1920,
                "height": 1080,
                "published": f"2026-01-{i:02d}T00:00:00Z",
            })
        return out

    def _ok(self, r, status=200):
        self.assertEqual(r.status, status, r.raw)
        self.assertIs(r.json["ok"], True, r.raw)
        return r.json

    def _wait(self, tp, pred, timeout=25):
        r = h.poll_state(tp, pred, timeout=timeout)
        self.assertEqual(r.status, 200, r.raw)
        return r.json

    def _subscribe(self, tp, kind="commons", query="", categories="100", key=None):
        args = {"kind": kind, "query": query}
        if kind == "wallhaven":
            args["categories"] = categories
        if key is not None:
            args["key"] = key
        j = self._ok(tp.action("cloud.subscribe", args))
        return j["action"]["result"]["id"]

    def _click_next(self, tp):
        r = self._ok(tp.action("ui.click", {"target": "overview.next"}, wait_ms=10000))
        self.assertEqual(r["action"]["status"], "completed", r)
        self.assertIs(r["action"]["result"].get("applied"), True, r)
        return r

    def test_prefetch_hysteresis_refill_and_zero_network_switch(self):
        with h.TestProcess(fixtures_dir=self.fixture_root,
                           seed_text=h.baseline_seed(["rotation_paused=1"])) as tp:
            self._ok(tp.action("simulate.cloud", {"kind": "commons", "items": self._items(6)}))
            sid = self._subscribe(tp)
            st = self._wait(tp, lambda j: j["cloud"]["sources"]
                            and j["cloud"]["sources"][0]["status"] == "ready"
                            and j["cloud"]["sources"][0]["freshCount"] == 4)
            src = st["cloud"]["sources"][0]
            self.assertEqual(src["freshCount"], 4)
            self.assertEqual(src["readyCount"], 4)
            self.assertEqual(len(st["cloud"]["entries"]), 4)
            self.assertTrue(all(e["state"] == "fresh" for e in st["cloud"]["entries"]))
            # Readable cache paths, complete files only, no .part left behind.
            cache_root = Path(st["dataDir"]) / "cloud-cache"
            parts = list(cache_root.rglob("*.part"))
            self.assertEqual(parts, [])
            for e in st["cloud"]["entries"]:
                p = Path(e["path"])
                self.assertTrue(p.is_file())
                self.assertIn("cloud-cache", str(p))
                self.assertFalse(p.name.startswith("dl-"))
                self.assertIn("Commons-", p.name)
                self.assertEqual(p.stat().st_size, e["bytes"])
                self.assertEqual(len(e["sha256"]), 64)

            # First switch uses a local cache file; fresh drops to 3 but
            # hysteresis keeps status ready and requests no refill.
            r1 = self._click_next(tp)
            path1 = Path(r1["action"]["result"]["path"])
            self.assertTrue(str(path1).startswith(str(cache_root)))
            st = self._wait(tp, lambda j: j["cloud"]["cache"]["freshCount"] == 3
                            and any(e["state"] == "consumed" for e in j["cloud"]["entries"]))
            self.assertEqual(st["cloud"]["sources"][0]["status"], "ready")
            self.assertEqual(st["cloud"]["cache"]["consumedCount"], 1)
            self.assertEqual(st["history"]["current"], str(path1))
            self.assertEqual(Path(st["config"]["lastApplied"]), path1)

            # Fail the feed and wake the worker. At 3 fresh no search is made,
            # so the row must stay ready with zero failures.
            self._ok(tp.action("simulate.cloud", {"kind": "commons", "failure": "offline", "items": []}))
            time.sleep(0.4)
            st = self._ok(tp.state())
            self.assertEqual(st["cloud"]["sources"][0]["status"], "ready")
            self.assertEqual(st["cloud"]["sources"][0]["failureCount"], 0)
            self.assertEqual(st["cloud"]["cache"]["freshCount"], 3)

            # Restore feed and consume a second picture: fresh becomes 2 and
            # refill fetches two more, back to 4. No request was needed by the
            # switch itself (the switch completed from the local cache).
            self._ok(tp.action("simulate.cloud", {"kind": "commons", "items": self._items(6)}))
            r2 = self._click_next(tp)
            path2 = Path(r2["action"]["result"]["path"])
            self.assertNotEqual(path1, path2)
            st = self._wait(tp, lambda j: j["cloud"]["sources"][0]["status"] == "ready"
                            and j["cloud"]["sources"][0]["freshCount"] == 4
                            and j["cloud"]["cache"]["entryCount"] == 6)
            self.assertEqual(st["cloud"]["cache"]["consumedCount"], 2)
            self.assertEqual(len(st["cloud"]["entries"]), 6)

    def test_offline_failures_are_quiet_and_recover(self):
        with h.TestProcess(fixtures_dir=self.fixture_root,
                           seed_text=h.baseline_seed(["rotation_paused=1"])) as tp:
            self._ok(tp.action("simulate.cloud", {"kind": "commons", "failure": "offline",
                                                  "items": [], "retryDelayMs": 40}))
            sid = self._subscribe(tp)
            st = self._wait(tp, lambda j: j["cloud"]["sources"]
                            and j["cloud"]["sources"][0]["failureCount"] >= 1)
            src = st["cloud"]["sources"][0]
            self.assertEqual(src["status"], "retry")
            self.assertEqual(src["freshCount"], 0)
            self.assertEqual(src["lastError"], "offline")
            self.assertFalse((Path(st["dataDir"]) / "cloud-cache").exists())
            self.assertEqual(st["apply"]["attempts"], 0)
            self.assertEqual(st["history"]["current"], None)
            # The failure must not replace the footer or open any notice.
            self.assertEqual(st["ui"]["status"]["notice"], "")

            # Backoff retries happen automatically without user action; 503
            # moves to retry with an incremented failure count.
            self._ok(tp.action("simulate.cloud", {"kind": "commons", "failure": "server",
                                                  "items": [], "retryDelayMs": 40}))
            st = self._wait(tp, lambda j: j["cloud"]["sources"][0]["failureCount"] >= 3)
            self.assertEqual(st["cloud"]["sources"][0]["status"], "retry")
            self.assertEqual(st["cloud"]["sources"][0]["lastError"], "http_503")

            # Recovery on a later retry resets the failure count and fills 4.
            self._ok(tp.action("simulate.cloud", {"kind": "commons",
                                                  "items": self._items(4), "retryDelayMs": 40}))
            st = self._wait(tp, lambda j: j["cloud"]["sources"][0]["status"] == "ready"
                            and j["cloud"]["sources"][0]["freshCount"] == 4)
            self.assertEqual(st["cloud"]["sources"][0]["failureCount"], 0)

            # Updating while four are ready does not fetch at all.
            self._ok(tp.action("simulate.cloud", {"kind": "commons", "failure": "empty", "items": []}))
            self._ok(tp.action("cloud.update", {"id": sid, "query": "mountain"}))
            time.sleep(0.3)
            st = self._ok(tp.state())
            self.assertEqual(st["cloud"]["sources"][0]["status"], "ready")
            self.assertEqual(st["cloud"]["sources"][0]["freshCount"], 4)
            # Consume down to 2; the empty feed becomes terminal (no hammering).
            self._click_next(tp)
            self._click_next(tp)
            st = self._wait(tp, lambda j: j["cloud"]["sources"][0]["status"] == "empty")
            self.assertEqual(st["cloud"]["sources"][0]["lastError"], "empty")
            self.assertEqual(st["cloud"]["sources"][0]["freshCount"], 2)

            # Editing again re-arms the source and it recovers to 4.
            self._ok(tp.action("simulate.cloud", {"kind": "commons", "items": self._items(6)}))
            self._ok(tp.action("cloud.update", {"id": sid, "query": ""}))
            st = self._wait(tp, lambda j: j["cloud"]["sources"][0]["status"] == "ready"
                            and j["cloud"]["sources"][0]["freshCount"] == 4)

            # With no cache/feed and no local sources, Next is a quiet footer
            # notice: no apply, no history/lastApplied advance, no crash.
            self._ok(tp.action("cloud.unsubscribe", {"id": sid}))
            self._ok(tp.action("simulate.cloud", {"kind": "commons", "failure": "offline",
                                                  "items": [], "retryDelayMs": 40}))
            sid2 = self._subscribe(tp)
            self._wait(tp, lambda j: j["cloud"]["sources"]
                       and j["cloud"]["sources"][0]["status"] == "retry")
            self._ok(tp.action("page.show", {"page": 0}))
            before = self._ok(tp.state())
            r = self._ok(tp.action("ui.click", {"target": "overview.next"}, wait_ms=5000))
            self.assertEqual(r["action"]["status"], "failed")
            self.assertEqual(r["action"]["error"]["code"], "no_pictures")
            st = r["state"]
            self.assertNotEqual(st["ui"]["status"]["notice"], "")
            self.assertEqual(st["apply"]["attempts"], before["apply"]["attempts"])
            self.assertEqual(st["history"]["current"], before["history"]["current"])
            self.assertEqual(st["config"]["lastApplied"], before["config"]["lastApplied"])

    def test_size_budget_and_skipped_memory(self):
        root = Path(tempfile.mkdtemp(prefix="wc-cloud-size-"))
        self.addCleanup(lambda: shutil.rmtree(root, ignore_errors=True))
        small = h.make_png(root / "small.png", 1920, 1080, (10, 20, 30))
        big15 = root / "big15.png"
        big15.write_bytes(small.read_bytes() + b"\0" * (16 * 1024 * 1024 - small.stat().st_size))
        big10 = root / "big10.png"
        big10.write_bytes(small.read_bytes() + b"\0" * (11 * 1024 * 1024 - small.stat().st_size))
        with h.TestProcess(fixtures_dir=root, seed_text=h.baseline_seed(["rotation_paused=1"])) as tp:
            # Metadata preselect: >15MB skipped, >10MB non-minimal skipped,
            # 11MB minimal accepted.
            items = [
                {"id": "pre15", "path": str(small), "fileSize": 16 * 1024 * 1024,
                 "published": "2026-02-01T00:00:00Z"},
                {"id": "pre10", "path": str(small), "fileSize": 11 * 1024 * 1024,
                 "minimalQualified": False, "published": "2026-02-02T00:00:00Z"},
                {"id": "ok11", "path": str(small), "declaredSize": 11 * 1024 * 1024,
                 "minimalQualified": True, "published": "2026-02-03T00:00:00Z"},
            ]
            self._ok(tp.action("simulate.cloud", {"kind": "commons", "items": items}))
            sid = self._subscribe(tp)
            st = self._wait(tp, lambda j: any(e["workId"] == "ok11" for e in j["cloud"]["entries"]))
            time.sleep(0.3)
            st = self._ok(tp.state())
            ids = [e["workId"] for e in st["cloud"]["entries"]]
            self.assertEqual(ids, ["ok11"])
            self.assertEqual(list((Path(st["dataDir"]) / "cloud-cache").rglob("*.part")), [])

            # Streaming without Content-Length: 16MB aborts, >10MB non-minimal
            # aborts, >10MB minimal is accepted. Skips are remembered by id.
            self._ok(tp.action("cloud.unsubscribe", {"id": sid}))
            items = [
                {"id": "s15", "path": str(big15), "skipDeclaredCheck": True,
                 "published": "2026-02-04T00:00:00Z"},
                {"id": "s10", "path": str(big10), "skipDeclaredCheck": True,
                 "minimalQualified": False, "published": "2026-02-05T00:00:00Z"},
                {"id": "s11ok", "path": str(big10), "skipDeclaredCheck": True,
                 "minimalQualified": True, "published": "2026-02-06T00:00:00Z"},
                {"id": "s16bad", "path": str(big15), "downloadError": "bad_image",
                 "published": "2026-02-07T00:00:00Z"},
            ]
            self._ok(tp.action("simulate.cloud", {"kind": "commons", "items": items}))
            sid = self._subscribe(tp)
            st = self._wait(tp, lambda j: any(e["workId"] == "s11ok" for e in j["cloud"]["entries"]))
            time.sleep(0.3)
            st = self._ok(tp.state())
            ids = [e["workId"] for e in st["cloud"]["entries"]]
            self.assertEqual(ids, ["s11ok"])
            self.assertFalse(any(e["workId"] in ("s15", "s10", "s16bad") for e in st["cloud"]["entries"]))
            self.assertEqual(list((Path(st["dataDir"]) / "cloud-cache").rglob("*.part")), [])

            # Remember skipped works within the same subscription: s15 now
            # points at a tiny file but stays skipped; a new id downloads.
            self._ok(tp.action("simulate.cloud", {"kind": "commons", "items": [
                {"id": "s15", "path": str(small), "published": "2026-02-08T00:00:00Z"},
            ]}))
            self._ok(tp.action("cloud.update", {"id": sid, "query": "retry"}))
            st = self._wait(tp, lambda j: j["cloud"]["sources"][0]["status"] == "empty")
            self.assertEqual([e["workId"] for e in st["cloud"]["entries"]], ["s11ok"])
            self._ok(tp.action("cloud.unsubscribe", {"id": sid}))
            self._ok(tp.action("simulate.cloud", {"kind": "commons", "items": [
                {"id": "s15", "path": str(small), "published": "2026-02-08T00:00:00Z"},
            ]}))
            sid = self._subscribe(tp)
            st = self._wait(tp, lambda j: any(e["workId"] == "s15" for e in j["cloud"]["entries"]))
            self._ok(tp.action("cloud.unsubscribe", {"id": sid}))

            # Local wallpapers keep no cloud size limit: an 11MB local PNG is
            # accepted by the scanner and applied normally.
            local = root / "localbig"
            local.mkdir()
            h.make_png(local / "wall.png", 1920, 1080, (1, 2, 3)).write_bytes(big10.read_bytes())
            seed = h.baseline_seed(["folder=" + str(local), "rotation_paused=1"])
        # Separate process to keep fixture path validation simple for folder.
        with h.TestProcess(fixtures_dir=root, seed_text=seed) as tp:
            r = self._click_next(tp)
            self.assertTrue(str(Path(r["action"]["result"]["path"])).lower().endswith("wall.png"))
            self.assertEqual(r["state"]["cloud"]["cache"]["entryCount"], 0)

    def test_cache_capacity_protection_clear_and_unsubscribe(self):
        with h.TestProcess(fixtures_dir=self.fixture_root,
                           seed_text=h.baseline_seed(["rotation_paused=1"])) as tp:
            one = self.imgs[0].stat().st_size
            max_bytes = one * 5 + 300
            self._ok(tp.action("simulate.cloud", {"kind": "commons", "items": self._items(10),
                                                  "maxCacheBytes": max_bytes, "reserveBytes": one}))
            sid = self._subscribe(tp)
            st = self._wait(tp, lambda j: j["cloud"]["sources"]
                            and j["cloud"]["sources"][0]["freshCount"] == 4)
            self.assertEqual(st["cloud"]["cache"]["maxBytes"], max_bytes)
            self.assertLessEqual(st["cloud"]["cache"]["usedBytes"], max_bytes)

            # Consume current + two refills under capacity pressure. Total
            # bytes must stay under the cap and current display never deleted.
            r1 = self._click_next(tp)
            p1 = r1["action"]["result"]["path"]
            r2 = self._click_next(tp)
            p2 = r2["action"]["result"]["path"]
            st = self._wait(tp, lambda j: j["cloud"]["sources"][0]["status"] == "ready"
                            and j["cloud"]["sources"][0]["freshCount"] >= 3)
            self.assertLessEqual(st["cloud"]["cache"]["usedBytes"], max_bytes)
            entries = st["cloud"]["entries"]
            self.assertTrue(any(e["path"] == p2 for e in entries), "current display was evicted")
            # Under cap pressure the oldest consumed file was evicted, so only
            # the current consumed entry remains; its history reference is gone.
            self.assertEqual(st["cloud"]["cache"]["consumedCount"], 1)
            self.assertNotIn(p1, st["history"]["entries"])
            # Eviction removes dangling history/forward references.
            hist = set(st["history"]["entries"]) | set(st["history"]["forward"])
            paths = {e["path"] for e in entries}
            for p in hist:
                self.assertIn(p, paths)
            # Keep a pinned non-current file across clearCache.
            victim = next(e for e in entries if e["state"] == "fresh")
            self._ok(tp.action("cloud.pin", {"path": victim["path"]}))
            r = self._ok(tp.action("cloud.clearCache"))
            self.assertGreater(r["action"]["result"]["freedBytes"], 0)
            st = r["state"]
            paths = {e["path"] for e in st["cloud"]["entries"]}
            self.assertIn(p2, paths, "current display deleted by clearCache")
            self.assertIn(victim["path"], paths, "pinned file deleted by clearCache")
            self.assertEqual(len(paths), 2)
            # Subscription remains and refills fresh entries in the background.
            st = self._wait(tp, lambda j: j["cloud"]["sources"][0]["status"] == "ready"
                            and j["cloud"]["sources"][0]["freshCount"] >= 3)
            self.assertIn(p2, {e["path"] for e in st["cloud"]["entries"]})

            # Unsubscribe keeps the current cloud file as retired until the
            # next successful switch, then removes it without changing config.
            attempts_before_unsubscribe = self._ok(tp.state())["apply"]["attempts"]
            self._ok(tp.action("cloud.unsubscribe", {"id": sid}))
            st = self._ok(tp.state())
            retired = [e for e in st["cloud"]["entries"] if e["path"] == p2]
            self.assertEqual(len(retired), 1)
            self.assertTrue(retired[0]["retired"])
            self.assertEqual(st["history"]["current"], p2)
            self.assertEqual(st["config"]["lastApplied"], p2)
            self.assertEqual(st["cloud"]["sources"], [])
            # No sources left: no apply cursor movement or forced swap.
            self.assertEqual(st["apply"]["attempts"], attempts_before_unsubscribe)

    def test_hidden_store_cross_source_same_work_and_current_safety(self):
        with h.TestProcess(fixtures_dir=self.fixture_root,
                           seed_text=h.baseline_seed(["rotation_paused=1"])) as tp:
            items = self._items(5)
            self._ok(tp.action("simulate.cloud", {"kind": "commons", "items": items}))
            sid = self._subscribe(tp)
            st = self._wait(tp, lambda j: j["cloud"]["sources"]
                            and j["cloud"]["sources"][0]["freshCount"] == 4)
            entries = st["cloud"]["entries"]
            # Hide a non-current cloud entry: its cache file is deleted at once.
            hidden_entry = entries[0]
            self._ok(tp.action("cloud.hide", {"path": hidden_entry["path"]}))
            st = self._ok(tp.state())
            self.assertEqual(len(st["cloud"]["hidden"]), 1)
            hr = st["cloud"]["hidden"][0]
            self.assertEqual(hr["hash"], hidden_entry["sha256"])
            self.assertEqual(hr["kind"], "commons")
            self.assertEqual(hr["workId"], hidden_entry["workId"])
            self.assertFalse(Path(hidden_entry["path"]).exists())
            self.assertEqual(st["cloud"]["cache"]["freshCount"], 3)
            # Fresh count is now 3: no automatic refill until below 3.
            time.sleep(0.3)
            st = self._ok(tp.state())
            self.assertEqual(st["cloud"]["cache"]["freshCount"], 3)

            # Same bytes from a different source (NASA) hit the SHA-256 record:
            # no cache entry is created for it.
            self._ok(tp.action("cloud.unsubscribe", {"id": sid}))
            self._ok(tp.action("simulate.cloud", {"kind": "nasa", "items": [
                {"id": "completely-different-id", "title": "Same bytes",
                 "path": str(self.imgs[0]), "published": "2026-03-01T00:00:00Z"},
            ]}))
            sid2 = self._subscribe(tp, "nasa", "nebula")
            st = self._wait(tp, lambda j: j["cloud"]["sources"]
                            and j["cloud"]["sources"][0]["status"] == "empty")
            self.assertEqual(st["cloud"]["cache"]["entryCount"], 0)

            # Same provider + same work id but different bytes also hits via
            # the source/work-id record.
            self._ok(tp.action("cloud.unsubscribe", {"id": sid2}))
            self._ok(tp.action("simulate.cloud", {"kind": "commons", "items": [
                {"id": hidden_entry["workId"], "title": "Different bytes",
                 "path": str(self.imgs[1]), "published": "2026-03-02T00:00:00Z"},
            ]}))
            sid3 = self._subscribe(tp)
            st = self._wait(tp, lambda j: j["cloud"]["sources"]
                            and j["cloud"]["sources"][0]["status"] in ("empty", "retry"))
            self.assertEqual(st["cloud"]["cache"]["entryCount"], 0)
            self._ok(tp.action("cloud.unsubscribe", {"id": sid3}))

            # Hidden record survives cache cleanup / unsubscribe (already done)
            # and can be restored; restored works become candidates again.
            self._ok(tp.action("cloud.restoreAllHidden"))
            st = self._ok(tp.state())
            self.assertEqual(st["cloud"]["hidden"], [])
            self._ok(tp.action("simulate.cloud", {"kind": "commons", "items": items}))
            sid4 = self._subscribe(tp)
            st = self._wait(tp, lambda j: j["cloud"]["sources"]
                            and j["cloud"]["sources"][0]["freshCount"] == 4)
            self.assertEqual(len(st["cloud"]["hidden"]), 0)

            # Redo stack is purged when its target is hidden; Prev refuses a
            # hidden timeline entry instead of flashing it back on screen.
            ra = self._click_next(tp)
            wa = ra["action"]["result"]["path"]
            rb = self._click_next(tp)
            wb = rb["action"]["result"]["path"]
            rp = self._ok(tp.action("ui.click", {"target": "overview.prev"}, wait_ms=10000))
            self.assertEqual(rp["action"]["status"], "completed")
            self.assertEqual(rp["state"]["history"]["current"], wa)
            self.assertIn(wb, rp["state"]["history"]["forward"])
            self._ok(tp.action("cloud.hide", {"path": wb}))
            st = self._ok(tp.state())
            self.assertNotIn(wb, st["history"]["forward"])
            rnext = self._click_next(tp)
            self.assertNotEqual(rnext["action"]["result"]["path"], wb)
            st = self._ok(tp.state())
            target_prev = st["history"]["entries"][-2] if len(st["history"]["entries"]) > 1 else None
            if target_prev:
                hidden_prev = target_prev
                self._ok(tp.action("cloud.hide", {"path": hidden_prev}))
                before = self._ok(tp.state())
                rprev = self._ok(tp.action("ui.click", {"target": "overview.prev"}, wait_ms=10000))
                self.assertEqual(rprev["action"]["status"], "failed")
                self.assertEqual(rprev["state"]["apply"]["attempts"],
                                 before["apply"]["attempts"])
                self.assertNotEqual(rprev["state"]["ui"]["status"]["notice"], "")
                self._ok(tp.action("cloud.restoreAllHidden"))

            # Hiding the currently displayed cloud picture does not switch it
            # immediately; the next successful switch purges the old file.
            st = self._ok(tp.state())
            current = st["history"]["current"]
            attempts = st["apply"]["attempts"]
            self._ok(tp.action("cloud.hide", {"path": current}))
            st = self._ok(tp.state())
            self.assertEqual(st["history"]["current"], current)
            self.assertEqual(st["config"]["lastApplied"], current)
            self.assertEqual(st["apply"]["attempts"], attempts)
            self.assertTrue(Path(current).exists())
            self.assertEqual(len(st["cloud"]["hidden"]), 1)
            self._click_next(tp)
            st = self._wait(tp, lambda j: not any(e["path"] == current for e in j["cloud"]["entries"]))
            self.assertFalse(Path(current).exists())
            self.assertNotEqual(st["history"]["current"], current)

    def test_manual_mode_excludes_cloud_and_local_hidden_filter(self):
        root = Path(tempfile.mkdtemp(prefix="wc-cloud-manual-"))
        self.addCleanup(lambda: shutil.rmtree(root, ignore_errors=True))
        local = root / "local"
        local.mkdir()
        a = h.make_png(local / "a.png", 64, 36, (1, 2, 3))
        b = h.make_png(local / "b.png", 64, 36, (4, 5, 6))
        cloud_imgs = []
        for i, color in enumerate([(200, 80, 40), (40, 120, 200), (60, 180, 90), (180, 100, 190)]):
            p = root / f"cloud{i}.png"
            h.make_png(p, 1920, 1080, color)
            cloud_imgs.append(p)
        items = [{"id": f"mw{i + 1}", "title": f"Manual Cloud {i + 1}",
                  "path": str(cloud_imgs[i]), "published": f"2026-01-0{i + 1}T00:00:00Z"}
                 for i in range(4)]
        seed = h.baseline_seed(["folder=" + str(local), "rotation_paused=1"])
        with h.TestProcess(fixtures_dir=root, seed_text=seed) as tp:
            # No cloud subscriptions: no cloud cache directory is created.
            st = self._ok(tp.state())
            self.assertFalse((Path(st["dataDir"]) / "cloud-cache").exists())
            self.assertEqual(st["cloud"]["sources"], [])
            self._ok(tp.action("simulate.cloud", {"kind": "commons", "items": items}))
            sid = self._subscribe(tp)
            st = self._wait(tp, lambda j: j["cloud"]["sources"]
                            and j["cloud"]["sources"][0]["freshCount"] == 4)
            # Manual mode on: Next must pick only a checked local picture; no
            # cloud entry is consumed.
            self._ok(tp.action("manual.set", {"paths": [str(a)]}))
            r = self._click_next(tp)
            self.assertEqual(Path(r["action"]["result"]["path"]).resolve(), a.resolve())
            time.sleep(0.3)
            st = self._ok(tp.state())
            self.assertEqual(st["cloud"]["cache"]["consumedCount"], 0)
            self.assertEqual(st["cloud"]["cache"]["freshCount"], 4)
            self._ok(tp.action("manual.set", {"paths": []}))

            # Local hide is by path+hash and filters the local pool.
            self._ok(tp.action("cloud.unsubscribe", {"id": sid}))
            self._ok(tp.action("cloud.hide", {"path": str(a)}))
            st = self._ok(tp.state())
            self.assertEqual(len(st["cloud"]["hidden"]), 1)
            self.assertTrue(Path(st["cloud"]["hidden"][0]["localPath"]).samefile(a))
            self.assertEqual(len(st["cloud"]["hidden"][0]["hash"]), 64)
            # Only two local files; hide both -> no picture, no apply advance.
            self._ok(tp.action("cloud.hide", {"path": str(b)}))
            st = self._ok(tp.state())
            before_attempts = st["apply"]["attempts"]
            r = self._ok(tp.action("ui.click", {"target": "overview.next"}, wait_ms=5000))
            self.assertEqual(r["action"]["status"], "failed")
            self.assertEqual(r["action"]["error"]["code"], "no_pictures")
            self.assertEqual(r["state"]["apply"]["attempts"], before_attempts)
            self._ok(tp.action("cloud.restoreAllHidden"))
            self._click_next(tp)

    def test_wallhaven_key_dpapi_401_and_config_roundtrip(self):
        with h.TestProcess(fixtures_dir=self.fixture_root,
                           seed_text=h.baseline_seed(["rotation_paused=1"])) as tp:
            secret = "wh-secret-key-0123456789"
            self._ok(tp.action("simulate.cloud", {"kind": "wallhaven", "items": self._items(4)}))
            j = self._ok(tp.action("cloud.subscribe", {
                "kind": "wallhaven", "query": "nature", "categories": "100", "key": secret,
            }))
            self.assertFalse(j["action"]["result"]["keyUnreadable"])
            sid = j["action"]["result"]["id"]
            self._wait(tp, lambda st: st["cloud"]["sources"]
                       and st["cloud"]["sources"][0]["freshCount"] == 4)
            ini = tp.read_ini()
            self.assertIn("cloud_source=", ini)
            self.assertIn("cloud_wallhaven_key=", ini)
            self.assertNotIn(secret, ini)
            self.assertNotIn(secret, tp.read_log())
            for p in Path(tp.data_dir).rglob("*"):
                if p.is_file():
                    data = p.read_bytes()
                    self.assertNotIn(secret.encode("utf-8"), data, f"plaintext key leaked in {p}")

            # Invalid key after editing: 401 stops requests and exposes the
            # invalid_key state; cached files stay intact for rotation.
            self._ok(tp.action("simulate.cloud", {"kind": "wallhaven", "failure": "unauthorized"}))
            # Consume two so fresh falls below the refill threshold.
            self._click_next(tp)
            self._click_next(tp)
            st = self._wait(tp, lambda st: st["cloud"]["sources"]
                            and st["cloud"]["sources"][0]["status"] == "invalid_key")
            self.assertEqual(st["cloud"]["sources"][0]["lastError"], "unauthorized")
            self.assertEqual(len(st["cloud"]["entries"]), 4)
            # Still selectable from existing cache.
            self._click_next(tp)
            self.assertEqual(self._ok(tp.state())["cloud"]["sources"][0]["status"], "invalid_key")

            # Updating with a new key (stored encrypted) re-arms and recovers.
            self._ok(tp.action("simulate.cloud", {"kind": "wallhaven",
                                                  "items": self._items(8)}))
            self._ok(tp.action("cloud.update", {"id": sid, "query": "nature",
                                                "categories": "100", "key": "wh-second-key-xyz"}))
            st = self._wait(tp, lambda st: st["cloud"]["sources"][0]["status"] == "ready")
            self.assertNotIn("wh-second-key-xyz", tp.read_ini())
            self.assertNotIn("wh-second-key-xyz", tp.read_log())
            self._ok(tp.action("cloud.unsubscribe", {"id": sid}))

        # Seeded config: disabled cloud source loads cleanly, does not start
        # network, and can be enabled later.
        seed = h.baseline_seed([
            "cloud_source=1|seeded123|commons||100|0",
            "rotation_paused=1",
        ])
        with h.TestProcess(fixtures_dir=self.fixture_root, seed_text=seed) as tp:
            st = self._ok(tp.state())
            self.assertEqual(len(st["cloud"]["sources"]), 1)
            src = st["cloud"]["sources"][0]
            self.assertEqual(src["id"], "seeded123")
            self.assertEqual(src["status"], "disabled")
            self.assertFalse(src["enabled"])
            self._ok(tp.action("simulate.cloud", {"kind": "commons", "items": self._items(4)}))
            self._ok(tp.action("cloud.setEnabled", {"id": "seeded123", "enabled": True}))
            st = self._wait(tp, lambda st: st["cloud"]["sources"][0]["freshCount"] == 4)

    def test_static_cloud_paths_have_no_notification_calls(self):
        root = h.REPO_ROOT / "native" / "WallpaperChanger"
        banned = ("NotifyBalloon", "ShowBalloonTip", "MessageBox.Show", "notifyIcon")
        files = list(root.glob("Cloud*.cs")) + [root / "MainForm.Cloud.cs"]
        for f in files:
            text = f.read_text(encoding="utf-8")
            for token in banned:
                self.assertNotIn(token, text, f"{f.name} must stay quiet: {token}")


if __name__ == "__main__":
    unittest.main()
