"""Headless regression for the wallpaper apply success predicate.

Real-shell evidence gathered on this machine on 2026-12-24:
- switching to a cached image can restore an OLDER TranscodedWallpaper mtime;
- COM may return S_OK while the transcode is still unchanged/async;
- an undecodable image can make SPI clear the wallpaper (empty transcode)
  while the timestamp advances — the old timestamp check called that success.

The truth table runs in-process via /wallverifytest and touches no desktop.
"""
from __future__ import annotations

import unittest

from tests import wc_test_harness as h


class WallpaperVerificationTests(unittest.TestCase):
    def test_evidence_truth_table(self):
        r = h.run_cli(h.get_exe(), ["/wallverifytest"], timeout=20)
        out = (r.stdout or b"").decode("utf-8", errors="replace")
        err = (r.stderr or b"").decode("utf-8", errors="replace")
        self.assertEqual(r.returncode, 0, f"out={out!r} err={err!r}")
        self.assertIn("RESULT wallverifytest pass=", out, out)
        self.assertIn("fail=0", out, out)
        # 5 positive rows + 7 rejection rows are asserted in Program.cs; keep
        # this count in sync so deleting assertions cannot silently pass.
        self.assertIn("RESULT wallverifytest pass=12 fail=0", out, out)


if __name__ == "__main__":
    unittest.main()