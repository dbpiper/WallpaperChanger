"""T8 gates: test-mode documentation, README link and hook-off Release checks.

The two Release tests need WC_RELEASE_EXE pointing at the published NativeAOT
exe and are skipped otherwise. They never touch real configuration, wallpaper,
startup folder or registry.
"""
from __future__ import annotations

import os
import re
import shutil
import tempfile
import time
import unittest
from pathlib import Path

from tests import wc_test_harness as h

DOC_PATH = h.REPO_ROOT / "docs" / "test-mode.md"
README_PATH = h.REPO_ROOT / "README.zh-CN.md"
OPTIONS_CS = (
    h.REPO_ROOT
    / "native"
    / "WallpaperChanger"
    / "TestMode"
    / "TestOptions.cs"
)

RELEASE_EXE = os.environ.get("WC_RELEASE_EXE")

DIAGNOSTICS = [
    "pickertest",
    "ordertest",
    "cfgtest",
    "langtest",
    "startuptest",
    "pausetest",
    "updatetest",
    "wallverifytest",
]


def snapshot_tree(root):
    root = Path(root)
    if not root.exists():
        return None
    entries = []
    import os as _os

    for dirpath, _dirnames, filenames in _os.walk(root):
        for fn in filenames:
            p = Path(dirpath) / fn
            try:
                st = p.stat()
                entries.append((str(p.relative_to(root)), st.st_size, st.st_mtime_ns))
            except OSError:
                pass
    entries.sort()
    return entries


class ProductionGateTests(unittest.TestCase):
    def test_readme_links_test_mode_doc_and_doc_has_sections(self):
        readme = README_PATH.read_text(encoding="utf-8")
        self.assertIn("docs/test-mode.md", readme, "README must link docs/test-mode.md")

        self.assertTrue(DOC_PATH.is_file(), "docs/test-mode.md is missing")
        doc = DOC_PATH.read_text(encoding="utf-8")

        required_literals = [
            "--test-mode",
            "--test-ready-file",
            "--test-sandbox-root",
            "--test-seed-ini",
            "--test-seed-scenes",
            "--test-fixtures-dir",
            "--test-port",
            "--test-max-runtime-ms",
            "/v1/health",
            "/v1/state",
            "/v1/actions",
            "/v1/actions/{id}",
            "/v1/shutdown",
            "Authorization: Bearer",
            "CORS",
            "protocol",
        ]
        for literal in required_literals:
            self.assertIn(literal, doc, f"docs/test-mode.md is missing {literal!r}")

        for heading in (
            "启动参数",
            "退出码",
            "ready 文件",
            "HTTP",
            "错误码",
            "端点",
            "状态快照",
            "语义控件",
            "动作",
            "隔离与限制",
            "扩展",
            "排查",
            "PowerShell",
        ):
            self.assertIn(heading, doc, f"docs/test-mode.md is missing section {heading!r}")

        for code in (
            "bad_request",
            "bad_json",
            "unauthorized",
            "not_found",
            "unknown_action",
            "unknown_action_id",
            "method_not_allowed",
            "busy",
            "control_disabled",
            "not_on_visible_page",
            "duplicate_source",
            "payload_too_large",
            "unsupported_media_type",
            "invalid_argument",
            "source_not_found",
            "path_not_allowed",
            "hotkey_rejected",
            "save_failed",
            "internal_error",
            "server_busy",
            "apply_failed",
            "no_pictures",
        ):
            self.assertIn(code, doc, f"docs/test-mode.md is missing error code {code!r}")

        options_src = OPTIONS_CS.read_text(encoding="utf-8")

        def const_int(name):
            m = re.search(rf"public const int {name} = ([^;]+);", options_src)
            self.assertIsNotNone(m, f"TestOptions.cs constant {name} not found")
            expr = m.group(1).replace("*", "*")
            return eval(expr, {"__builtins__": {}}, {})  # noqa: S307 - literal arithmetic

        self.assertEqual(const_int("Protocol"), 1)
        for name, code in (
            ("ExitOk", 0),
            ("ExitUsage", 2),
            ("ExitPrecondition", 3),
            ("ExitBindOrReady", 4),
            ("ExitFatal", 5),
            ("ExitTimeout", 6),
        ):
            self.assertEqual(const_int(name), code)
            self.assertRegex(
                doc,
                rf"(?m)^\|\s*`?{code}`?\s*\|",
                f"docs/test-mode.md exit-code table does not list {code}",
            )

        # Numeric limits/defaults in the doc must match the parser constants.
        self.assertIn(str(const_int("DefaultMaxRuntimeMs")), doc)
        self.assertIn(
            f"{const_int('MinMaxRuntimeMs')}..{const_int('MaxMaxRuntimeMs')}", doc
        )
        self.assertIn(f"{const_int('MaxBodyBytes') // 1024} KiB", doc)
        self.assertIn(f"{const_int('MaxRequestLineBytes') // 1024} KiB", doc)
        self.assertIn(f"{const_int('MaxHeaderBytes') // 1024} KiB", doc)
        self.assertIn(f"并发连接上限 `{const_int('MaxConcurrentConnections')}`", doc)
        self.assertIn(f"{const_int('IoTimeoutMs') // 1000} 秒", doc)

        for action in (
            "page.show",
            "ui.click",
            "ui.select",
            "ui.toggle",
            "rotation.togglePause",
            "sources.add",
            "sources.remove",
            "sources.setEnabled",
            "sources.setAll",
            "manual.set",
            "hotkey.set",
            "simulate.apply",
            "simulate.saveFailure",
        ):
            self.assertIn(action, doc, f"docs/test-mode.md is missing action {action!r}")

        for control_id in (
            "overview.next",
            "overview.prev",
            "overview.style",
            "overview.interval",
            "overview.order",
            "sources.recount",
            "sources.allOn",
            "sources.allOff",
            "sources.add",
            "sources.manualPick",
            "general.autoStart",
            "general.startMinimized",
            "general.updateCheck",
            "general.theme",
            "general.language",
            "general.hotkeyNext",
            "general.hotkeyPrev",
            "general.openConfigFolder",
            "general.updateCheckButton",
        ):
            self.assertIn(control_id, doc, f"docs/test-mode.md is missing control {control_id!r}")

        self.assertGreaterEqual(
            doc.count("Invoke-RestMethod"), 3, "docs need at least 3 PowerShell examples"
        )
        self.assertIsNone(
            re.search(r"(?<![0-9A-Fa-f])[0-9a-f]{64}(?![0-9A-Fa-f])", doc),
            "docs/test-mode.md must not contain a real 64-hex token literal",
        )
        self.assertIsNone(
            re.search(r"(?<![0-9A-Fa-f])[0-9a-f]{64}(?![0-9A-Fa-f])", readme),
            "README must not contain a real 64-hex token literal",
        )

    @unittest.skipUnless(RELEASE_EXE, "WC_RELEASE_EXE is not set")
    def test_release_normal_launch_has_no_test_listener_or_ready_file(self):
        release = Path(RELEASE_EXE)
        self.assertTrue(release.is_file(), f"WC_RELEASE_EXE not found: {release}")
        if h.single_instance_mutex_exists():
            self.skipTest(
                "another WallpaperChanger instance holds Local\\WallpaperChanger_SingleInstance; "
                "refusing to launch a second normal instance that would wake the running one"
            )

        root = h.long_path(tempfile.mkdtemp(prefix="wc-release-normal-"))
        self.addCleanup(lambda: shutil.rmtree(root, ignore_errors=True))
        work = root / "app"
        exe = h.copy_release_exe(release, work)
        ini = work / "WallpaperChanger.ini"
        ini.write_bytes(
            (
                "language=zh\r\n"
                "auto_start=0\r\n"
                "check_updates=0\r\n"
                "hotkey=-1\r\n"
                "hotkey_prev=-1\r\n"
                "rotation_paused=1\r\n"
            ).encode("utf-8")
        )

        proc = h.start_normal_process(exe, ["/minimized"], cwd=work)
        try:
            time.sleep(1.5)
            self.assertIsNone(
                proc.poll(), f"normal /minimized launch exited early with {proc.poll()}"
            )
            self.assertFalse(
                h.pid_listening(proc.pid),
                f"normal launch must not listen: {h.process_netstat_lines(proc.pid)}",
            )
            names = [p.name for p in work.iterdir()]
            bad = [
                n
                for n in names
                if n.startswith("wc-test-") or "ready" in n.lower()
            ]
            self.assertEqual(bad, [], f"normal launch left test-mode files: {names}")
            self.assertFalse((work / ".wc-test-sandbox").exists())
        finally:
            if proc.poll() is None:
                try:
                    proc.kill()
                except Exception:
                    pass
            try:
                proc.wait(timeout=5)
            except Exception:
                pass

    @unittest.skipUnless(RELEASE_EXE, "WC_RELEASE_EXE is not set")
    def test_release_legacy_headless_diagnostics_pass(self):
        release = Path(RELEASE_EXE)
        self.assertTrue(release.is_file(), f"WC_RELEASE_EXE not found: {release}")
        root = h.long_path(tempfile.mkdtemp(prefix="wc-release-diag-"))
        self.addCleanup(lambda: shutil.rmtree(root, ignore_errors=True))
        exe = h.copy_release_exe(release, root / "bin")
        # /cfgtest calls ThumbCache; point LOCALAPPDATA at the temp root so the
        # real thumbnail cache stays untouched.
        fake_lad = root / "localappdata"
        real_thumbs = (
            Path(os.environ.get("LOCALAPPDATA", Path.home() / "AppData" / "Local"))
            / "WallpaperChanger"
            / "thumbs"
        )
        thumbs_before = snapshot_tree(real_thumbs)
        for name in DIAGNOSTICS:
            with self.subTest(diag=name):
                r = h.run_cli(
                    exe,
                    ["/" + name],
                    timeout=90,
                    cwd=root,
                    env={"LOCALAPPDATA": str(fake_lad)},
                )
                out = (r.stdout or b"").decode("utf-8", errors="replace")
                self.assertEqual(
                    r.returncode, 0, f"/{name}: out={out!r} err={r.stderr!r}"
                )
                self.assertIn("RESULT " + name + " pass=", out, out)
                self.assertIn("fail=0", out, out)
        self.assertEqual(
            snapshot_tree(real_thumbs), thumbs_before, "Release diagnostics touched the real thumbs cache"
        )


if __name__ == "__main__":
    unittest.main()
