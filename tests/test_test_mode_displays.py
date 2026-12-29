"""Multi-display configuration, independent rotation and track tests."""
import shutil
import tempfile
import time
import unittest
from pathlib import Path
from urllib.parse import quote

from tests import wc_test_harness as h


class DisplayTests(unittest.TestCase):
    def _fixture_dir(self, count=4):
        tmp = Path(tempfile.mkdtemp(prefix="wc-displays-"))
        self.addCleanup(lambda: shutil.rmtree(tmp, ignore_errors=True))
        d = tmp / "shots"
        d.mkdir(parents=True, exist_ok=True)
        for i in range(count):
            h.make_png(d / f"wall{i}.png", color=(30 + 45 * i, 100, 180))
        return d

    def _seed(self, folder):
        return h.baseline_seed(
            [
                "folder=" + str(folder),
                "rotation_paused=1",
                "style=Fill",
                "rotate_order=0",
            ]
        )

    def _ok(self, r, status=200):
        self.assertEqual(r.status, status, r.raw)
        self.assertIs(r.json["ok"], True)
        return r.json

    def _err(self, r, status, code):
        self.assertEqual(r.status, status, r.raw)
        self.assertEqual(r.json["error"]["code"], code, r.raw)

    def _wait_counts(self, tp, count):
        r = h.poll_state(
            tp,
            lambda j: len(j["sources"]) == 1
            and j["sources"][0]["pending"] is False
            and j["sources"][0]["count"] == count,
            timeout=10,
        )
        self.assertEqual(r.status, 200)

    def test_single_display_disables_page_and_keeps_defaults(self):
        with h.TestProcess() as tp:
            s = tp.state().json
            self.assertEqual(s["config"]["displayMode"], 0)
            self.assertEqual(s["config"]["displayUpdate"], 0)
            self.assertEqual(s["displays"]["count"], 1)
            self.assertIs(s["displays"]["available"], False)
            self.assertIs(s["displays"]["navEnabled"], False)
            j = self._ok(tp.action("page.show", {"page": 3}))
            self.assertEqual(j["state"]["ui"]["page"], 0)
            self._err(
                tp.action("ui.select", {"target": "display.mode", "index": 1}),
                409,
                "not_on_visible_page",
            )

    def test_two_displays_independent_tracks_distinct_prev_redo_and_shared_restore(self):
        fixtures = self._fixture_dir(4)
        with h.TestProcess(seed_text=self._seed(fixtures), fixtures_dir=fixtures) as tp:
            self._wait_counts(tp, 4)
            j = self._ok(tp.action("simulate.monitors", {"count": 2}))
            st = j["state"]
            self.assertEqual(st["displays"]["count"], 2)
            self.assertIs(st["displays"]["navEnabled"], True)
            self.assertEqual(st["displays"]["cards"], 2)
            self.assertEqual(st["displays"]["historyTracks"], 1)

            self._ok(tp.action("page.show", {"page": 3}))
            j = self._ok(tp.action("ui.select", {"target": "display.mode", "index": 1}))
            st = j["state"]
            self.assertEqual(st["config"]["displayMode"], 1)
            self.assertEqual(st["config"]["displayUpdate"], 0)
            self.assertEqual(st["displays"]["historyTracks"], 2)
            self.assertIn("display_mode=1", tp.read_ini())
            self.assertIn("display_update=0", tp.read_ini())
            self._ok(tp.action("page.show", {"page": 0}))

            j = self._ok(tp.action("ui.click", {"target": "overview.next"}, wait_ms=5000))
            self.assertEqual(j["action"]["status"], "completed", j)
            st = j["state"]
            self.assertEqual(st["apply"]["attempts"], 2)
            items = st["displays"]["items"]
            self.assertEqual(len(items[0]["history"]), 1)
            self.assertEqual(len(items[1]["history"]), 1)
            self.assertNotEqual(
                Path(items[0]["current"]).resolve(),
                Path(items[1]["current"]).resolve(),
            )
            self.assertEqual(st["history"]["current"], items[0]["current"])
            want_caption = Path(items[0]["current"]).name
            seen = h.poll_state(
                tp,
                lambda s: s["ui"]["preview"]["caption"] == want_caption,
                timeout=10,
            )
            self.assertEqual(seen.json["ui"]["preview"]["caption"], want_caption)
            self.assertEqual(len(st["apply"]["calls"]), 2)
            self.assertNotEqual(
                Path(st["apply"]["calls"][0]["path"]).resolve(),
                Path(st["apply"]["calls"][1]["path"]).resolve(),
            )
            first = [items[0]["current"], items[1]["current"]]

            j = self._ok(tp.action("ui.click", {"target": "overview.next"}, wait_ms=5000))
            st = j["state"]
            second = [st["displays"]["items"][0]["current"],
                      st["displays"]["items"][1]["current"]]
            self.assertEqual(len(st["displays"]["items"][0]["history"]), 2)
            self.assertEqual(len(st["displays"]["items"][1]["history"]), 2)
            self.assertNotEqual(Path(first[0]).resolve(), Path(second[0]).resolve())

            j = self._ok(tp.action("ui.click", {"target": "overview.prev"}, wait_ms=5000))
            self.assertEqual(j["action"]["status"], "completed", j)
            st = j["state"]
            self.assertEqual(st["displays"]["items"][0]["history"], [first[0]])
            self.assertEqual(st["displays"]["items"][1]["history"], [first[1]])
            self.assertEqual(st["displays"]["items"][0]["forward"], [second[0]])
            self.assertEqual(st["displays"]["items"][1]["forward"], [second[1]])

            j = self._ok(tp.action("ui.click", {"target": "overview.next"}, wait_ms=5000))
            st = j["state"]
            self.assertEqual(st["displays"]["items"][0]["current"], second[0])
            self.assertEqual(st["displays"]["items"][1]["current"], second[1])
            self.assertEqual(st["displays"]["items"][0]["forward"], [])

            self._ok(tp.action("page.show", {"page": 3}))
            j = self._ok(tp.action("ui.select", {"target": "display.mode", "index": 0}))
            st = j["state"]
            self.assertEqual(st["config"]["displayMode"], 0)
            self.assertEqual(st["config"]["displayUpdate"], 0)
            self.assertEqual(st["displays"]["historyTracks"], 1)
            self._err(
                tp.action("ui.select", {"target": "display.update", "index": 1}),
                409,
                "control_disabled",
            )

            attempts_before = st["apply"]["attempts"]
            self._ok(tp.action("page.show", {"page": 0}))
            j = self._ok(tp.action("ui.click", {"target": "overview.next"}, wait_ms=5000))
            st = j["state"]
            self.assertEqual(st["apply"]["attempts"], attempts_before + 1)
            self.assertEqual(st["displays"]["items"][0]["current"],
                             st["displays"]["items"][1]["current"])

    def test_independent_sequential_updates_one_display_per_step(self):
        fixtures = self._fixture_dir(3)
        with h.TestProcess(seed_text=self._seed(fixtures), fixtures_dir=fixtures) as tp:
            self._wait_counts(tp, 3)
            self._ok(tp.action("simulate.monitors", {"count": 2}))
            self._ok(tp.action("page.show", {"page": 3}))
            self._ok(tp.action("ui.select", {"target": "display.mode", "index": 1}))
            j = self._ok(tp.action("ui.select", {"target": "display.update", "index": 1}))
            self.assertEqual(j["state"]["config"]["displayUpdate"], 1)
            self.assertIn("display_update=1", tp.read_ini())
            self._ok(tp.action("page.show", {"page": 0}))

            # First Next advances only display 1.
            j = self._ok(tp.action("ui.click", {"target": "overview.next"}, wait_ms=10000))
            self.assertEqual(j["action"]["status"], "completed", j)
            st = j["state"]
            self.assertEqual(st["apply"]["attempts"], 1)
            self.assertEqual(st["apply"]["calls"][-1]["monitor"], "mock-display-1")
            self.assertEqual(st["config"]["displayNext"], "mock-display-2")
            items = st["displays"]["items"]
            self.assertEqual(len(items[0]["history"]), 1)
            self.assertEqual(len(items[1]["history"]), 0)
            first0 = items[0]["current"]

            # Second Next advances only display 2.
            j = self._ok(tp.action("ui.click", {"target": "overview.next"}, wait_ms=10000))
            st = j["state"]
            self.assertEqual(st["apply"]["attempts"], 2)
            self.assertEqual(st["apply"]["calls"][-1]["monitor"], "mock-display-2")
            self.assertEqual(st["config"]["displayNext"], "mock-display-1")
            items = st["displays"]["items"]
            self.assertEqual(items[0]["current"], first0)
            self.assertEqual(len(items[0]["history"]), 1)
            self.assertEqual(len(items[1]["history"]), 1)
            first1 = items[1]["current"]

            # Third Next wraps back to display 1.
            j = self._ok(tp.action("ui.click", {"target": "overview.next"}, wait_ms=10000))
            st = j["state"]
            self.assertEqual(st["apply"]["calls"][-1]["monitor"], "mock-display-1")
            items = st["displays"]["items"]
            self.assertEqual(len(items[0]["history"]), 2)
            self.assertEqual(items[1]["current"], first1)
            self.assertNotEqual(items[0]["current"], first0)

            # Previous steps the most recently updated display back one.
            j = self._ok(tp.action("ui.click", {"target": "overview.prev"}, wait_ms=10000))
            st = j["state"]
            self.assertEqual(st["apply"]["calls"][-1]["monitor"], "mock-display-1")
            items = st["displays"]["items"]
            self.assertEqual(items[0]["history"], [first0])
            self.assertEqual(items[1]["history"], [first1])

            # Next then redoes that display before moving on.
            j = self._ok(tp.action("ui.click", {"target": "overview.next"}, wait_ms=10000))
            st = j["state"]
            self.assertEqual(st["apply"]["calls"][-1]["monitor"], "mock-display-1")
            self.assertEqual(len(st["displays"]["items"][0]["history"]), 2)

            # A failure leaves both tracks and the cursor untouched so retry
            # targets the same display.
            before = [list(i["history"]) for i in st["displays"]["items"]]
            self._ok(tp.action("simulate.apply", {"mode": "fail", "target": "mock-display-2"}))
            j = self._ok(tp.action("ui.click", {"target": "overview.next"}, wait_ms=10000))
            st = j["state"]
            self.assertEqual(st["apply"]["calls"][-1]["monitor"], "mock-display-2")
            self.assertEqual([list(i["history"]) for i in st["displays"]["items"]], before)
            self.assertIn("display_last=", tp.read_ini())

            self._ok(tp.action("simulate.apply", {"mode": "success"}))
            j = self._ok(tp.action("ui.click", {"target": "overview.next"}, wait_ms=10000))
            st = j["state"]
            self.assertEqual(st["apply"]["calls"][-1]["monitor"], "mock-display-2")
            self.assertEqual(len(st["displays"]["items"][1]["history"]), 2)

            j = self._ok(tp.action("simulate.monitors", {"count": 1}))
            st = j["state"]
            self.assertEqual(st["displays"]["count"], 1)
            self.assertIs(st["displays"]["navEnabled"], False)
            self.assertEqual(st["ui"]["page"], 0)
            self.assertEqual(st["config"]["displayMode"], 1)
            self.assertEqual(st["config"]["displayUpdate"], 1)

            j = self._ok(tp.action("simulate.monitors", {"count": 2}))
            self.assertEqual(j["state"]["displays"]["count"], 2)
            self.assertIs(j["state"]["displays"]["navEnabled"], True)
            self.assertEqual(j["state"]["config"]["displayMode"], 1)

    def test_span_forces_shared_and_irrelevant_update_is_normalized(self):
        fixtures = self._fixture_dir(2)
        with h.TestProcess(seed_text=self._seed(fixtures), fixtures_dir=fixtures) as tp:
            self._ok(tp.action("simulate.monitors", {"count": 2}))
            self._ok(tp.action("page.show", {"page": 3}))
            self._ok(tp.action("ui.select", {"target": "display.mode", "index": 1}))
            self._ok(tp.action("ui.select", {"target": "display.update", "index": 1}))
            self._ok(tp.action("page.show", {"page": 0}))
            j = self._ok(tp.action("ui.select", {"target": "overview.style", "index": 5}))
            st = j["state"]
            self.assertEqual(st["config"]["style"], "Span")
            self.assertEqual(st["config"]["displayMode"], 0)
            self.assertEqual(st["config"]["displayUpdate"], 0)
            self.assertEqual(st["displays"]["historyTracks"], 1)
            self.assertIn("display_mode=0", tp.read_ini())
            self.assertIn("display_update=0", tp.read_ini())

    def test_display_config_roundtrip_and_inconsistent_update_normalizes(self):
        fixtures = self._fixture_dir(2)
        saved = fixtures / "wall0.png"
        seed = h.baseline_seed(
            [
                "folder=" + str(fixtures),
                "rotation_paused=1",
                "display_mode=1",
                "display_update=1",
                "display_last=mock-display-1|" + quote(str(saved), safe=""),
                "display_last=mock-display-2|" + quote(str(saved), safe=""),
            ]
        )
        with h.TestProcess(seed_text=seed, fixtures_dir=fixtures) as tp:
            s = tp.state().json
            self.assertEqual(s["config"]["displayMode"], 1)
            self.assertEqual(s["config"]["displayUpdate"], 1)
            self.assertEqual(
                Path(s["config"]["monitorLastApplied"]["mock-display-1"]).resolve(),
                saved.resolve(),
            )
            self._ok(tp.action("simulate.monitors", {"count": 2}))
            s = tp.state().json
            rows = s["displays"]["items"]
            self.assertEqual(Path(rows[0]["lastApplied"]).resolve(), saved.resolve())
            self.assertEqual(Path(rows[1]["lastApplied"]).resolve(), saved.resolve())
            self.assertIn("display_mode=1", tp.read_ini())
            self.assertIn("display_update=1", tp.read_ini())

            # A persisted next-display cursor resumes the cycle after restart.
            resumed = h.baseline_seed(
                [
                    "folder=" + str(fixtures),
                    "rotation_paused=1",
                    "display_mode=1",
                    "display_update=1",
                    "display_next=mock-display-2",
                ]
            )
            with h.TestProcess(seed_text=resumed, fixtures_dir=fixtures) as tp2:
                self._wait_counts(tp2, 2)
                self._ok(tp2.action("simulate.monitors", {"count": 2}))
                self._ok(tp2.action("page.show", {"page": 0}))
                j = self._ok(tp2.action("ui.click", {"target": "overview.next"}, wait_ms=10000))
                st = j["state"]
                self.assertEqual(st["apply"]["calls"][-1]["monitor"], "mock-display-2")
                self.assertEqual(st["config"]["displayNext"], "mock-display-1")

        bad = h.baseline_seed(
            [
                "folder=" + str(fixtures),
                "rotation_paused=1",
                "display_mode=0",
                "display_update=1",
            ]
        )
        with h.TestProcess(seed_text=bad, fixtures_dir=fixtures) as tp:
            s = tp.state().json
            self.assertEqual(s["config"]["displayMode"], 0)
            self.assertEqual(s["config"]["displayUpdate"], 0)


if __name__ == "__main__":
    unittest.main()
