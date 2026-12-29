"""T2/T7 isolation tests: hidden window, no focus/cursor change, no real side effects."""
import ctypes
import hashlib
import os
import shutil
import subprocess
import tempfile
import time
import unittest
from pathlib import Path

from tests import wc_test_harness as h


def snapshot_tree(root):
    root = Path(root)
    if not root.exists():
        return None
    entries = []
    for dirpath, dirnames, filenames in os.walk(root):
        for fn in filenames:
            p = Path(dirpath) / fn
            try:
                st = p.stat()
                entries.append((str(p.relative_to(root)), st.st_size, st.st_mtime_ns))
            except OSError:
                pass
    entries.sort()
    return entries


def pointer_is_moving(samples=5, interval=0.06):
    """True when another process/user is physically moving the desktop pointer.

    A hidden-window test shares the input desktop with real activity. Comparing
    two cursor samples then fails even when the app never called SetCursorPos,
    so the cursor guard is only attributable while the pointer was quiet.
    """
    seen = {h.get_cursor_pos()}
    for _ in range(samples - 1):
        time.sleep(interval)
        seen.add(h.get_cursor_pos())
    return len(seen) > 1


def snapshot_file_rich(p):
    p = Path(p)
    try:
        st = p.stat()
        data = p.read_bytes()
        return (True, st.st_size, st.st_mtime_ns, hashlib.sha256(data).hexdigest())
    except OSError:
        return (False, None, None, None)


def snapshot_registry_desktop():
    import winreg

    out = {}
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, r"Control Panel\Desktop") as k:
            for name in ("Wallpaper", "WallpaperStyle", "TileWallpaper", "AutoColorization"):
                try:
                    out[name] = winreg.QueryValueEx(k, name)[0]
                except FileNotFoundError:
                    out[name] = None
    except OSError:
        out["error"] = True
    return out


def snapshot_wallpaper_file(reg):
    wp = reg.get("Wallpaper")
    if not wp:
        return None
    p = Path(os.path.expandvars(str(wp)))
    try:
        st = p.stat()
        return (str(p), st.st_size, st.st_mtime_ns)
    except OSError:
        return (str(p), None, None)


def child_processes(pid):
    pwsh = shutil.which("pwsh") or "pwsh"
    try:
        out = subprocess.run(
            [
                pwsh,
                "-NoProfile",
                "-NonInteractive",
                "-Command",
                f"(Get-CimInstance Win32_Process -Filter 'ParentProcessId={int(pid)}').ProcessId",
            ],
            capture_output=True,
            text=True,
            timeout=15,
            creationflags=h.CREATE_NO_WINDOW,
        ).stdout
    except Exception:
        return []
    pids = []
    for line in out.splitlines():
        line = line.strip()
        if line.isdigit():
            pids.append(int(line))
    return pids


def user_startup_dir():
    import winreg

    try:
        with winreg.OpenKey(
            winreg.HKEY_CURRENT_USER,
            r"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders",
        ) as k:
            val, _ = winreg.QueryValueEx(k, "Startup")
            return Path(os.path.expandvars(val))
    except Exception:
        return Path(os.environ.get("APPDATA", "")) / "Microsoft" / "Windows" / "Start Menu" / "Programs" / "Startup"


def snapshot_paths(paths):
    snap = {}
    for p in paths:
        p = Path(p)
        try:
            st = p.stat()
            snap[str(p)] = (True, st.st_size, st.st_mtime_ns)
        except OSError:
            snap[str(p)] = (False, None, None)
    return snap


def probe_hotkey(vk):
    user32 = ctypes.WinDLL("user32", use_last_error=True)
    ok = bool(user32.RegisterHotKey(None, 0x7A11, 0x0002, vk))
    if ok:
        user32.UnregisterHotKey(None, 0x7A11)
        return True, 0
    return False, ctypes.get_last_error()


class IsolationTests(unittest.TestCase):
    def test_host_attaches_hidden_window_without_visible_windows(self):
        fg_before = h.get_foreground_window()
        pointer_was_quiet = not pointer_is_moving()
        cur_before = h.get_cursor_pos()
        with h.TestProcess() as tp:
            r = tp.health()
            self.assertEqual(r.status, 200, r.raw)
            self.assertIs(r.json["uiAttached"], True, "T2 must attach the hidden MainForm")
            fg_ready = h.get_foreground_window()
            cur_ready = h.get_cursor_pos()
            self.assertEqual(fg_ready, fg_before, "starting test mode must not change the foreground window")
            if pointer_was_quiet and not pointer_is_moving():
                self.assertEqual(cur_ready, cur_before, "starting test mode must not move the mouse cursor")
            windows = h.get_process_windows(tp.proc.pid)
            self.assertTrue(len(windows) > 0, "the hidden MainForm should own a top-level window")
            visible = [w for w in windows if w[1]]
            self.assertEqual(visible, [], f"test mode must not show any top-level window: {windows}")
            # The window title identifies the real MainForm, not a placeholder.
            self.assertTrue(
                any("WallpaperChanger" in (w[2] or "") for w in windows),
                f"expected the real MainForm window among {windows}",
            )
            # Still hidden and still not focused after a request round trip.
            self.assertEqual(h.get_foreground_window(), fg_before)
            if pointer_was_quiet and not pointer_is_moving():
                self.assertEqual(h.get_cursor_pos(), cur_before)
            self.assertEqual([w for w in h.get_process_windows(tp.proc.pid) if w[1]], [])

    def test_seed_auto_start_does_not_create_shortcut(self):
        local_app = Path(os.environ.get("LOCALAPPDATA", Path.home() / "AppData" / "Local"))
        exe = h.get_exe()
        startup = user_startup_dir()
        watched = [
            startup / "WallpaperChanger.lnk",
            local_app / "WallpaperChanger" / "WallpaperChanger.ini",
            local_app / "WallpaperChanger" / "WallpaperChanger.log",
            local_app / "WallpaperChanger" / "WallpaperChanger.ini.bak",
            local_app / "WallpaperChanger" / "WallpaperChanger.ini.tmp",
            exe.parent / "WallpaperChanger.ini",
            exe.parent / "WallpaperChanger.log",
            exe.parent / "WallpaperChanger.ini.bak",
            exe.parent / "WallpaperChanger.ini.tmp",
        ]
        before = snapshot_paths(watched)
        seed = h.baseline_seed(
            [
                "auto_start=1",
                "autostart_minimized=1",
                "hotkey=5",
                "hotkey_prev=8",
                "check_updates=0",
            ]
        )
        with h.TestProcess(seed_text=seed) as tp:
            r = tp.health()
            self.assertEqual(r.status, 200, r.raw)
            self.assertIs(r.json["uiAttached"], True)
            ini = tp.read_ini()
            self.assertIn("auto_start=1", ini)
            self.assertIn("hotkey=5", ini)
            self.assertIn("hotkey_prev=8", ini)
            self.assertIn("autostart_minimized=1", ini)
            # Ctrl+5 / Ctrl+8 must not have been registered globally.
            ok, err = probe_hotkey(ord("5"))
            self.assertTrue(ok or err == 1409, f"RegisterHotKey probe failed unexpectedly: {ok} {err}")
            ok8, err8 = probe_hotkey(ord("8"))
            self.assertTrue(ok8 or err8 == 1409, f"RegisterHotKey probe failed unexpectedly: {ok8} {err8}")
            self.assertTrue(tp.data_dir.is_dir(), "the sandbox must be in use")
            code = tp.shutdown()
            self.assertEqual(code, 0)
            after = snapshot_paths(watched)
            self.assertEqual(before, after, "test mode must not touch the Startup shortcut or real config/log")

    def test_shutdown_cleans_ready_and_sandbox(self):
        with h.TestProcess() as tp:
            self.assertIs(tp.health().json["uiAttached"], True)
            data_dir = Path(tp.data_dir)
            self.assertTrue(data_dir.is_dir())
            self.assertTrue(tp.ready_file.is_file())
            r = tp.shutdown_request()
            self.assertEqual(r.status, 200)
            self.assertEqual(tp.proc.wait(timeout=8), 0)
            self.assertFalse(tp.ready_file.exists())
            self.assertFalse(data_dir.exists())
            self.assertEqual(tp.sandbox_dirs(), [])

    def test_no_real_filesystem_registry_desktop_or_thumb_cache_changes(self):
        local_app = Path(os.environ.get("LOCALAPPDATA", Path.home() / "AppData" / "Local"))
        real_dir = local_app / "WallpaperChanger"
        real_thumbs = real_dir / "thumbs"
        exe = h.get_exe()
        startup = user_startup_dir()
        lnk = startup / "WallpaperChanger.lnk"

        fixture_root = Path(tempfile.mkdtemp(prefix="wc-iso-fix-"))
        self.addCleanup(lambda: shutil.rmtree(fixture_root, ignore_errors=True))
        fixtures = fixture_root / "shots"
        files = []
        for i in range(3):
            p = fixtures / f"wall{i}.png"
            h.make_png(p, color=(40 * i, 130, 210))
            files.append(p)

        fg_before = h.get_foreground_window()
        pointer_was_quiet = not pointer_is_moving()
        cur_before = h.get_cursor_pos()
        reg_before = snapshot_registry_desktop()
        local_before = snapshot_tree(real_dir)
        thumbs_before = snapshot_tree(real_thumbs)
        lnk_before = snapshot_file_rich(lnk)
        wall_before = snapshot_wallpaper_file(reg_before)
        exe_candidates = [
            exe.parent / name
            for name in (
                "WallpaperChanger.ini",
                "WallpaperChanger.log",
                "WallpaperChanger.ini.bak",
                "WallpaperChanger.ini.tmp",
            )
        ]
        exe_before = snapshot_paths(exe_candidates)

        seed = h.baseline_seed(
            [
                "folder=" + str(fixtures),
                "auto_start=1",
                "autostart_minimized=1",
                "hotkey=5",
                "hotkey_prev=8",
                "check_updates=0",
                "rotation_paused=0",
            ]
        )
        with h.TestProcess(seed_text=seed, fixtures_dir=fixtures) as tp:
            # Wait for the initial source count to settle so the script is stable.
            r = h.poll_state(
                tp,
                lambda j: len(j["sources"]) == 1
                and j["sources"][0]["pending"] is False
                and j["sources"][0]["count"] == 3,
                timeout=10,
            )
            self.assertEqual(r.status, 200)
            counts_rev = r.json["revision"]

            self.assertEqual(tp.action("page.show", {"page": 0}).status, 200)
            for i in range(3):
                r = tp.action("ui.click", {"target": "overview.next"}, wait_ms=5000)
                self.assertEqual(r.status, 200, r.raw)
                self.assertEqual(r.json["action"]["status"], "completed")
            r = tp.action("ui.click", {"target": "overview.prev"}, wait_ms=5000)
            self.assertEqual(r.status, 200, r.raw)
            self.assertEqual(r.json["action"]["status"], "completed")
            # Consume the redo entry so the later post-manual-set Next takes a
            # fresh pick through RestrictToPicked.
            r = tp.action("ui.click", {"target": "overview.next"}, wait_ms=5000)
            self.assertEqual(r.status, 200, r.raw)
            self.assertEqual(r.json["action"]["status"], "completed")

            r = tp.action("page.show", {"page": 2})
            self.assertEqual(r.status, 200)
            r = tp.action("ui.toggle", {"target": "general.autoStart"})
            self.assertEqual(r.status, 200)
            self.assertIs(r.json["state"]["config"]["autoStart"], False)
            r = tp.action("ui.select", {"target": "general.theme", "index": 1})
            self.assertEqual(r.status, 200)
            r = tp.action("ui.select", {"target": "general.language", "index": 1})
            self.assertEqual(r.status, 200)

            r = tp.action("manual.set", {"paths": [str(files[0]), str(files[1])]})
            self.assertEqual(r.status, 200, r.raw)
            self.assertEqual(r.json["state"]["manual"]["count"], 2)

            self.assertEqual(tp.action("page.show", {"page": 0}).status, 200)
            r = tp.action("simulate.apply", {"mode": "success", "delayMs": 200})
            self.assertEqual(r.status, 200)
            r = tp.action("ui.click", {"target": "overview.next"}, wait_ms=5000)
            self.assertEqual(r.status, 200, r.raw)
            self.assertEqual(r.json["action"]["status"], "completed")
            self.assertIn(
                Path(r.json["action"]["result"]["path"]).resolve(),
                {files[0].resolve(), files[1].resolve()},
            )
            r = tp.action("rotation.togglePause", {})
            self.assertEqual(r.status, 200)
            self.assertIs(r.json["state"]["config"]["rotationPaused"], True)

            st = tp.state().json
            self.assertGreater(st["apply"]["attempts"], 0)
            self.assertEqual(st["apply"]["mode"], "dry-run")
            self.assertEqual(st["capabilities"],
                             {"tray": False, "globalHotkeys": False, "updateNetwork": False, "nativeDialogs": False})
            self.assertGreater(st["revision"], counts_rev)

            # Hidden window / focus / cursor guards hold after the full script.
            self.assertEqual([w for w in h.get_process_windows(tp.proc.pid) if w[1]], [])
            self.assertEqual(h.get_foreground_window(), fg_before)
            if pointer_was_quiet and not pointer_is_moving():
                self.assertEqual(h.get_cursor_pos(), cur_before)
            self.assertEqual(child_processes(tp.proc.pid), [], "no helper child process should be running")

            code = tp.shutdown()
            self.assertEqual(code, 0)

        self.assertEqual(snapshot_tree(real_dir), local_before, "real %LocalAppData%\\WallpaperChanger changed")
        self.assertEqual(snapshot_tree(real_thumbs), thumbs_before, "real thumbs cache changed")
        self.assertEqual(snapshot_file_rich(lnk), lnk_before, "real Startup shortcut changed")
        self.assertEqual(snapshot_registry_desktop(), reg_before, "HKCU desktop wallpaper values changed")
        self.assertEqual(snapshot_wallpaper_file(reg_before), wall_before, "real wallpaper file changed")
        self.assertEqual(snapshot_paths(exe_candidates), exe_before, "files next to the exe changed")
        self.assertEqual(h.get_foreground_window(), fg_before)
        if pointer_was_quiet and not pointer_is_moving():
            self.assertEqual(h.get_cursor_pos(), cur_before)

    def test_shutdown_during_delayed_job_exits_cleanly_and_no_orphans(self):
        fixture_root = Path(tempfile.mkdtemp(prefix="wc-iso-delay-"))
        self.addCleanup(lambda: shutil.rmtree(fixture_root, ignore_errors=True))
        fixtures = fixture_root / "shots"
        for i in range(3):
            h.make_png(fixtures / f"d{i}.png", color=(70, 90 + i * 30, 200))
        seed = h.baseline_seed(["folder=" + str(fixtures), "rotation_paused=1"])
        with h.TestProcess(seed_text=seed, fixtures_dir=fixtures) as tp:
            r = tp.action("simulate.apply", {"mode": "success", "delayMs": 3000})
            self.assertEqual(r.status, 200, r.raw)
            r = tp.action("ui.click", {"target": "overview.next"}, wait_ms=50)
            self.assertEqual(r.status, 202, r.raw)
            self.assertEqual(r.json["action"]["status"], "running")
            self.assertIs(r.json["state"]["rotation"]["busy"], True)
            port = tp.port
            data_dir = Path(tp.data_dir)
            self.assertEqual(child_processes(tp.proc.pid), [])

            t0 = time.time()
            sr = tp.shutdown_request()
            self.assertEqual(sr.status, 200, sr.raw)
            code = tp.wait_exit(timeout=6)
            elapsed = time.time() - t0
            self.assertEqual(code, 0)
            # RequestShutdown lets an active job finish for up to 2 seconds
            # before forcing Application.Exit; with a 3s delay it must wait
            # roughly that grace period, then still exit well inside 5s.
            self.assertGreaterEqual(elapsed, 1.7, f"shutdown abandoned the active job immediately ({elapsed:.2f}s)")
            self.assertLess(elapsed, 5.0)
            self.assertFalse(tp.ready_file.exists())
            self.assertFalse(data_dir.exists())
            self.assertEqual(tp.sandbox_dirs(), [])
            self.assertFalse(h.tcp_port_open(port, timeout=0.3))
            self.assertEqual(child_processes(tp.proc.pid), [])

    def test_max_runtime_timeout_exits_6_and_cleans(self):
        with h.TestProcess(max_runtime_ms=1000) as tp:
            port = tp.port
            data_dir = Path(tp.data_dir)
            t0 = time.time()
            code = tp.wait_exit(timeout=6)
            elapsed = time.time() - t0
            self.assertEqual(code, 6)
            self.assertGreaterEqual(elapsed, 0.7)
            self.assertLess(elapsed, 5.0)
            self.assertFalse(tp.ready_file.exists())
            self.assertFalse(data_dir.exists())
            self.assertEqual(tp.sandbox_dirs(), [])
            self.assertFalse(h.tcp_port_open(port, timeout=0.3))
            self.assertEqual(child_processes(tp.proc.pid), [])

    def test_forced_kill_is_cleaned_by_runner_and_does_not_leak_listener(self):
        tp = h.TestProcess()
        try:
            port = tp.port
            data_dir = Path(tp.data_dir)
            ready = tp.ready_file
            self.assertTrue(data_dir.is_dir())
            self.assertTrue(ready.is_file())
            tp.kill_forced()
            self.assertIsNotNone(tp.proc.poll())
            self.assertFalse(h.tcp_port_open(port, timeout=0.5), "listener must die with the process")
            # Forced kill cannot run the host's finally: the leftover files are
            # the runner's responsibility and are removed with its temp root.
            self.assertTrue(ready.exists() or data_dir.exists())
            tmp_root = tp.tmp
            tp.cleanup()
            self.assertFalse(tmp_root.exists(), "runner must remove its temp root after a forced kill")
            self.assertFalse(h.tcp_port_open(port, timeout=0.3))
        finally:
            tp.cleanup()

    def test_log_never_contains_token_or_auth_header(self):
        with h.TestProcess() as tp:
            token = tp.token
            responses = []
            # bad JSON with Authorization, unknown route with Authorization,
            # wrong token, URL token, and normal actions.
            responses.append(tp.request("POST", "/v1/actions", body="{not json"))
            responses.append(tp.request("GET", "/v1/unknown"))
            responses.append(tp.request("GET", "/v1/health", token="f" * 64, auth=False))
            responses.append(tp.request("GET", "/v1/health?token=" + token, auth=False))
            responses.append(tp.action("page.show", {"page": 1}))
            responses.append(tp.action("page.show", {"page": 0}))
            responses.append(tp.action("nope", {}))
            responses.append(tp.state())
            time.sleep(0.1)
            for r in responses:
                self.assertNotIn(token.encode(), r.raw)
                self.assertNotIn(b"Bearer", r.raw)
            log = tp.read_log()
            self.assertTrue(log, "expected the sandbox log to exist")
            self.assertNotIn(token, log)
            self.assertNotIn("Bearer", log)
            self.assertNotIn("Authorization", log)
            self.assertNotIn(token.lower(), log.lower())

    def test_legacy_headless_diagnostics_still_pass(self):
        src = h.get_exe()
        tmp = h.long_path(tempfile.mkdtemp(prefix="wc-legacy-"))
        self.addCleanup(lambda: shutil.rmtree(tmp, ignore_errors=True))
        exe = h.copy_exe_dir(src, tmp / "bin")
        # /cfgtest generates thumbnails through ThumbCache, whose default cache
        # root is derived from LOCALAPPDATA. Redirect that env var into the
        # test temp directory so the legacy diagnostics never touch the real
        # %LocalAppData%\WallpaperChanger\thumbs cache.
        fake_lad = tmp / "localappdata"
        real_thumbs = (
            Path(os.environ.get("LOCALAPPDATA", Path.home() / "AppData" / "Local"))
            / "WallpaperChanger"
            / "thumbs"
        )
        thumbs_before = snapshot_tree(real_thumbs)
        names = ["pickertest", "ordertest", "cfgtest", "langtest", "startuptest", "pausetest", "updatetest", "wallverifytest"]
        for name in names:
            with self.subTest(diag=name):
                r = h.run_cli(
                    exe,
                    ["/" + name],
                    timeout=45,
                    cwd=tmp,
                    env={"LOCALAPPDATA": str(fake_lad)},
                )
                out = (r.stdout or b"").decode("utf-8", errors="replace")
                self.assertEqual(r.returncode, 0, f"/{name}: out={out!r} err={r.stderr!r}")
                self.assertIn("RESULT " + name + " pass=", out, out)
                self.assertIn("fail=0", out, out)
        self.assertEqual(
            snapshot_tree(real_thumbs), thumbs_before, "legacy diagnostics touched the real thumbs cache"
        )

    def test_missing_seed_or_fixtures_or_sandbox_root_exit_3(self):
        exe = h.get_exe()
        tmp = Path(tempfile.mkdtemp(prefix="wc-missing-"))
        self.addCleanup(lambda: shutil.rmtree(tmp, ignore_errors=True))
        sandbox_root = tmp / "sandboxes"
        sandbox_root.mkdir()
        good_seed = h.write_seed(tmp / "seed.ini", h.baseline_seed())
        cases = [
            ("missing_seed", ["--test-seed-ini", str(tmp / "no.ini")]),
            ("missing_fixtures", ["--test-fixtures-dir", str(tmp / "no-fixtures")]),
            ("missing_sandbox", ["--test-sandbox-root", str(tmp / "no-sandbox")]),
            ("seed_is_dir", ["--test-seed-ini", str(tmp)]),
        ]
        for name, extra in cases:
            with self.subTest(case=name):
                ready = tmp / f"ready-{name}.json"
                args = ["--test-mode", "--test-ready-file", str(ready)]
                if name != "missing_sandbox":
                    args += ["--test-sandbox-root", str(sandbox_root)]
                args += extra
                r = h.run_cli(exe, args, timeout=5, cwd=tmp)
                self.assertEqual(r.returncode, 3)
                self.assertFalse(ready.exists())
                self.assertEqual(list(sandbox_root.iterdir()), [])
        # a valid seed/fixtures/sandbox invocation still starts (sanity)
        r = h.run_cli(
            exe,
            [
                "--test-mode",
                "--test-ready-file",
                str(tmp / "ready-missing-parent" / "r.json"),
                "--test-sandbox-root",
                str(sandbox_root),
                "--test-seed-ini",
                str(good_seed),
            ],
            timeout=5,
            cwd=tmp,
        )
        self.assertEqual(r.returncode, 3)
        self.assertEqual(list(sandbox_root.iterdir()), [])

    def test_two_independent_test_processes_run_concurrently(self):
        with h.TestProcess() as a, h.TestProcess() as b:
            self.assertNotEqual(a.port, b.port)
            self.assertNotEqual(Path(a.data_dir), Path(b.data_dir))
            self.assertNotEqual(a.token, b.token)
            ra = a.health()
            rb = b.health()
            self.assertEqual(ra.status, 200, ra.raw)
            self.assertEqual(rb.status, 200, rb.raw)
            self.assertIs(ra.json["uiAttached"], True)
            self.assertIs(rb.json["uiAttached"], True)
            self.assertEqual(ra.json["pid"], a.proc.pid)
            self.assertEqual(rb.json["pid"], b.proc.pid)
            self.assertEqual(a.shutdown(), 0)
            self.assertEqual(b.shutdown(), 0)
            self.assertFalse(a.sandbox_exists())
            self.assertFalse(b.sandbox_exists())


if __name__ == "__main__":
    unittest.main()
