"""Phase 3: day/night rhythm weighting in the picker's pool narrowing."""
import re
import shutil
import tempfile
import unittest
from pathlib import Path

from tests import wc_test_harness as h


class ColorRhythmTests(unittest.TestCase):
    def _fixture_root(self):
        tmp = Path(tempfile.mkdtemp(prefix="wc-rhythm-"))
        self.addCleanup(lambda: shutil.rmtree(tmp, ignore_errors=True))
        return tmp

    def _tone_pool(self, root):
        d = root / "shots"
        for i in range(3):
            h.make_png(d / f"bright{i}.png", 400, 300, (235, 235, 235))
            h.make_png(d / f"warm{i}.png", 400, 300, (190, 90, 90))
            h.make_png(d / f"dark{i}.png", 400, 300, (30, 30, 30))
        return d

    def _ok(self, r, status=200):
        self.assertEqual(r.status, status, r.raw)
        self.assertIs(r.json["ok"], True)
        return r.json

    def _wait_sources(self, tp, count):
        r = h.poll_state(
            tp,
            lambda j: len(j["sources"]) == count
            and all(s["pending"] is False for s in j["sources"]),
            timeout=10,
        )
        self.assertEqual(r.status, 200)

    def _auto(self, tp):
        j = self._ok(tp.action("rotation.auto", {}, wait_ms=5000))
        self.assertEqual(j["action"]["status"], "completed", j)
        self.assertIsNone(j["action"]["error"], j)
        return j

    def _group(self, path):
        return re.sub(r"\d+\.png$", "", Path(path).name)

    def _warm(self, tp, folder):
        files = [str(p) for p in sorted(folder.glob("*.png"))]
        self._ok(tp.action("features.warm", {"paths": files}))

    def _seed(self, folder, extra=None):
        lines = [
            "folder=" + str(folder),
            "rotate_order=0",
            "color_mode=1",
            "color_slide=0",
            "color_rhythm=1",
        ]
        if extra:
            lines.extend(extra)
        return h.baseline_seed(lines)

    def _run_window(self, tp, hour, minute=0, rounds=3):
        self._ok(tp.action("time.set", {"hour": hour, "minute": minute}))
        seen = set()
        for _ in range(rounds):
            st = self._auto(tp)["state"]
            seen.add(self._group(st["history"]["current"]))
        return seen

    def test_windows_pick_the_matching_tone(self):
        root = self._fixture_root()
        d = self._tone_pool(root)
        with h.TestProcess(seed_text=self._seed(d), fixtures_dir=root) as tp:
            self._wait_sources(tp, 1)
            self._warm(tp, d)
            self.assertEqual(self._run_window(tp, 10), {"bright"})
            self.assertEqual(self._run_window(tp, 19), {"warm"})
            self.assertEqual(self._run_window(tp, 23), {"dark"})
            self.assertEqual(self._run_window(tp, 3), {"dark"})

    def test_hour_boundaries(self):
        root = self._fixture_root()
        d = self._tone_pool(root)
        with h.TestProcess(seed_text=self._seed(d), fixtures_dir=root) as tp:
            self._wait_sources(tp, 1)
            self._warm(tp, d)
            self.assertEqual(self._run_window(tp, 6, 59, 2), {"dark"})
            self.assertEqual(self._run_window(tp, 7, 0, 2), {"bright"})
            self.assertEqual(self._run_window(tp, 16, 59, 2), {"bright"})
            self.assertEqual(self._run_window(tp, 17, 0, 2), {"warm"})
            self.assertEqual(self._run_window(tp, 20, 59, 2), {"warm"})
            self.assertEqual(self._run_window(tp, 21, 0, 2), {"dark"})

    def test_rhythm_with_color_slide_on_still_follows_the_window(self):
        root = self._fixture_root()
        d = self._tone_pool(root)
        seed = h.baseline_seed([
            "folder=" + str(d),
            "rotate_order=0",
            "color_mode=1",
            "color_slide=1",
            "color_rhythm=1",
        ])
        with h.TestProcess(seed_text=seed, fixtures_dir=root) as tp:
            self._wait_sources(tp, 1)
            self._warm(tp, d)
            self.assertEqual(self._run_window(tp, 10), {"bright"})
            self.assertEqual(self._run_window(tp, 23), {"dark"})
            self.assertEqual(self._run_window(tp, 19), {"warm"})

    def test_manual_switch_ignores_the_rhythm(self):
        root = self._fixture_root()
        d = self._tone_pool(root)
        with h.TestProcess(seed_text=self._seed(d), fixtures_dir=root) as tp:
            self._wait_sources(tp, 1)
            self._warm(tp, d)
            self._ok(tp.action("time.set", {"hour": 10}))
            seen = set()
            for _ in range(9):
                j = self._ok(tp.action("ui.click", {"target": "overview.next"}, wait_ms=5000))
                self.assertEqual(j["action"]["status"], "completed", j)
                seen.add(self._group(j["state"]["history"]["current"]))
            self.assertEqual(seen, {"bright", "warm", "dark"})

    def test_order_mode_ignores_the_rhythm(self):
        root = self._fixture_root()
        d = self._tone_pool(root)
        seed = self._seed(d, ["rotate_order=1"])
        with h.TestProcess(seed_text=seed, fixtures_dir=root) as tp:
            self._wait_sources(tp, 1)
            self._warm(tp, d)
            self._ok(tp.action("time.set", {"hour": 10}))
            seen = set()
            for _ in range(9):
                st = self._auto(tp)["state"]
                seen.add(self._group(st["history"]["current"]))
            self.assertEqual(seen, {"bright", "warm", "dark"})

    def test_rhythm_switch_off_and_subitem_visibility(self):
        root = self._fixture_root()
        d = self._tone_pool(root)
        seed = h.baseline_seed(["folder=" + str(d), "rotation_paused=1"])
        with h.TestProcess(seed_text=seed, fixtures_dir=root) as tp:
            self._wait_sources(tp, 1)
            st = tp.state().json
            self.assertIs(st["config"]["colorRhythm"], True)
            self.assertIs(st["config"]["colorDim"], True)
            self.assertIs(st["ui"]["labels"]["colorRhythmVisible"], False)
            self.assertIs(st["ui"]["labels"]["colorDimVisible"], False)
            self.assertIn("color_rhythm=1", tp.read_ini())
            self.assertIn("color_dim=1", tp.read_ini())

            self._ok(tp.action("page.show", {"page": 4}))
            j = self._ok(tp.action("ui.toggle", {"target": "general.colorMode"}))
            labels = j["state"]["ui"]["labels"]
            self.assertIs(labels["colorSlideVisible"], True)
            self.assertIs(labels["colorRhythmVisible"], True)
            self.assertIs(labels["colorDimVisible"], True)

            j = self._ok(tp.action("ui.toggle", {"target": "general.colorRhythm"}))
            self.assertIs(j["state"]["config"]["colorRhythm"], False)
            self.assertIn("color_rhythm=0", tp.read_ini())

            j = self._ok(tp.action("ui.toggle", {"target": "general.colorDim"}))
            self.assertIs(j["state"]["config"]["colorDim"], False)
            self.assertIn("color_dim=0", tp.read_ini())

            j = self._ok(tp.action("ui.toggle", {"target": "general.colorMode"}))
            labels = j["state"]["ui"]["labels"]
            self.assertIs(labels["colorRhythmVisible"], False)
            self.assertIs(labels["colorDimVisible"], False)

    def test_rhythm_off_keeps_plain_random(self):
        root = self._fixture_root()
        d = self._tone_pool(root)
        seed = self._seed(d, ["color_rhythm=0"])
        with h.TestProcess(seed_text=seed, fixtures_dir=root) as tp:
            self._wait_sources(tp, 1)
            self._warm(tp, d)
            self._ok(tp.action("time.set", {"hour": 10}))
            seen = set()
            for _ in range(9):
                st = self._auto(tp)["state"]
                seen.add(self._group(st["history"]["current"]))
            self.assertEqual(seen, {"bright", "warm", "dark"})


if __name__ == "__main__":
    unittest.main()
