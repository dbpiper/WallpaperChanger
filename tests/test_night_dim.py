"""Phase 5: night dimming copy handed to Windows while records stay original."""
import os
import shutil
import struct
import tempfile
import time
import unittest
import zlib
from pathlib import Path

from tests import wc_test_harness as h


def make_huge_png(path, w, h):
    def chunk(kind, data):
        return (struct.pack(">I", len(data)) + kind + data
                + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF))
    path.parent.mkdir(parents=True, exist_ok=True)
    raw_row = b"\x00" + b"\xd0\xd0\xd0" * w
    comp = zlib.compressobj(1)
    with open(path, "wb") as f:
        f.write(b"\x89PNG\r\n\x1a\n")
        f.write(chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0)))
        body = bytearray()
        block = 500
        for _ in range(h // block):
            body += comp.compress(raw_row * block)
        body += comp.compress(raw_row * (h % block))
        body += comp.flush()
        f.write(chunk(b"IDAT", bytes(body)))
        f.write(chunk(b"IEND", b""))


class NightDimTests(unittest.TestCase):
    def _fixture_root(self):
        tmp = Path(tempfile.mkdtemp(prefix="wc-night-"))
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

    def _next(self, tp):
        j = self._ok(tp.action("ui.click", {"target": "overview.next"}, wait_ms=5000))
        self.assertEqual(j["action"]["status"], "completed", j)
        self.assertIsNone(j["action"]["error"], j)
        return j

    def _seed(self, folder, extra=None):
        lines = [
            "folder=" + str(folder),
            "rotation_paused=1",
            "color_mode=1",
            "color_slide=0",
            "color_rhythm=0",
            "color_dim=1",
        ]
        if extra:
            lines.extend(extra)
        return h.baseline_seed(lines)

    def _night_dir(self, tp):
        return Path(tp.data_dir) / "night"

    def test_night_applies_a_dimmed_copy_and_records_the_original(self):
        root = self._fixture_root()
        d = root / "shots"
        img = h.make_png(d / "white.png", 2400, 1600, (255, 255, 255))
        with h.TestProcess(seed_text=self._seed(d), fixtures_dir=root) as tp:
            self._wait_sources(tp, 1)
            self._ok(tp.action("time.set", {"hour": 23}))
            j = self._next(tp)
            applied = j["state"]["apply"]["last"]["path"]
            original = j["state"]["history"]["current"]
            self.assertEqual(Path(original).name, white_name := "white.png")
            self.assertNotEqual(Path(applied).name, white_name)
            self.assertTrue(applied.lower().endswith(".jpg"), applied)
            self.assertTrue(Path(applied).is_file(), applied)
            self.assertEqual(Path(applied).parent, self._night_dir(tp))
            self.assertEqual(Path(original).parent, d)
            self.assertIn("last_applied=" + str(img), tp.read_ini())
            self.assertEqual(Path(j["state"]["displays"]["items"][0]["current"]).name, white_name)

            # The copy is smaller (long side capped at the 1920 screen) and its
            # pixels are darker and warmer than the white original.
            r = self._ok(tp.action("features.warm", {"paths": [applied]}))
            self.assertEqual(r["action"]["result"]["warmed"], 1)
            f = self._ok(tp.action("features.get", {"path": applied}))["action"]["result"]
            self.assertEqual((f["w"], f["h"]), (1920, 1280))
            self.assertLess(f["bright"], 85.0)
            self.assertGreater(f["bright"], 60.0)
            self.assertGreater(f["warm"], 10.0)

    def test_day_time_and_switched_off_use_the_original(self):
        root = self._fixture_root()
        d = root / "shots"
        img = h.make_png(d / "white.png", 2400, 1600, (255, 255, 255))
        with h.TestProcess(seed_text=self._seed(d), fixtures_dir=root) as tp:
            self._wait_sources(tp, 1)
            self._ok(tp.action("time.set", {"hour": 12}))
            j = self._next(tp)
            self.assertEqual(Path(j["state"]["apply"]["last"]["path"]).name, "white.png")

            self._ok(tp.action("time.set", {"hour": 23}))
            self._ok(tp.action("page.show", {"page": 4}))
            self._ok(tp.action("ui.toggle", {"target": "general.colorDim"}))
            self._ok(tp.action("page.show", {"page": 0}))
            j = self._next(tp)
            self.assertEqual(Path(j["state"]["apply"]["last"]["path"]).name, "white.png")

            self._ok(tp.action("page.show", {"page": 4}))
            self._ok(tp.action("ui.toggle", {"target": "general.colorDim"}))
            self._ok(tp.action("ui.toggle", {"target": "general.colorMode"}))
            self._ok(tp.action("page.show", {"page": 0}))
            j = self._next(tp)
            self.assertEqual(Path(j["state"]["apply"]["last"]["path"]).name, "white.png")
            self.assertFalse(self._night_dir(tp).exists())
            self.assertEqual(Path(j["state"]["history"]["current"]).name, "white.png")

    def test_cache_hit_reuses_the_copy_and_source_change_rebuilds_it(self):
        root = self._fixture_root()
        d = root / "shots"
        h.make_png(d / "a.png", 2400, 1600, (255, 255, 255))
        h.make_png(d / "b.png", 2400, 1600, (120, 120, 120))
        with h.TestProcess(seed_text=self._seed(d), fixtures_dir=root) as tp:
            self._wait_sources(tp, 1)
            self._ok(tp.action("time.set", {"hour": 23}))
            st1 = self._next(tp)["state"]
            first = st1["apply"]["last"]["path"]
            orig1 = st1["history"]["current"]
            st2 = self._next(tp)["state"]
            second = st2["apply"]["last"]["path"]
            self.assertNotEqual(Path(first).name, Path(second).name)
            self.assertEqual(len(list(self._night_dir(tp).glob("*.jpg"))), 2)
            # Two pictures alternate, so the third switch lands on the first
            # picture again and must reuse its cached copy.
            third = self._next(tp)["state"]["apply"]["last"]["path"]
            self.assertEqual(Path(third).name, Path(first).name)
            self.assertEqual(len(list(self._night_dir(tp).glob("*.jpg"))), 2)

            # Change the first source: its next switch builds a new copy.
            st = Path(orig1).stat()
            h.make_png(Path(orig1), 2400, 1600, (255, 255, 200))
            os.utime(Path(orig1), (st.st_atime, st.st_mtime + 5))
            rebuilt = None
            for _ in range(2):
                s = self._next(tp)["state"]
                if Path(s["history"]["current"]).name == Path(orig1).name:
                    rebuilt = s["apply"]["last"]["path"]
            self.assertIsNotNone(rebuilt)
            self.assertNotEqual(Path(rebuilt).name, Path(first).name)
            self.assertEqual(len(list(self._night_dir(tp).glob("*.jpg"))), 3)

    def test_lru_eviction_keeps_the_newest_two_hundred(self):
        root = self._fixture_root()
        d = root / "shots"
        h.make_png(d / "a.png", 400, 300, (200, 200, 200))
        with h.TestProcess(seed_text=self._seed(d), fixtures_dir=root) as tp:
            self._wait_sources(tp, 1)
            night = self._night_dir(tp)
            night.mkdir(parents=True, exist_ok=True)
            base = time.time() - 100000
            names = []
            for i in range(205):
                p = night / f"f{i:03d}.jpg"
                p.write_bytes(b"\xff\xd8\xff\xd9")
                os.utime(p, (base + i, base + i))
                names.append(p.name)
            r = self._ok(tp.action("night.evict", {}))
            self.assertEqual(r["action"]["result"]["remaining"], 200)
            left = sorted(p.name for p in night.glob("*.jpg"))
            self.assertEqual(len(left), 200)
            for gone in names[:5]:
                self.assertNotIn(gone, left)

    def test_oversize_source_and_undecodable_file_fall_back_to_original(self):
        root = self._fixture_root()
        d = root / "shots"
        huge = d / "huge.png"
        make_huge_png(huge, 7200, 7000)
        bad = d / "broken.png"
        bad.parent.mkdir(parents=True, exist_ok=True)
        bad.write_bytes(b"\x89PNG\r\n\x1a\n" + b"\x00" * 400)
        with h.TestProcess(seed_text=self._seed(d), fixtures_dir=root) as tp:
            self._wait_sources(tp, 1)
            self._ok(tp.action("time.set", {"hour": 23}))
            seen = {}
            for _ in range(2):
                j = self._next(tp)
                seen[Path(j["state"]["history"]["current"]).name] = \
                    Path(j["state"]["apply"]["last"]["path"]).name
            self.assertEqual(seen.get("huge.png"), "huge.png")
            self.assertEqual(seen.get("broken.png"), "broken.png")
            night = self._night_dir(tp)
            self.assertEqual(len(list(night.glob("*.jpg"))) if night.exists() else 0, 0)
            self.assertIs(j["state"]["ui"]["status"]["isError"], False)


if __name__ == "__main__":
    unittest.main()
