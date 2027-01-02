"""T4 semantic control actions: ui.select/toggle/click, page.show, rotation.togglePause."""
import os
import shutil
import tempfile
import unittest
from pathlib import Path

from tests import wc_test_harness as h


def startup_lnk():
    import winreg

    try:
        with winreg.OpenKey(
            winreg.HKEY_CURRENT_USER,
            r"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders",
        ) as k:
            val, _ = winreg.QueryValueEx(k, "Startup")
            return Path(os.path.expandvars(val)) / "WallpaperChanger.lnk"
    except Exception:
        return Path(os.environ.get("APPDATA", "")) / "Microsoft" / "Windows" / "Start Menu" / "Programs" / "Startup" / "WallpaperChanger.lnk"


class ActionTests(unittest.TestCase):
    def _fixture_dir(self, name="fixtures", count=2):
        tmp = Path(tempfile.mkdtemp(prefix="wc-actfix-"))
        self.addCleanup(lambda: shutil.rmtree(tmp, ignore_errors=True))
        d = tmp / name
        d.mkdir(parents=True, exist_ok=True)
        for i in range(count):
            h.make_png(d / f"p{i}.png", color=(50 + 20 * i, 90, 180))
        return d

    def _ok(self, r, status=200):
        self.assertEqual(r.status, status, r.raw)
        self.assertIs(r.json["ok"], True)
        return r.json

    def _err(self, r, status, code, field=None):
        self.assertEqual(r.status, status, r.raw)
        self.assertIs(r.json["ok"], False)
        self.assertEqual(r.json["error"]["code"], code, r.raw)
        if field is not None:
            self.assertEqual(r.json["error"].get("field"), field, r.raw)

    def test_ui_select_style_interval_order_persists_sandbox_ini(self):
        with h.TestProcess() as tp:
            r = tp.action("ui.select", {"target": "overview.style", "index": 5})
            j = self._ok(r)
            self.assertEqual(j["action"]["status"], "completed")
            self.assertEqual(j["action"]["result"], {"target": "overview.style", "index": 5})
            self.assertEqual(j["state"]["config"]["style"], "Span")
            self.assertIn("style=Span", tp.read_ini())

            j = self._ok(tp.action("ui.select", {"target": "overview.interval", "index": 7}))
            self.assertEqual(j["state"]["config"]["intervalMinutes"], 1440)
            self.assertIn("interval_minutes=1440", tp.read_ini())

            j = self._ok(tp.action("ui.select", {"target": "overview.order", "index": 2}))
            self.assertEqual(j["state"]["config"]["rotateOrder"], 2)
            self.assertIn("rotate_order=2", tp.read_ini())

            state_before = tp.state().json
            ini_before = tp.read_ini()
            for target in ("overview.style", "overview.interval", "overview.order"):
                for bad in (-1, 99):
                    with self.subTest(target=target, index=bad):
                        self._err(
                            tp.action("ui.select", {"target": target, "index": bad}),
                            422,
                            "invalid_argument",
                            "index",
                        )
            self._err(
                tp.action("ui.select", {"target": "nope", "index": 0}),
                422,
                "invalid_argument",
                "target",
            )
            self._err(tp.action("ui.select", {"index": 0}), 422, "invalid_argument", "target")
            self._err(tp.action("ui.select", {"target": "overview.style"}), 422, "invalid_argument", "index")
            self._err(
                tp.action("ui.select", {"target": "overview.style", "index": "x"}),
                422,
                "invalid_argument",
                "index",
            )
            state_after = tp.state().json
            self.assertEqual(state_after["config"], state_before["config"])
            self.assertEqual(state_after["revision"], state_before["revision"])
            self.assertEqual(tp.read_ini(), ini_before)

    def test_page_show_and_off_page_rejection(self):
        with h.TestProcess() as tp:
            self.assertEqual(tp.state().json["ui"]["page"], 0)
            self._err(
                tp.action("ui.click", {"target": "sources.allOn"}),
                409,
                "not_on_visible_page",
            )
            self._err(
                tp.action("ui.toggle", {"target": "general.autoStart"}),
                409,
                "not_on_visible_page",
            )
            j = self._ok(tp.action("page.show", {"page": 1}))
            self.assertEqual(j["state"]["ui"]["page"], 1)
            self.assertTrue(j["state"]["ui"]["pageTitles"][1])
            self.assertTrue(j["action"]["result"]["page"], 1)
            # Off-page overview control is rejected while on the sources page.
            self._err(
                tp.action("ui.select", {"target": "overview.style", "index": 1}),
                409,
                "not_on_visible_page",
            )
            for bad in (5, -1, 99):
                with self.subTest(page=bad):
                    self._err(tp.action("page.show", {"page": bad}), 422, "invalid_argument", "page")
            self._err(tp.action("page.show", {}), 422, "invalid_argument", "page")
            self._err(tp.action("page.show", {"page": "1"}), 422, "invalid_argument", "page")
            self.assertEqual(tp.state().json["ui"]["page"], 1)
            # General is always the last rail page; it never moves above the
            # feature pages as new destinations are added.
            j = self._ok(tp.action("page.show", {"page": 4}))
            self.assertEqual(j["state"]["ui"]["page"], 4)
            self.assertEqual(j["state"]["ui"]["pageTitles"][-1], "常规")
            j = self._ok(tp.action("page.show", {"page": 0}))
            self.assertEqual(j["state"]["ui"]["page"], 0)

    def test_ui_toggle_autostart_startminimized_and_disabled(self):
        lnk = startup_lnk()
        existed = lnk.exists()
        mtime = lnk.stat().st_mtime_ns if existed else None
        with h.TestProcess() as tp:
            self._ok(tp.action("page.show", {"page": 4}))

            # startMinimized is disabled while autoStart is off.
            self._err(
                tp.action("ui.toggle", {"target": "general.startMinimized"}),
                409,
                "control_disabled",
            )
            s = tp.state().json
            self.assertIs(s["config"]["autoStart"], False)
            self.assertIs(s["config"]["autoStartMinimized"], True)
            self.assertIn("auto_start=0", tp.read_ini())
            self.assertIn("autostart_minimized=1", tp.read_ini())

            j = self._ok(tp.action("ui.toggle", {"target": "general.autoStart"}))
            self.assertIs(j["state"]["config"]["autoStart"], True)
            self.assertIn("auto_start=1", tp.read_ini())
            self.assertEqual(lnk.exists(), existed)
            if existed:
                self.assertEqual(lnk.stat().st_mtime_ns, mtime)

            j = self._ok(tp.action("ui.toggle", {"target": "general.startMinimized"}))
            self.assertIs(j["state"]["config"]["autoStartMinimized"], False)
            self.assertIn("autostart_minimized=0", tp.read_ini())

            j = self._ok(tp.action("ui.toggle", {"target": "general.updateCheck"}))
            self.assertIs(j["state"]["config"]["checkUpdates"], True)
            self.assertIn("check_updates=1", tp.read_ini())
            self.assertIs(j["state"]["capabilities"]["updateNetwork"], False)

            j = self._ok(tp.action("ui.toggle", {"target": "general.autoStart"}))
            self.assertIs(j["state"]["config"]["autoStart"], False)
            self.assertIn("auto_start=0", tp.read_ini())
            self.assertEqual(lnk.exists(), existed)
            if existed:
                self.assertEqual(lnk.stat().st_mtime_ns, mtime)

            self._err(tp.action("ui.toggle", {"target": "nope"}), 422, "invalid_argument", "target")
            self._err(tp.action("ui.toggle", {}), 422, "invalid_argument", "target")

    def test_theme_and_language_select_changes_labels(self):
        with h.TestProcess() as tp:
            self._ok(tp.action("page.show", {"page": 4}))
            s0 = tp.state().json
            self.assertEqual(s0["config"]["theme"], "light")
            self.assertEqual(s0["config"]["language"], "zh")
            zh_titles = s0["ui"]["pageTitles"]
            zh_labels = s0["ui"]["labels"]

            j = self._ok(tp.action("ui.select", {"target": "general.theme", "index": 1}))
            self.assertEqual(j["state"]["config"]["theme"], "dark")
            self.assertIn("theme=dark", tp.read_ini())
            self._err(
                tp.action("ui.select", {"target": "general.theme", "index": 2}),
                422,
                "invalid_argument",
                "index",
            )
            self.assertEqual(tp.state().json["config"]["theme"], "dark")

            j = self._ok(tp.action("ui.select", {"target": "general.language", "index": 1}))
            self.assertEqual(j["state"]["config"]["language"], "en")
            self.assertIn("language=en", tp.read_ini())
            en_titles = j["state"]["ui"]["pageTitles"]
            en_labels = j["state"]["ui"]["labels"]
            self.assertNotEqual(en_titles, zh_titles)
            self.assertNotEqual(en_labels, zh_labels)

            j = self._ok(tp.action("ui.select", {"target": "general.language", "index": 2}))
            self.assertEqual(j["state"]["config"]["language"], "ja")
            self.assertIn("language=ja", tp.read_ini())
            ja_titles = j["state"]["ui"]["pageTitles"]
            ja_labels = j["state"]["ui"]["labels"]
            self.assertNotEqual(ja_titles, en_titles)
            self.assertNotEqual(ja_labels, en_labels)

            self._err(
                tp.action("ui.select", {"target": "general.language", "index": 3}),
                422,
                "invalid_argument",
                "index",
            )
            self._err(
                tp.action("ui.select", {"target": "general.language", "index": -1}),
                422,
                "invalid_argument",
                "index",
            )
            self.assertEqual(tp.state().json["config"]["language"], "ja")

    def test_rotation_pause_toggles_timer_and_persists(self):
        fixtures = self._fixture_dir("pause", count=2)
        seed = h.baseline_seed(["folder=" + str(fixtures), "rotation_paused=0"])
        with h.TestProcess(seed_text=seed, fixtures_dir=fixtures) as tp:
            s0 = tp.state().json
            self.assertIs(s0["rotation"]["timerEnabled"], True)
            self.assertIs(s0["rotation"]["railRotating"], True)
            self.assertIsNotNone(s0["rotation"]["nextSwitchAt"])
            self.assertIs(s0["config"]["rotationPaused"], False)
            pause_before = s0["ui"]["labels"]["pauseMenu"]

            j = self._ok(tp.action("rotation.togglePause", {}))
            self.assertIs(j["state"]["config"]["rotationPaused"], True)
            self.assertIs(j["state"]["rotation"]["timerEnabled"], False)
            self.assertIs(j["state"]["rotation"]["railRotating"], False)
            self.assertIsNone(j["state"]["rotation"]["nextSwitchAt"])
            self.assertNotEqual(j["state"]["ui"]["labels"]["pauseMenu"], pause_before)
            self.assertIn("rotation_paused=1", tp.read_ini())

            j = self._ok(tp.action("rotation.togglePause", {}))
            self.assertIs(j["state"]["config"]["rotationPaused"], False)
            self.assertIs(j["state"]["rotation"]["timerEnabled"], True)
            self.assertIs(j["state"]["rotation"]["railRotating"], True)
            self.assertIsNotNone(j["state"]["rotation"]["nextSwitchAt"])
            self.assertEqual(j["state"]["ui"]["labels"]["pauseMenu"], pause_before)
            self.assertIn("rotation_paused=0", tp.read_ini())

    def test_ui_click_buttons_and_unknown_action(self):
        root = Path(tempfile.mkdtemp(prefix="wc-actroot-"))
        self.addCleanup(lambda: shutil.rmtree(root, ignore_errors=True))
        a = root / "srcA"
        b = root / "srcB"
        for d in (a, b):
            d.mkdir(parents=True)
            for i in range(2):
                h.make_png(d / f"p{i}.png", color=(60 + i * 30, 110, 190))
        seed = h.baseline_seed(
            ["folder=" + str(a), "folder=" + str(b), "rotation_paused=1"]
        )
        with h.TestProcess(seed_text=seed, fixtures_dir=root) as tp:
            self._ok(tp.action("page.show", {"page": 1}))

            # Disallow controls that would open native dialogs / explorer / network.
            for target in (
                "sources.add",
                "sources.manualPick",
                "general.openConfigFolder",
                "general.updateCheckButton",
                "general.updatePrimary",
                "general.updateLink",
                "not.a.control",
            ):
                with self.subTest(target=target):
                    self._err(
                        tp.action("ui.click", {"target": target}),
                        422,
                        "invalid_argument",
                        "target",
                    )
            self._err(tp.action("ui.click", {}), 422, "invalid_argument", "target")

            j = self._ok(tp.action("ui.click", {"target": "sources.allOff"}))
            self.assertEqual(j["action"]["result"], {"target": "sources.allOff"})
            self.assertTrue(all(not s["enabled"] for s in j["state"]["sources"]))
            self.assertEqual(len(j["state"]["sources"]), 2)
            ini = tp.read_ini()
            self.assertIn("disabled=" + str(a), ini)
            self.assertIn("disabled=" + str(b), ini)

            j = self._ok(tp.action("ui.click", {"target": "sources.allOn"}))
            self.assertTrue(all(s["enabled"] for s in j["state"]["sources"]))
            self.assertFalse(
                any(line.startswith("disabled=") for line in tp.read_ini().splitlines()),
                "allOn should clear disabled= entries",
            )

            j = self._ok(tp.action("ui.click", {"target": "sources.recount"}))
            r = h.poll_state(
                tp,
                lambda st: len(st["sources"]) == 2
                and all(not s["pending"] and s["count"] == 2 for s in st["sources"]),
                timeout=10,
            )
            self.assertEqual(r.status, 200)
            self.assertTrue(all(s["count"] == 2 for s in r.json["sources"]))

            # Action records are addressable and expire as unknown ids.
            aid = j["action"]["id"]
            self.assertRegex(aid, r"^act-\d{6}$")
            r = tp.action_status(aid)
            self.assertEqual(r.status, 200, r.raw)
            self.assertEqual(r.json["action"]["id"], aid)
            self.assertEqual(r.json["action"]["name"], "ui.click")
            self.assertEqual(r.json["action"]["status"], "completed")
            self.assertIn("state", r.json)

            self._err(tp.action("nope", {}), 404, "unknown_action")
            self._err(tp.action_status("act-999999"), 404, "unknown_action_id")
            self._err(tp.request("GET", "/v1/actions"), 405, "method_not_allowed")
            self._err(tp.request("POST", "/v1/actions/act-000001", body={}), 405, "method_not_allowed")


if __name__ == "__main__":
    unittest.main()
