"""T6 domain actions: sources, manual.set, hotkey.set, path constraints and seed escape rejection."""
import ctypes
import os
import shutil
import subprocess
import tempfile
import unittest
from pathlib import Path

from tests import wc_test_harness as h


def probe_hotkey(vk):
    user32 = ctypes.WinDLL("user32", use_last_error=True)
    ok = bool(user32.RegisterHotKey(None, 0x7A22, 0x0002, vk))
    if ok:
        user32.UnregisterHotKey(None, 0x7A22)
        return True, 0
    return False, ctypes.get_last_error()


class DomainTests(unittest.TestCase):
    def _root(self):
        tmp = Path(tempfile.mkdtemp(prefix="wc-domain-"))
        self.addCleanup(lambda: shutil.rmtree(tmp, ignore_errors=True))
        return tmp

    def _ok(self, r, status=200):
        self.assertEqual(r.status, status, r.raw)
        self.assertIs(r.json["ok"], True)
        return r.json

    def _err(self, r, status, code=None, field=None, allowed_codes=None):
        self.assertEqual(r.status, status, r.raw)
        self.assertIs(r.json["ok"], False)
        ec = r.json["error"]["code"]
        if code is not None:
            self.assertEqual(ec, code, r.raw)
        if allowed_codes is not None:
            self.assertIn(ec, allowed_codes, r.raw)
        if field is not None:
            self.assertEqual(r.json["error"].get("field"), field, r.raw)

    def test_sources_add_toggle_remove_recount_roundtrip(self):
        root = self._root()
        a = root / "srcA"
        b = root / "源 B #2"
        for d, n in ((a, 2), (b, 2)):
            d.mkdir(parents=True)
            for i in range(n):
                h.make_png(d / f"p{i}.png", color=(80 + i * 40, 120, 210))
        seed = h.baseline_seed(["folder=" + str(a), "rotation_paused=1"])
        with h.TestProcess(seed_text=seed, fixtures_dir=root) as tp:
            self._ok(tp.action("page.show", {"page": 1}))

            self._ok(tp.action("ui.click", {"target": "sources.recount"}))
            r = h.poll_state(
                tp,
                lambda j: len(j["sources"]) == 1
                and j["sources"][0]["pending"] is False
                and j["sources"][0]["count"] == 2,
                timeout=10,
            )
            self.assertEqual(r.status, 200)

            j = self._ok(tp.action("sources.add", {"path": str(b)}))
            self.assertEqual(Path(j["action"]["result"]["path"]).resolve(), b.resolve())
            self.assertEqual(len(j["state"]["sources"]), 2)
            r = h.poll_state(
                tp,
                lambda st: len(st["sources"]) == 2
                and all(not s["pending"] and s["count"] == 2 for s in st["sources"]),
                timeout=10,
            )
            self.assertEqual(r.status, 200, r.raw)
            ini = tp.read_ini()
            folder_lines = [ln[len("folder="):] for ln in ini.splitlines() if ln.startswith("folder=")]
            self.assertEqual([Path(x).resolve() for x in folder_lines], [a.resolve(), b.resolve()])

            # duplicate source -> 409 duplicate_source
            self._err(tp.action("sources.add", {"path": str(b)}), 409, "duplicate_source")

            # disable A; B remains enabled and is the only source next can pick from.
            j = self._ok(tp.action("sources.setEnabled", {"path": str(a), "enabled": False}))
            by_path = {Path(s["path"]).resolve(): s for s in j["state"]["sources"]}
            self.assertIs(by_path[a.resolve()]["enabled"], False)
            self.assertIs(by_path[b.resolve()]["enabled"], True)
            disabled_lines = [ln[len("disabled="):] for ln in tp.read_ini().splitlines() if ln.startswith("disabled=")]
            self.assertEqual([Path(x).resolve() for x in disabled_lines], [a.resolve()])
            self._ok(tp.action("page.show", {"page": 0}))
            for _ in range(2):
                r = self._ok(tp.action("ui.click", {"target": "overview.next"}, wait_ms=5000))
                self.assertEqual(r["action"]["status"], "completed")
                picked = Path(r["action"]["result"]["path"]).resolve()
                self.assertTrue(str(picked).startswith(str(b.resolve())), picked)

            # re-enable A
            j = self._ok(tp.action("sources.setEnabled", {"path": str(a), "enabled": True}))
            self.assertTrue(all(s["enabled"] for s in j["state"]["sources"]))
            self.assertFalse(any(ln.startswith("disabled=") for ln in tp.read_ini().splitlines()))

            # remove B
            j = self._ok(tp.action("sources.remove", {"path": str(b)}))
            self.assertEqual(len(j["state"]["sources"]), 1)
            self.assertEqual(Path(j["state"]["sources"][0]["path"]).resolve(), a.resolve())
            folder_lines = [Path(ln[len("folder="):]).resolve() for ln in tp.read_ini().splitlines() if ln.startswith("folder=")]
            self.assertEqual(folder_lines, [a.resolve()])

            # setAll false / true
            j = self._ok(tp.action("sources.setAll", {"enabled": False}))
            self.assertTrue(all(not s["enabled"] for s in j["state"]["sources"]))
            self.assertTrue(any(ln.startswith("disabled=" + str(a)) or ln.startswith("disabled=") for ln in tp.read_ini().splitlines()))
            j = self._ok(tp.action("sources.setAll", {"enabled": True}))
            self.assertTrue(all(s["enabled"] for s in j["state"]["sources"]))
            self.assertFalse(any(ln.startswith("disabled=") for ln in tp.read_ini().splitlines()))

            # missing source -> 422 source_not_found
            self._err(
                tp.action("sources.setEnabled", {"path": str(root / "ghost"), "enabled": False}),
                422,
                "source_not_found",
            )
            self._err(tp.action("sources.remove", {"path": str(root / "ghost")}), 422, "source_not_found")
            self._err(tp.action("sources.setEnabled", {"path": str(a)}), 422, "invalid_argument", "enabled")
            self._err(tp.action("sources.setAll", {"enabled": "no"}), 422, "invalid_argument", "enabled")
            self._err(tp.action("sources.add", {}), 422, "invalid_argument", "path")

    def test_sources_and_manual_reject_outside_roots_and_reparse(self):
        root = self._root()
        fixtures = root / "fixtures"
        outside = root / "outside"
        fixtures.mkdir()
        outside.mkdir()
        good = fixtures / "good.png"
        h.make_png(good)
        outside_png = outside / "o.png"
        h.make_png(outside_png)
        fake = fixtures / "fake.png"
        fake.write_text("not an image at all, just text", encoding="utf-8")
        (fixtures / "plain.txt").write_text("hello", encoding="utf-8")
        (fixtures / "afile").write_bytes(b"x")

        junction = fixtures / "junc"
        made_junction = False
        try:
            cp = subprocess.run(
                ["cmd", "/c", "mklink", "/J", str(junction), str(outside)],
                capture_output=True,
                timeout=10,
                creationflags=h.CREATE_NO_WINDOW,
            )
            made_junction = cp.returncode == 0 and junction.exists()
        except Exception:
            made_junction = False

        def cleanup_junction():
            if made_junction:
                try:
                    os.rmdir(junction)
                except Exception:
                    pass

        self.addCleanup(cleanup_junction)

        empty_sandbox = root / "sandboxes"
        empty_sandbox.mkdir()
        with h.TestProcess(fixtures_dir=fixtures, sandbox_root=empty_sandbox) as tp:
            # ---- sources.add rejections
            self._err(tp.action("sources.add", {"path": str(outside)}), 422, "path_not_allowed", "path")
            self._err(
                tp.action("sources.add", {"path": str(fixtures / ".." / "outside")}),
                422,
                "path_not_allowed",
                "path",
            )
            self._err(
                tp.action("sources.add", {"path": r"\\server\share\wallpapers"}),
                422,
                "path_not_allowed",
                "path",
            )
            self._err(
                tp.action("sources.add", {"path": str(fixtures / "missing")}),
                422,
                allowed_codes=("invalid_argument", "path_not_allowed"),
                field="path",
            )
            self._err(
                tp.action("sources.add", {"path": str(good)}),
                422,
                allowed_codes=("invalid_argument", "path_not_allowed"),
                field="path",
            )
            self._err(
                tp.action("sources.add", {"path": str(fixtures / "afile") + ":evil"}),
                422,
                "path_not_allowed",
                "path",
            )
            self._err(
                tp.action("sources.add", {"path": str(fixtures) + "\\trail "}),
                422,
                "path_not_allowed",
                "path",
            )
            if made_junction:
                self._err(
                    tp.action("sources.add", {"path": str(junction)}),
                    422,
                    "path_not_allowed",
                    "path",
                )

            # ---- manual.set rejections
            self._err(tp.action("manual.set", {"paths": [str(outside_png)]}), 422, "path_not_allowed", "paths")
            self._err(
                tp.action("manual.set", {"paths": [str(fixtures / ".." / "outside" / "o.png")]}),
                422,
                "path_not_allowed",
                "paths",
            )
            self._err(
                tp.action("manual.set", {"paths": [str(fixtures / "missing.png")]}),
                422,
                allowed_codes=("invalid_argument", "path_not_allowed"),
                field="paths",
            )
            self._err(tp.action("manual.set", {"paths": [str(fake)]}), 422, "invalid_argument", "paths")
            self._err(tp.action("manual.set", {"paths": [str(fixtures / "plain.txt")]}), 422, "invalid_argument", "paths")
            self._err(tp.action("manual.set", {"paths": "nope"}), 422, "invalid_argument", "paths")
            self._err(tp.action("manual.set", {"paths": [123]}), 422, "invalid_argument", "paths")
            self._err(tp.action("manual.set", {}), 422, "invalid_argument", "paths")

            s = tp.state().json
            self.assertEqual(s["sources"], [])
            self.assertEqual(s["manual"], {"enabled": False, "count": 0})
            self.assertEqual(s["config"]["manualPicked"], [])

    def test_manual_set_limits_pool_and_clear_restores(self):
        root = self._root()
        fixtures = root / "fixtures"
        fixtures.mkdir()
        files = []
        for i in range(3):
            p = fixtures / f"m{i}.png"
            h.make_png(p, color=(20 * i + 30, 140, 220))
            files.append(p)
        seed = h.baseline_seed(["folder=" + str(fixtures), "rotation_paused=1"])
        with h.TestProcess(seed_text=seed, fixtures_dir=fixtures) as tp:
            r = h.poll_state(
                tp,
                lambda j: len(j["sources"]) == 1 and j["sources"][0]["pending"] is False and j["sources"][0]["count"] == 3,
                timeout=10,
            )
            self.assertEqual(r.status, 200)
            badge_before = tp.state().json["ui"]["labels"]["manualBadge"]
            chosen = [files[0], files[1]]
            # duplicates and blank items are ignored
            j = self._ok(
                tp.action(
                    "manual.set",
                    {"paths": [str(chosen[0]), "", "   ", str(chosen[1]), str(chosen[0])]},
                )
            )
            self.assertEqual(j["state"]["manual"], {"enabled": True, "count": 2})
            self.assertEqual(
                [Path(x).resolve() for x in j["state"]["config"]["manualPicked"]],
                [chosen[0].resolve(), chosen[1].resolve()],
            )
            self.assertNotEqual(j["state"]["ui"]["labels"]["manualBadge"], badge_before)
            picked_lines = [ln for ln in tp.read_ini().splitlines() if ln.startswith("picked=")]
            self.assertEqual(len(picked_lines), 2, picked_lines)
            self.assertEqual(
                [Path(ln.split("=", 1)[1]).resolve() for ln in picked_lines],
                [chosen[0].resolve(), chosen[1].resolve()],
            )

            chosen_resolved = {p.resolve() for p in chosen}
            for i in range(3):
                with self.subTest(next=i):
                    r = self._ok(tp.action("ui.click", {"target": "overview.next"}, wait_ms=5000))
                    self.assertEqual(r["action"]["status"], "completed")
                    self.assertIn(Path(r["action"]["result"]["path"]).resolve(), chosen_resolved)
            self.assertEqual(tp.state().json["apply"]["attempts"], 3)

            j = self._ok(tp.action("manual.set", {"paths": []}))
            self.assertEqual(j["state"]["manual"], {"enabled": False, "count": 0})
            self.assertEqual(j["state"]["ui"]["labels"]["manualBadge"], badge_before)
            self.assertFalse(any(ln.startswith("picked=") for ln in tp.read_ini().splitlines()))

            r = self._ok(tp.action("ui.click", {"target": "overview.next"}, wait_ms=5000))
            self.assertEqual(r["action"]["status"], "completed")
            self.assertEqual(tp.state().json["apply"]["attempts"], 4)

    def test_hotkey_set_validation_and_no_global_registration(self):
        with h.TestProcess() as tp:
            j = self._ok(tp.action("hotkey.set", {"next": 5, "prev": 8}))
            self.assertEqual(j["action"]["result"], {"next": 5, "prev": 8})
            self.assertEqual(j["state"]["config"]["hotkey"], 5)
            self.assertEqual(j["state"]["config"]["hotkeyPrev"], 8)
            ini = tp.read_ini()
            self.assertIn("hotkey=5", ini)
            self.assertIn("hotkey_prev=8", ini)
            ok, err = probe_hotkey(ord("5"))
            self.assertTrue(ok or err == 1409, f"test mode must not register Ctrl+5 globally: {ok} {err}")
            ok8, err8 = probe_hotkey(ord("8"))
            self.assertTrue(ok8 or err8 == 1409, f"test mode must not register Ctrl+8 globally: {ok8} {err8}")
            self.assertNotIn("registered", str(tp.state().json.get("config", {})).lower())

            # conflicting pair rejected and rolled back
            r = tp.action("hotkey.set", {"next": 7, "prev": 7})
            self._err(r, 422, "hotkey_rejected")
            s = tp.state().json
            self.assertEqual(s["config"]["hotkey"], 5)
            self.assertEqual(s["config"]["hotkeyPrev"], 8)
            ini = tp.read_ini()
            self.assertIn("hotkey=5", ini)
            self.assertIn("hotkey_prev=8", ini)

            # both off accepted
            j = self._ok(tp.action("hotkey.set", {"next": -1, "prev": -1}))
            self.assertEqual(j["state"]["config"]["hotkey"], -1)
            self.assertEqual(j["state"]["config"]["hotkeyPrev"], -1)
            ini = tp.read_ini()
            self.assertIn("hotkey=-1", ini)
            self.assertIn("hotkey_prev=-1", ini)

            # out of range / wrong type
            for args, field in [
                ({"next": 10, "prev": 0}, "next"),
                ({"next": 0, "prev": -2}, "prev"),
                ({"next": "5", "prev": 0}, "next"),
                ({"next": 0, "prev": 1.5}, "prev"),
                ({"next": 0}, "prev"),
                ({"prev": 0}, "next"),
            ]:
                with self.subTest(args=args):
                    r = tp.action("hotkey.set", args)
                    self.assertEqual(r.status, 422, r.raw)
                    self.assertEqual(r.json["error"]["code"], "invalid_argument", r.raw)
                    self.assertEqual(r.json["error"].get("field"), field)
            s = tp.state().json
            self.assertEqual(s["config"]["hotkey"], -1)
            self.assertEqual(s["config"]["hotkeyPrev"], -1)

    def test_seed_ini_with_path_outside_allowed_roots_exits_3(self):
        root = self._root()
        fixtures = root / "fixtures"
        outside = root / "outside"
        fixtures.mkdir()
        outside.mkdir()
        sandbox_root = root / "sandboxes"
        sandbox_root.mkdir()
        cases = [
            ("windows", "folder=C:\\Windows\r\n"),
            ("outside", "folder=" + str(outside) + "\r\n"),
            ("escape", "folder=" + str(fixtures) + "\\..\\outside\r\n"),
            ("picked", "picked=" + str(outside / "x.png") + "\r\n"),
            ("disabled", "folder=" + str(fixtures) + "\r\ndisabled=" + str(outside) + "\r\n"),
        ]
        for name, text in cases:
            with self.subTest(case=name):
                seed = root / f"seed-{name}.ini"
                seed.write_text(text, encoding="utf-8")
                tp = h.TestProcess(
                    seed_path=seed,
                    fixtures_dir=fixtures,
                    sandbox_root=sandbox_root,
                    expect_ready=False,
                )
                try:
                    code = tp.wait_exit(timeout=5)
                    self.assertEqual(code, 3, f"seed={text!r}")
                    self.assertFalse(tp.ready_file.exists())
                    self.assertEqual(list(sandbox_root.iterdir()), [])
                finally:
                    tp.cleanup()


if __name__ == "__main__":
    unittest.main()
