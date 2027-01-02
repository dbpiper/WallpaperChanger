using System;
using System.Collections.Generic;
using System.IO;

namespace WallpaperChanger
{
    public partial class MainForm
    {
        internal enum TestUiStatus
        {
            Ok,
            UnknownTarget,
            NotOnPage,
            Disabled,
            InvalidIndex
        }

        internal sealed class TestSourceRow
        {
            public string Path;
            public bool Enabled;
            public int Count;
            public bool Pending;
        }

        internal sealed class TestDisplayRow
        {
            public string Id;
            public bool Primary;
            public int Width;
            public int Height;
            public string Current;
            public string LastApplied;
            public List<string> History;
            public List<string> Forward;
            public List<string> Sources;
            public string BindText;
            public bool BindEnabled;
        }

        // ---- read-only snapshot accessors ---------------------------------

        internal int Test_CurrentPage { get { return currentPage; } }

        internal string Test_StatusMain { get { return footer == null ? "" : footer.MainText; } }
        internal string Test_StatusSub { get { return footer == null ? "" : footer.SubText; } }
        internal string Test_StatusNotice { get { return footer == null ? "" : footer.Notice; } }
        internal bool Test_StatusNoticeIsError { get { return footer != null && footer.NoticeIsError; } }

        internal bool Test_Busy { get { return busy; } }
        internal DateTime Test_NextSwitchAt { get { return nextSwitchAt; } }

        // The overview preview paints its empty-state text until it holds a
        // decoded bitmap. Exposed so the test suite can assert that a landed
        // wallpaper is actually visible there, not just present in history.
        internal bool Test_PreviewHasImage { get { return nowPreview != null && nowPreview.Image != null; } }
        internal string Test_PreviewCaption { get { return nowPreview == null ? "" : nowPreview.Caption; } }

        internal List<string> Test_HistoryEntries { get { return new List<string>(history); } }
        internal List<string> Test_ForwardEntries { get { return new List<string>(forward); } }

        internal List<TestDisplayRow> Test_DisplayRows()
        {
            List<TestDisplayRow> rows = new List<TestDisplayRow>();
            foreach (MonitorInfo m in monitors)
            {
                if (m == null) continue;
                DisplayTrack tr = FindTrackById(m.Id);
                TestDisplayRow r = new TestDisplayRow();
                r.Id = m.Id;
                r.Primary = m.IsPrimary;
                r.Width = m.Bounds.Width;
                r.Height = m.Bounds.Height;
                r.History = tr == null ? new List<string>() : new List<string>(tr.History);
                r.Forward = tr == null ? new List<string>() : new List<string>(tr.Forward);
                r.Current = r.History.Count > 0 ? r.History[r.History.Count - 1] : null;
                r.LastApplied = tr == null ? "" : (tr.LastApplied ?? "");
                r.Sources = Config.GetMonitorSources(m.Id);
                DisplayCardView card = null;
                foreach (DisplayCardView v in displayCards)
                {
                    if (v != null && string.Equals(v.MonitorId, m.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        card = v;
                        break;
                    }
                }
                r.BindText = card != null && card.Bind != null ? card.Bind.Text : "";
                r.BindEnabled = card != null && card.Bind != null && card.Bind.Enabled;
                rows.Add(r);
            }
            return rows;
        }

        internal int Test_DisplayCardCount { get { return displayCards.Count; } }
        internal bool Test_DisplayNavEnabled { get { return DisplayNavEnabled; } }
        internal int Test_HistoryTrackCount { get { return 1 + extraTrackRows.Count; } }

        internal List<TestSourceRow> Test_SourceRows()
        {
            List<TestSourceRow> rows = new List<TestSourceRow>();
            if (srcList == null) return rows;
            foreach (string f in srcList.Sources)
            {
                rows.Add(new TestSourceRow
                {
                    Path = f,
                    Enabled = srcList.IsOn(f),
                    Count = srcList.CountOf(f),
                    Pending = srcList.IsPending(f)
                });
            }
            return rows;
        }

        // ---- semantic control operations (no coordinates, no focus) --------

        private FlatButton ResolveClickButton(string target, out int page)
        {
            page = -1;
            switch (target)
            {
                case "overview.prev": page = 0; return btnPrev;
                case "overview.next": page = 0; return btnNext;
                case "sources.recount": page = 1; return btnRecount;
                case "sources.allOn": page = 1; return btnAllOn;
                case "sources.allOff": page = 1; return btnAllOff;
                case "sources.subscribe": page = 1; return btnSubscribe;
                case "sources.clearCache": page = 1; return btnClearCache;
            }
            return null;
        }

        internal TestUiStatus Test_ValidateClick(string target)
        {
            int page;
            FlatButton b = ResolveClickButton(target, out page);
            if (b == null) return TestUiStatus.UnknownTarget;
            if (currentPage != page) return TestUiStatus.NotOnPage;
            if (!b.Enabled) return TestUiStatus.Disabled;
            return TestUiStatus.Ok;
        }

        internal TestUiStatus Test_Click(string target)
        {
            int page;
            FlatButton b = ResolveClickButton(target, out page);
            if (b == null) return TestUiStatus.UnknownTarget;
            if (currentPage != page) return TestUiStatus.NotOnPage;
            if (!b.Enabled) return TestUiStatus.Disabled;
            // PerformClick goes straight to the real Click handler; no mouse
            // message, focus change or coordinate is involved.
            b.PerformClick();
            return TestUiStatus.Ok;
        }

        internal TestUiStatus Test_Select(string target, int index)
        {
            int page;
            KitDropdown combo = null;
            SegmentedControl seg = null;
            switch (target)
            {
                case "overview.style": page = 0; combo = cmbStyle; break;
                case "overview.interval": page = 0; combo = cmbInterval; break;
                case "overview.order": page = 0; combo = cmbOrder; break;
                case "general.theme": page = 4; seg = segTheme; break;
                case "general.language": page = 4; combo = cmbLang; break;
                case "display.mode": page = 2; seg = segDisplayMode; break;
                case "display.update": page = 2; seg = segDisplayUpdate; break;
                default: return TestUiStatus.UnknownTarget;
            }
            if (combo == null && seg == null) return TestUiStatus.UnknownTarget;
            if (currentPage != page) return TestUiStatus.NotOnPage;
            if (seg != null && !seg.Enabled) return TestUiStatus.Disabled;
            if (combo != null && !combo.Enabled) return TestUiStatus.Disabled;
            int count = combo != null ? combo.Items.Length : seg.Items.Length;
            if (index < 0 || index >= count) return TestUiStatus.InvalidIndex;
            // Set the real control property so its SelectedIndexChanged handler
            // runs exactly as it does for a user selection.
            if (combo != null) combo.SelectedIndex = index;
            else seg.SelectedIndex = index;
            return TestUiStatus.Ok;
        }

        internal TestUiStatus Test_Toggle(string target)
        {
            ToggleSwitch sw;
            switch (target)
            {
                case "general.autoStart": sw = swAutoStart; break;
                case "general.startMinimized": sw = swStartTray; break;
                case "general.updateCheck": sw = swUpdateCheck; break;
                case "general.aspectAware": sw = swAspectAware; break;
                case "general.colorMode": sw = swColorMode; break;
                case "general.colorSlide": sw = swColorSlide; break;
                case "general.colorRhythm": sw = swColorRhythm; break;
                case "general.colorDim": sw = swColorDim; break;
                default: return TestUiStatus.UnknownTarget;
            }
            if (currentPage != 4) return TestUiStatus.NotOnPage;
            if (sw == null) return TestUiStatus.UnknownTarget;
            if (!sw.Enabled) return TestUiStatus.Disabled;
            // Flip the real property so its CheckedChanged handler runs.
            sw.Checked = !sw.Checked;
            return TestUiStatus.Ok;
        }

        internal void Test_ShowPage(int page)
        {
            ShowPage(page);
        }

        internal bool Test_TogglePauseValue()
        {
            TogglePause();
            return Config.RotationPaused;
        }

        // ---- domain operations (used only by TestActions) -----------------

        internal int Test_SourceIndexOf(string path)
        {
            if (srcList == null || string.IsNullOrEmpty(path)) return -1;
            string want = path.Trim();
            string wantFull = null;
            try { wantFull = Path.GetFullPath(want).TrimEnd('\\'); } catch { }
            IList<string> list = srcList.Sources;
            for (int i = 0; i < list.Count; i++)
            {
                string f = list[i];
                if (f == null) continue;
                if (string.Equals(f.Trim(), want, StringComparison.OrdinalIgnoreCase)) return i;
                if (wantFull != null)
                {
                    try
                    {
                        string fFull = Path.GetFullPath(f.Trim()).TrimEnd('\\');
                        if (string.Equals(fFull, wantFull, StringComparison.OrdinalIgnoreCase)) return i;
                    }
                    catch { }
                }
            }
            return -1;
        }

        internal bool Test_AddSource(string fullPath)
        {
            if (srcList == null) return false;
            if (Test_SourceIndexOf(fullPath) >= 0) return false;
            if (!srcList.AddSource(fullPath)) return false;
            OnSourcesEdited();
            StartSourceCounts(false);
            SetStatus(delegate { return Loc.F("status.folder.added", fullPath); });
            return true;
        }

        internal bool Test_RemoveSource(string fullPath)
        {
            if (srcList == null) return false;
            int i = Test_SourceIndexOf(fullPath);
            if (i < 0) return false;
            srcList.RemoveAt(i);
            OnSourcesEdited();
            return true;
        }

        internal bool Test_SetSourceEnabled(string fullPath, bool enabled)
        {
            if (srcList == null) return false;
            int i = Test_SourceIndexOf(fullPath);
            if (i < 0) return false;
            string actual = srcList.Sources[i];
            if (!srcList.SetOn(actual, enabled)) return false;
            OnSourcesEdited();
            return true;
        }

        internal void Test_SetAllSources(bool enabled)
        {
            if (srcList == null) return;
            srcList.SetAll(enabled);
            OnSourcesEdited();
        }

        internal bool Test_SetManualPicked(List<string> paths)
        {
            Config.ManualPicked = paths == null ? new List<string>() : new List<string>(paths);
            bool saved = Config.Save();
            RefreshManualBadge();
            RefreshNowCard();
            RefreshStatusLine();
            return saved;
        }

        internal void Test_AutoRotate()
        {
            AutoRotate();
        }

        internal bool Test_ColorSlideCardVisible
        {
            get { return cardColor != null && colorSlideShown; }
        }

        internal bool Test_RhythmCardVisible
        {
            get { return cardColor != null && colorSlideShown; }
        }

        internal bool Test_DimCardVisible
        {
            get { return cardColor != null && colorSlideShown; }
        }

        internal bool Test_SetDisplaySources(string monitorId, List<string> folders)
        {
            if (FindMonitor(monitorId) == null) return false;
            Config.SetMonitorSources(monitorId, folders);
            bool ok = Config.Save();
            SyncBindButtons();
            if (ok)
            {
                SyncDefaultSnapshotFromLive();
                RefreshSceneUi();
            }
            return ok;
        }

        internal bool Test_TryCommitHotkey(int next, int prev)
        {
            return CommitHotkey(next, prev);
        }
    }
}
