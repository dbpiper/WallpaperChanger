"""Phase 4: per-display wallpaper-source bindings (display_sources=)."""
import shutil
import tempfile
import unittest
from pathlib import Path
from urllib.parse import quote

from tests import wc_test_harness as h


def h_quote(text):
    return quote(text, safe="")


class DisplaySourcesTests(unittest.TestCase):
    def _fixture_root(self):
        tmp = Path(tempfile.mkdtemp(prefix="wc-dispsrc-"))
        self.addCleanup(lambda: shutil.rmtree(tmp, ignore_errors=True))
        return tmp

    def _two_sources(self):
        root = self._fixture_root()
        a = root / "src a"
        b = root / "src b"
        h.make_png(a / "a1.png", 400, 300, (200, 40, 40))
        h.make_png(a / "a2.png", 400, 300, (210, 60, 60))
        h.make_png(b / "b1.png", 400, 300, (40, 40, 200))
        h.make_png(b / "b2.png", 400, 300, (60, 60, 210))
        return root, a, b

    def _seed(self, lines):
        return h.baseline_seed(lines)

    def _ok(self, r, status=200):
        self.assertEqual(r.status, status, r.raw)
        self.assertIs(r.json["ok"], True)
        return r.json

    def _err(self, r, status, code):
        self.assertEqual(r.status, status, r.raw)
        self.assertEqual(r.json["error"]["code"], code, r.raw)

    def _wait_sources(self, tp, count):
        r = h.poll_state(
            tp,
            lambda j: len(j["sources"]) == count
            and all(s["pending"] is False for s in j["sources"]),
            timeout=10,
        )
        self.assertEqual(r.status, 200)

    def _next(self, tp):
        j = self._ok(tp.action("ui.click", {"target": "overview.next"}, wait_ms=5000))
        self.assertEqual(j["action"]["status"], "completed", j)
        self.assertIsNone(j["action"]["error"], j)
        return j

    def test_two_displays_bound_to_different_sources_pick_only_their_own(self):
        root, a, b = self._two_sources()
        seed = self._seed([
            "folder=" + str(a),
            "folder=" + str(b),
            "rotation_paused=1",
            "style=Fill",
            "rotate_order=0",
            "display_mode=1",
            "display_update=0",
        ])
        with h.TestProcess(seed_text=seed, fixtures_dir=root) as tp:
            self._wait_sources(tp, 2)
            self._ok(tp.action("simulate.monitors", {"count": 2}))
            self._ok(tp.action("display.setSources", {
                "monitor": "mock-display-1", "paths": [str(a)]}))
            j = self._ok(tp.action("display.setSources", {
                "monitor": "mock-display-2", "paths": [str(b)]}))
            items = j["state"]["displays"]["items"]
            self.assertEqual(items[0]["sources"], [str(a)])
            self.assertEqual(items[1]["sources"], [str(b)])
            self.assertIs(items[0]["bindEnabled"], True)
            self.assertEqual(items[0]["bindText"], "壁纸源：1 个源")
            ini = tp.read_ini()
            self.assertIn("display_sources=", ini)
            self.assertEqual(ini.count("display_sources="), 2)

            for _ in range(4):
                st = self._next(tp)["state"]
                items = st["displays"]["items"]
                name0 = Path(items[0]["current"]).name
                name1 = Path(items[1]["current"]).name
                self.assertTrue(name0.startswith("a"), name0)
                self.assertTrue(name1.startswith("b"), name1)

    def test_unbound_display_follows_the_global_pool(self):
        root, a, b = self._two_sources()
        seed = self._seed([
            "folder=" + str(a),
            "folder=" + str(b),
            "rotation_paused=1",
            "style=Fill",
            "rotate_order=0",
            "display_mode=1",
            "display_update=0",
        ])
        with h.TestProcess(seed_text=seed, fixtures_dir=root) as tp:
            self._wait_sources(tp, 2)
            self._ok(tp.action("simulate.monitors", {"count": 2}))
            j = self._ok(tp.action("display.setSources", {
                "monitor": "mock-display-1", "paths": [str(b)]}))
            items = j["state"]["displays"]["items"]
            self.assertEqual(items[0]["sources"], [str(b)])
            self.assertEqual(items[1]["sources"], [])
            self.assertEqual(items[1]["bindText"], "壁纸源：全部源")

            seen0 = set()
            seen1 = set()
            for _ in range(6):
                items = self._next(tp)["state"]["displays"]["items"]
                seen0.add(Path(items[0]["current"]).name[0])
                seen1.add(Path(items[1]["current"]).name[0])
            self.assertEqual(seen0, {"b"})
            # The unbound display still draws from the whole enabled pool, so
            # the source the other display is bound to shows up on it too.
            self.assertIn("a", seen1)

    def test_shared_mode_ignores_bindings_and_disables_the_button(self):
        root, a, b = self._two_sources()
        seed = self._seed([
            "folder=" + str(a),
            "folder=" + str(b),
            "rotation_paused=1",
            "style=Fill",
            "rotate_order=0",
            "display_mode=0",
        ])
        with h.TestProcess(seed_text=seed, fixtures_dir=root) as tp:
            self._wait_sources(tp, 2)
            self._ok(tp.action("simulate.monitors", {"count": 2}))
            j = self._ok(tp.action("display.setSources", {
                "monitor": "mock-display-1", "paths": [str(a)]}))
            j = self._ok(tp.action("display.setSources", {
                "monitor": "mock-display-2", "paths": [str(b)]}))
            items = j["state"]["displays"]["items"]
            self.assertIs(items[0]["bindEnabled"], False)
            self.assertIs(items[1]["bindEnabled"], False)

            seen = set()
            for _ in range(4):
                st = self._next(tp)["state"]
                seen.add(Path(st["apply"]["last"]["path"]).name[0])
            self.assertEqual(seen, {"a", "b"})

    def test_seed_ini_parsing_roundtrip_and_tolerance(self):
        root, a, b = self._two_sources()
        seed = self._seed([
            "folder=" + str(a),
            "folder=" + str(b),
            "rotation_paused=1",
            "style=Fill",
            "display_mode=1",
            "display_update=0",
            "display_sources=mock-display-1|" + h_quote(str(a)),
            "display_sources=no-bar-here",
            "display_sources=|only-path",
            "display_sources=mock-display-2|",
            "display_sources=",
            "display_sources=mock-display-1|" + h_quote(str(b)),
        ])
        with h.TestProcess(seed_text=seed, fixtures_dir=root) as tp:
            self._wait_sources(tp, 2)
            self._ok(tp.action("simulate.monitors", {"count": 2}))
            items = tp.state().json["displays"]["items"]
            self.assertEqual(sorted(items[0]["sources"]), sorted([str(a), str(b)]))
            self.assertEqual(items[1]["sources"], [])
            self.assertEqual(items[0]["bindText"], "壁纸源：2 个源")

            # A save rewrites only the parsed bindings; junk lines are gone.
            self._ok(tp.action("display.setSources", {
                "monitor": "mock-display-2", "paths": [str(b)]}))
            lines = [ln for ln in tp.read_ini().splitlines()
                     if ln.startswith("display_sources=")]
            self.assertEqual(len(lines), 3, lines)
            self.assertFalse(any("no-bar-here" in ln for ln in lines), lines)

    def test_hotplug_keeps_bindings_and_unknown_ids_are_ignored(self):
        root, a, b = self._two_sources()
        seed = self._seed([
            "folder=" + str(a),
            "folder=" + str(b),
            "rotation_paused=1",
            "style=Fill",
            "rotate_order=0",
            "display_mode=1",
            "display_update=0",
            "display_sources=ghost-monitor-9|" + h_quote(str(a)),
        ])
        with h.TestProcess(seed_text=seed, fixtures_dir=root) as tp:
            self._wait_sources(tp, 2)
            self._ok(tp.action("simulate.monitors", {"count": 2}))
            self._ok(tp.action("display.setSources", {
                "monitor": "mock-display-1", "paths": [str(a)]}))
            self._ok(tp.action("display.setSources", {
                "monitor": "mock-display-2", "paths": [str(b)]}))

            j = self._ok(tp.action("simulate.monitors", {"count": 1}))
            self.assertEqual(j["state"]["displays"]["count"], 1)
            items = j["state"]["displays"]["items"]
            self.assertEqual(items[0]["sources"], [str(a)])

            j = self._ok(tp.action("simulate.monitors", {"count": 2}))
            items = j["state"]["displays"]["items"]
            self.assertEqual(items[0]["sources"], [str(a)])
            self.assertEqual(items[1]["sources"], [str(b)])
            st = self._next(tp)["state"]
            items = st["displays"]["items"]
            self.assertTrue(Path(items[0]["current"]).name.startswith("a"))
            self.assertTrue(Path(items[1]["current"]).name.startswith("b"))

    def test_a_bound_source_includes_its_whole_subtree(self):
        root = self._fixture_root()
        a = root / "src a"
        sub = a / "inner"
        h.make_png(a / "a1.png", 400, 300, (200, 40, 40))
        h.make_png(sub / "s1.png", 400, 300, (120, 40, 160))
        seed = self._seed([
            "folder=" + str(a),
            "rotation_paused=1",
            "style=Fill",
            "rotate_order=0",
            "display_mode=1",
            "display_update=0",
        ])
        with h.TestProcess(seed_text=seed, fixtures_dir=root) as tp:
            self._wait_sources(tp, 1)
            self._ok(tp.action("simulate.monitors", {"count": 2}))
            self._ok(tp.action("display.setSources", {
                "monitor": "mock-display-1", "paths": [str(a)]}))
            self._ok(tp.action("display.setSources", {
                "monitor": "mock-display-2", "paths": [str(a)]}))
            seen = set()
            for _ in range(4):
                items = self._next(tp)["state"]["displays"]["items"]
                for it in items:
                    seen.add(Path(it["current"]).name)
            self.assertIn("a1.png", seen)
            self.assertIn("s1.png", seen)

    def test_overlapping_parent_and_child_sources_appear_on_both_displays(self):
        root = self._fixture_root()
        a = root / "src a"
        sub = a / "inner"
        h.make_png(a / "a1.png", 400, 300, (200, 40, 40))
        h.make_png(sub / "s1.png", 400, 300, (120, 40, 160))
        h.make_png(sub / "s2.png", 400, 300, (130, 50, 170))
        seed = self._seed([
            "folder=" + str(a),
            "folder=" + str(sub),
            "rotation_paused=1",
            "style=Fill",
            "rotate_order=0",
            "display_mode=1",
            "display_update=0",
        ])
        with h.TestProcess(seed_text=seed, fixtures_dir=root) as tp:
            self._wait_sources(tp, 2)
            self._ok(tp.action("simulate.monitors", {"count": 2}))
            self._ok(tp.action("display.setSources", {
                "monitor": "mock-display-1", "paths": [str(a)]}))
            self._ok(tp.action("display.setSources", {
                "monitor": "mock-display-2", "paths": [str(sub)]}))
            seen0 = set()
            seen1 = set()
            for _ in range(6):
                items = self._next(tp)["state"]["displays"]["items"]
                seen0.add(Path(items[0]["current"]).name)
                seen1.add(Path(items[1]["current"]).name)
            self.assertIn("a1.png", seen0)
            self.assertTrue(seen0 & {"s1.png", "s2.png"}, seen0)
            self.assertEqual(seen1, {"s1.png", "s2.png"})

    def test_cloud_source_can_be_bound_per_display(self):
        root = self._fixture_root()
        local = root / "local"
        h.make_png(local / "l1.png", 400, 300, (200, 40, 40))
        h.make_png(local / "l2.png", 400, 300, (210, 60, 60))
        cloud_dir = root / "cloud"
        colors = [(20, 80, 200), (40, 160, 60), (220, 180, 30)]
        items = []
        for i, color in enumerate(colors, 1):
            p = h.make_png(cloud_dir / f"c{i}.png", 1920, 1080, color)
            items.append({
                "id": f"c{i}",
                "title": f"Cloud {i}",
                "author": "Tester",
                "licenseName": "CC0",
                "path": str(p),
                "width": 1920,
                "height": 1080,
                "published": f"2026-01-{i:02d}T00:00:00Z",
            })
        seed = self._seed([
            "folder=" + str(local),
            "rotation_paused=1",
            "style=Fill",
            "rotate_order=0",
            "display_mode=1",
            "display_update=0",
        ])
        with h.TestProcess(seed_text=seed, fixtures_dir=root) as tp:
            self._wait_sources(tp, 1)
            self._ok(tp.action("simulate.cloud", {"kind": "commons", "items": items}))
            sub = self._ok(tp.action("cloud.subscribe", {"kind": "commons"}))
            sid = sub["action"]["result"]["id"]
            token = "cloud:" + sid
            st = h.poll_state(
                tp,
                lambda j: j["cloud"]["sources"]
                and j["cloud"]["sources"][0]["id"] == sid
                and j["cloud"]["sources"][0]["freshCount"] >= 2,
                timeout=25,
            )
            self.assertEqual(st.status, 200, st.raw)
            self._ok(tp.action("simulate.monitors", {"count": 2}))
            j = self._ok(tp.action("display.setSources", {
                "monitor": "mock-display-1", "paths": [token]}))
            rows = j["state"]["displays"]["items"]
            self.assertEqual(rows[0]["sources"], [token])
            self.assertEqual(rows[0]["bindText"], "壁纸源：1 个源")
            self._ok(tp.action("display.setSources", {
                "monitor": "mock-display-2", "paths": [str(local)]}))
            ini = tp.read_ini()
            self.assertIn("display_sources=mock-display-1|" + h_quote(token), ini)

            for _ in range(2):
                rows = self._next(tp)["state"]["displays"]["items"]
                p0 = str(rows[0]["current"] or "")
                p1 = str(rows[1]["current"] or "")
                self.assertIn("cloud-cache", p0, rows)
                self.assertTrue(Path(p1).name.startswith("l"), rows)

            self._ok(tp.action("cloud.setEnabled", {"id": sid, "enabled": False}))
            self._err(tp.action("display.setSources", {
                "monitor": "mock-display-2", "paths": [token]}), 422, "unknown_source")

    def test_set_sources_rejects_unknown_monitor_and_source(self):
        root, a, b = self._two_sources()
        seed = self._seed([
            "folder=" + str(a),
            "rotation_paused=1",
            "style=Fill",
            "display_mode=1",
        ])
        with h.TestProcess(seed_text=seed, fixtures_dir=root) as tp:
            self._wait_sources(tp, 1)
            self._ok(tp.action("simulate.monitors", {"count": 2}))
            self._err(tp.action("display.setSources", {
                "monitor": "nope", "paths": [str(a)]}), 422, "invalid_argument")
            self._err(tp.action("display.setSources", {
                "monitor": "mock-display-1", "paths": [str(b)]}), 422, "unknown_source")
            # clearing works and drops the lines
            self._ok(tp.action("display.setSources", {
                "monitor": "mock-display-1", "paths": []}))
            self.assertEqual(tp.state().json["displays"]["items"][0]["sources"], [])
            self.assertNotIn("display_sources=", tp.read_ini())


if __name__ == "__main__":
    unittest.main()