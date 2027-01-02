using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace WallpaperChanger
{
    // Environment sources for auto triggers. Production reads Win32; tests
    // inject values through TestHooks (see TestMode/TestHooks.cs).
    internal static class SceneEnv
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct SYSTEM_POWER_STATUS
        {
            public byte ACLineStatus;
            public byte BatteryFlag;
            public byte BatteryLifePercent;
            public byte SystemStatusFlag;
            public int BatteryLifeTime;
            public int BatteryFullLifeTime;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, uint flags,
            StringBuilder exeName, ref int size);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr h);

        [DllImport("kernel32.dll")]
        private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);

        public static DateTime Now()
        {
            if (TestHooks.SceneNowOverride.HasValue) return TestHooks.SceneNowOverride.Value;
            return SceneClock.Now;
        }

        public static string ForegroundExe()
        {
            if (TestHooks.SceneExeOverride != null) return TestHooks.SceneExeOverride;
            try
            {
                IntPtr hwnd = GetForegroundWindow();
                if (hwnd == IntPtr.Zero) return "";
                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                if (pid == 0) return "";
                return ProcessExeName(pid);
            }
            catch
            {
                return "";
            }
        }

        private static string ProcessExeName(uint pid)
        {
            const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return "";
            try
            {
                StringBuilder sb = new StringBuilder(1024);
                int size = sb.Capacity;
                if (!QueryFullProcessImageNameW(h, 0, sb, ref size)) return "";
                return SceneRules.NormalizeExe(sb.ToString());
            }
            catch
            {
                return "";
            }
            finally
            {
                CloseHandle(h);
            }
        }

        public static string PowerState()
        {
            if (TestHooks.ScenePowerOverride != null) return TestHooks.ScenePowerOverride;
            try
            {
                SYSTEM_POWER_STATUS st;
                if (!GetSystemPowerStatus(out st)) return "";
                if (st.ACLineStatus == 1) return "ac";
                if (st.ACLineStatus == 0) return "battery";
            }
            catch { }
            return "";
        }

        // Foreground candidates for the condition editor: processes that own a
        // visible top-level window with a title, de-duplicated and sorted.
        public static List<string> ListVisiblePrograms()
        {
            List<string> names = new List<string>();
            try
            {
                HashSet<uint> pids = new HashSet<uint>();
                EnumVisibleWindowPids(delegate (IntPtr hwnd)
                {
                    uint pid;
                    GetWindowThreadProcessId(hwnd, out pid);
                    if (pid != 0) pids.Add(pid);
                });
                foreach (uint pid in pids)
                {
                    string exe = ProcessExeName(pid);
                    if (exe.Length == 0) continue;
                    if (!names.Contains(exe)) names.Add(exe);
                }
                names.Sort(StringComparer.OrdinalIgnoreCase);
            }
            catch { }
            return names;
        }

        private static void EnumVisibleWindowPids(Action<IntPtr> visit)
        {
            try
            {
                Process[] procs = Process.GetProcesses();
                foreach (Process p in procs)
                {
                    try
                    {
                        if (p.MainWindowHandle == IntPtr.Zero) continue;
                        visit(p.MainWindowHandle);
                    }
                    catch { }
                    finally
                    {
                        try { p.Dispose(); } catch { }
                    }
                }
            }
            catch { }
        }
    }

    public partial class MainForm
    {
        private SceneDoc sceneDoc;
        private string activeSceneId = SceneDoc.DefaultId;
        private bool sceneStoreCorrupt;
        private System.Windows.Forms.Timer sceneTimer;
        private string sceneLastSatisfied = "";
        private string sceneAutoBase = SceneDoc.DefaultId;
        private bool sceneManualHold;
        private ToolStripSeparator traySceneSeparator;
        private readonly List<ToolStripMenuItem> traySceneItems = new List<ToolStripMenuItem>();
        private PageStack scenePage;
        private CardPanel cardScenes;
        private SceneList sceneList;
        private FlatButton btnSceneNew;
        private SceneForm testSceneForm;

        // scenes.json persistence is on in production and in --test-mode (its
        // own sandbox), off for slash diagnostics that reuse the real config.
        private static bool ScenePersistence
        {
            get { return !Program.DiagnosticRun || Program.TestMode; }
        }

        // ---- loading / persistence ----------------------------------------

        private void InitScenes()
        {
            bool corrupt, missing;
            SceneDoc loaded = SceneStore.Load(out corrupt, out missing);
            sceneStoreCorrupt = corrupt;
            if (loaded == null)
            {
                sceneDoc = new SceneDoc();
                sceneDoc.Active = SceneDoc.DefaultId;
                sceneDoc.DefaultSnapshot = SceneRules.CaptureSnapshot();
                if (missing && ScenePersistence) SceneStore.Save(sceneDoc);
            }
            else
            {
                sceneDoc = loaded;
                if (string.Equals(sceneDoc.Active, SceneDoc.DefaultId, StringComparison.OrdinalIgnoreCase))
                {
                    // Active default scene means the live config IS the default
                    // snapshot (e.g. settings edited while in default).
                    sceneDoc.DefaultSnapshot = SceneRules.CaptureSnapshot();
                    if (!corrupt && ScenePersistence) SceneStore.Save(sceneDoc);
                }
            }
            activeSceneId = string.IsNullOrEmpty(sceneDoc.Active) ? SceneDoc.DefaultId : sceneDoc.Active;
            if (sceneDoc.Find(activeSceneId) == null)
            {
                activeSceneId = SceneDoc.DefaultId;
                sceneDoc.Active = activeSceneId;
            }

            if (sceneTimer == null)
            {
                sceneTimer = new System.Windows.Forms.Timer();
                sceneTimer.Interval = 5000;
                sceneTimer.Tick += delegate { EvaluateScenes("timer"); };
            }
            if (!Program.TestMode && ScenePersistence) sceneTimer.Start();

            RefreshSceneUi();
            SyncTrayScenes();
            // Startup evaluation treats a persisted active auto scene as already satisfied.
            EvaluateScenesAt(SceneEnv.Now(), SceneEnv.ForegroundExe(), SceneEnv.PowerState());
        }

        internal SceneDoc Test_SceneDoc { get { return sceneDoc; } }
        internal string Test_ActiveSceneId { get { return activeSceneId; } }
        internal bool Test_SceneTimerEnabled { get { return sceneTimer != null && sceneTimer.Enabled; } }
        internal void Test_SceneTick() { EvaluateScenes("test"); }
        internal string Test_SceneLastSatisfied { get { return sceneLastSatisfied; } }
        internal bool Test_SceneManualHold { get { return sceneManualHold; } }
        internal string Test_SceneAutoBase { get { return sceneAutoBase; } }
        internal List<MonitorInfo> SceneMonitors
        {
            get
            {
                List<MonitorInfo> list = new List<MonitorInfo>();
                foreach (MonitorInfo m in monitors)
                    if (m != null && !string.IsNullOrEmpty(m.Id)) list.Add(m);
                return list;
            }
        }
        internal string SceneMonitorLabel(MonitorInfo m) { return MonitorLabel(m); }
        internal MonitorInfo SceneFindMonitor(string id) { return FindMonitor(id); }
        internal SceneForm Test_SceneForm { get { return testSceneForm; } }
        internal FlatButton Test_SceneNewButton { get { return btnSceneNew; } }
        internal SceneList Test_SceneList { get { return sceneList; } }
        internal SceneSnapshot Test_CaptureSnapshot() { return SceneRules.CaptureSnapshot(); }
        internal bool Test_SceneManualActivate(string id) { return OnManualSceneChosen(id); }

        internal string SceneDisplayName(SceneDef s)
        {
            if (s == null) return "";
            return s.IsDefault ? Loc.T("scene.default.name") : s.Name;
        }

        private Action<string, bool> CloudEnableAction()
        {
            return delegate (string id, bool on)
            {
                CloudSourceConfig cs = Config.FindCloudSource(id);
                if (cs == null) return;
                if (cloud != null) cloud.SetEnabled(id, on);
                else cs.Enabled = on;
            };
        }

        // Unified entry point for tray clicks, auto triggers and test actions.
        // Applies the snapshot to Config, syncs the UI, saves the ini, then
        // persists active in scenes.json. A genuine scene change then switches
        // the wallpaper once so the switch has visible feedback.
        internal bool ApplyScene(string id, string source)
        {
            if (sceneDoc == null) return false;
            if (busy) return false;
            SceneDef target = sceneDoc.Find(id);
            if (target == null) return false;

            string prevActiveId = activeSceneId;
            string prevDocActive = sceneDoc.Active;
            SceneSnapshot rollback = SceneRules.CaptureSnapshot();
            bool leavingDefault = string.Equals(activeSceneId, SceneDoc.DefaultId, StringComparison.OrdinalIgnoreCase)
                && !target.IsDefault;
            SceneSnapshot previousDefault = sceneDoc.DefaultSnapshot;
            if (leavingDefault) sceneDoc.DefaultSnapshot = rollback.Clone();

            SceneRules.ApplySnapshotToConfig(target.Snapshot, CloudEnableAction());
            if (Config.DisplayMode != DisplayPolicy.Independent || Config.DisplayUpdate != DisplayPolicy.Sequential)
                ResetSequentialCursor();
            else
                SyncSequentialCursorFromConfig();

            SyncSettingsFromScene();
            bool configSaved = Config.Save();
            bool saved = configSaved;
            if (saved)
            {
                activeSceneId = target.Id;
                sceneDoc.Active = target.Id;
                if (ScenePersistence && !SceneStore.Save(sceneDoc)) saved = false;
            }
            if (!saved)
            {
                // Roll both stores and the live config back so a failed write
                // never leaves ini, scenes.json and the active scene disagreeing.
                if (leavingDefault) sceneDoc.DefaultSnapshot = previousDefault;
                activeSceneId = prevActiveId;
                sceneDoc.Active = prevDocActive;
                SceneRules.ApplySnapshotToConfig(rollback, CloudEnableAction());
                if (configSaved) Config.Save();
                SyncSettingsFromScene();
                dirty = true;
                RefreshDirty();
                RefreshSceneUi();
                SyncTrayScenes();
                SetStatus(delegate { return Loc.T("status.savefail"); }, true);
                return false;
            }

            dirty = false;
            RefreshDirty();
            RefreshSceneUi();
            SyncTrayScenes();
            SetStatus(delegate { return Loc.F("scene.status.applied", SceneDisplayName(target)); });
            Log.Write("scene apply: " + target.Id + " (" + (source ?? "") + ")");
            if (!string.Equals(prevActiveId, target.Id, StringComparison.OrdinalIgnoreCase)
                && (!Program.DiagnosticRun || Program.TestMode))
            {
                SwitchWallpaperForSceneChange();
            }
            return true;
        }

        // Every real scene switch lands one fresh wallpaper, regardless of
        // rotation pause and without replaying an old scene's redo stack. Runs
        // through the same worker pipeline as Next/Auto so the write never
        // blocks the UI thread; failures surface through the usual status.
        private void SwitchWallpaperForSceneChange()
        {
            if (busy) return;
            if (!HasValidFolders())
            {
                Log.Write("scene switch: no valid folder");
                SetStatus(delegate { return Loc.T("status.novalidfolder"); }, true);
                return;
            }
            forward.Clear();
            if (UseIndependentMode)
            {
                foreach (DisplayTrack tr in displayTracks.Values)
                    if (tr != null) tr.Forward.Clear();
                List<MonitorInfo> snapshot = new List<MonitorInfo>(monitors);
                if (Config.DisplayUpdate == DisplayPolicy.Sequential && snapshot.Count >= 2)
                {
                    StartSequentialStep(true, false, snapshot);
                    return;
                }
                StartIndependentRound(true, false);
                return;
            }
            busy = true;
            StartFreshPickTask(false);
        }

        private void SyncSettingsFromScene()
        {
            bool prev = loadingUi;
            loadingUi = true;
            try
            {
                LoadSettingsIntoUi();
                SyncDisplayControls();
                if (Config.DisplayMode == DisplayPolicy.Independent) InitializeIndependentTracks();
                SyncHistoryTracks();
                RebuildHistory();
                RefreshNowCard();
                RefreshDisplayPreviews();
            }
            finally { loadingUi = prev; }
            RestartTimer();
            RefreshSourceSummary();
            SyncOverviewFacts();
            RefreshStatusLine();
            RefreshResetUi();
            RefreshSceneUi();
        }

        // ---- CRUD ----------------------------------------------------------

        internal bool TryCreateScene(SceneDef input, out SceneValidationResult result, out string newId)
        {
            newId = "";
            result = new SceneValidationResult();
            if (sceneDoc == null) return false;
            SceneDef cand = new SceneDef
            {
                Id = SceneRules.NewSceneId(),
                Name = input == null ? "" : (input.Name ?? "").Trim(),
                Snapshot = input == null || input.Snapshot == null
                    ? SceneRules.CaptureSnapshot() : input.Snapshot.Clone(),
                Triggers = input == null || input.Triggers == null
                    ? new SceneTriggers() : input.Triggers.Clone()
            };
            SceneRules.NormalizeSnapshot(cand.Snapshot);
            SceneRules.NormalizeAndDedupeTriggers(cand.Triggers);
            result = SceneRules.Validate(cand, sceneDoc, null);
            if (!result.Ok) return false;
            cand.Name = (cand.Name ?? "").Trim();
            sceneDoc.Scenes.Add(cand);
            if (ScenePersistence)
            {
                if (!SceneStore.Save(sceneDoc))
                {
                    sceneDoc.Scenes.Remove(cand);
                    result.Errors.Add(Loc.T("scene.err.save"));
                    return false;
                }
            }
            newId = cand.Id;
            RefreshSceneUi();
            SyncTrayScenes();
            return true;
        }

        internal bool TryDuplicateScene(string id, out string newId, out string error)
        {
            newId = "";
            error = "";
            if (sceneDoc == null) return false;
            SceneDef src = sceneDoc.Find(id);
            if (src == null)
            {
                error = "scene_not_found";
                return false;
            }
            SceneDef cand = new SceneDef
            {
                Id = SceneRules.NewSceneId(),
                Name = SceneRules.NextDuplicateName(sceneDoc),
                Snapshot = src.Snapshot == null ? SceneRules.CaptureSnapshot() : src.Snapshot.Clone(),
                Triggers = src.IsDefault || src.Triggers == null ? new SceneTriggers() : src.Triggers.Clone()
            };
            SceneRules.NormalizeSnapshot(cand.Snapshot);
            SceneRules.NormalizeAndDedupeTriggers(cand.Triggers);
            // A verbatim copy shares its source's triggers, and further copies
            // can share them too, so cross-scene conflict checks are skipped for
            // duplicates; name, sources, conditions and self-contradiction are
            // still validated.
            SceneValidationResult r = SceneRules.Validate(cand, sceneDoc, src.Id, false);
            if (!r.Ok)
            {
                error = r.Errors.Count > 0 ? r.Errors[0] : Loc.T("scene.err.save");
                return false;
            }
            sceneDoc.Scenes.Add(cand);
            if (ScenePersistence && !SceneStore.Save(sceneDoc))
            {
                sceneDoc.Scenes.Remove(cand);
                error = Loc.T("scene.err.save");
                return false;
            }
            newId = cand.Id;
            RefreshSceneUi();
            SyncTrayScenes();
            return true;
        }

        private void DuplicateScene(string id)
        {
            string newId, err;
            if (!TryDuplicateScene(id, out newId, out err))
            {
                if (!string.IsNullOrEmpty(err)) SetStatus(delegate { return err; }, true);
                return;
            }
            SceneDef created = sceneDoc.Find(newId);
            string createdName = created != null ? created.Name : "";
            SetStatus(delegate { return Loc.F("scene.status.duplicated", createdName); });
        }

        internal bool TryUpdateScene(string id, SceneDef input, out SceneValidationResult result)
        {
            result = new SceneValidationResult();
            if (sceneDoc == null) return false;
            SceneDef existing = sceneDoc.Find(id);
            if (existing == null || existing.IsDefault) return false;
            SceneDef cand = new SceneDef
            {
                Id = existing.Id,
                Name = input == null ? existing.Name : (input.Name ?? "").Trim(),
                Snapshot = input == null || input.Snapshot == null ? existing.Snapshot.Clone() : input.Snapshot.Clone(),
                Triggers = input == null || input.Triggers == null ? new SceneTriggers() : input.Triggers.Clone()
            };
            SceneRules.NormalizeSnapshot(cand.Snapshot);
            SceneRules.NormalizeAndDedupeTriggers(cand.Triggers);
            result = SceneRules.Validate(cand, sceneDoc, existing.Id);
            if (!result.Ok) return false;
            SceneDef old = existing.Clone();
            existing.Name = (cand.Name ?? "").Trim();
            existing.Snapshot = cand.Snapshot;
            existing.Triggers = cand.Triggers;
            if (string.Equals(activeSceneId, existing.Id, StringComparison.OrdinalIgnoreCase))
            {
                if (!ApplyScene(existing.Id, "edit"))
                {
                    existing.Name = old.Name;
                    existing.Snapshot = old.Snapshot;
                    existing.Triggers = old.Triggers;
                    RefreshSceneUi();
                    SyncTrayScenes();
                    result.Errors.Add(Loc.T("status.savefail"));
                    return false;
                }
            }
            else if (ScenePersistence)
            {
                if (!SceneStore.Save(sceneDoc))
                {
                    existing.Name = old.Name;
                    existing.Snapshot = old.Snapshot;
                    existing.Triggers = old.Triggers;
                    result.Errors.Add(Loc.T("scene.err.save"));
                    return false;
                }
            }
            RefreshSceneUi();
            SyncTrayScenes();
            return true;
        }

        internal bool TryUpdateDefaultScene(SceneSnapshot snap, out SceneValidationResult result)
        {
            result = new SceneValidationResult();
            if (sceneDoc == null) return false;
            SceneDef cand = new SceneDef
            {
                Id = SceneDoc.DefaultId,
                Name = Loc.T("scene.default.name"),
                Snapshot = snap == null ? SceneRules.CaptureSnapshot() : snap.Clone(),
                Triggers = new SceneTriggers()
            };
            SceneRules.NormalizeSnapshot(cand.Snapshot);
            result = SceneRules.Validate(cand, sceneDoc, SceneDoc.DefaultId);
            if (!result.Ok) return false;
            SceneSnapshot old = sceneDoc.DefaultSnapshot;
            sceneDoc.DefaultSnapshot = cand.Snapshot;
            if (string.Equals(activeSceneId, SceneDoc.DefaultId, StringComparison.OrdinalIgnoreCase))
            {
                if (!ApplyScene(SceneDoc.DefaultId, "edit"))
                {
                    sceneDoc.DefaultSnapshot = old;
                    RefreshSceneUi();
                    SyncTrayScenes();
                    result.Errors.Add(Loc.T("status.savefail"));
                    return false;
                }
            }
            else if (ScenePersistence)
            {
                if (!SceneStore.Save(sceneDoc))
                {
                    sceneDoc.DefaultSnapshot = old;
                    result.Errors.Add(Loc.T("scene.err.save"));
                    return false;
                }
            }
            RefreshSceneUi();
            SyncTrayScenes();
            return true;
        }

        internal bool TryDeleteScene(string id, out string error)
        {
            error = "";
            if (sceneDoc == null) return false;
            SceneDef s = sceneDoc.Find(id);
            if (s == null)
            {
                error = "scene_not_found";
                return false;
            }
            if (s.IsDefault)
            {
                error = "default_protected";
                return false;
            }
            bool wasActive = string.Equals(activeSceneId, s.Id, StringComparison.OrdinalIgnoreCase);
            int index = sceneDoc.Scenes.IndexOf(s);
            if (index < 0) index = 0;
            string oldDocActive = sceneDoc.Active;
            sceneDoc.Scenes.RemoveAt(index);
            if (wasActive)
            {
                // Keep doc.Active on the deleted scene until ApplyScene commits,
                // so a failed apply rolls the active scene back to it.
                if (!ApplyScene(SceneDoc.DefaultId, "delete"))
                {
                    sceneDoc.Scenes.Insert(Math.Min(index, sceneDoc.Scenes.Count), s);
                    sceneDoc.Active = oldDocActive;
                    RefreshSceneUi();
                    SyncTrayScenes();
                    error = Loc.T("status.savefail");
                    return false;
                }
            }
            else if (ScenePersistence && !SceneStore.Save(sceneDoc))
            {
                sceneDoc.Scenes.Insert(Math.Min(index, sceneDoc.Scenes.Count), s);
                sceneDoc.Active = oldDocActive;
                RefreshSceneUi();
                SyncTrayScenes();
                error = Loc.T("scene.err.save");
                return false;
            }
            if (string.Equals(sceneLastSatisfied, s.Id, StringComparison.OrdinalIgnoreCase))
                sceneLastSatisfied = "";
            if (string.Equals(sceneAutoBase, s.Id, StringComparison.OrdinalIgnoreCase))
                sceneAutoBase = SceneDoc.DefaultId;
            if (string.Equals(sceneDoc.Active, s.Id, StringComparison.OrdinalIgnoreCase))
                sceneDoc.Active = SceneDoc.DefaultId;
            RefreshSceneUi();
            SyncTrayScenes();
            return true;
        }

        // ---- tray ----------------------------------------------------------

        private void SyncTrayScenes()
        {
            if (trayMenu == null || traySceneSeparator == null) return;
            // Scene items live flat at the top of the first-level tray menu,
            // above traySceneSeparator, followed by the original action block.
            int sepIndex = trayMenu.Items.IndexOf(traySceneSeparator);
            if (sepIndex < 0) return;
            for (int i = sepIndex - 1; i >= 0; i--)
                trayMenu.Items.RemoveAt(i);
            traySceneItems.Clear();
            List<SceneDef> all = sceneDoc == null ? new List<SceneDef>() : sceneDoc.AllInOrder();
            for (int i = 0; i < all.Count; i++)
            {
                SceneDef s = all[i];
                ToolStripMenuItem item = new ToolStripMenuItem(SceneDisplayName(s));
                item.Checked = string.Equals(activeSceneId, s.Id, StringComparison.OrdinalIgnoreCase);
                item.ToolTipText = SceneRules.DescribeTriggers(s.Triggers);
                string id = s.Id;
                item.Click += delegate { OnManualSceneChosen(id); };
                traySceneItems.Add(item);
                trayMenu.Items.Insert(i, item);
            }
            traySceneSeparator.Visible = traySceneItems.Count > 0;
        }

        internal List<ToolStripMenuItem> Test_TraySceneItems { get { return traySceneItems; } }
        internal int Test_TraySceneSeparatorIndex
        {
            get { return trayMenu == null || traySceneSeparator == null ? -1 : trayMenu.Items.IndexOf(traySceneSeparator); }
        }

        // Manual pick from the tray. Sets manual hold when an auto scene is
        // currently satisfied, otherwise clears the auto edge state.
        internal bool OnManualSceneChosen(string id)
        {
            if (sceneDoc == null || sceneDoc.Find(id) == null) return false;
            if (busy) return false;
            if (!Enabled && !Program.TestMode) return false;
            if (testSceneForm != null) return false;
            string satisfied = CurrentSatisfiedSceneId(SceneEnv.Now(), SceneEnv.ForegroundExe(), SceneEnv.PowerState());
            bool ok = ApplyScene(id, "manual");
            if (!ok) return false;
            if (satisfied.Length > 0)
            {
                sceneManualHold = true;
            }
            else
            {
                sceneManualHold = false;
                sceneLastSatisfied = "";
            }
            return true;
        }

        // ---- trigger evaluator --------------------------------------------

        private string CurrentSatisfiedSceneId(DateTime now, string exe, string power)
        {
            if (sceneDoc == null) return "";
            foreach (SceneDef s in sceneDoc.Scenes)
            {
                if (s == null || s.Triggers == null || !s.Triggers.HasAny) continue;
                if (SceneRules.SceneSatisfied(s.Triggers, now, exe, power)) return s.Id;
            }
            return "";
        }

        internal void EvaluateScenes(string reason)
        {
            if (sceneDoc == null) return;
            if (busy) return;
            if (!Enabled && !Program.TestMode) return;
            if (testSceneForm != null) return;
            if (Program.DiagnosticRun && !Program.TestMode) return;
            EvaluateScenesAt(SceneEnv.Now(), SceneEnv.ForegroundExe(), SceneEnv.PowerState());
        }

        internal void EvaluateScenesAt(DateTime now, string exe, string power)
        {
            if (sceneDoc == null) return;
            string satisfied = CurrentSatisfiedSceneId(now, exe, power);
            string prev = sceneLastSatisfied ?? "";
            if (satisfied.Length > 0)
            {
                if (!string.Equals(prev, satisfied, StringComparison.OrdinalIgnoreCase))
                {
                    // No -> X or X -> Y. On the first evaluation after startup
                    // the persisted active scene must not become its own
                    // fallback base: if we already sit in X, leave from default.
                    sceneManualHold = false;
                    string cur = activeSceneId ?? SceneDoc.DefaultId;
                    if (prev.Length == 0 || !string.Equals(cur, prev, StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.Equals(cur, satisfied, StringComparison.OrdinalIgnoreCase))
                            sceneAutoBase = SceneDoc.DefaultId;
                        else
                            sceneAutoBase = sceneDoc.Find(cur) == null ? SceneDoc.DefaultId : cur;
                    }
                    sceneLastSatisfied = satisfied;
                    if (!string.Equals(cur, satisfied, StringComparison.OrdinalIgnoreCase))
                        ApplyScene(satisfied, "auto");
                }
                // X stays X: nothing, so manual edits or picks are not forced back.
                return;
            }

            if (prev.Length > 0)
            {
                sceneLastSatisfied = "";
                if (sceneManualHold)
                {
                    sceneManualHold = false;
                    return;
                }
                if (string.Equals(activeSceneId, prev, StringComparison.OrdinalIgnoreCase))
                {
                    string baseId = string.IsNullOrEmpty(sceneAutoBase) ? SceneDoc.DefaultId : sceneAutoBase;
                    if (sceneDoc.Find(baseId) == null) baseId = SceneDoc.DefaultId;
                    ApplyScene(baseId, "auto-restore");
                }
            }
        }

        // ---- warnings / descriptions --------------------------------------

        internal bool SnapshotSourceExists(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            if (Config.IsCloudBindingToken(key))
                return Config.FindCloudSource(Config.CloudBindingId(key)) != null;
            string k = key.Trim();
            foreach (string f in Config.Folders)
            {
                if (f != null && string.Equals(f.Trim(), k, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        internal bool SnapshotSourceOn(SceneSnapshot snap, string key)
        {
            if (snap == null || snap.Sources == null || string.IsNullOrEmpty(key)) return false;
            string k = key.Trim();
            foreach (SceneSourceState s in snap.Sources)
            {
                if (s == null || string.IsNullOrEmpty(s.Key)) continue;
                if (string.Equals(s.Key.Trim(), k, StringComparison.OrdinalIgnoreCase)) return s.On;
            }
            return false;
        }

        internal int MissingSourceCount(SceneSnapshot snap)
        {
            int n = 0;
            if (snap == null || snap.Sources == null) return 0;
            foreach (SceneSourceState s in snap.Sources)
            {
                if (s == null || string.IsNullOrEmpty(s.Key)) continue;
                if (!SnapshotSourceExists(s.Key)) n++;
            }
            return n;
        }

        internal bool BindingFallbackWarning(SceneSnapshot snap)
        {
            if (snap == null || snap.DisplaySources == null) return false;
            // Per-monitor bindings only take effect in independent mode; in
            // shared mode (or Span) stale bindings are kept in the snapshot
            // for a later mode switch but are not used and must not warn.
            if (snap.DisplayMode != DisplayPolicy.Independent || snap.Style == WallpaperStyle.Span)
                return false;
            foreach (SceneMonitorBinding b in snap.DisplaySources)
            {
                if (b == null || string.IsNullOrEmpty(b.MonitorId) || b.Sources == null || b.Sources.Count == 0)
                    continue;
                bool any = false;
                foreach (string tok in b.Sources)
                {
                    if (!SnapshotSourceExists(tok)) continue;
                    if (!SnapshotSourceOn(snap, tok)) continue;
                    any = true;
                    break;
                }
                if (!any) return true;
            }
            return false;
        }

        internal List<string> SceneWarnings(SceneDef s)
        {
            List<string> list = new List<string>();
            if (s == null) return list;
            int missing = MissingSourceCount(s.Snapshot);
            if (missing > 0) list.Add(Loc.F("scene.warn.missingSources", missing));
            if (!SceneRules.SnapshotAvailable(s.Snapshot))
                list.Add(Loc.T("scene.warn.noSource"));
            if (BindingFallbackWarning(s.Snapshot))
                list.Add(Loc.T("scene.detail.bind.fallback"));
            return list;
        }

        internal static string SceneSourceLabel(string token)
        {
            if (string.IsNullOrEmpty(token)) return "";
            if (Config.IsCloudBindingToken(token))
            {
                CloudSourceConfig cs = Config.FindCloudSource(Config.CloudBindingId(token));
                return cs != null ? cs.DisplayName() : token;
            }
            return SourceName(token);
        }

        internal List<string> SceneSourceChoices(SceneSnapshot snap)
        {
            List<string> list = new List<string>();
            if (snap == null) return list;
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string f in Config.Folders)
            {
                if (string.IsNullOrEmpty(f)) continue;
                if (!seen.Add(f.Trim())) continue;
                list.Add(f);
            }
            foreach (CloudSourceConfig cs in Config.CloudSources)
            {
                if (cs == null || string.IsNullOrEmpty(cs.Id)) continue;
                string token = Config.CloudBindingToken(cs.Id);
                if (!seen.Add(token)) continue;
                list.Add(token);
            }
            return list;
        }

        // ---- scene page ---------------------------------------------------

        private void BuildScenesPage()
        {
            scenePage = NewPage("nav.scenes", "scene.page.note");
            btnSceneNew = scenePage.Head.AddAction(new FlatButton(), 148);
            btnSceneNew.Kind = BtnKind.Primary;
            btnSceneNew.Icon = IconKind.Plus;
            btnSceneNew.Text = Loc.T("scene.new");
            btnSceneNew.Click += delegate { OpenNewSceneForm(); };

            cardScenes = CardText(scenePage.AddCard(160), "scene.list.title", null);
            sceneList = cardScenes.AddChild(new SceneList(), 0, 0, 684, 120);
            sceneList.AccessibleName = Loc.T("scene.list.title");
            sceneList.EmptyText = "";
            sceneList.ExpandedChanged += delegate { RefreshSceneCardNote(); };
            sceneList.ActivateRequested += delegate (string id) { OnManualSceneChosen(id); };
            sceneList.EditRequested += delegate (string id) { OpenEditSceneForm(id); };
            sceneList.DuplicateRequested += delegate (string id) { DuplicateScene(id); };
            sceneList.DeleteRequested += delegate (string id) { ConfirmDeleteScene(id); };
            RefreshSceneUi();
        }

        private void RefreshSceneTexts()
        {
            if (btnSceneNew != null) btnSceneNew.Text = Loc.T("scene.new");
            if (sceneList != null) sceneList.AccessibleName = Loc.T("scene.list.title");
            SyncTrayScenes();
            RefreshSceneUi();
        }

        private string SceneOrderName(int order)
        {
            string[] names = new string[] {
                Loc.T("ov.order.random"), Loc.T("ov.order.newest"), Loc.T("ov.order.oldest") };
            return names[Math.Max(0, Math.Min(2, order))];
        }

        private string SceneIntervalName(int minutes)
        {
            int[] presets = SceneRules.IntervalPresets;
            string[] names = Loc.IntervalNames();
            for (int i = 0; i < presets.Length && i < names.Length; i++)
                if (presets[i] == minutes) return names[i];
            return minutes + " min";
        }

        private static string SceneOnOff(bool on)
        {
            return Loc.T(on ? "gen.reset.words.on" : "gen.reset.words.off");
        }

        internal List<SceneDetailLine> Test_SceneDetails(SceneDef scene) { return BuildSceneDetails(scene); }

        private List<SceneDetailLine> BuildSceneDetails(SceneDef scene)
        {
            List<SceneDetailLine> lines = new List<SceneDetailLine>();
            SceneSnapshot snap = scene.Snapshot ?? new SceneSnapshot();

            // sources
            List<string> onNames = new List<string>();
            int existing = 0, enabled = 0;
            if (snap.Sources != null)
            {
                foreach (SceneSourceState s in snap.Sources)
                {
                    if (s == null || string.IsNullOrEmpty(s.Key)) continue;
                    if (!SnapshotSourceExists(s.Key)) continue;
                    existing++;
                    if (!s.On) continue;
                    enabled++;
                    onNames.Add(SceneSourceLabel(s.Key));
                }
            }
            string srcText;
            if (enabled == 0) srcText = Loc.T("scene.detail.noSources");
            else if (onNames.Count > 3) srcText = Loc.F("scene.detail.sources.count", enabled, existing);
            else
            {
                string sep = Loc.Language == Loc.En ? ", " : "、";
                srcText = string.Join(sep, onNames.ToArray());
            }
            lines.Add(new SceneDetailLine { Label = Loc.T("scene.detail.sources"), Text = srcText, Warn = enabled == 0 });
            int missing = MissingSourceCount(snap);
            if (missing > 0)
                lines.Add(new SceneDetailLine { Label = Loc.T("scene.badge.warn"), Text = Loc.F("scene.warn.missingSources", missing), Warn = true });

            lines.Add(new SceneDetailLine { Label = Loc.T("scene.detail.style"),
                Text = Loc.StyleNames()[Math.Max(0, Math.Min(5, (int)snap.Style))] });
            lines.Add(new SceneDetailLine { Label = Loc.T("scene.detail.interval"), Text = SceneIntervalName(snap.IntervalMinutes) });
            lines.Add(new SceneDetailLine { Label = Loc.T("scene.detail.order"), Text = SceneOrderName(snap.RotateOrder) });
            lines.Add(new SceneDetailLine { Label = Loc.T("scene.detail.aspect"), Text = SceneOnOff(snap.AspectAware) });

            string colorText = Loc.T("gen.colormode.title") + " " + SceneOnOff(snap.ColorMode)
                + " · " + Loc.T("gen.colorslide.title") + " " + SceneOnOff(snap.ColorSlide)
                + " · " + Loc.T("gen.rhythm.title") + " " + SceneOnOff(snap.ColorRhythm)
                + " · " + Loc.T("gen.night.title") + " " + SceneOnOff(snap.ColorDim);
            lines.Add(new SceneDetailLine { Label = Loc.T("scene.detail.color"), Text = colorText });

            // displays: mode, update, and binding summary
            string modeText = Loc.T(snap.DisplayMode == DisplayPolicy.Independent ? "disp.mode.independent" : "disp.mode.shared");
            string updText = Loc.T(snap.DisplayUpdate == DisplayPolicy.Sequential ? "disp.update.sequential" : "disp.update.together");
            bool independent = snap.DisplayMode == DisplayPolicy.Independent && snap.Style != WallpaperStyle.Span;
            List<string> bindParts = new List<string>();
            HashSet<string> connectedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (independent)
            {
                foreach (MonitorInfo m in monitors)
                {
                    if (m == null || string.IsNullOrEmpty(m.Id)) continue;
                    connectedIds.Add(m.Id);
                    List<string> bound = null;
                    if (snap.DisplaySources != null)
                    {
                        foreach (SceneMonitorBinding b in snap.DisplaySources)
                        {
                            if (b != null && string.Equals(b.MonitorId, m.Id, StringComparison.OrdinalIgnoreCase))
                            { bound = b.Sources; break; }
                        }
                    }
                    if (bound != null && bound.Count > 0)
                        bindParts.Add(Loc.F("scene.detail.bind.count", m.Number, bound.Count));
                    else
                        bindParts.Add(Loc.F("scene.detail.bind.follow", m.Number));
                }
                int disconnected = 0;
                if (snap.DisplaySources != null)
                {
                    foreach (SceneMonitorBinding b in snap.DisplaySources)
                    {
                        if (b == null || string.IsNullOrEmpty(b.MonitorId)) continue;
                        if (connectedIds.Contains(b.MonitorId)) continue;
                        if (b.Sources != null && b.Sources.Count > 0) disconnected++;
                    }
                }
                if (disconnected > 0)
                    bindParts.Add(Loc.F("scene.detail.bind.disconnected", disconnected));
            }
            string bindSep = Loc.Language == Loc.En ? "; " : "；";
            string dispText = modeText + " · " + updText
                + (bindParts.Count > 0 ? bindSep + string.Join(bindSep, bindParts.ToArray()) : "");
            lines.Add(new SceneDetailLine { Label = Loc.T("scene.detail.display"), Text = dispText });
            if (BindingFallbackWarning(snap))
                lines.Add(new SceneDetailLine { Label = Loc.T("scene.badge.warn"), Text = Loc.T("scene.detail.bind.fallback"), Warn = true });

            lines.Add(new SceneDetailLine { Label = Loc.T("scene.detail.triggers"),
                Text = SceneRules.DescribeTriggers(scene.Triggers) });
            return lines;
        }

        private void RefreshSceneCardNote()
        {
            if (cardScenes == null || sceneDoc == null) return;
            SceneDef cur = sceneDoc.Find(activeSceneId);
            string curName = cur != null ? SceneDisplayName(cur) : Loc.T("scene.default.name");
            cardScenes.Note = Loc.F("scene.list.note", sceneDoc.AllInOrder().Count, curName);
            if (scenePage != null && scenePage.Visible) scenePage.RefreshLayout();
        }

        // While the default scene is active it is the live config, so live
        // edits refresh its snapshot; leaving default captures it in ApplyScene.
        internal void SyncDefaultSnapshotFromLive()
        {
            if (sceneDoc == null) return;
            if (!string.Equals(activeSceneId, SceneDoc.DefaultId, StringComparison.OrdinalIgnoreCase)) return;
            SceneSnapshot live = SceneRules.CaptureSnapshot();
            if (sceneDoc.DefaultSnapshot != null && sceneDoc.DefaultSnapshot.SameAs(live)) return;
            sceneDoc.DefaultSnapshot = live;
            if (ScenePersistence) SceneStore.Save(sceneDoc);
        }

        private void RefreshSceneUi()
        {
            if (sceneDoc == null || sceneList == null) return;
            SceneSnapshot live = SceneRules.CaptureSnapshot();
            List<SceneRowView> rows = new List<SceneRowView>();
            foreach (SceneDef s in sceneDoc.AllInOrder())
            {
                SceneRowView v = new SceneRowView();
                v.Id = s.Id;
                v.IsDefault = s.IsDefault;
                v.Current = string.Equals(s.Id, activeSceneId, StringComparison.OrdinalIgnoreCase);
                v.Name = SceneDisplayName(s);
                v.TriggerSummary = SceneRules.DescribeTriggers(s.Triggers);
                v.CanDelete = !s.IsDefault;
                if (s.IsDefault) v.Badges.Add(Loc.T("scene.badge.default"));
                if (v.Current) v.Badges.Add(Loc.T("scene.badge.current"));
                if (v.Current && !s.IsDefault && !s.Snapshot.SameAs(live))
                    v.Badges.Add(Loc.T("scene.badge.drift"));
                List<string> warnings = SceneWarnings(s);
                v.HasWarn = warnings.Count > 0;
                if (v.HasWarn) v.Badges.Add(Loc.T("scene.badge.warn"));
                v.Details = BuildSceneDetails(s);
                rows.Add(v);
            }
            sceneList.SetRows(rows);
            RefreshSceneCardNote();
        }

        internal bool Test_SceneRowMenuDeleteEnabled(string id)
        {
            if (sceneList == null) return false;
            List<SceneList.MenuItem> items = sceneList.BuildMenu(id);
            foreach (SceneList.MenuItem it in items)
                if (it.Text == Loc.T("scene.menu.delete")) return it.Enabled;
            return false;
        }

        internal string Test_SceneRowMenuDeleteTooltip(string id)
        {
            if (sceneList == null) return "";
            List<SceneList.MenuItem> items = sceneList.BuildMenu(id);
            foreach (SceneList.MenuItem it in items)
                if (it.Text == Loc.T("scene.menu.delete")) return it.Tooltip ?? "";
            return "";
        }

        internal bool Test_SceneRowMenuActivateEnabled(string id)
        {
            if (sceneList == null) return false;
            List<SceneList.MenuItem> items = sceneList.BuildMenu(id);
            foreach (SceneList.MenuItem it in items)
                if (it.Text == Loc.T("scene.menu.activate")) return it.Enabled;
            return false;
        }

        internal string Test_SceneRowMenuActivateTooltip(string id)
        {
            if (sceneList == null) return "";
            List<SceneList.MenuItem> items = sceneList.BuildMenu(id);
            foreach (SceneList.MenuItem it in items)
                if (it.Text == Loc.T("scene.menu.activate")) return it.Tooltip ?? "";
            return "";
        }

        internal void Test_SceneOpenNewForm() { OpenNewSceneForm(); }
        internal void Test_SceneOpenEditForm(string id) { OpenEditSceneForm(id); }

        private void OpenNewSceneForm()
        {
            SceneDef blank = new SceneDef
            {
                Id = "",
                Name = "",
                Snapshot = SceneRules.CaptureSnapshot(),
                Triggers = new SceneTriggers()
            };
            if (Program.TestMode)
            {
                testSceneForm = new SceneForm(this, blank, false, true);
                return;
            }
            using (SceneForm form = new SceneForm(this, blank, false, true))
            {
                form.Owner = this;
                form.ShowDialog(this);
            }
            RefreshSceneUi();
            SyncTrayScenes();
        }

        private void OpenEditSceneForm(string id)
        {
            if (sceneDoc == null) return;
            SceneDef s = sceneDoc.Find(id);
            if (s == null) return;
            bool def = s.IsDefault;
            SceneDef copy;
            if (def)
            {
                copy = new SceneDef
                {
                    Id = SceneDoc.DefaultId,
                    Name = Loc.T("scene.default.name"),
                    Snapshot = s.Snapshot.Clone(),
                    Triggers = new SceneTriggers()
                };
            }
            else
            {
                copy = s.Clone();
            }
            if (Program.TestMode)
            {
                testSceneForm = new SceneForm(this, copy, def, false);
                return;
            }
            using (SceneForm form = new SceneForm(this, copy, def, false))
            {
                form.Owner = this;
                form.ShowDialog(this);
            }
            RefreshSceneUi();
            SyncTrayScenes();
        }

        internal void Test_CloseSceneForm()
        {
            if (testSceneForm == null) return;
            try { testSceneForm.Close(); } catch { }
            testSceneForm = null;
        }

        private void ConfirmDeleteScene(string id)
        {
            if (sceneDoc == null) return;
            SceneDef s = sceneDoc.Find(id);
            if (s == null || s.IsDefault) return;
            if (!Program.TestMode)
            {
                using (SceneDeleteConfirmForm dlg = new SceneDeleteConfirmForm(SceneDisplayName(s)))
                {
                    dlg.Owner = this;
                    if (dlg.ShowDialog(this) != System.Windows.Forms.DialogResult.OK) return;
                }
            }
            string err;
            if (!TryDeleteScene(id, out err))
            {
                if (!string.IsNullOrEmpty(err) && err != "scene_not_found" && err != "default_protected")
                    SetStatus(delegate { return err; }, true);
            }
            RefreshSceneUi();
        }
    }
}
