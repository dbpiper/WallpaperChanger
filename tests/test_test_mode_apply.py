"""T5 dry-run wallpaper apply, job status, failure/delay injection and polling."""
import shutil
import tempfile
import time
import unittest
from pathlib import Path

from tests import wc_test_harness as h


class ApplyTests(unittest.TestCase):
    def _fixture_dir(self, count=3, name="shots"):
        tmp = Path(tempfile.mkdtemp(prefix="wc-apply-"))
        self.addCleanup(lambda: shutil.rmtree(tmp, ignore_errors=True))
        d = tmp / name
        d.mkdir(parents=True, exist_ok=True)
        for i in range(count):
            h.make_png(d / f"wall{i}.png", color=(40 + 60 * i, 100, 170))
        return d

    def _seed_for(self, folder):
        return h.baseline_seed(
            [
                "folder=" + str(folder),
                "rotation_paused=1",
                "style=Fill",
                "rotate_order=0",
            ]
        )

    def _ok(self, r, status=200):
        self.assertEqual(r.status, status, r.raw)
        self.assertIs(r.json["ok"], True)
        return r.json

    def _err(self, r, status, code, field=None):
        self.assertEqual(r.status, status, r.raw)
        self.assertEqual(r.json["error"]["code"], code, r.raw)
        if field is not None:
            self.assertEqual(r.json["error"].get("field"), field, r.raw)

    def _wait_counts(self, tp, count):
        r = h.poll_state(
            tp,
            lambda j: len(j["sources"]) == 1
            and j["sources"][0]["pending"] is False
            and j["sources"][0]["count"] == count,
            timeout=10,
        )
        self.assertEqual(r.status, 200)
        self.assertIs(r.json["sources"][0]["pending"], False)

    def test_next_uses_dry_run_and_updates_history_without_real_apply(self):
        fixtures = self._fixture_dir(3)
        expected_files = {p.resolve() for p in fixtures.glob("*.png")}
        with h.TestProcess(seed_text=self._seed_for(fixtures), fixtures_dir=fixtures) as tp:
            self._wait_counts(tp, 3)
            s0 = tp.state().json
            self.assertEqual(s0["apply"]["mode"], "dry-run")
            self.assertEqual(s0["apply"]["attempts"], 0)
            self.assertIsNone(s0["apply"]["last"])
            self.assertEqual(s0["history"], {"current": None, "entries": [], "forward": []})

            r = tp.action("ui.click", {"target": "overview.next"}, wait_ms=5000)
            j = self._ok(r)
            self.assertEqual(j["action"]["status"], "completed", j)
            self.assertIsNone(j["action"]["error"])
            res = j["action"]["result"]
            self.assertEqual(res["target"], "overview.next")
            self.assertIs(res["applied"], True)
            self.assertEqual(res["style"], "Fill")
            path = Path(res["path"])
            self.assertIn(path.resolve(), expected_files)
            self.assertTrue(path.exists())

            st = j["state"]
            self.assertEqual(st["apply"]["mode"], "dry-run")
            self.assertEqual(st["apply"]["attempts"], 1)
            self.assertIs(st["apply"]["last"]["ok"], True)
            self.assertEqual(Path(st["apply"]["last"]["path"]).resolve(), path.resolve())
            self.assertEqual(st["apply"]["last"]["style"], "Fill")
            self.assertTrue(st["apply"]["last"]["at"].endswith("Z"))
            self.assertIsNotNone(st["history"]["current"])
            self.assertEqual(Path(st["history"]["current"]).resolve(), path.resolve())
            self.assertEqual(len(st["history"]["entries"]), 1)
            self.assertEqual(st["history"]["forward"], [])
            self.assertIs(st["rotation"]["busy"], False)
            ini_lines = tp.read_ini().splitlines()
            last_lines = [ln for ln in ini_lines if ln.startswith("last_applied=")]
            self.assertEqual(len(last_lines), 1, ini_lines)
            self.assertEqual(Path(last_lines[0].split("=", 1)[1]).resolve(), path.resolve())

    def test_every_fresh_wallpaper_lands_in_the_overview_preview(self):
        # Regression: the filmstrip prewarms a missing tile in the background
        # while the overview asks for the same tile. Generate used to return
        # early just because that key was in flight, PreviewThumb got null and
        # cached the miss, and the box kept saying "no wallpaper" although the
        # switch had succeeded and the history tile appeared moments later.
        fixtures = self._fixture_dir(4)
        with h.TestProcess(seed_text=self._seed_for(fixtures), fixtures_dir=fixtures) as tp:
            self._wait_counts(tp, 4)
            self.assertEqual(tp.state().json["ui"]["preview"], {"hasImage": False, "caption": ""})

            for _ in range(3):
                r = tp.action("ui.click", {"target": "overview.next"}, wait_ms=5000)
                j = self._ok(r)
                self.assertEqual(j["action"]["status"], "completed", j)
                path = Path(j["action"]["result"]["path"])
                st = j["state"]
                self.assertEqual(Path(st["history"]["current"]).resolve(), path.resolve())
                # A fresh tile is generated off the UI thread; the preview must
                # fill in by itself when it lands, without another user action.
                want = {"hasImage": True, "caption": path.name}
                rr = h.poll_state(
                    tp,
                    lambda s: s.get("ui", {}).get("preview") == want,
                    timeout=10,
                )
                self.assertEqual(
                    rr.json["ui"]["preview"],
                    want,
                    f"overview preview stayed empty after switching to {path.name}",
                )
                thumbs = list((Path(tp.data_dir) / "thumbs").glob("*.png"))
                self.assertTrue(thumbs, "sandbox thumbnail cache is empty after a switch")

    def test_slow_thumbnail_generation_does_not_block_the_ui_action(self):
        # Regression: the fix for the empty preview first waited for the tile
        # on the UI thread, which froze window painting and mouse input for
        # the decode (reported as a sub-second stutter with a system beep).
        # Hold the tile for 1.2 s: the apply job must still answer promptly,
        # and the preview must fill in on its own when the tile is released.
        fixtures = self._fixture_dir(2)
        with h.TestProcess(seed_text=self._seed_for(fixtures), fixtures_dir=fixtures) as tp:
            self._wait_counts(tp, 2)
            for bad in ({"delayMs": -1}, {"delayMs": 5001}, {"delayMs": "x"}, {"delayMs": 1.5}):
                self._err(tp.action("simulate.thumbnail", bad), 422, "invalid_argument", "delayMs")
            hold = self._ok(tp.action("simulate.thumbnail", {"delayMs": 1200}))
            self.assertEqual(hold["action"]["result"], {"delayMs": 1200})

            t0 = time.monotonic()
            r = tp.action("ui.click", {"target": "overview.next"}, wait_ms=5000)
            elapsed = time.monotonic() - t0
            j = self._ok(r)
            self.assertEqual(j["action"]["status"], "completed", j)
            path = Path(j["action"]["result"]["path"])
            want = {"hasImage": True, "caption": path.name}
            self.assertLess(
                elapsed,
                0.7,
                f"UI action took {elapsed:.2f}s while the thumbnail was held for 1.2s",
            )
            self.assertNotEqual(
                j["state"]["ui"]["preview"],
                want,
                "preview showed the new tile before the held generation could finish",
            )

            rr = h.poll_state(
                tp,
                lambda s: s.get("ui", {}).get("preview") == want,
                timeout=10,
            )
            self.assertEqual(rr.json["ui"]["preview"], want)
            self.assertGreaterEqual(
                time.monotonic() - t0,
                1.0,
                "preview filled before the deliberately slow tile could exist",
            )

    def test_previous_and_repeat_actions_advance_and_retain_redo(self):
        fixtures = self._fixture_dir(3)
        with h.TestProcess(seed_text=self._seed_for(fixtures), fixtures_dir=fixtures) as tp:
            self._wait_counts(tp, 3)
            r1 = self._ok(tp.action("ui.click", {"target": "overview.next"}, wait_ms=5000))
            p1 = Path(r1["action"]["result"]["path"]).resolve()
            r2 = self._ok(tp.action("ui.click", {"target": "overview.next"}, wait_ms=5000))
            p2 = Path(r2["action"]["result"]["path"]).resolve()
            self.assertNotEqual(p1, p2)
            self.assertEqual(r2["state"]["apply"]["attempts"], 2)
            self.assertEqual(len(r2["state"]["history"]["entries"]), 2)
            self.assertEqual(Path(r2["state"]["history"]["current"]).resolve(), p2)
            self.assertIs(r2["state"]["rotation"]["busy"], False)

            r3 = self._ok(tp.action("ui.click", {"target": "overview.prev"}, wait_ms=5000))
            self.assertEqual(r3["action"]["status"], "completed")
            self.assertEqual(r3["state"]["apply"]["attempts"], 3)
            self.assertEqual(Path(r3["state"]["history"]["current"]).resolve(), p1)
            fwd = [Path(x).resolve() for x in r3["state"]["history"]["forward"]]
            self.assertEqual(fwd, [p2])
            self.assertIs(r3["state"]["rotation"]["busy"], False)

            r4 = self._ok(tp.action("ui.click", {"target": "overview.next"}, wait_ms=5000))
            self.assertEqual(r4["action"]["status"], "completed")
            self.assertEqual(r4["state"]["apply"]["attempts"], 4)
            self.assertEqual(Path(r4["state"]["history"]["current"]).resolve(), p2)
            self.assertEqual(r4["state"]["history"]["forward"], [])
            self.assertIs(r4["state"]["rotation"]["busy"], False)
            self.assertEqual(len(r4["state"]["history"]["entries"]), 2)
            # Redo is a real navigation success: it must move the persisted
            # resume cursor too, or a restart resumes from the wallpaper the
            # user just stepped away from.
            self.assertEqual(Path(r4["state"]["config"]["lastApplied"]).resolve(), p2)
            last_lines = [
                ln for ln in tp.read_ini().splitlines() if ln.startswith("last_applied=")
            ]
            self.assertEqual(len(last_lines), 1)
            self.assertEqual(Path(last_lines[0].split("=", 1)[1]).resolve(), p2)

            # A failed redo must leave both the screen cursor and the redo stack
            # alone so the user can retry.
            r5 = tp.action("ui.click", {"target": "overview.prev"}, wait_ms=5000)
            self.assertEqual(r5.status, 200, r5.raw)
            self.assertEqual(r5.json["action"]["status"], "completed")
            self.assertEqual(Path(r5.json["state"]["config"]["lastApplied"]).resolve(), p1)
            fwd = [Path(x).resolve() for x in r5.json["state"]["history"]["forward"]]
            self.assertEqual(fwd, [p2])
            self._ok(tp.action("simulate.apply", {"mode": "fail"}))
            r6 = tp.action("ui.click", {"target": "overview.next"}, wait_ms=5000)
            self.assertEqual(r6.status, 200, r6.raw)
            self.assertEqual(r6.json["action"]["status"], "failed")
            self.assertEqual(Path(r6.json["state"]["config"]["lastApplied"]).resolve(), p1)
            fwd = [Path(x).resolve() for x in r6.json["state"]["history"]["forward"]]
            self.assertEqual(fwd, [p2], "failed redo must not consume the forward entry")
            self.assertEqual(Path(r6.json["state"]["history"]["current"]).resolve(), p1)
            self._ok(tp.action("simulate.apply", {"mode": "success"}))
            r7 = tp.action("ui.click", {"target": "overview.next"}, wait_ms=5000)
            self.assertEqual(r7.json["action"]["status"], "completed")
            self.assertEqual(Path(r7.json["state"]["config"]["lastApplied"]).resolve(), p2)

    def test_apply_failure_is_action_failed_no_history_growth(self):
        fixtures = self._fixture_dir(3)
        with h.TestProcess(seed_text=self._seed_for(fixtures), fixtures_dir=fixtures) as tp:
            self._wait_counts(tp, 3)
            j = self._ok(tp.action("simulate.apply", {"mode": "fail"}))
            self.assertEqual(j["action"]["result"], {"mode": "fail", "delayMs": 0})
            self.assertEqual(j["state"]["apply"]["behavior"], {"mode": "fail", "delayMs": 0})

            r = tp.action("ui.click", {"target": "overview.next"}, wait_ms=5000)
            j = self._ok(r, 200)
            self.assertEqual(j["action"]["status"], "failed", j)
            self.assertEqual(j["action"]["error"]["code"], "apply_failed")
            self.assertIs(j["action"]["result"]["applied"], False)
            st = j["state"]
            self.assertEqual(st["apply"]["attempts"], 1)
            self.assertEqual(st["apply"]["behavior"], {"mode": "fail", "delayMs": 0})
            self.assertIs(st["apply"]["last"]["ok"], False)
            self.assertEqual(st["history"], {"current": None, "entries": [], "forward": []})
            self.assertIs(st["rotation"]["busy"], False)
            self.assertEqual(st["config"]["lastApplied"], "")

            j = self._ok(tp.action("simulate.apply", {"mode": "success"}))
            self.assertEqual(j["action"]["result"], {"mode": "success", "delayMs": 0})
            r = tp.action("ui.click", {"target": "overview.next"}, wait_ms=5000)
            j = self._ok(r)
            self.assertEqual(j["action"]["status"], "completed")
            self.assertEqual(j["state"]["apply"]["attempts"], 2)
            self.assertIs(j["state"]["apply"]["last"]["ok"], True)
            self.assertEqual(len(j["state"]["history"]["entries"]), 1)

    def test_delayed_apply_returns_202_then_polls_and_rejects_concurrent_job(self):
        fixtures = self._fixture_dir(3)
        with h.TestProcess(seed_text=self._seed_for(fixtures), fixtures_dir=fixtures) as tp:
            self._wait_counts(tp, 3)
            j = self._ok(tp.action("simulate.apply", {"mode": "success", "delayMs": 800}))
            self.assertEqual(j["state"]["apply"]["behavior"], {"mode": "success", "delayMs": 800})
            rev_before = tp.state().json["revision"]

            r = tp.action("ui.click", {"target": "overview.next"}, wait_ms=50)
            j = self._ok(r, 202)
            self.assertEqual(j["action"]["status"], "running")
            self.assertIs(j["state"]["rotation"]["busy"], True)
            aid = j["action"]["id"]
            self.assertEqual(j.get("actionId"), aid)
            rev_running = j["state"]["revision"]

            # While the delayed job is in flight, a second job is rejected.
            for target in ("ui.click:overview.next", "ui.click:overview.prev"):
                name, tgt = target.split(":")
                r = tp.action(name, {"target": tgt}, wait_ms=50)
                self._err(r, 409, "busy")
                self.assertEqual(r.json["error"].get("activeActionId"), aid)

            # Long poll from the revision observed while busy wakes when the
            # delayed apply finishes.
            t0 = time.time()
            r = tp.state(f"sinceRevision={rev_running}&waitMs=4000", timeout=10)
            elapsed = time.time() - t0
            self.assertEqual(r.status, 200, r.raw)
            self.assertGreater(r.json["revision"], rev_running)
            self.assertLess(elapsed, 3.0)
            self.assertGreaterEqual(elapsed, 0.2, "long poll returned before the delayed apply could finish")
            self.assertGreaterEqual(r.json["revision"], rev_running)
            self.assertIs(r.json["rotation"]["busy"], False)
            self.assertEqual(r.json["apply"]["attempts"], 1)

            # Polling the action record reaches the final completed state.
            r = h.poll_action(tp, aid, timeout=5)
            self.assertEqual(r.status, 200, r.raw)
            self.assertEqual(r.json["action"]["status"], "completed")
            self.assertEqual(r.json["action"]["result"]["target"], "overview.next")
            self.assertIs(r.json["action"]["result"]["applied"], True)
            self.assertEqual(r.json["action"]["result"]["style"], "Fill")
            self.assertEqual(r.json["state"]["apply"]["attempts"], 1)
            self.assertIs(r.json["state"]["rotation"]["busy"], False)

            # A new job is accepted once the previous one finished.
            r = tp.action("ui.click", {"target": "overview.next"}, wait_ms=5000)
            j = self._ok(r, 200)
            self.assertEqual(j["action"]["status"], "completed")
            self.assertEqual(j["state"]["apply"]["attempts"], 2)

    def test_invalid_simulate_args_and_job_without_images(self):
        with h.TestProcess() as tp:
            for args, field in [
                ({"mode": "bogus"}, "mode"),
                ({"mode": 1}, "mode"),
                ({"mode": "success", "delayMs": -1}, "delayMs"),
                ({"mode": "success", "delayMs": 5001}, "delayMs"),
                ({"mode": "success", "delayMs": "x"}, "delayMs"),
            ]:
                with self.subTest(args=args):
                    r = tp.action("simulate.apply", args)
                    self._err(r, 422, "invalid_argument", field)
            self.assertEqual(
                tp.state().json["apply"]["behavior"], {"mode": "success", "delayMs": 0}
            )

            r = tp.action("simulate.apply", {"mode": "success", "delayMs": 0})
            self._ok(r, 200)

            r = tp.action("ui.click", {"target": "overview.next"}, wait_ms=5000)
            j = self._ok(r, 200)
            self.assertEqual(j["action"]["status"], "failed")
            self.assertEqual(j["action"]["error"]["code"], "no_pictures")
            self.assertEqual(j["state"]["apply"]["attempts"], 0)
            self.assertIsNone(j["state"]["apply"]["last"])
            self.assertEqual(j["state"]["history"], {"current": None, "entries": [], "forward": []})
            self.assertIs(j["state"]["rotation"]["busy"], False)

            # Invalid waitMs on POST /v1/actions is rejected cleanly.
            for q in ("waitMs=abc", "waitMs=-1", "waitMs=30001"):
                with self.subTest(q=q):
                    r = tp.request(
                        "POST",
                        "/v1/actions?" + q,
                        body={"name": "page.show", "args": {"page": 0}},
                    )
                    self._err(r, 422, "invalid_argument", "waitMs")
            # Invalid action payload shapes.
            self._err(tp.action("nope", {}), 404, "unknown_action")
            r = tp.request("POST", "/v1/actions", body=[])
            self._err(r, 422, "invalid_argument", "body")
            r = tp.request("POST", "/v1/actions", body={})
            self._err(r, 422, "invalid_argument", "name")
            r = tp.request("POST", "/v1/actions", body={"name": "page.show", "args": []})
            self._err(r, 422, "invalid_argument", "args")


if __name__ == "__main__":
    unittest.main()
