"""Slash diagnostics run on a copy of the app must not rewrite its live ini.

They build real forms and use real load/save paths, so the only acceptable
target is a throwaway data directory. These tests never launch the developer's
real WallpaperChanger.exe and never open a visible window.
"""
from __future__ import annotations

import shutil
import tempfile
import unittest
from pathlib import Path

from tests import wc_test_harness as h


class DiagnosticIsolationTests(unittest.TestCase):
    def test_pickersort_roundtrip_leaves_live_ini_byte_for_byte_intact(self):
        exe0 = h.get_exe()
        root = Path(tempfile.mkdtemp(prefix="wc-diag-isolation-"))
        self.addCleanup(lambda: shutil.rmtree(root, ignore_errors=True))
        exe = h.copy_exe_dir(exe0, root / "app")
        ini = exe.parent / "WallpaperChanger.ini"
        sentinel = (
            "; hand-written settings: comments and trailing spaces are intentional\r\n"
            "language=en\r\n"
            "theme=dark\r\n"
            "rotation_paused=1\r\n"
            "interval_minutes=7\r\n"
            "sort=4\r\n"
            "\r\n"
        ).encode("utf-8")
        ini.write_bytes(sentinel)
        siblings_before = sorted(p.name for p in exe.parent.iterdir())

        env = {
            "LOCALAPPDATA": str(root / "localappdata"),
            "APPDATA": str(root / "appdata"),
        }
        r = h.run_cli(exe, ["/pickersort", "3"], timeout=30, cwd=root, env=env)
        out = (r.stdout or b"").decode("utf-8", errors="replace")
        err = (r.stderr or b"").decode("utf-8", errors="replace")
        self.assertEqual(r.returncode, 0, f"out={out!r} err={err!r}")
        self.assertIn("ROUNDTRIP OK", out, out)

        self.assertEqual(
            ini.read_bytes(),
            sentinel,
            "/pickersort rewrote the installation's live WallpaperChanger.ini",
        )
        self.assertEqual(
            sorted(p.name for p in exe.parent.iterdir()),
            siblings_before,
            "diagnostic left config/log side files next to the exe",
        )
        # The diagnostic still performs its real save/reload round trip; it
        # just does it in a throwaway data directory (cleaned up on exit).
        self.assertIn("saved         : sort=3", out)
        self.assertIn("reloaded      : sort=3", out)


if __name__ == "__main__":
    unittest.main()
