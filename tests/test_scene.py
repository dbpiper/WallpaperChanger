"""Desktop scenes: snapshot defaults/CRUD, exact apply, triggers, state machine."""
import json
import os
import shutil
import tempfile
import unittest
from pathlib import Path

from tests import wc_test_harness as h


class SceneTests(unittest.TestCase):
    def setUp(self):
        self.root = Path(tempfile.mkdtemp(prefix="wc-scene-"))
        self.addCleanup(lambda: shutil.rmtree(self.root, ignore_errors=True))
        self.a = self.root / "srcA"
        self.b = self.root / "srcB"
        self.c = self.root / "srcC"
        for i in range(2):
            h.make_png(self.a / f"a{i}.png", 400, 300, (200, 40 + 10 * i, 40))
            h.make_png(self.b / f"b{i}.png", 400, 300, (40, 40 + 10 * i, 200))
        h.make_png(self.c / "c0.png", 400, 300, (40, 200, 60))

    def _seed(self, overrides=None, folders=None):
        vals = {
            "language": "zh",
            "theme": "light",
            "interval_minutes": "10",
            "style": "Fill",
            "rotate_order": "0",
            "rotation_paused": "1",
            "auto_start": "0",
            "autostart_minimized": "1",
            "check_updates": "0",
            "recursive": "1",
            "sort": "0",
            "hotkey": "-1",
            "hotkey_prev": "-1",
            "display_mode": "0",
            "display_update": "0",
        }
        if overrides:
            vals.update({k: str(v) for k, v in overrides.items()})
        lines = [f"{k}={v}" for k, v in vals.items()]
        for f in (folders if folders is not None else [self.a, self.b]):
            lines.append("folder=" + str(f))
        return "\r\n".join(lines) + "\r\n"

    def _ok(self, r, status=200):
        self.assertEqual(r.status, status, r.raw)
        self.assertIs(r.json["ok"], True, r.raw)
        return r.json

    def _err(self, r, status, code):
        self.assertEqual(r.status, status, r.raw)
        self.assertIs(r.json["ok"], False, r.raw)
        self.assertEqual(r.json["error"]["code"], code, r.raw)
        return r.json

    def _wait_sources(self, tp, count=2):
        r = h.poll_state(
            tp,
            lambda j: len(j["sources"]) == count
            and all(s["pending"] is False for s in j["sources"]),
            timeout=10,
        )
        self.assertEqual(r.status, 200)

    def _scenes_state(self, tp):
        return tp.state().json["scenes"]

    def _item(self, scenes, sid):
        for it in scenes["list"]:
            if it["id"] == sid:
                return it
        return None

    def _scenes_json(self, tp):
        return json.loads((Path(tp.data_dir) / "scenes.json").read_text(encoding="utf-8"))

    def _norm(self, p):
        return os.path.normcase(os.path.realpath(str(p)))

    # ---- 1. default scene lifecycle ------------------------------------

    def test_default_scene_matches_live_config_and_restores_on_return(self):
        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            self._ok(tp.action("simulate.monitors", {"count": 2}))
            st = tp.state().json
            sc = st["scenes"]
            self.assertEqual(sc["activeSceneId"], "default")
            self.assertEqual(len(sc["list"]), 1)
            d = sc["list"][0]
            self.assertIs(d["isDefault"], True)
            self.assertIs(d["current"], True)
            self.assertIs(d["canDelete"], False)
            self.assertIs(d["menuDeleteEnabled"], False)
            self.assertTrue(d["menuDeleteTooltip"])
            snap = d["snapshot"]
            self.assertEqual(snap["style"], "Fill")
            self.assertEqual(snap["intervalMinutes"], 10)
            self.assertEqual(snap["rotateOrder"], 0)
            self.assertEqual(snap["displayMode"], 0)
            self.assertEqual(snap["displayUpdate"], 0)
            keys = {s["key"]: s["on"] for s in snap["sources"]}
            self.assertEqual(keys, {str(self.a): True, str(self.b): True})
            self.assertEqual(snap["displaySources"], [])
            # default snapshot starts as the current configuration
            cfg = st["config"]
            self.assertEqual(snap["aspectAware"], cfg["aspectAware"])
            self.assertEqual(snap["colorMode"], cfg["colorMode"])
            self.assertEqual(snap["colorRhythm"], cfg["colorRhythm"])
            self.assertEqual(snap["colorDim"], cfg["colorDim"])

            # cannot delete or rename the default scene
            self._err(tp.action("scene.delete", {"id": "default"}), 409, "default_protected")
            self._err(tp.action("scene.update", {"id": "default", "name": "x"}), 422, "default_protected")

            j = self._ok(tp.action("scene.create", {"name": "工作", "snapshot": {
                "style": "Fit", "intervalMinutes": 30, "rotateOrder": 1,
                "sources": [{"key": str(self.a), "on": False}, {"key": str(self.b), "on": True}],
            }}))
            sid = j["action"]["result"]["id"]
            # creating does not activate or touch the live config
            self.assertEqual(j["state"]["scenes"]["activeSceneId"], "default")
            self.assertEqual(j["state"]["config"]["style"], "Fill")
            self.assertEqual(j["state"]["config"]["intervalMinutes"], 10)

            j = self._ok(tp.action("scene.activate", {"id": sid}))
            cfg = j["state"]["config"]
            self.assertEqual(cfg["style"], "Fit")
            self.assertEqual(cfg["intervalMinutes"], 30)
            self.assertEqual(cfg["rotateOrder"], 1)
            self.assertEqual(cfg["disabledFolders"], [str(self.a)])
            ini = tp.read_ini()
            self.assertIn("style=Fit", ini)
            self.assertIn("interval_minutes=30", ini)
            self.assertIn("rotate_order=1", ini)
            self.assertIn("disabled=", ini)
            data = self._scenes_json(tp)
            self.assertEqual(data["active"], sid)

            # live editing while a user scene is active does not rewrite default
            self._ok(tp.action("page.show", {"page": 0}))
            self._ok(tp.action("ui.select", {"target": "overview.style", "index": 0}))
            self.assertEqual(tp.state().json["config"]["style"], "Fill")

            # returning to default restores the config captured when we left it
            j = self._ok(tp.action("scene.activate", {"id": "default"}))
            cfg = j["state"]["config"]
            self.assertEqual(cfg["style"], "Fill")
            self.assertEqual(cfg["intervalMinutes"], 10)
            self.assertEqual(cfg["rotateOrder"], 0)
            self.assertEqual(cfg["disabledFolders"], [])
            self.assertEqual(j["state"]["scenes"]["activeSceneId"], "default")
            self.assertEqual(self._scenes_json(tp)["active"], "default")

    def test_default_scene_update_snapshot_and_active_default_sync(self):
        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            j = self._ok(tp.action("scene.update", {"id": "default", "snapshot": {
                "style": "Stretch", "intervalMinutes": 60,
                "sources": [{"key": str(self.a), "on": True}, {"key": str(self.b), "on": False}],
            }}))
            self.assertEqual(j["state"]["config"]["style"], "Stretch")
            self.assertEqual(j["state"]["config"]["intervalMinutes"], 60)
            self.assertEqual(j["state"]["config"]["disabledFolders"], [str(self.b)])
            self.assertIn("style=Stretch", tp.read_ini())
            d = j["state"]["scenes"]["list"][0]
            self.assertEqual(d["snapshot"]["style"], "Stretch")
            self.assertEqual(d["snapshot"]["intervalMinutes"], 60)
            # while active, default equals live config: further live edits stay
            # only in config until persisted, and default tracks them
            self._ok(tp.action("page.show", {"page": 0}))
            self._ok(tp.action("ui.select", {"target": "overview.style", "index": 0}))
            self.assertEqual(tp.state().json["scenes"]["list"][0]["snapshot"]["style"], "Fill")

    # ---- 2. CRUD --------------------------------------------------------

    def test_crud_validation_delete_and_persistence_file(self):
        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            self._err(tp.action("scene.create", {"name": ""}), 422, "validation_failed")
            self._err(tp.action("scene.create", {"name": "   "}), 422, "validation_failed")
            self._err(tp.action("scene.create", {"name": "x" * 41}), 422, "validation_failed")
            self._err(tp.action("scene.create", {"name": "bad\nname"}), 422, "validation_failed")
            j = self._ok(tp.action("scene.create", {"name": "  工作  "}))
            sid = j["action"]["result"]["id"]
            self.assertEqual(j["action"]["result"]["name"], "工作")
            self._err(tp.action("scene.create", {"name": "工作"}), 422, "validation_failed")
            self._err(tp.action("scene.create", {"name": "default"}), 422, "validation_failed")
            self._err(tp.action("scene.create", {"name": "默认场景"}), 422, "validation_failed")
            self._err(tp.action("scene.create", {}), 422, "invalid_argument")

            # rename keeps id and active flag
            self._ok(tp.action("scene.activate", {"id": sid}))
            j = self._ok(tp.action("scene.update", {"id": sid, "name": "专注"}))
            self.assertEqual(j["action"]["result"]["name"], "专注")
            self.assertEqual(j["state"]["scenes"]["activeSceneId"], sid)
            self.assertEqual(self._item(j["state"]["scenes"], sid)["name"], "专注")
            self._err(tp.action("scene.update", {"id": sid, "name": ""}), 422, "validation_failed")

            # non-active delete leaves current alone
            j = self._ok(tp.action("scene.create", {"name": "游戏"}))
            other = j["action"]["result"]["id"]
            j = self._ok(tp.action("scene.delete", {"id": other}))
            self.assertEqual(j["state"]["scenes"]["activeSceneId"], sid)
            self.assertIsNone(self._item(j["state"]["scenes"], other))
            self._err(tp.action("scene.delete", {"id": other}), 404, "not_found")

            # active delete switches back to default and applies default snapshot
            self._ok(tp.action("scene.update", {"id": sid, "snapshot": {"style": "Span"}}))
            self.assertEqual(tp.state().json["config"]["style"], "Span")
            j = self._ok(tp.action("scene.delete", {"id": sid}))
            self.assertEqual(j["state"]["scenes"]["activeSceneId"], "default")
            self.assertEqual(j["state"]["config"]["style"], "Fill")
            self.assertEqual([s["name"] for s in j["state"]["scenes"]["list"]], ["默认场景"])
            self.assertEqual(self._scenes_json(tp)["active"], "default")
            self.assertEqual(self._scenes_json(tp)["scenes"], [])

            # file persists list/active state; .bak appears after replacement
            self._ok(tp.action("scene.create", {"name": "夜间"}))
            data = self._scenes_json(tp)
            self.assertEqual([s["name"] for s in data["scenes"]], ["夜间"])
            act = self._ok(tp.action("scene.activate", {"id": data["scenes"][0]["id"]}))
            self.assertEqual(self._scenes_json(tp)["active"], data["scenes"][0]["id"])
            self.assertTrue((Path(tp.data_dir) / "scenes.json.bak").exists())
            # snapshots never carry manual-picker fields
            text = (Path(tp.data_dir) / "scenes.json").read_text(encoding="utf-8")
            self.assertNotIn("manualPicked", text)
            self.assertNotIn("manual_picked", text)
            self.assertNotIn("sort", text.lower().replace("aspectaware", ""))

    def test_scene_list_and_activation_errors(self):
        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            j = self._ok(tp.action("scene.list"))
            res = j["action"]["result"]
            self.assertEqual(res["activeSceneId"], "default")
            self.assertEqual(res["count"], 1)
            self.assertEqual(res["items"][0]["id"], "default")
            self._err(tp.action("scene.activate", {"id": "nope"}), 404, "not_found")
            self._err(tp.action("scene.update", {"id": "nope", "name": "x"}), 404, "not_found")
            self._err(tp.action("scene.validate", {"id": "nope"}), 404, "not_found")
            # invalid arguments are rejected
            self._err(tp.action("scene.simulate", {"now": "not-a-time"}), 422, "invalid_argument")
            self._err(tp.action("scene.simulate", {"power": "solar"}), 422, "invalid_argument")
            self._err(tp.action("scene.simulate", {"now": {"date": "bad", "hour": 1, "minute": 0}}),
                      422, "invalid_argument")
            self._err(tp.action("scene.formClose", {}), 409, "no_form")
            self._err(tp.action("scene.formSave", {}), 409, "no_form")
            self._err(tp.action("scene.formBind", {"monitor": "mock-display-1"}), 409, "no_form")

    # ---- 3. snapshot apply exactness -----------------------------------

    def test_snapshot_apply_only_touches_listed_fields(self):
        seed = self._seed(overrides={
            "language": "en", "theme": "dark", "interval_minutes": "10",
            "style": "Fill", "rotate_order": "0", "hotkey": "3", "hotkey_prev": "4",
            "check_updates": "1", "recursive": "0", "sort": "2",
            "rotation_paused": "1", "aspect_aware": "0", "color_mode": "0",
            "color_slide": "0", "color_rhythm": "1", "color_dim": "1",
            "display_mode": "0", "display_update": "0", "display_next": "",
        })
        with h.TestProcess(seed_text=seed, fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            self._ok(tp.action("page.show", {"page": 0}))
            self._ok(tp.action("manual.set", {"paths": [str(self.a / "a0.png")]}))
            before = tp.state().json["config"]
            j = self._ok(tp.action("scene.create", {"name": "全量", "snapshot": {
                "style": "Span", "intervalMinutes": 60, "rotateOrder": 2,
                "aspectAware": True, "colorMode": True, "colorSlide": True,
                "colorRhythm": False, "colorDim": False,
                "displayMode": "independent", "displayUpdate": "sequential",
                "sources": [{"key": str(self.a), "on": False}, {"key": str(self.b), "on": True}],
            }}))
            sid = j["action"]["result"]["id"]
            j = self._ok(tp.action("scene.activate", {"id": sid}))
            cfg = j["state"]["config"]
            self.assertEqual(cfg["style"], "Span")
            self.assertEqual(cfg["intervalMinutes"], 60)
            self.assertEqual(cfg["rotateOrder"], 2)
            self.assertIs(cfg["aspectAware"], True)
            self.assertIs(cfg["colorMode"], True)
            self.assertIs(cfg["colorSlide"], True)
            self.assertIs(cfg["colorRhythm"], False)
            self.assertIs(cfg["colorDim"], False)
            self.assertEqual(cfg["disabledFolders"], [str(self.a)])
            # Span forces shared + together, and independent was normalized
            self.assertEqual(cfg["displayMode"], 0)
            self.assertEqual(cfg["displayUpdate"], 0)
            snap = self._item(j["state"]["scenes"], sid)["snapshot"]
            self.assertEqual(snap["displayMode"], 0)
            self.assertEqual(snap["displayUpdate"], 0)

            # untouched fields
            self.assertEqual(cfg["folders"], before["folders"])
            self.assertEqual(cfg["manualPicked"], before["manualPicked"])
            self.assertEqual(cfg["language"], "en")
            self.assertEqual(cfg["theme"], "dark")
            self.assertEqual(cfg["hotkey"], 3)
            self.assertEqual(cfg["hotkeyPrev"], 4)
            self.assertIs(cfg["checkUpdates"], True)
            self.assertIs(cfg["recursive"], False)
            self.assertEqual(cfg["sortPicker"], 2)
            self.assertIs(cfg["rotationPaused"], True)
            self.assertEqual(cfg["lastApplied"], before["lastApplied"])
            self.assertEqual(cfg["displayNext"], before["displayNext"])
            self.assertEqual(cfg["monitorLastApplied"], before["monitorLastApplied"])
            self.assertEqual(j["state"]["history"]["entries"], [])
            self.assertEqual(j["state"]["apply"]["attempts"], 0)
            ini = tp.read_ini()
            for line in ["language=en", "theme=dark", "hotkey=3", "hotkey_prev=4",
                         "check_updates=1", "recursive=0", "sort=2", "rotation_paused=1",
                         "aspect_aware=1", "color_mode=1", "color_slide=1",
                         "color_rhythm=0", "color_dim=0", "style=Span",
                         "interval_minutes=60", "rotate_order=2"]:
                self.assertIn(line, ini, line)
            # paused: no timer started by applying a scene
            self.assertIs(j["state"]["rotation"]["timerEnabled"], False)
            self.assertIsNone(j["state"]["rotation"]["nextSwitchAt"])

    def test_applying_scene_restarts_timer_only_when_not_paused(self):
        with h.TestProcess(seed_text=self._seed({"rotation_paused": "0"}),
                           fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            j = self._ok(tp.action("scene.create", {"name": "快", "snapshot": {"intervalMinutes": 5}}))
            sid = j["action"]["result"]["id"]
            j = self._ok(tp.action("scene.activate", {"id": sid}))
            self.assertIs(j["state"]["config"]["rotationPaused"], False)
            self.assertIs(j["state"]["rotation"]["timerEnabled"], True)
            self.assertIsNotNone(j["state"]["rotation"]["nextSwitchAt"])
            self.assertEqual(j["state"]["config"]["intervalMinutes"], 5)

    # ---- 4. sources boundary -------------------------------------------

    def test_current_scene_can_be_reactivated_to_clear_drift(self):
        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            j = self._ok(tp.action("scene.create", {"name": "工作", "snapshot": {
                "intervalMinutes": 30,
                "sources": [{"key": str(self.a), "on": True}, {"key": str(self.b), "on": False}],
            }}))
            sid = j["action"]["result"]["id"]
            j = self._ok(tp.action("scene.activate", {"id": sid}))
            item = self._item(j["state"]["scenes"], sid)
            self.assertIs(item["current"], True)
            self.assertIs(item["drift"], False)
            self.assertIs(item["menuActivateEnabled"], True)
            self.assertTrue(item["menuActivateTooltip"])
            self.assertEqual([self._norm(x) for x in j["state"]["config"]["disabledFolders"]],
                             [self._norm(self.b)])

            # Changing settings after the scene was applied marks drift, and
            # the activate menu item stays clickable on the current row.
            self._ok(tp.action("sources.setEnabled", {"path": str(self.a), "enabled": False}))
            self._ok(tp.action("sources.setEnabled", {"path": str(self.b), "enabled": True}))
            item = self._item(self._scenes_state(tp), sid)
            self.assertIs(item["drift"], True)
            self.assertIn("应用该场景设置", " ".join(item["badges"]))
            self.assertIs(item["menuActivateEnabled"], True)
            self.assertTrue(item["menuActivateTooltip"])

            # Re-activating the current scene reapplies its snapshot over the
            # live edits and clears the drift badge without changing active.
            j = self._ok(tp.action("scene.activate", {"id": sid}))
            item = self._item(j["state"]["scenes"], sid)
            self.assertEqual(j["state"]["scenes"]["activeSceneId"], sid)
            self.assertIs(item["drift"], False)
            self.assertFalse(any("应用该场景设置" in b for b in item["badges"]))
            self.assertEqual([self._norm(x) for x in j["state"]["config"]["disabledFolders"]],
                             [self._norm(self.b)])
            self.assertEqual(j["state"]["config"]["intervalMinutes"], 30)


    def test_source_states_manual_picked_and_missing_source_warnings(self):
        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            j = self._ok(tp.action("scene.create", {"name": "只留B", "snapshot": {
                "sources": [{"key": str(self.a), "on": False}, {"key": str(self.b), "on": True}],
            }}))
            sid = j["action"]["result"]["id"]
            # a source added after the scene snapshot keeps its live state
            self._ok(tp.action("sources.add", {"path": str(self.c)}))
            self._wait_sources(tp, 3)
            j = self._ok(tp.action("scene.activate", {"id": sid}))
            enabled = {self._norm(s["path"]) for s in j["state"]["sources"] if s["enabled"]}
            self.assertEqual(enabled, {self._norm(self.b), self._norm(self.c)})
            self.assertEqual([self._norm(x) for x in j["state"]["config"]["disabledFolders"]],
                             [self._norm(self.a)])

            # c is not in this scene's snapshot: toggling it off and applying
            # the scene again leaves its live state alone
            self._ok(tp.action("sources.setEnabled", {"path": str(self.c), "enabled": False}))
            j = self._ok(tp.action("scene.activate", {"id": sid}))
            enabled = {self._norm(s["path"]) for s in j["state"]["sources"] if s["enabled"]}
            self.assertEqual(enabled, {self._norm(self.b)}, "c stays disabled, not in snapshot")
            # default was captured when we first left it (a, b, c enabled)
            j = self._ok(tp.action("scene.activate", {"id": "default"}))
            enabled = {self._norm(s["path"]) for s in j["state"]["sources"] if s["enabled"]}
            self.assertEqual(enabled, {self._norm(self.a), self._norm(self.b), self._norm(self.c)})
            self._ok(tp.action("scene.activate", {"id": sid}))

            # removing a source referenced by the scene produces a warning
            self._ok(tp.action("sources.remove", {"path": str(self.a)}))
            self._wait_sources(tp, 2)
            sc = tp.state().json["scenes"]
            item = self._item(sc, sid)
            self.assertIs(item["warn"], True)
            self.assertGreaterEqual(len(item["warnings"]), 1)
            self.assertTrue(any(d["warn"] for d in item["details"]))
            # applying a scene with a missing source still works
            j = self._ok(tp.action("scene.activate", {"id": sid}))
            self.assertEqual(j["state"]["scenes"]["activeSceneId"], sid)

            # manual picked and sort are never touched
            self._ok(tp.action("page.show", {"page": 0}))
            mp = self._ok(tp.action("manual.set", {"paths": [str(self.b / "b0.png")]}))
            before = mp["state"]["config"]
            self._ok(tp.action("scene.activate", {"id": "default"}))
            self._ok(tp.action("scene.activate", {"id": sid}))
            after = tp.state().json["config"]
            self.assertEqual(after["manualPicked"], before["manualPicked"])
            self.assertEqual(after["sortPicker"], before["sortPicker"])

    def test_display_bindings_applied_and_preserved_across_topology(self):
        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            self._ok(tp.action("simulate.monitors", {"count": 2}))
            snap = {
                "displayMode": "independent", "displayUpdate": "sequential",
                "displaySources": [
                    {"monitorId": "mock-display-1", "sources": [str(self.a)]},
                    {"monitorId": "mock-display-2", "sources": [str(self.b)]},
                    {"monitorId": "mock-display-9", "sources": [str(self.a)]},
                ],
            }
            j = self._ok(tp.action("scene.create", {"name": "双屏", "snapshot": snap}))
            sid = j["action"]["result"]["id"]
            j = self._ok(tp.action("scene.activate", {"id": sid}))
            cfg = j["state"]["config"]
            self.assertEqual(cfg["displayMode"], 1)
            self.assertEqual(cfg["displayUpdate"], 1)
            items = j["state"]["displays"]["items"]
            self.assertEqual([self._norm(x) for x in items[0]["sources"]], [self._norm(self.a)])
            self.assertEqual([self._norm(x) for x in items[1]["sources"]], [self._norm(self.b)])
            ini = tp.read_ini()
            self.assertEqual(ini.count("display_sources="), 3)
            sc = j["state"]["scenes"]
            stored = self._item(sc, sid)["snapshot"]["displaySources"]
            self.assertIn("mock-display-9", [b["monitorId"] for b in stored])
            self.assertIn("未连接", " ".join(d["text"] for d in self._item(sc, sid)["details"]))

            # fewer monitors: bindings and independent value kept, runtime falls
            # back to shared/together without crashing
            j = self._ok(tp.action("simulate.monitors", {"count": 1}))
            self.assertIs(j["state"]["displays"]["available"], False)
            self.assertEqual(len(j["state"]["displays"]["items"]), 1)
            stored = self._item(j["state"]["scenes"], sid)["snapshot"]["displaySources"]
            self.assertEqual(len(stored), 3)
            # a new display (no entry) follows the global pool
            j = self._ok(tp.action("simulate.monitors", {"count": 3}))
            items = j["state"]["displays"]["items"]
            self.assertEqual(items[2]["sources"], [])

            # scene switching after topology changes stays consistent
            self._ok(tp.action("scene.activate", {"id": "default"}))
            j = self._ok(tp.action("scene.activate", {"id": sid}))
            self.assertEqual(j["state"]["scenes"]["activeSceneId"], sid)
            items = j["state"]["displays"]["items"]
            self.assertEqual([self._norm(x) for x in items[0]["sources"]], [self._norm(self.a)])
            self.assertEqual([self._norm(x) for x in items[1]["sources"]], [self._norm(self.b)])
            self.assertEqual(items[2]["sources"], [])

    def test_binding_to_disabled_or_missing_source_warns_and_falls_back(self):
        with h.TestProcess(seed_text=self._seed({"rotation_paused": "0"}),
                           fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            self._ok(tp.action("simulate.monitors", {"count": 2}))
            j = self._ok(tp.action("scene.create", {"name": "源失配", "snapshot": {
                "displayMode": "independent",
                "sources": [{"key": str(self.a), "on": False}, {"key": str(self.b), "on": True}],
                "displaySources": [{"monitorId": "mock-display-1", "sources": [str(self.a)]}],
            }}))
            sid = j["action"]["result"]["id"]
            item = self._item(j["state"]["scenes"], sid)
            self.assertIs(item["warn"], True)
            self.assertTrue(any(d["warn"] for d in item["details"]))
            j = self._ok(tp.action("scene.activate", {"id": sid}))
            items = j["state"]["displays"]["items"]
            # the stored binding is kept, but the disabled source does not take part
            self.assertEqual([self._norm(x) for x in items[0]["sources"]], [self._norm(self.a)])
            self.assertIn("全部源", items[0]["bindText"])
            stored = self._item(j["state"]["scenes"], sid)["snapshot"]["displaySources"]
            self.assertEqual([self._norm(x) for x in stored[0]["sources"]], [self._norm(self.a)])
            # runtime falls back to the global pool (only b is enabled)
            self._ok(tp.action("page.show", {"page": 0}))
            j = self._ok(tp.action("ui.click", {"target": "overview.next"}, wait_ms=5000))
            self.assertEqual(j["action"]["status"], "completed", j)
            cur = j["state"]["displays"]["items"][0]["current"]
            self.assertTrue(cur and Path(cur).name.startswith("b"), cur)

    def test_shared_mode_ignores_stale_display_bindings_and_unbound_disabled_sources(self):
        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            self._ok(tp.action("simulate.monitors", {"count": 2}))
            # Shared scene carrying an old binding to a source disabled in this
            # scene: bindings are unused in shared mode, so no warning at all.
            j = self._ok(tp.action("scene.create", {"name": "共享旧绑定", "snapshot": {
                "displayMode": "shared",
                "sources": [{"key": str(self.a), "on": True}, {"key": str(self.b), "on": False}],
                "displaySources": [{"monitorId": "mock-display-1", "sources": [str(self.b)]}],
            }}))
            sid = j["action"]["result"]["id"]
            item = self._item(j["state"]["scenes"], sid)
            self.assertIs(item["warn"], False)
            self.assertFalse(any(d["warn"] for d in item["details"]))
            disp = [d for d in item["details"] if d["label"] == "显示器"][0]
            self.assertIn("所有显示器共用一张", disp["text"])
            self.assertNotIn("个源", disp["text"])
            self.assertFalse(any("跟随全局" in d["text"] for d in item["details"]))

            # Independent scene bound to an enabled source: unbound disabled
            # sources alone never trigger the warning.
            j = self._ok(tp.action("scene.create", {"name": "独立正常", "snapshot": {
                "displayMode": "independent",
                "sources": [{"key": str(self.a), "on": True}, {"key": str(self.b), "on": False}],
                "displaySources": [{"monitorId": "mock-display-1", "sources": [str(self.a)]}],
            }}))
            item = self._item(j["state"]["scenes"], j["action"]["result"]["id"])
            self.assertIs(item["warn"], False)
            self.assertFalse(any(d["warn"] for d in item["details"]))

    def test_scene_form_new_edit_validation_and_fill_current(self):
        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            j = self._ok(tp.action("scene.formOpen", {}))
            res = j["action"]["result"]
            self.assertIs(res["isNew"], True)
            self.assertIs(res["isDefault"], False)
            form = j["state"]["scenes"]["form"]
            self.assertIs(form["isNew"], True)
            self.assertEqual(form["name"], "")
            keys = {s["key"]: s["on"] for s in form["snapshot"]["sources"]}
            self.assertEqual(keys, {str(self.a): True, str(self.b): True})

            # live validation on save failure keeps the form open with errors
            self._err(tp.action("scene.formSave", {}), 422, "validation_failed")
            form = tp.state().json["scenes"]["form"]
            self.assertIsNotNone(form)
            self.assertTrue(form["errorText"])
            self._ok(tp.action("scene.formName", {"name": "   "}))
            self._err(tp.action("scene.formSave", {}), 422, "validation_failed")
            self._ok(tp.action("scene.formName", {"name": "表单新建"}))
            j = self._ok(tp.action("scene.formSave", {}))
            sid = j["action"]["result"]["id"]
            self.assertEqual(j["action"]["result"]["name"], "表单新建")
            self.assertIsNone(j["state"]["scenes"]["form"])
            self.assertEqual(j["state"]["scenes"]["activeSceneId"], "default")
            self.assertEqual(self._item(j["state"]["scenes"], sid)["name"], "表单新建")

            # default form hides triggers and saves the default snapshot
            j = self._ok(tp.action("scene.formOpen", {"id": "default"}))
            form = j["state"]["scenes"]["form"]
            self.assertIs(form["isDefault"], True)
            self.assertEqual(form["conditions"], [])
            self.assertFalse(form["snapshot"]["style"] == "Stretch")
            self._ok(tp.action("scene.formClose", {}))

            # edit form keeps name; fill current refreshes snapshot fields only
            j = self._ok(tp.action("scene.formOpen", {"id": sid}))
            form = j["state"]["scenes"]["form"]
            self.assertEqual(form["name"], "表单新建")
            self._ok(tp.action("scene.formClose", {}))
            self._ok(tp.action("scene.activate", {"id": sid}))
            self._ok(tp.action("scene.update", {"id": sid, "snapshot": {"style": "Fit"}}))
            self._ok(tp.action("page.show", {"page": 0}))
            self._ok(tp.action("ui.select", {"target": "overview.style", "index": 0}))
            j = self._ok(tp.action("scene.formOpen", {"id": sid}))
            form = j["state"]["scenes"]["form"]
            self.assertEqual(form["snapshot"]["style"], "Fit")
            j = self._ok(tp.action("scene.formFillCurrent", {}))
            form = j["state"]["scenes"]["form"]
            self.assertEqual(form["snapshot"]["style"], "Fill")
            self.assertEqual(form["name"], "表单新建")
            self._ok(tp.action("scene.formClose", {}))

    def test_binding_picker_context_uses_draft_sources_only(self):
        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            self._ok(tp.action("simulate.monitors", {"count": 2}))
            j = self._ok(tp.action("scene.create", {"name": "草稿", "snapshot": {
                "sources": [{"key": str(self.a), "on": False}, {"key": str(self.b), "on": True}],
            }}))
            sid = j["action"]["result"]["id"]
            self._ok(tp.action("scene.formOpen", {"id": sid}))
            state = tp.state().json
            form = state["scenes"]["form"]
            opts = {b["monitorId"]: b["tokens"] for b in form["bindOptions"]}
            self.assertEqual(opts["mock-display-1"], [str(self.b)])
            ini_before = tp.read_ini()
            cfg_before = state["config"]
            disp_before = state["displays"]

            # tokens outside the draft's enabled sources are rejected
            self._err(tp.action("scene.formBind", {"monitor": "mock-display-1",
                                                    "tokens": [str(self.a)]}),
                      422, "not_in_options")
            j = self._ok(tp.action("scene.formBind", {"monitor": "mock-display-1",
                                                       "tokens": [str(self.b)]}))
            res = j["action"]["result"]
            self.assertEqual(res["options"], [str(self.b)])
            self.assertEqual(res["bound"], [str(self.b)])
            form = j["state"]["scenes"]["form"]
            stored = {b["monitorId"]: b["sources"] for b in form["snapshot"]["displaySources"]}
            self.assertEqual(stored["mock-display-1"], [str(self.b)])
            # only the dialog draft changed: Config, ini and display page intact
            self.assertEqual(j["state"]["config"], cfg_before)
            self.assertEqual(j["state"]["displays"], disp_before)
            self.assertEqual(tp.read_ini(), ini_before)
            # saving the form commits the binding
            j = self._ok(tp.action("scene.formSave", {}))
            self.assertEqual(self._item(j["state"]["scenes"], sid)["snapshot"]["displaySources"],
                             [{"monitorId": "mock-display-1", "sources": [str(self.b)]}])

    # ---- 6. conflict validation -----------------------------------------

    def _time(self, start, end, days=None):
        return {"type": "time", "days": days or ["mon", "tue", "wed", "thu", "fri"],
                "start": start, "end": end}

    def _trig(self, conditions, combine="all"):
        return {"combine": combine, "conditions": conditions}

    def test_conflict_matrix_time(self):
        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            # baseline scene: workdays 09:00-18:00
            j = self._ok(tp.action("scene.create", {
                "name": "白天", "triggers": self._trig([self._time("09:00", "18:00")])}))
            day_id = j["action"]["result"]["id"]

            # overlap on same day -> rejected
            self._err(tp.action("scene.create", {
                "name": "重叠", "triggers": self._trig([self._time("17:00", "20:00")])}),
                422, "validation_failed")
            # boundary touching counts as overlap
            self._err(tp.action("scene.create", {
                "name": "相接", "triggers": self._trig([self._time("18:00", "21:00")])}),
                422, "validation_failed")
            # crossing midnight into a day the other scene covers
            self._err(tp.action("scene.create", {
                "name": "跨夜", "triggers": self._trig([self._time("23:00", "10:00", ["mon"])])}),
                422, "validation_failed")
            # non-overlapping same day is fine
            j = self._ok(tp.action("scene.create", {
                "name": "晚间", "triggers": self._trig([self._time("19:00", "22:00")])}))
            eve_id = j["action"]["result"]["id"]
            # weekend-only 09:00-18:00 does not overlap a workday scene
            self._ok(tp.action("scene.create", {
                "name": "周末白天", "triggers": self._trig([self._time("09:00", "18:00", ["sat", "sun"])])}))

            # validate returns conflicts with scene ids/names/messages
            j = self._ok(tp.action("scene.validate", {
                "name": "预检", "triggers": self._trig([self._time("18:00", "18:30")])}))
            res = j["action"]["result"]
            self.assertIs(res["valid"], False)
            self.assertGreaterEqual(len(res["conflicts"]), 1)
            c = res["conflicts"][0]
            self.assertEqual(c["sceneId"], day_id)
            self.assertIn("白天", c["sceneName"])
            self.assertTrue(c["message"])
            # edit existing scene excludes itself
            res = self._ok(tp.action("scene.validate", {
                "id": eve_id, "triggers": self._trig([self._time("19:00", "22:00")])}))
            self.assertIs(res["action"]["result"]["valid"], True)

    def test_conflict_matrix_foreground_and_power(self):
        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            self._ok(tp.action("scene.create", {
                "name": "chrome", "triggers": self._trig([{"type": "foreground", "exe": "chrome.exe"}])}))
            # same exe (case-insensitive) conflicts; a different one does not
            self._err(tp.action("scene.create", {
                "name": "chrome2", "triggers": self._trig([{"type": "foreground", "exe": "CHROME.EXE"}])}),
                422, "validation_failed")
            self._ok(tp.action("scene.create", {
                "name": "code", "triggers": self._trig([{"type": "foreground", "exe": "code.exe"}])}))
        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            self._ok(tp.action("scene.create", {
                "name": "电池", "triggers": self._trig([{"type": "power", "state": "battery"}])}))
            self._err(tp.action("scene.create", {
                "name": "电池2", "triggers": self._trig([{"type": "power", "state": "battery"}])}),
                422, "validation_failed")
            self._ok(tp.action("scene.create", {
                "name": "交流", "triggers": self._trig([{"type": "power", "state": "ac"}])}))
            # a time-only scene can co-hold with a power-only scene -> conflict
            self._err(tp.action("scene.create", {
                "name": "工作", "triggers": self._trig([self._time("09:00", "18:00")])}),
                422, "validation_failed")

    def test_any_or_branches_and_cross_type_compatibility(self):
        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            # scene A: any(time 09-18 weekdays, foreground code.exe)
            j = self._ok(tp.action("scene.create", {
                "name": "A", "triggers": self._trig([
                    self._time("09:00", "18:00"), {"type": "foreground", "exe": "code.exe"}], "any")}))
            # a branch that can hold together with one of A's branches conflicts
            self._err(tp.action("scene.create", {
                "name": "B", "triggers": self._trig([{"type": "foreground", "exe": "code.exe"}])}),
                422, "validation_failed")
            self._err(tp.action("scene.create", {
                "name": "C", "triggers": self._trig([{"type": "power", "state": "ac"}])}),
                422, "validation_failed")
            # an all-branch conflicting with the time branch through both time
            # and a different exe conflicts via the time branch
            self._err(tp.action("scene.create", {
                "name": "E", "triggers": self._trig([
                    self._time("10:00", "11:00"), {"type": "foreground", "exe": "notepad.exe"}])}),
                422, "validation_failed")
            # an all-branch that contradicts both of A's branches is allowed
            self._ok(tp.action("scene.create", {
                "name": "D", "triggers": self._trig([
                    {"type": "foreground", "exe": "notepad.exe"},
                    self._time("20:00", "23:00")])}))
            self._ok(tp.action("scene.create", {
                "name": "夜里编码", "triggers": self._trig([
                    self._time("20:00", "23:00"), {"type": "foreground", "exe": "vim.exe"}])}))

    def test_self_contradictions_are_rejected(self):
        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            cases = [
                ("exe", self._trig([
                    {"type": "foreground", "exe": "chrome.exe"},
                    {"type": "foreground", "exe": "notepad.exe"}], "all")),
                ("power", self._trig([
                    {"type": "power", "state": "ac"},
                    {"type": "power", "state": "battery"}], "all")),
                ("time", self._trig([
                    self._time("09:00", "12:00"),
                    self._time("14:00", "16:00")], "all")),
            ]
            for kind, trig in cases:
                with self.subTest(kind=kind):
                    self._err(tp.action("scene.create", {"name": "矛盾" + kind, "triggers": trig}),
                              422, "validation_failed")
                    j = self._ok(tp.action("scene.validate", {"name": "矛盾" + kind, "triggers": trig}))
                    self.assertIs(j["action"]["result"]["valid"], False)
                    self.assertGreaterEqual(j["action"]["result"]["firstErrorCondition"], 0)
            # same conditions under any are satisfiable
            j = self._ok(tp.action("scene.create", {"name": "任一", "triggers": self._trig([
                {"type": "power", "state": "ac"}, {"type": "power", "state": "battery"}], "any")}))
            self.assertIsNotNone(j["action"]["result"]["id"])
            # too many conditions (>8, all distinct) rejected
            conds = [{"type": "foreground", "exe": f"app{i}.exe"} for i in range(9)]
            r = tp.action("scene.create", {"name": "太多", "triggers": self._trig(conds)})
            self.assertEqual(r.status, 422, r.raw)
            self.assertEqual(r.json["error"]["code"], "validation_failed")

    def test_conflict_message_names_the_other_scene_and_condition(self):
        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            self._ok(tp.action("scene.create", {
                "name": "工作时段", "triggers": self._trig([self._time("09:00", "18:00")])}))
            r = tp.action("scene.create", {
                "name": "加班", "triggers": self._trig([self._time("17:30", "21:00")])})
            self.assertEqual(r.status, 422, r.raw)
            msg = r.json["error"]["message"]
            self.assertIn("工作时段", msg)
            self.assertIn("17:30", msg)
            self.assertIn("09:00", msg)

            # editing a scene into a new conflict is rejected; the old version stays
            j = self._ok(tp.action("scene.create", {"name": "夜间", "triggers": self._trig([
                self._time("21:00", "23:00")])}))
            nid = j["action"]["result"]["id"]
            r = tp.action("scene.update", {"id": nid, "triggers": self._trig([
                self._time("10:00", "11:00")])})
            self.assertEqual(r.status, 422, r.raw)
            self.assertIn("工作时段", r.json["error"]["message"])
            stored = self._item(tp.state().json["scenes"], nid)
            self.assertEqual(stored["triggers"]["conditions"][0]["start"], "21:00")
        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            # foreground conflict mentions the exe
            self._ok(tp.action("scene.create", {
                "name": "浏览器", "triggers": self._trig([{"type": "foreground", "exe": "chrome.exe"}])}))
            r = tp.action("scene.create", {
                "name": "浏览器2", "triggers": self._trig([{"type": "foreground", "exe": "chrome.exe"}])})
            self.assertEqual(r.status, 422, r.raw)
            msg = r.json["error"]["message"]
            self.assertIn("浏览器", msg)
            self.assertIn("chrome.exe", msg)

    def _sim(self, tp, date="2027-01-05", hour=10, minute=0, exe="", power="ac"):
        j = self._ok(tp.action("scene.simulate", {
            "now": {"date": date, "hour": hour, "minute": minute},
            "exe": exe, "power": power}))
        return j["action"]["result"]

    def test_state_machine_edges_manual_hold_and_modal_deferral(self):
        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            # scene X: weekdays 09:00-18:00; scene Y: foreground code.exe
            # X and Y would conflict, so give X the power=ac constraint instead:
            # X: weekdays 09:00-18:00 AND ac; Y: foreground code.exe -> still can
            # co-hold; make X and Y mutually exclusive by power.
            j = self._ok(tp.action("scene.create", {"name": "白天", "triggers": self._trig([
                self._time("09:00", "18:00"), {"type": "power", "state": "ac"}])}))
            x_id = j["action"]["result"]["id"]
            j = self._ok(tp.action("scene.create", {"name": "电池模式", "triggers": self._trig([
                {"type": "power", "state": "battery"}])}))
            y_id = j["action"]["result"]["id"]

            # no -> X: applied on rising edge
            self._sim(tp, hour=10, power="ac")
            j = self._ok(tp.action("scene.tick", {}))
            res = j["action"]["result"]
            self.assertEqual(res["activeSceneId"], x_id)
            self.assertEqual(res["lastSatisfied"], x_id)
            self.assertEqual(res["autoBase"], "default")
            self.assertIs(res["manualHold"], False)
            self.assertEqual(j["state"]["config"]["style"], "Fill")
            self.assertIn("scene apply:", tp.read_log())

            # X stays X: repeated tick does not re-apply or move
            rev = j["state"]["revision"]
            j2 = self._ok(tp.action("scene.tick", {}))
            self.assertEqual(j2["action"]["result"]["activeSceneId"], x_id)
            self.assertEqual(j2["state"]["revision"], rev, "steady state must not churn state")

            # manual pick while X is satisfied sets manualHold
            j = self._ok(tp.action("scene.activate", {"id": "default"}))
            self.assertEqual(j["state"]["scenes"]["activeSceneId"], "default")
            self.assertIs(j["state"]["scenes"]["manualHold"], True)
            # X stays satisfied -> tick keeps the manual scene
            j = self._ok(tp.action("scene.tick", {}))
            self.assertEqual(j["action"]["result"]["activeSceneId"], "default")
            self.assertIs(j["action"]["result"]["manualHold"], True)
            # X -> none (battery + still time? use 20:00 to drop time edge)
            self._sim(tp, hour=20, power="ac")
            j = self._ok(tp.action("scene.tick", {}))
            res = j["action"]["result"]
            self.assertEqual(res["activeSceneId"], "default")
            self.assertEqual(res["lastSatisfied"], "")
            self.assertIs(res["manualHold"], False)

            # X -> Y direct switch
            self._sim(tp, hour=10, power="ac")
            j = self._ok(tp.action("scene.tick", {}))
            self.assertEqual(j["action"]["result"]["activeSceneId"], x_id)
            self._sim(tp, hour=10, power="battery")
            j = self._ok(tp.action("scene.tick", {}))
            res = j["action"]["result"]
            self.assertEqual(res["activeSceneId"], y_id)
            self.assertEqual(res["lastSatisfied"], y_id)
            self.assertIs(res["manualHold"], False)
            # Y -> none restores the recorded baseline (default)
            self._sim(tp, hour=10, power="ac")
            self._sim(tp, hour=20, power="ac")
            j = self._ok(tp.action("scene.tick", {}))
            res = j["action"]["result"]
            self.assertEqual(res["activeSceneId"], "default")
            self.assertEqual(res["lastSatisfied"], "")
            # auto baseline uses the non-auto scene active before the trigger
            j = self._ok(tp.action("scene.activate", {"id": y_id}))  # manual, nothing satisfied
            self.assertIs(j["state"]["scenes"]["manualHold"], False)
            j = self._ok(tp.action("scene.activate", {"id": "default"}))
            self._sim(tp, hour=10, power="ac")
            j = self._ok(tp.action("scene.tick", {}))
            self.assertEqual(j["action"]["result"]["activeSceneId"], x_id)
            self.assertEqual(j["action"]["result"]["autoBase"], "default")

            # modal (scene form) defers evaluation until it closes
            self._sim(tp, hour=20, power="ac")
            self._ok(tp.action("scene.formOpen", {}))
            j = self._ok(tp.action("scene.tick", {}))
            self.assertEqual(j["state"]["scenes"]["activeSceneId"], x_id)
            self.assertEqual(j["state"]["scenes"]["lastSatisfied"], x_id)
            self._ok(tp.action("scene.formClose", {}))
            j = self._ok(tp.action("scene.tick", {}))
            self.assertEqual(j["state"]["scenes"]["activeSceneId"], "default")
            self.assertEqual(j["state"]["scenes"]["lastSatisfied"], "")

    def test_scene_switch_always_switches_wallpaper_once(self):
        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            base = tp.state().json["apply"]["attempts"]

            # Switching to a scene with only source B enabled switches once,
            # even while rotation is paused, and applies the new style.
            j = self._ok(tp.action("scene.create", {"name": "只看B", "snapshot": {
                "style": "Fit",
                "sources": [{"key": str(self.a), "on": False}, {"key": str(self.b), "on": True}],
            }}))
            b_id = j["action"]["result"]["id"]
            j = self._ok(tp.action("scene.activate", {"id": b_id}))
            st = j["state"]
            self.assertEqual(st["apply"]["attempts"], base + 1)
            applied = st["apply"]["last"]["path"]
            self.assertEqual(Path(applied).parent.resolve(), self.b.resolve())
            self.assertEqual(st["apply"]["last"]["style"], "Fit")
            self.assertEqual(self._norm(st["config"]["lastApplied"]), self._norm(applied))
            self.assertEqual(self._norm(st["history"]["entries"][-1]), self._norm(applied))
            self.assertIs(st["rotation"]["busy"], False)

            # Re-activating the same scene is not a scene switch.
            self._ok(tp.action("scene.activate", {"id": b_id}))
            self.assertEqual(tp.state().json["apply"]["attempts"], base + 1)

            # Editing the active scene updates config without switching wallpaper.
            self._ok(tp.action("scene.update", {"id": b_id, "snapshot": {"style": "Stretch"}}))
            st = tp.state().json
            self.assertEqual(st["config"]["style"], "Stretch")
            self.assertEqual(st["apply"]["attempts"], base + 1)

            # Another scene switch switches again from the new scene's source A.
            j = self._ok(tp.action("scene.create", {"name": "只看A", "snapshot": {
                "style": "Fill",
                "sources": [{"key": str(self.a), "on": True}, {"key": str(self.b), "on": False}],
            }}))
            a_id = j["action"]["result"]["id"]
            j = self._ok(tp.action("scene.activate", {"id": a_id}))
            st = j["state"]
            self.assertEqual(st["apply"]["attempts"], base + 2)
            applied2 = st["apply"]["last"]["path"]
            self.assertEqual(Path(applied2).parent.resolve(), self.a.resolve())
            self.assertNotEqual(applied2, applied)

            # Auto trigger rising edge switches once; steady state and restore
            # each switch once too (never on a steady tick).
            j = self._ok(tp.action("scene.create", {"name": "白天", "triggers": self._trig([
                self._time("09:00", "18:00")])}))
            z_id = j["action"]["result"]["id"]
            self._sim(tp, hour=10)
            j = self._ok(tp.action("scene.tick", {}))
            self.assertEqual(j["action"]["result"]["activeSceneId"], z_id)
            self.assertEqual(j["state"]["apply"]["attempts"], base + 3)
            j2 = self._ok(tp.action("scene.tick", {}))
            self.assertEqual(j2["state"]["apply"]["attempts"], base + 3)
            self._sim(tp, hour=20)
            j = self._ok(tp.action("scene.tick", {}))
            self.assertEqual(j["action"]["result"]["activeSceneId"], a_id)
            self.assertEqual(j["state"]["apply"]["attempts"], base + 4)

    def test_independent_scene_switch_switches_wallpaper(self):
        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            self._ok(tp.action("simulate.monitors", {"count": 2}))
            base = tp.state().json["apply"]["attempts"]
            j = self._ok(tp.action("scene.create", {"name": "双屏同时", "snapshot": {
                "displayMode": "independent", "displayUpdate": "together",
                "sources": [{"key": str(self.a), "on": True}, {"key": str(self.b), "on": False}],
            }}))
            together = j["action"]["result"]["id"]
            j = self._ok(tp.action("scene.activate", {"id": together}))
            st = j["state"]
            self.assertEqual(st["apply"]["attempts"], base + 2)
            self.assertEqual(st["apply"]["last"]["monitor"], "mock-display-2")
            self.assertEqual(Path(st["apply"]["last"]["path"]).parent.resolve(), self.a.resolve())

            j = self._ok(tp.action("scene.create", {"name": "双屏依次", "snapshot": {
                "displayMode": "independent", "displayUpdate": "sequential",
                "sources": [{"key": str(self.a), "on": False}, {"key": str(self.b), "on": True}],
            }}))
            sequential = j["action"]["result"]["id"]
            j = self._ok(tp.action("scene.activate", {"id": sequential}))
            st = j["state"]
            self.assertEqual(st["apply"]["attempts"], base + 3)
            self.assertEqual(Path(st["apply"]["last"]["path"]).parent.resolve(), self.b.resolve())

    def test_simulate_env_roundtrip_and_clear(self):
        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            j = self._ok(tp.action("scene.simulate", {
                "now": "2027-01-05T10:30:00", "exe": "Chrome.EXE", "power": "battery"}))
            res = j["action"]["result"]
            self.assertEqual(res["now"], "2027-01-05T10:30:00")
            self.assertEqual(res["exe"], "chrome.exe")
            self.assertEqual(res["power"], "battery")
            env = j["state"]["scenes"]["env"]
            self.assertEqual(env, res)
            j = self._ok(tp.action("scene.simulate", {"now": None, "exe": None, "power": None}))
            self.assertEqual(j["action"]["result"], {"now": None, "exe": None, "power": None})
            self.assertEqual(j["state"]["scenes"]["env"], {"now": None, "exe": None, "power": None})

    def test_duplicate_scene_copies_snapshot_names_and_rejects_trigger_conflicts(self):
        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            j = self._ok(tp.action("scene.create", {
                "name": "工作", "snapshot": {"style": "Fit", "intervalMinutes": 30}}))
            src_id = j["action"]["result"]["id"]
            src = self._item(self._scenes_state(tp), src_id)

            j1 = self._ok(tp.action("scene.duplicate", {"id": src_id}))
            c1 = j1["action"]["result"]
            self.assertEqual(c1["name"], "新场景")
            self.assertNotEqual(c1["id"], src_id)
            j2 = self._ok(tp.action("scene.duplicate", {"id": src_id}))
            self.assertEqual(j2["action"]["result"]["name"], "新场景（1）")
            j3 = self._ok(tp.action("scene.duplicate", {"id": src_id}))
            self.assertEqual(j3["action"]["result"]["name"], "新场景（2）")
            j4 = self._ok(tp.action("scene.duplicate", {"id": "default"}))
            self.assertEqual(j4["action"]["result"]["name"], "新场景（3）")

            st = self._scenes_state(tp)
            copied = self._item(st, c1["id"])
            self.assertIsNotNone(copied)
            self.assertFalse(copied["current"])
            self.assertEqual(copied["snapshot"], src["snapshot"])
            self.assertEqual(copied["triggers"], src["triggers"])
            self.assertEqual(copied["triggerSummary"], src["triggerSummary"])
            names = [it["name"] for it in st["list"]]
            self.assertEqual(names, ["默认场景", "工作", "新场景", "新场景（1）", "新场景（2）", "新场景（3）"])
            disk = self._scenes_json(tp)
            self.assertEqual([x["name"] for x in disk["scenes"]],
                             ["工作", "新场景", "新场景（1）", "新场景（2）", "新场景（3）"])

            # A triggered scene conflicts with its own copy, so duplication is
            # rejected by the existing cross-scene validation with its message.
            j = self._ok(tp.action("scene.create", {
                "name": "定时", "triggers": self._trig([self._time("09:00", "18:00")])}))
            timed_id = j["action"]["result"]["id"]
            before = self._scenes_json(tp)
            r = self._err(tp.action("scene.duplicate", {"id": timed_id}), 422, "validation_failed")
            msg = r["error"]["message"]
            self.assertIn("定时", msg)
            self.assertIn("冲突", msg)
            after = self._scenes_json(tp)
            self.assertEqual(after["scenes"], before["scenes"])

            self._err(tp.action("scene.duplicate", {"id": "nope"}), 404, "not_found")

    def test_conflicting_scenes_on_disk_are_marked_with_conflict_text(self):
        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            j = self._ok(tp.action("scene.create", {
                "name": "定时", "triggers": self._trig([self._time("09:00", "18:00")])}))
            timed_id = j["action"]["result"]["id"]
            data = self._scenes_json(tp)
            dup = json.loads(json.dumps(data["scenes"][0], ensure_ascii=False))
            dup["id"] = "s-legacy"
            dup["name"] = "旧副本"
            data["scenes"].append(dup)
            seed_scenes = self.root / "scenes-legacy-conflict.json"
            seed_scenes.write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding="utf-8")

        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root,
                           scenes_seed=seed_scenes) as tp:
            self._wait_sources(tp)
            sc = self._scenes_state(tp)
            items = [it for it in sc["list"] if it["id"] in (timed_id, "s-legacy")]
            self.assertEqual(len(items), 2)
            for it in items:
                self.assertIs(it["warn"], True)
                self.assertTrue(any("冲突" in w for w in it["warnings"]))
                self.assertTrue(any(d["warn"] and "冲突" in d["text"] for d in it["details"]))

    # ---- 8. UI, tray, languages -----------------------------------------

    def test_scenes_page_tray_and_language_switch(self):
        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            j = self._ok(tp.action("scene.create", {"name": "Scene A"}))
            sid = j["action"]["result"]["id"]
            j = self._ok(tp.action("page.show", {"page": 3}))
            self.assertEqual(j["state"]["ui"]["page"], 3)
            titles = j["state"]["ui"]["pageTitles"]
            self.assertEqual(len(titles), 5)
            self.assertTrue(titles[3])
            tray = j["state"]["scenes"]["tray"]
            self.assertEqual([t["text"] for t in tray], ["默认场景", "Scene A"])
            self.assertEqual([t["checked"] for t in tray], [True, False])
            self.assertTrue(all(t["toolTip"] for t in tray))
            # Scene items are flat at the top of the tray menu; the separator
            # directly after them splits the original action block.
            self.assertEqual(j["state"]["scenes"]["traySeparatorIndex"], 2)

            # activation updates tray check marks
            j = self._ok(tp.action("scene.activate", {"id": sid}))
            tray = j["state"]["scenes"]["tray"]
            self.assertEqual([t["checked"] for t in tray], [False, True])

            # English / Japanese localize page title, list rows and tray
            self._ok(tp.action("page.show", {"page": 4}))
            j = self._ok(tp.action("ui.select", {"target": "general.language", "index": 1}))
            en_titles = j["state"]["ui"]["pageTitles"]
            self.assertNotEqual(en_titles[3], titles[3])
            en = j["state"]["scenes"]
            self.assertEqual(en["list"][0]["name"], "Default")
            self.assertEqual(en["tray"][0]["text"], "Default")
            self.assertEqual(en["tray"][1]["text"], "Scene A")
            j = self._ok(tp.action("ui.select", {"target": "general.language", "index": 2}))
            ja_titles = j["state"]["ui"]["pageTitles"]
            self.assertNotEqual(ja_titles[3], en_titles[3])
            ja = j["state"]["scenes"]
            self.assertNotEqual(ja["list"][0]["name"], en["list"][0]["name"])
            self.assertNotEqual(ja["tray"][0]["text"], en["tray"][0]["text"])

            # every non-default row carries a trigger summary; default too
            self.assertTrue(all(it["triggerSummary"] for it in ja["list"]))
            # menu delete is enabled for user scenes, disabled for default
            by_id = {it["id"]: it for it in ja["list"]}
            self.assertIs(by_id["default"]["menuDeleteEnabled"], False)
            self.assertIs(by_id[sid]["menuDeleteEnabled"], True)
            self.assertTrue(by_id["default"]["menuDeleteTooltip"])
            self.assertEqual(by_id[sid]["menuDeleteTooltip"], "")


    # ---- 9. review regressions -------------------------------------------

    def test_restart_inside_auto_scene_falls_back_to_default_when_trigger_ends(self):
        import datetime
        now = datetime.datetime.now()
        start = (now - datetime.timedelta(minutes=30)).strftime("%H:%M")
        end = (now + datetime.timedelta(minutes=30)).strftime("%H:%M")
        later = (now + datetime.timedelta(hours=3)).strftime("%Y-%m-%dT%H:%M:%S")
        days = ["mon", "tue", "wed", "thu", "fri", "sat", "sun"]

        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            j = self._ok(tp.action("scene.create", {
                "name": "自动", "triggers": self._trig([self._time(start, end, days)])}))
            sid = j["action"]["result"]["id"]
            self._ok(tp.action("scene.simulate", {
                "now": now.strftime("%Y-%m-%dT%H:%M:%S"), "exe": "", "power": "ac"}))
            j = self._ok(tp.action("scene.tick", {}))
            res = j["action"]["result"]
            self.assertEqual(res["activeSceneId"], sid)
            self.assertEqual(res["lastSatisfied"], sid)
            self.assertEqual(res["autoBase"], "default")
            scenes_bytes = (Path(tp.data_dir) / "scenes.json").read_bytes()

        seed_scenes = self.root / "scenes-restart.json"
        seed_scenes.write_bytes(scenes_bytes)

        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root,
                           scenes_seed=seed_scenes) as tp:
            self._wait_sources(tp)
            sc = tp.state().json["scenes"]
            # Restarted while the persisted auto scene is still satisfied: the
            # scene must not become its own fallback base.
            self.assertEqual(sc["activeSceneId"], sid)
            self.assertEqual(sc["lastSatisfied"], sid)
            self.assertEqual(sc["autoBase"], "default")
            self._ok(tp.action("scene.simulate", {"now": later, "exe": "", "power": "ac"}))
            j = self._ok(tp.action("scene.tick", {}))
            res = j["action"]["result"]
            self.assertEqual(res["activeSceneId"], "default")
            self.assertEqual(res["lastSatisfied"], "")
            self.assertEqual(j["state"]["config"]["style"], "Fill")
            self.assertEqual(self._scenes_json(tp)["active"], "default")

    def test_display_page_changes_refresh_default_scene_snapshot(self):
        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            self._ok(tp.action("simulate.monitors", {"count": 2}))
            self._ok(tp.action("page.show", {"page": 2}))
            self._ok(tp.action("ui.select", {"target": "display.mode", "index": 1}))
            self._ok(tp.action("ui.select", {"target": "display.update", "index": 1}))
            j = self._ok(tp.action("display.setSources", {
                "monitor": "mock-display-1", "paths": [str(self.a)]}))
            d = self._item(j["state"]["scenes"], "default")
            self.assertEqual(d["snapshot"]["displayMode"], 1)
            self.assertEqual(d["snapshot"]["displayUpdate"], 1)
            stored = {b["monitorId"]: [self._norm(x) for x in b["sources"]]
                      for b in d["snapshot"]["displaySources"]}
            self.assertEqual(stored, {"mock-display-1": [self._norm(self.a)]})
            ini = tp.read_ini()
            self.assertIn("display_mode=1", ini)
            self.assertIn("display_update=1", ini)
            self.assertIn("display_sources=", ini)

            # Re-activating default keeps the new display settings instead of
            # restoring the startup snapshot.
            j = self._ok(tp.action("scene.activate", {"id": "default"}))
            cfg = j["state"]["config"]
            self.assertEqual(cfg["displayMode"], 1)
            self.assertEqual(cfg["displayUpdate"], 1)
            items = j["state"]["displays"]["items"]
            self.assertEqual([self._norm(x) for x in items[0]["sources"]], [self._norm(self.a)])
            self.assertIn("display_mode=1", tp.read_ini())
            self.assertIn("display_update=1", tp.read_ini())
            self.assertIn("display_sources=", tp.read_ini())

    def test_non_preset_interval_is_normalized_and_tolerated(self):
        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            # A non-preset interval in a created snapshot snaps to the nearest
            # preset instead of breaking the saved file or falling to 1 minute.
            j = self._ok(tp.action("scene.create", {
                "name": "非预设", "snapshot": {"intervalMinutes": 7}}))
            sid = j["action"]["result"]["id"]
            self.assertEqual(self._item(j["state"]["scenes"], sid)["snapshot"]["intervalMinutes"], 5)
            data = self._scenes_json(tp)
            self.assertEqual(data["scenes"][0]["snapshot"]["intervalMinutes"], 5)
            data["defaultSnapshot"]["intervalMinutes"] = 15
            data["scenes"][0]["snapshot"]["intervalMinutes"] = 15
            seed_scenes = self.root / "scenes-nonpreset.json"
            seed_scenes.write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding="utf-8")

        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root,
                           scenes_seed=seed_scenes) as tp:
            self._wait_sources(tp)
            sc = tp.state().json["scenes"]
            self.assertEqual(len(sc["list"]), 2)
            # A stored non-preset interval degrades to the default interval
            # instead of marking the whole scenes.json corrupt.
            self.assertEqual(self._item(sc, "default")["snapshot"]["intervalMinutes"], 10)
            item = self._item(sc, sid)
            self.assertIsNotNone(item)
            self.assertEqual(item["snapshot"]["intervalMinutes"], 10)
            log = tp.read_log()
            self.assertNotIn("defaultSnapshot fields invalid", log)
            self.assertNotIn("scenes: save failed", log)

    def test_apply_scene_write_failure_rolls_back_config_and_active(self):
        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            j = self._ok(tp.action("scene.create", {
                "name": "工作", "snapshot": {"style": "Fit", "intervalMinutes": 30}}))
            sid = j["action"]["result"]["id"]

            # scenes.json write fails after ini was written: both roll back
            self._ok(tp.action("simulate.saveFailure", {"scenes": 1}))
            self._err(tp.action("scene.activate", {"id": sid}), 500, "save_failed")
            st = tp.state().json
            self.assertEqual(st["scenes"]["activeSceneId"], "default")
            self.assertEqual(st["config"]["style"], "Fill")
            self.assertEqual(st["config"]["intervalMinutes"], 10)
            ini = tp.read_ini()
            self.assertIn("style=Fill", ini)
            self.assertIn("interval_minutes=10", ini)
            self.assertEqual(self._scenes_json(tp)["active"], "default")

            # clean apply then works
            j = self._ok(tp.action("scene.activate", {"id": sid}))
            self.assertEqual(j["state"]["config"]["style"], "Fit")
            self.assertEqual(self._scenes_json(tp)["active"], sid)

            # editing the active scene with a failed scenes.json write keeps
            # the old name/snapshot/active state
            self._ok(tp.action("simulate.saveFailure", {"scenes": 1}))
            self._err(tp.action("scene.update", {"id": sid, "name": "改名"}),
                      422, "validation_failed")
            st = tp.state().json
            item = self._item(st["scenes"], sid)
            self.assertEqual(item["name"], "工作")
            self.assertEqual(st["scenes"]["activeSceneId"], sid)
            self.assertEqual(st["config"]["style"], "Fit")
            self.assertEqual(self._scenes_json(tp)["active"], sid)
            self.assertEqual(self._scenes_json(tp)["scenes"][0]["name"], "工作")

            # ini write failure rolls back config and leaves active unchanged
            self._ok(tp.action("simulate.saveFailure", {"config": 1}))
            self._err(tp.action("scene.activate", {"id": "default"}), 500, "save_failed")
            st = tp.state().json
            self.assertEqual(st["scenes"]["activeSceneId"], sid)
            self.assertEqual(st["config"]["style"], "Fit")
            self.assertEqual(self._scenes_json(tp)["active"], sid)

    def test_delete_scene_write_failure_rolls_back_scene_active_and_config(self):
        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            j = self._ok(tp.action("scene.create", {
                "name": "活跃", "snapshot": {"style": "Fit", "intervalMinutes": 30}}))
            cid = j["action"]["result"]["id"]
            j = self._ok(tp.action("scene.create", {"name": "空闲"}))
            other = j["action"]["result"]["id"]

            # non-active delete failure keeps the scene in its slot
            before = [it["id"] for it in tp.state().json["scenes"]["list"]]
            self._ok(tp.action("simulate.saveFailure", {"scenes": 1}))
            self._err(tp.action("scene.delete", {"id": other}), 500, "save_failed")
            self.assertEqual([it["id"] for it in tp.state().json["scenes"]["list"]], before)
            self.assertEqual([s["id"] for s in self._scenes_json(tp)["scenes"]], [cid, other])

            # active delete failure rolls back apply, active and list
            self._ok(tp.action("scene.activate", {"id": cid}))
            self._ok(tp.action("simulate.saveFailure", {"scenes": 1}))
            self._err(tp.action("scene.delete", {"id": cid}), 500, "save_failed")
            st = tp.state().json
            self.assertEqual(st["scenes"]["activeSceneId"], cid)
            self.assertEqual(st["config"]["style"], "Fit")
            self.assertEqual([it["id"] for it in st["scenes"]["list"]], ["default", cid, other])
            self.assertIn("style=Fit", tp.read_ini())
            data = self._scenes_json(tp)
            self.assertEqual(data["active"], cid)
            self.assertEqual([s["id"] for s in data["scenes"]], [cid, other])

            # ini failure during active delete also rolls back
            self._ok(tp.action("simulate.saveFailure", {"config": 1}))
            self._err(tp.action("scene.delete", {"id": cid}), 500, "save_failed")
            st = tp.state().json
            self.assertEqual(st["scenes"]["activeSceneId"], cid)
            self.assertEqual(st["config"]["style"], "Fit")
            self.assertEqual([it["id"] for it in st["scenes"]["list"]], ["default", cid, other])
            self.assertIn("style=Fit", tp.read_ini())

            # then a clean delete succeeds and switches to default
            j = self._ok(tp.action("scene.delete", {"id": cid}))
            self.assertEqual(j["state"]["scenes"]["activeSceneId"], "default")
            self.assertEqual(j["state"]["config"]["style"], "Fill")
            self.assertEqual([it["id"] for it in j["state"]["scenes"]["list"]], ["default", other])
            self.assertEqual(self._scenes_json(tp)["active"], "default")
            self.assertEqual([s["id"] for s in self._scenes_json(tp)["scenes"]], [other])

    def test_overlap_message_uses_inclusive_end_minute(self):
        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            self._ok(tp.action("scene.create", {
                "name": "白天", "triggers": self._trig([self._time("09:00", "18:00")])}))
            r = tp.action("scene.create", {
                "name": "重叠", "triggers": self._trig([self._time("17:00", "20:00")])})
            self.assertEqual(r.status, 422, r.raw)
            msg = r.json["error"]["message"]
            self.assertIn("17:00–18:00", msg)
            self.assertNotIn("18:01", msg)
        with h.TestProcess(seed_text=self._seed(), fixtures_dir=self.root) as tp:
            self._wait_sources(tp)
            self._ok(tp.action("scene.create", {
                "name": "上午", "triggers": self._trig([self._time("09:00", "10:00")])}))
            r = tp.action("scene.create", {
                "name": "相邻", "triggers": self._trig([self._time("10:00", "11:00")])})
            self.assertEqual(r.status, 422, r.raw)
            msg = r.json["error"]["message"]
            self.assertIn("10:00–10:00", msg)
            self.assertNotIn("10:01", msg)


if __name__ == "__main__":
    unittest.main()
