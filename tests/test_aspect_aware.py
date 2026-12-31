"""Aspect-aware picking: portrait screens prefer portrait artwork."""
import shutil
import tempfile
import unittest
from pathlib import Path

from tests import wc_test_harness as h


class AspectAwareTests(unittest.TestCase):
    def _mixed_dir(self):
        tmp = Path(tempfile.mkdtemp(prefix="wc-aspect-"))
        self.addCleanup(lambda: shutil.rmtree(tmp, ignore_errors=True))
        d = tmp / "shots"
        d.mkdir(parents=True, exist_ok=True)
        h.make_png(d / "tall1.png", 900, 1600, (200, 60, 40))
        h.make_png(d / "tall2.png", 1000, 1800, (210, 70, 50))
        h.make_png(d / "wide1.png", 1600, 900, (40, 60, 200))
        h.make_png(d / "wide2.png", 1800, 1000, (50, 70, 210))
        h.make_png(d / "square1.png", 1000, 1000, (60, 160, 80))
        h.make_png(d / "square2.png", 1200, 1200, (70, 170, 90))
        return d

    def _wide_only_dir(self):
        tmp = Path(tempfile.mkdtemp(prefix="wc-aspect-wide-"))
        self.addCleanup(lambda: shutil.rmtree(tmp, ignore_errors=True))
        d = tmp / "shots"
        d.mkdir(parents=True, exist_ok=True)
        for i in range(4):
            h.make_png(d / f"wide{i}.png", 1600, 900, (40 + i * 20, 60, 200))
        return d

    def _seed(self, folder, aspect=True):
        lines = [
            "folder=" + str(folder),
            "rotation_paused=1",
            "style=Fill",
            "rotate_order=0",
        ]
        if aspect is not None:
            lines.append("aspect_aware=" + ("1" if aspect else "0"))
        return h.baseline_seed(lines)

    def _ok(self, r, status=200):
        self.assertEqual(r.status, status, r.raw)
        self.assertIs(r.json["ok"], True)
        return r.json

    def _wait_counts(self, tp, count):
        r = h.poll_state(
            tp,
            lambda j: len(j["sources"]) == 1
            and j["sources"][0]["pending"] is False
            and j["sources"][0]["count"] == count,
            timeout=10,
        )
        self.assertEqual(r.status, 200)

    def _portrait(self, path):
        return Path(path).name.startswith("tall")

    def _square(self, path):
        return Path(path).name.startswith("square")

    def _next(self, tp):
        j = self._ok(tp.action("ui.click", {"target": "overview.next"}, wait_ms=5000))
        self.assertEqual(j["action"]["status"], "completed", j)
        self.assertIsNone(j["action"]["error"], j)
        return j

    def test_portrait_screen_picks_portrait_or_square_only(self):
        fixtures = self._mixed_dir()
        with h.TestProcess(seed_text=self._seed(fixtures), fixtures_dir=fixtures) as tp:
            self._wait_counts(tp, 6)
            self._ok(tp.action("simulate.monitors", {
                "count": 1, "sizes": [{"width": 1080, "height": 1920}]}))
            st = tp.state().json
            self.assertEqual(st["displays"]["items"][0]["width"], 1080)
            self.assertEqual(st["displays"]["items"][0]["height"], 1920)
            seen = []
            for _ in range(12):
                j = self._next(tp)
                seen.append(Path(j["action"]["result"]["path"]).name)
            for name in seen:
                self.assertFalse(name.startswith("wide"), seen)
                self.assertTrue(name.startswith("tall") or name.startswith("square"), seen)
            self.assertTrue(any(n.startswith("tall") for n in seen), seen)

    def test_landscape_screen_picks_landscape_or_square_only(self):
        fixtures = self._mixed_dir()
        with h.TestProcess(seed_text=self._seed(fixtures), fixtures_dir=fixtures) as tp:
            self._wait_counts(tp, 6)
            self._ok(tp.action("simulate.monitors", {
                "count": 1, "sizes": [{"width": 1920, "height": 1080}]}))
            seen = []
            for _ in range(12):
                j = self._next(tp)
                seen.append(Path(j["action"]["result"]["path"]).name)
            for name in seen:
                self.assertFalse(name.startswith("tall"), seen)
                self.assertTrue(name.startswith("wide") or name.startswith("square"), seen)
            self.assertTrue(any(n.startswith("wide") for n in seen), seen)

    def test_portrait_screen_falls_back_when_pool_has_no_portrait(self):
        fixtures = self._wide_only_dir()
        with h.TestProcess(seed_text=self._seed(fixtures), fixtures_dir=fixtures) as tp:
            self._wait_counts(tp, 4)
            self._ok(tp.action("simulate.monitors", {
                "count": 1, "sizes": [{"width": 1080, "height": 1920}]}))
            j = self._next(tp)
            path = j["action"]["result"]["path"]
            self.assertTrue(Path(path).exists(), path)
            self.assertIs(j["action"]["result"]["applied"], True)
            st = j["state"]
            self.assertIs(st["ui"]["status"]["isError"], False, st["ui"]["status"])
            self.assertNotEqual(st["ui"]["status"]["notice"], "", st["ui"]["status"])
            self.assertIs(st["history"]["current"] is not None, True)
            # every wallpaper comes from the only pool there is
            j2 = self._next(tp)
            self.assertNotEqual(
                Path(j2["action"]["result"]["path"]).name, Path(path).name)

    def test_switch_off_keeps_random_pool_untouched(self):
        fixtures = self._mixed_dir()
        with h.TestProcess(seed_text=self._seed(fixtures, aspect=None), fixtures_dir=fixtures) as tp:
            self._wait_counts(tp, 6)
            st0 = tp.state().json
            self.assertIs(st0["config"]["aspectAware"], False)
            self._ok(tp.action("simulate.monitors", {
                "count": 1, "sizes": [{"width": 1080, "height": 1920}]}))
            seen = []
            for _ in range(6):
                j = self._next(tp)
                seen.append(Path(j["action"]["result"]["path"]).name)
            self.assertTrue(any(n.startswith("wide") for n in seen), seen)
            self.assertEqual(len(set(seen)), 6, seen)

    def test_single_fitting_image_that_is_current_does_not_block_switching(self):
        fixtures = self._wide_only_dir()
        h.make_png(fixtures / "tall1.png", 900, 1600, (200, 60, 40))
        with h.TestProcess(seed_text=self._seed(fixtures), fixtures_dir=fixtures) as tp:
            self._wait_counts(tp, 5)
            self._ok(tp.action("simulate.monitors", {
                "count": 1, "sizes": [{"width": 1080, "height": 1920}]}))
            first = self._next(tp)
            self.assertEqual(Path(first["action"]["result"]["path"]).name, "tall1.png")
            second = self._next(tp)
            self.assertEqual(second["action"]["status"], "completed", second)
            name = Path(second["action"]["result"]["path"]).name
            self.assertNotEqual(name, "tall1.png")

    def test_toggle_controls_aspect_aware_and_persists(self):
        fixtures = self._wide_only_dir()
        with h.TestProcess(seed_text=self._seed(fixtures, aspect=None), fixtures_dir=fixtures) as tp:
            self._wait_counts(tp, 4)
            st = tp.state().json
            self.assertIs(st["config"]["aspectAware"], False)
            self.assertIn("aspect_aware=0", tp.read_ini())
            self._ok(tp.action("page.show", {"page": 2}))
            j = self._ok(tp.action("ui.toggle", {"target": "general.aspectAware"}))
            self.assertIs(j["state"]["config"]["aspectAware"], True)
            self.assertIn("aspect_aware=1", tp.read_ini())
            j = self._ok(tp.action("ui.toggle", {"target": "general.aspectAware"}))
            self.assertIs(j["state"]["config"]["aspectAware"], False)
            self.assertIn("aspect_aware=0", tp.read_ini())

            # off-page toggle is refused like every other general.* switch
            self._ok(tp.action("page.show", {"page": 0}))
            r = tp.action("ui.toggle", {"target": "general.aspectAware"})
            self.assertEqual(r.status, 409, r.raw)
            self.assertEqual(r.json["error"]["code"], "not_on_visible_page", r.raw)

    def test_independent_mode_follows_each_screens_orientation(self):
        fixtures = self._mixed_dir()
        with h.TestProcess(seed_text=self._seed(fixtures), fixtures_dir=fixtures) as tp:
            self._wait_counts(tp, 6)
            self._ok(tp.action("simulate.monitors", {
                "count": 2,
                "sizes": [{"width": 1080, "height": 1920}, {"width": 1920, "height": 1080}],
            }))
            self._ok(tp.action("page.show", {"page": 3}))
            self._ok(tp.action("ui.select", {"target": "display.mode", "index": 1}))
            self._ok(tp.action("page.show", {"page": 0}))

            j = self._next(tp)
            st = j["state"]
            items = st["displays"]["items"]
            self.assertEqual(items[0]["width"], 1080)
            self.assertEqual(items[0]["height"], 1920)
            self.assertEqual(items[1]["width"], 1920)
            self.assertEqual(items[1]["height"], 1080)
            tall_path = Path(items[0]["current"]).name
            wide_path = Path(items[1]["current"]).name
            self.assertTrue(tall_path.startswith("tall") or tall_path.startswith("square"), tall_path)
            self.assertTrue(wide_path.startswith("wide") or wide_path.startswith("square"), wide_path)
            self.assertNotEqual(items[0]["current"], items[1]["current"])


if __name__ == "__main__":
    unittest.main()
