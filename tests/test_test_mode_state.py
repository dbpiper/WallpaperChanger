"""T3 state snapshot, seed round-trip, revision and long-poll tests."""
import shutil
import tempfile
import time
import unittest
from pathlib import Path

from tests import wc_test_harness as h


class StateTests(unittest.TestCase):
    def _fixture_dir(self, name="fixtures", count=3):
        tmp = Path(tempfile.mkdtemp(prefix="wc-fix-"))
        self.addCleanup(lambda: shutil.rmtree(tmp, ignore_errors=True))
        d = tmp / name
        d.mkdir(parents=True, exist_ok=True)
        for i in range(count):
            h.make_png(d / f"img{i:02d}.png", color=(30 * i % 255, 120, 200))
        return d

    def test_initial_state_is_deterministic_and_headless(self):
        with h.TestProcess() as tp:
            r = tp.state()
            self.assertEqual(r.status, 200, r.raw)
            s = r.json
            self.assertIs(s["ok"], True)
            self.assertEqual(s["protocol"], 1)
            self.assertIsInstance(s["revision"], int)
            self.assertGreaterEqual(s["revision"], 1)
            self.assertEqual(s["pid"], tp.proc.pid)
            self.assertEqual(s["version"], tp.ready["version"])
            self.assertEqual(s["mode"], "test")
            self.assertEqual(s["dataDir"], tp.ready["dataDir"])
            self.assertEqual(
                s["capabilities"],
                {"tray": False, "globalHotkeys": False, "updateNetwork": False, "nativeDialogs": False},
            )
            ui = s["ui"]
            self.assertIs(ui["visible"], False)
            self.assertEqual(ui["page"], 0)
            self.assertEqual(len(ui["pageTitles"]), 3)
            self.assertIsInstance(ui["labels"], dict)
            self.assertIsInstance(ui["labels"]["manualBadge"], str)
            self.assertTrue(ui["labels"]["pauseMenu"])
            self.assertTrue(ui["labels"]["manualBadge"])
            st = ui["status"]
            for k in ("main", "sub", "notice"):
                self.assertIsInstance(st[k], str)
            self.assertIsInstance(st["isError"], bool)

            c = s["config"]
            self.assertEqual(c["folders"], [])
            self.assertEqual(c["disabledFolders"], [])
            self.assertEqual(c["manualPicked"], [])
            self.assertEqual(c["style"], "Fill")
            self.assertEqual(c["intervalMinutes"], 10)
            self.assertEqual(c["rotateOrder"], 0)
            self.assertIs(c["rotationPaused"], False)
            self.assertIs(c["autoStart"], False)
            self.assertIs(c["autoStartMinimized"], True)
            self.assertIs(c["checkUpdates"], False)
            self.assertEqual(c["language"], "zh")
            self.assertEqual(c["theme"], "light")
            self.assertEqual(c["sortPicker"], 0)
            self.assertEqual(c["hotkey"], -1)
            self.assertEqual(c["hotkeyPrev"], -1)
            self.assertIs(c["recursive"], True)
            self.assertEqual(c["lastApplied"], "")

            rot = s["rotation"]
            self.assertIs(rot["timerEnabled"], False)
            self.assertIs(rot["railRotating"], False)
            self.assertIs(rot["busy"], False)
            self.assertIsNone(rot["nextSwitchAt"])
            self.assertEqual(s["sources"], [])
            self.assertEqual(s["manual"], {"enabled": False, "count": 0})
            self.assertEqual(s["history"], {"current": None, "entries": [], "forward": []})
            self.assertEqual(s["apply"]["mode"], "dry-run")
            self.assertEqual(s["apply"]["behavior"], {"mode": "success", "delayMs": 0})
            self.assertEqual(s["apply"]["attempts"], 0)
            self.assertIsNone(s["apply"]["last"])

            # Deterministic: no observable change means the same revision.
            r2 = tp.state()
            self.assertEqual(r2.status, 200)
            self.assertEqual(r2.json["revision"], s["revision"])
            self.assertEqual(r2.json, s)

            # Invalid query values are rejected without changing state.
            for q, code, field in [
                ("waitMs=abc", "invalid_argument", "waitMs"),
                ("waitMs=-1", "invalid_argument", "waitMs"),
                ("waitMs=30001", "invalid_argument", "waitMs"),
                ("sinceRevision=-1", "invalid_argument", "sinceRevision"),
                ("sinceRevision=x", "invalid_argument", "sinceRevision"),
            ]:
                with self.subTest(query=q):
                    r3 = tp.state(q)
                    self.assertEqual(r3.status, 422, r3.raw)
                    self.assertEqual(r3.json["error"]["code"], code)
                    self.assertEqual(r3.json["error"].get("field"), field)

    def test_seed_ini_fields_roundtrip_with_unicode_path(self):
        fixtures = self._fixture_dir("fixture 目录 #1", count=3)
        seed = h.baseline_seed(
            [
                "language=en",
                "interval_minutes=1440",
                "style=Fill",
                "rotate_order=2",
                "rotation_paused=1",
                "auto_start=1",
                "autostart_minimized=0",
                "check_updates=0",
                "hotkey=-1",
                "hotkey_prev=-1",
                "folder=" + str(fixtures),
            ]
        )
        with h.TestProcess(seed_text=seed, fixtures_dir=fixtures) as tp:
            r = tp.state()
            self.assertEqual(r.status, 200, r.raw)
            s = r.json
            c = s["config"]
            self.assertEqual(c["language"], "en")
            self.assertEqual(c["intervalMinutes"], 1440)
            self.assertEqual(c["style"], "Fill")
            self.assertEqual(c["rotateOrder"], 2)
            self.assertIs(c["rotationPaused"], True)
            self.assertIs(c["autoStart"], True)
            self.assertIs(c["autoStartMinimized"], False)
            self.assertIs(c["checkUpdates"], False)
            self.assertEqual(c["hotkey"], -1)
            self.assertEqual(c["hotkeyPrev"], -1)
            self.assertIs(c["recursive"], True)
            self.assertEqual(c["folders"], [str(fixtures)])
            self.assertEqual(s["dataDir"], tp.ready["dataDir"])
            self.assertEqual(Path(tp.ready["fixturesDir"]).resolve(), fixtures.resolve())
            self.assertIs(s["rotation"]["timerEnabled"], False)
            self.assertIsNone(s["rotation"]["nextSwitchAt"])
            self.assertEqual(len(s["sources"]), 1)
            src = s["sources"][0]
            self.assertEqual(Path(src["path"]).resolve(), fixtures.resolve())
            self.assertIs(src["enabled"], True)

            ini = tp.read_ini()
            for want in [
                "language=en",
                "interval_minutes=1440",
                "style=Fill",
                "rotate_order=2",
                "rotation_paused=1",
                "auto_start=1",
                "autostart_minimized=0",
                "check_updates=0",
                "folder=" + str(fixtures),
            ]:
                self.assertIn(want, ini)

            r2 = h.poll_state(
                tp,
                lambda j: len(j.get("sources", [])) == 1
                and j["sources"][0]["pending"] is False
                and j["sources"][0]["count"] == 3,
                timeout=10,
            )
            self.assertEqual(r2.status, 200, r2.raw)
            src = r2.json["sources"][0]
            self.assertIs(src["pending"], False)
            self.assertEqual(src["count"], 3)

    def test_state_revision_changes_only_on_observable_change_and_long_poll_returns(self):
        fixtures = self._fixture_dir("scan", count=1800)
        seed = h.baseline_seed(["folder=" + str(fixtures), "rotation_paused=1"])
        with h.TestProcess(seed_text=seed, fixtures_dir=fixtures, ready_timeout=10) as tp:
            r1 = tp.state()
            self.assertEqual(r1.status, 200, r1.raw)
            j1 = r1.json
            rev1 = j1["revision"]
            # The first snapshot should still see the background source count
            # pending; if the scan already won the race the transition still
            # has to be observable, so wait for pending false and assert the
            # revision advanced.
            self.assertEqual(len(j1["sources"]), 1)
            if j1["sources"][0]["pending"]:
                r2 = h.poll_state(
                    tp,
                    lambda j: j["sources"][0]["pending"] is False and j["sources"][0]["count"] == 1800,
                    timeout=20,
                )
                self.assertEqual(r2.status, 200)
                self.assertGreater(r2.json["revision"], rev1)
                rev2 = r2.json["revision"]
            else:
                # Already finished: use r1 itself as the settled revision, but
                # the transition could not be observed; force a fresh recount
                # via the actions endpoint in T4+ is out of scope here, so fail
                # loudly rather than silently accepting a non-deterministic test.
                self.fail("background source count finished before the first snapshot; fixture too small")

            # No observable change: revision stays put.
            a = tp.state()
            b = tp.state()
            self.assertEqual(a.json["revision"], rev2)
            self.assertEqual(b.json["revision"], rev2)
            self.assertEqual(a.json, b.json)

            # Long poll with an already-satisfied sinceRevision returns at once.
            t0 = time.time()
            r = tp.state(f"sinceRevision={rev1}&waitMs=3000")
            self.assertEqual(r.status, 200)
            self.assertGreaterEqual(r.json["revision"], rev2)
            self.assertLess(time.time() - t0, 2.0)

            # Long poll with the current revision and no change waits ~waitMs.
            t0 = time.time()
            r = tp.state(f"sinceRevision={rev2}&waitMs=300")
            elapsed = time.time() - t0
            self.assertEqual(r.status, 200)
            self.assertEqual(r.json["revision"], rev2)
            self.assertGreaterEqual(elapsed, 0.24, "long poll returned early without a change")
            self.assertLess(elapsed, 2.5)


if __name__ == "__main__":
    unittest.main()
