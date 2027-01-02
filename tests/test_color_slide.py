"""Phase 0+2: image feature cache and colour slide."""
import os
import shutil
import tempfile
import unittest
from pathlib import Path

from tests import wc_test_harness as h


class ColorSlideTests(unittest.TestCase):
    def _fixture_root(self):
        tmp = Path(tempfile.mkdtemp(prefix="wc-color-"))
        self.addCleanup(lambda: shutil.rmtree(tmp, ignore_errors=True))
        return tmp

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
        return Path(path).name[0]

    def test_feature_values_match_known_colours(self):
        root = self._fixture_root()
        d = root / "shots"
        red = h.make_png(d / "red.png", 400, 300, (255, 0, 0))
        gray = h.make_png(d / "gray.png", 400, 300, (128, 128, 128))
        blue = h.make_png(d / "blue.png", 400, 300, (0, 0, 255))
        seed = h.baseline_seed(["folder=" + str(d), "rotation_paused=1"])
        with h.TestProcess(seed_text=seed, fixtures_dir=root) as tp:
            self._wait_sources(tp, 1)
            j = self._ok(tp.action("features.warm", {
                "paths": [str(red), str(gray), str(blue)]}))
            self.assertEqual(j["action"]["result"]["warmed"], 3)

            f = self._ok(tp.action("features.get", {"path": str(red)}))["action"]["result"]
            self.assertIs(f["found"], True)
            self.assertEqual((f["w"], f["h"]), (400, 300))
            self.assertAlmostEqual(f["bright"], 21.26, delta=0.5)
            self.assertAlmostEqual(f["warm"], 100.0, delta=0.5)
            self.assertAlmostEqual(f["sat"], 100.0, delta=0.5)

            f = self._ok(tp.action("features.get", {"path": str(gray)}))["action"]["result"]
            self.assertAlmostEqual(f["bright"], 50.196, delta=0.5)
            self.assertAlmostEqual(f["warm"], 0.0, delta=0.5)
            self.assertAlmostEqual(f["sat"], 0.0, delta=0.5)

            f = self._ok(tp.action("features.get", {"path": str(blue)}))["action"]["result"]
            self.assertAlmostEqual(f["bright"], 7.22, delta=0.5)
            self.assertAlmostEqual(f["warm"], -100.0, delta=0.5)
            self.assertAlmostEqual(f["sat"], 100.0, delta=0.5)

    def test_feature_cache_written_to_disk_and_invalidated_by_mtime_or_size(self):
        root = self._fixture_root()
        d = root / "shots"
        img = h.make_png(d / "one.png", 400, 300, (255, 0, 0))
        seed = h.baseline_seed(["folder=" + str(d), "rotation_paused=1"])
        with h.TestProcess(seed_text=seed, fixtures_dir=root) as tp:
            self._wait_sources(tp, 1)
            self.assertIs(self._ok(tp.action("features.get", {"path": str(img)}))["action"]["result"]["found"], False)
            self._ok(tp.action("features.warm", {"paths": [str(img)]}))
            cache = Path(tp.data_dir) / "features.json"
            self.assertTrue(cache.is_file(), cache)
            self.assertIn("bright", cache.read_text(encoding="utf-8"))
            self.assertIs(self._ok(tp.action("features.get", {"path": str(img)}))["action"]["result"]["found"], True)

            # mtime only: the stored entry stops matching
            st = img.stat()
            os.utime(img, (st.st_atime, st.st_mtime + 10))
            self.assertIs(self._ok(tp.action("features.get", {"path": str(img)}))["action"]["result"]["found"], False)
            self._ok(tp.action("features.warm", {"paths": [str(img)]}))
            self.assertIs(self._ok(tp.action("features.get", {"path": str(img)}))["action"]["result"]["found"], True)

            # new content and size: recomputed values follow the new file
            h.make_png(img, 320, 200, (0, 0, 255))
            self.assertIs(self._ok(tp.action("features.get", {"path": str(img)}))["action"]["result"]["found"], False)
            self._ok(tp.action("features.warm", {"paths": [str(img)]}))
            f = self._ok(tp.action("features.get", {"path": str(img)}))["action"]["result"]
            self.assertIs(f["found"], True)
            self.assertEqual((f["w"], f["h"]), (320, 200))
            self.assertAlmostEqual(f["warm"], -100.0, delta=0.5)

    def _tone_pool(self, root):
        d = root / "shots"
        for i in range(3):
            h.make_png(d / f"r{i}.png", 400, 300, (200, 50, 50))
            h.make_png(d / f"b{i}.png", 400, 300, (50, 50, 200))
        return d

    def test_color_slide_keeps_automatic_switches_in_the_same_tone(self):
        root = self._fixture_root()
        d = self._tone_pool(root)
        seed = h.baseline_seed([
            "folder=" + str(d),
            "rotate_order=0",
            "color_mode=1",
            "color_slide=1",
        ])
        with h.TestProcess(seed_text=seed, fixtures_dir=root) as tp:
            self._wait_sources(tp, 1)
            files = [str(p) for p in sorted(d.glob("*.png"))]
            self._ok(tp.action("features.warm", {"paths": files}))
            first = self._auto(tp)["state"]["history"]["current"]
            group = self._group(first)
            seen = [group]
            for _ in range(6):
                st = self._auto(tp)["state"]
                seen.append(self._group(st["history"]["current"]))
            self.assertEqual(set(seen), {group}, seen)

    def test_color_slide_off_is_plain_random_over_the_whole_pool(self):
        root = self._fixture_root()
        d = self._tone_pool(root)
        seed = h.baseline_seed([
            "folder=" + str(d),
            "rotate_order=0",
            "color_mode=0",
        ])
        with h.TestProcess(seed_text=seed, fixtures_dir=root) as tp:
            self._wait_sources(tp, 1)
            files = [str(p) for p in sorted(d.glob("*.png"))]
            self._ok(tp.action("features.warm", {"paths": files}))
            seen = set()
            for _ in range(6):
                st = self._auto(tp)["state"]
                seen.add(self._group(st["history"]["current"]))
            self.assertEqual(seen, {"r", "b"})

    def test_missing_features_leave_the_pick_unfiltered(self):
        root = self._fixture_root()
        d = self._tone_pool(root)
        seed = h.baseline_seed([
            "folder=" + str(d),
            "rotate_order=0",
            "color_mode=1",
            "color_slide=1",
        ])
        with h.TestProcess(seed_text=seed, fixtures_dir=root) as tp:
            self._wait_sources(tp, 1)
            files = sorted(p.name for p in d.glob("*.png"))
            st = self._auto(tp)["state"]
            picked = Path(st["history"]["current"]).name
            self.assertIn(picked, files)
            # The pick did not need the cache, and did not decode the rest of
            # the pool to build one: at most the applied picture got measured.
            others = [name for name in files if name != picked]
            known = 0
            for name in others:
                r = self._ok(tp.action("features.get", {"path": str(d / name)}))
                if r["action"]["result"]["found"]:
                    known += 1
            self.assertLessEqual(known, 0, others)

    def test_manual_switch_is_not_restricted_by_color_slide(self):
        root = self._fixture_root()
        d = self._tone_pool(root)
        seed = h.baseline_seed([
            "folder=" + str(d),
            "rotate_order=0",
            "color_mode=1",
            "color_slide=1",
        ])
        with h.TestProcess(seed_text=seed, fixtures_dir=root) as tp:
            self._wait_sources(tp, 1)
            files = [str(p) for p in sorted(d.glob("*.png"))]
            self._ok(tp.action("features.warm", {"paths": files}))
            self._auto(tp)
            seen = set()
            for _ in range(6):
                j = self._ok(tp.action("ui.click", {"target": "overview.next"}, wait_ms=5000))
                self.assertEqual(j["action"]["status"], "completed", j)
                seen.add(self._group(j["state"]["history"]["current"]))
            self.assertEqual(seen, {"r", "b"})

    def test_order_mode_is_not_restricted_by_color_slide(self):
        root = self._fixture_root()
        d = self._tone_pool(root)
        seed = h.baseline_seed([
            "folder=" + str(d),
            "rotate_order=1",
            "color_mode=1",
            "color_slide=1",
        ])
        with h.TestProcess(seed_text=seed, fixtures_dir=root) as tp:
            self._wait_sources(tp, 1)
            files = [str(p) for p in sorted(d.glob("*.png"))]
            self._ok(tp.action("features.warm", {"paths": files}))
            seen = set()
            for _ in range(6):
                st = self._auto(tp)["state"]
                seen.add(self._group(st["history"]["current"]))
            self.assertEqual(seen, {"r", "b"})

    def test_color_mode_toggle_hides_subitem_and_persists(self):
        root = self._fixture_root()
        d = self._tone_pool(root)
        seed = h.baseline_seed(["folder=" + str(d), "rotation_paused=1"])
        with h.TestProcess(seed_text=seed, fixtures_dir=root) as tp:
            self._wait_sources(tp, 1)
            st = tp.state().json
            self.assertIs(st["config"]["colorMode"], False)
            self.assertIs(st["config"]["colorSlide"], False)
            self.assertIs(st["config"]["colorRhythm"], True)
            self.assertIs(st["config"]["colorDim"], True)
            self.assertIs(st["ui"]["labels"]["colorSlideVisible"], False)
            self.assertIs(st["ui"]["labels"]["colorRhythmVisible"], False)
            self.assertIs(st["ui"]["labels"]["colorDimVisible"], False)
            self.assertIn("color_mode=0", tp.read_ini())
            self.assertIn("color_slide=0", tp.read_ini())
            self.assertIn("color_rhythm=1", tp.read_ini())
            self.assertIn("color_dim=1", tp.read_ini())

            self._ok(tp.action("page.show", {"page": 4}))
            j = self._ok(tp.action("ui.toggle", {"target": "general.colorMode"}))
            self.assertIs(j["state"]["config"]["colorMode"], True)
            self.assertIs(j["state"]["ui"]["labels"]["colorSlideVisible"], True)
            self.assertIs(j["state"]["ui"]["labels"]["colorRhythmVisible"], True)
            self.assertIs(j["state"]["ui"]["labels"]["colorDimVisible"], True)
            self.assertIn("color_mode=1", tp.read_ini())

            j = self._ok(tp.action("ui.toggle", {"target": "general.colorSlide"}))
            self.assertIs(j["state"]["config"]["colorSlide"], True)
            self.assertIn("color_slide=1", tp.read_ini())

            j = self._ok(tp.action("ui.toggle", {"target": "general.colorMode"}))
            self.assertIs(j["state"]["config"]["colorMode"], False)
            self.assertIs(j["state"]["ui"]["labels"]["colorSlideVisible"], False)
            self.assertIs(j["state"]["ui"]["labels"]["colorRhythmVisible"], False)
            self.assertIs(j["state"]["ui"]["labels"]["colorDimVisible"], False)

    def test_existing_ini_color_slide_on_is_not_dropped(self):
        root = self._fixture_root()
        d = self._tone_pool(root)
        seed = h.baseline_seed([
            "folder=" + str(d),
            "rotation_paused=1",
            "color_mode=1",
            "color_slide=1",
        ])
        with h.TestProcess(seed_text=seed, fixtures_dir=root) as tp:
            self._wait_sources(tp, 1)
            st = tp.state().json
            self.assertIs(st["config"]["colorSlide"], True)
            self.assertIs(st["config"]["colorRhythm"], True)
            self.assertIs(st["config"]["colorDim"], True)


if __name__ == "__main__":
    unittest.main()
