using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace WallpaperChanger
{
    public partial class MainForm
    {
        private const int TrackRowStep = 118;

        // ---- track-driven window height -------------------------------------

        // Number of extra history tracks shown under the primary one: one per
        // non-primary active monitor in independent mode, 0 otherwise.
        private int ExtraTrackCount()
        {
            if (!UseIndependentMode) return 0;
            int extra = 0;
            foreach (MonitorInfo m in monitors)
            {
                if (m == null || string.IsNullOrEmpty(m.Id)) continue;
                if (primaryTrack != null
                    && string.Equals(m.Id, primaryTrack.MonitorId, StringComparison.OrdinalIgnoreCase))
                    continue;
                extra++;
            }
            return extra;
        }

        // Design-pixel size of the fixed window. Width never changes; the
        // height is the overview's base height plus one TrackRowStep per extra
        // history track, so every display's strip is on screen without
        // scrolling.
        private Size DesignWindowSize()
        {
            return new Size(Theme.WindowW, Theme.WindowH + ExtraTrackCount() * TrackRowStep);
        }

        // Physical window size for a DPI: the design size scaled, capped by the
        // work area of the screen the window is on (a stack taller than the
        // screen falls back to the PageStack scroller).
        private Size DesiredWindowSize(int dpi)
        {
            Size design = DesignWindowSize();
            Size wanted = new Size(
                (int)Math.Round(design.Width * dpi / 96.0),
                (int)Math.Round(design.Height * dpi / 96.0));
            Rectangle wa = Screen.FromControl(this).WorkingArea;
            wanted.Width = Math.Min(wanted.Width, wa.Width);
            wanted.Height = Math.Min(wanted.Height, wa.Height);
            return wanted;
        }

        // Re-apply the track-driven height when the display mode, style or
        // topology changes while the window is already open. The top edge stays
        // put (the window grows downward) unless the bottom would leave the
        // work area, in which case it slides up just enough.
        private void SyncWindowHeightToTracks()
        {
            if (!IsHandleCreated) return;
            Size wanted = DesiredWindowSize(DeviceDpi > 0 ? DeviceDpi : 96);
            if (Size == wanted) return;
            Rectangle wa = Screen.FromControl(this).WorkingArea;
            int top = Math.Max(wa.Top, Math.Min(Top, wa.Bottom - wanted.Height));
            Bounds = new Rectangle(Left, top, wanted.Width, wanted.Height);
            LayoutChrome();
        }

        private sealed class TrackRow
        {
            public string MonitorId;
            public HistoryList List;
        }

        private sealed class DisplayCardView
        {
            public string MonitorId;
            public PreviewBox Preview;
            public KitLabel Label;
            public KitLabel File;
            public KitLabel Source;
            public FlatButton Bind;
            public string LastPath = "";
        }

        private const int PreviewTileMaxW = 224;
        private const int PreviewTileGap = 12;

        private sealed class RoundPlan
        {
            public MonitorInfo Monitor;
            public DisplayTrack Track;
            public string Path;
            public bool Redo;
            public bool FromPrevious;
            public int PoolCount;
        }

        private sealed class RoundResult
        {
            public RoundPlan Plan;
            public bool Ok;
        }

        private List<MonitorInfo> monitors = new List<MonitorInfo>();
        private readonly Dictionary<string, DisplayTrack> displayTracks =
            new Dictionary<string, DisplayTrack>(StringComparer.OrdinalIgnoreCase);
        private readonly List<TrackRow> extraTrackRows = new List<TrackRow>();
        private readonly List<DisplayCardView> displayCards = new List<DisplayCardView>();

        private PageStack displayPage;
        private CardPanel cardDisplayPreviews;
        private CardPanel cardDisplayPolicy;
        private SegmentedControl segDisplayMode;
        private SegmentedControl segDisplayUpdate;
        private KitLabel lblDisplayModeCap;
        private KitLabel lblDisplayUpdateCap;
        private KitLabel lblDisplayNote;
        private System.Windows.Forms.Timer topologyTimer;
        private int sequentialCursor;
        private bool sequentialStarted;

        private bool UseIndependentMode
        {
            get
            {
                return DisplayPolicy.IsIndependent(Config.DisplayMode, Config.Style, monitors.Count);
            }
        }

        private DisplayTrack FindTrackById(string monitorId)
        {
            if (string.IsNullOrEmpty(monitorId)) return null;
            DisplayTrack tr;
            if (displayTracks.TryGetValue(monitorId, out tr)) return tr;
            return null;
        }

        private MonitorInfo FindMonitor(string monitorId)
        {
            foreach (MonitorInfo m in monitors)
                if (m != null && string.Equals(m.Id, monitorId, StringComparison.OrdinalIgnoreCase))
                    return m;
            return null;
        }

        private DisplayTrack CreateDisplayTrack(MonitorInfo monitor)
        {
            DisplayTrack tr = new DisplayTrack();
            tr.MonitorId = monitor != null ? monitor.Id ?? "" : "";
            if (monitor != null)
            {
                string cursor = Config.GetMonitorLastApplied(monitor.Id);
                if (string.IsNullOrEmpty(cursor) && monitor.IsPrimary)
                    cursor = Config.LastApplied ?? "";
                tr.LastApplied = cursor ?? "";
            }
            return tr;
        }

        private void CopyTrackState(DisplayTrack src, DisplayTrack dst)
        {
            if (src == null || dst == null || ReferenceEquals(src, dst)) return;
            dst.History.Clear();
            dst.History.AddRange(src.History);
            dst.Forward.Clear();
            dst.Forward.AddRange(src.Forward);
            dst.WorkList.Clear();
            dst.WorkList.AddRange(src.WorkList);
            dst.WorkIndex = src.WorkIndex;
            dst.LastApplied = src.LastApplied;
            dst.LastTotal = src.LastTotal;
            dst.HistHi = src.HistHi;
            dst.HistLo = src.HistLo;
            dst.Initialized = src.Initialized;
        }

        // Called after Config.Load. Discovers the active topology, restores
        // per-monitor cursors and builds the display page's previews.
        private void InitDisplayTracking()
        {
            monitors = DisplayTopology.Discover();
            displayTracks.Clear();
            displayTracks[""] = primaryTrack;
            foreach (MonitorInfo m in monitors)
            {
                if (m == null || string.IsNullOrEmpty(m.Id)) continue;
                DisplayTrack tr = CreateDisplayTrack(m);
                displayTracks[m.Id] = tr;
            }
            MonitorInfo primary = monitors.Count > 0 ? monitors[0] : null;
            foreach (MonitorInfo m in monitors)
            {
                if (m != null && m.IsPrimary) { primary = m; break; }
            }
            if (primary != null)
            {
                DisplayTrack pt = FindTrackById(primary.Id);
                if (pt != null)
                {
                    primaryTrack = pt;
                    primaryTrack.Initialized = true;
                }
            }
            SeedStartupDisplayWallpapers();
            SyncSequentialCursorFromConfig();
            // The primary preview was constructed before discovery; mirror the
            // startup state into the real primary track and refresh the shells.
            RebuildDisplayCards();
            SyncDisplayNav();
            SyncDisplayControls();
            SyncHistoryTracks();
            RebuildHistory();
            RefreshNowCard();
            RefreshDisplayPreviews();
        }

        private void RefreshDisplayTopology()
        {
            string oldPrimaryId = primaryTrack == null ? "" : primaryTrack.MonitorId ?? "";
            monitors = DisplayTopology.Discover();
            foreach (MonitorInfo m in monitors)
            {
                if (m == null || string.IsNullOrEmpty(m.Id)) continue;
                if (!displayTracks.ContainsKey(m.Id))
                    displayTracks[m.Id] = CreateDisplayTrack(m);
            }
            MonitorInfo primary = monitors.Count > 0 ? monitors[0] : null;
            foreach (MonitorInfo m in monitors)
            {
                if (m != null && m.IsPrimary) { primary = m; break; }
            }
            if (primary != null)
            {
                DisplayTrack pt = FindTrackById(primary.Id);
                if (pt != null)
                {
                    primaryTrack = pt;
                    primaryTrack.Initialized = true;
                }
            }
            else if (primaryTrack == null)
            {
                primaryTrack = new DisplayTrack { MonitorId = "", Initialized = true };
            }
            if (!string.Equals(oldPrimaryId, primaryTrack.MonitorId, StringComparison.OrdinalIgnoreCase))
                historySweep = false;
            if (monitors.Count < 2 && currentPage == 2) ShowPage(0);
            SeedStartupDisplayWallpapers();
            SyncSequentialCursorFromConfig();
            RebuildDisplayCards();
            SyncDisplayNav();
            SyncDisplayControls();
            SyncHistoryTracks();
            RebuildHistory();
            RefreshNowCard();
            RefreshDisplayPreviews();
        }

        // Independent-mode startup: the primary track gets the live desktop
        // wallpaper pushed by the constructor, but the other monitors stayed
        // empty until their first switch. Seed every active monitor from the
        // shell's current wallpaper so its history track and preview open on
        // what is actually on that screen.
        private void SeedStartupDisplayWallpapers()
        {
            if (Program.TestMode || Program.DiagnosticRun) return;
            foreach (MonitorInfo m in monitors)
            {
                if (m == null || string.IsNullOrEmpty(m.Id)) continue;
                DisplayTrack tr = FindTrackById(m.Id);
                if (tr == null || tr.History.Count > 0) continue;
                string cur = WallpaperEngine.GetMonitorWallpaper(m.Id);
                if (string.IsNullOrEmpty(cur)) cur = tr.LastApplied;
                if (!string.IsNullOrEmpty(cur) && File.Exists(cur))
                    PushTrackHistory(tr, cur);
            }
        }

        private void SyncSequentialCursorFromConfig()
        {
            sequentialCursor = 0;
            sequentialStarted = false;
            string nextId = Config.DisplayNext ?? "";
            if (nextId.Length == 0 || monitors.Count == 0) return;
            for (int i = 0; i < monitors.Count; i++)
            {
                MonitorInfo m = monitors[i];
                if (m != null && string.Equals(m.Id, nextId, StringComparison.OrdinalIgnoreCase))
                {
                    sequentialCursor = i;
                    sequentialStarted = true;
                    return;
                }
            }
        }

        private void ResetSequentialCursor()
        {
            sequentialCursor = 0;
            sequentialStarted = false;
            Config.DisplayNext = "";
        }

        private void ScheduleTopologyRefresh()
        {
            if (Program.DiagnosticRun && TestHooks.MonitorOverride == null) return;
            if (topologyTimer == null)
            {
                topologyTimer = new System.Windows.Forms.Timer();
                topologyTimer.Interval = 300;
                topologyTimer.Tick += delegate
                {
                    topologyTimer.Stop();
                    // Topology rebuilds mutate the track table and UI; finish
                    // the in-flight wallpaper round first, then settle.
                    if (busy || (!Enabled && !Program.TestMode) || testSceneForm != null)
                    {
                        topologyTimer.Start();
                        return;
                    }
                    RefreshDisplayTopology();
                };
            }
            topologyTimer.Stop();
            topologyTimer.Start();
        }

        internal void Test_RefreshTopology()
        {
            RefreshDisplayTopology();
        }

        internal void Test_PreviewDisplayMode(int mode, int update)
        {
            Config.DisplayMode = mode == DisplayPolicy.Independent
                ? DisplayPolicy.Independent : DisplayPolicy.Shared;
            Config.DisplayUpdate = update == DisplayPolicy.Sequential
                ? DisplayPolicy.Sequential : DisplayPolicy.Together;
            DisplayPolicy.Normalize(ref Config.DisplayMode, ref Config.DisplayUpdate);
            if (Config.DisplayMode == DisplayPolicy.Independent) InitializeIndependentTracks();
            SyncDisplayControls();
            SyncHistoryTracks();
            RebuildHistory();
            RefreshNowCard();
            RefreshDisplayPreviews();
        }

        private void SyncDisplayNav()
        {
            if (rail == null) return;
            rail.DisabledHint = Loc.T("disp.disabled.hint");
            rail.SetItemEnabled(2, monitors.Count >= 2);
        }

        private bool DisplayNavEnabled
        {
            get { return monitors.Count >= 2; }
        }

        private string MonitorLabel(MonitorInfo m)
        {
            if (m == null) return "";
            return Loc.F(m.IsPrimary ? "disp.label.primary" : "disp.label.secondary", m.Number);
        }

        private string MonitorLabelForTrack(DisplayTrack tr)
        {
            if (tr == null) return "";
            MonitorInfo m = FindMonitor(tr.MonitorId);
            if (m != null) return MonitorLabel(m);
            return Loc.F("disp.label.secondary", 1);
        }

        private string TrackCaption(DisplayTrack tr)
        {
            string recent = Loc.F("hist.recent", 5);
            if (!UseIndependentMode) return recent;
            return MonitorLabelForTrack(tr) + " · " + recent;
        }

        private void MirrorSharedTracks()
        {
            if (primaryTrack == null || string.IsNullOrEmpty(primaryTrack.MonitorId)) return;
            foreach (MonitorInfo m in monitors)
            {
                if (m == null || string.IsNullOrEmpty(m.Id)) continue;
                DisplayTrack tr = FindTrackById(m.Id);
                if (tr != null && !ReferenceEquals(tr, primaryTrack)) CopyTrackState(primaryTrack, tr);
            }
        }

        // Switching per-display rotation on at runtime leaves every active
        // monitor with its own track. A track that already has history keeps
        // it (in shared mode every track mirrored the same wallpapers); an
        // empty one is seeded with what that monitor is actually showing.
        //
        // Nothing is copied from the primary track any more. Copying it used
        // to hand the secondary the primary's shuffled deck and cursor, so
        // both monitors walked the same deck one step apart: every Next gave
        // display A the wallpaper display B had just left. The deck is dropped
        // too - a track that inherited one from shared mirroring has to
        // shuffle its own on the next fresh pick.
        private void InitializeIndependentTracks()
        {
            if (!UseIndependentMode) return;
            foreach (MonitorInfo m in monitors)
            {
                if (m == null || string.IsNullOrEmpty(m.Id)) continue;
                DisplayTrack tr = FindTrackById(m.Id);
                if (tr == null || ReferenceEquals(tr, primaryTrack)) continue;
                if (tr.History.Count == 0)
                {
                    string cur = null;
                    if (!Program.TestMode && !Program.DiagnosticRun)
                        cur = WallpaperEngine.GetMonitorWallpaper(m.Id);
                    if (string.IsNullOrEmpty(cur)) cur = tr.LastApplied;
                    if (string.IsNullOrEmpty(cur)) cur = primaryTrack.LastApplied;
                    if (!string.IsNullOrEmpty(cur) && File.Exists(cur))
                    {
                        PushTrackHistory(tr, cur);
                        tr.LastApplied = cur;
                    }
                }
                tr.WorkList.Clear();
                tr.WorkIndex = 0;
                tr.Initialized = true;
            }
        }

        // ---- display settings page -----------------------------------------

        private void BuildDisplayPage()
        {
            displayPage = NewPage("nav.displays", "disp.page.note");
            cardDisplayPreviews = CardText(displayPage.AddCard(252),
                "disp.preview.title", null);
            cardDisplayPolicy = CardText(displayPage.AddCard(222),
                "disp.policy.title", "disp.policy.note");

            // The segmented controls run to the card's right edge: English and
            // Japanese option labels ("Separate wallpaper per display", "Update
            // one by one") are far wider than the CJK ones the 300px design was
            // sized for. At 300px the control wrapped to two rows, its grown
            // height overlapped the next label and the note, and the fixed-Y
            // column broke apart.
            lblDisplayModeCap = cardDisplayPolicy.AddChild(
                Txt(LabelStyle.BodyBold), 0, 4, 220, 22);
            segDisplayMode = cardDisplayPolicy.AddChild(
                new SegmentedControl(), 236, 0, 448, 34);
            segDisplayMode.Items = new string[] {
                Loc.T("disp.mode.shared"), Loc.T("disp.mode.independent") };
            segDisplayMode.SelectedIndexChanged += delegate
            {
                if (loadingUi) return;
                int mode = segDisplayMode.SelectedIndex;
                Config.DisplayMode = mode == DisplayPolicy.Independent
                    ? DisplayPolicy.Independent : DisplayPolicy.Shared;
                if (Config.DisplayMode == DisplayPolicy.Shared
                    || Config.DisplayUpdate != DisplayPolicy.Sequential)
                {
                    ResetSequentialCursor();
                }
                if (Config.DisplayMode == DisplayPolicy.Shared) Config.DisplayUpdate = DisplayPolicy.Together;
                DisplayPolicy.Normalize(ref Config.DisplayMode, ref Config.DisplayUpdate);
                SaveDisplaySettings();
                SyncDisplayControls();
                if (Config.DisplayMode == DisplayPolicy.Independent) InitializeIndependentTracks();
                SyncHistoryTracks();
                RebuildHistory();
                RefreshNowCard();
                RefreshDisplayPreviews();
            };

            lblDisplayUpdateCap = cardDisplayPolicy.AddChild(
                Txt(LabelStyle.BodyBold), 0, 52, 220, 22);
            segDisplayUpdate = cardDisplayPolicy.AddChild(
                new SegmentedControl(), 236, 48, 448, 34);
            segDisplayUpdate.Items = new string[] {
                Loc.T("disp.update.together"), Loc.T("disp.update.sequential") };
            segDisplayUpdate.SelectedIndexChanged += delegate
            {
                if (loadingUi) return;
                if (Config.DisplayMode != DisplayPolicy.Independent) return;
                int next = segDisplayUpdate.SelectedIndex == DisplayPolicy.Sequential
                    ? DisplayPolicy.Sequential : DisplayPolicy.Together;
                if (next != Config.DisplayUpdate)
                {
                    ResetSequentialCursor();
                }
                Config.DisplayUpdate = next;
                DisplayPolicy.Normalize(ref Config.DisplayMode, ref Config.DisplayUpdate);
                SaveDisplaySettings();
                SyncDisplayControls();
            };

            lblDisplayNote = cardDisplayPolicy.AddChild(
                Txt(LabelStyle.CardNote, true), 0, 98, 684, 36);
            lblDisplayNote.Wrap = true;
        }

        private void RefreshDisplayTexts()
        {
            if (segDisplayMode != null)
            {
                SetSegItems(segDisplayMode, new string[] {
                    Loc.T("disp.mode.shared"), Loc.T("disp.mode.independent") });
            }
            if (segDisplayUpdate != null)
            {
                SetSegItems(segDisplayUpdate, new string[] {
                    Loc.T("disp.update.together"), Loc.T("disp.update.sequential") });
            }
            if (lblDisplayModeCap != null) lblDisplayModeCap.Text = Loc.T("disp.mode.cap");
            if (lblDisplayUpdateCap != null) lblDisplayUpdateCap.Text = Loc.T("disp.update.cap");
            SyncDisplayControls();
            RefreshDisplayCardsTexts();
        }

        private void SyncDisplayControls()
        {
            if (segDisplayMode == null || segDisplayUpdate == null) return;
            bool span = Config.Style == WallpaperStyle.Span;
            bool blocked = busy || monitors.Count < 2 || span;
            int mode = Config.DisplayMode == DisplayPolicy.Independent
                ? DisplayPolicy.Independent : DisplayPolicy.Shared;
            if (span) mode = DisplayPolicy.Shared;
            int update = mode == DisplayPolicy.Independent && Config.DisplayUpdate == DisplayPolicy.Sequential
                ? DisplayPolicy.Sequential : DisplayPolicy.Together;
            bool prev = loadingUi;
            loadingUi = true;
            try
            {
                segDisplayMode.SelectedIndex = mode;
                segDisplayUpdate.SelectedIndex = update;
            }
            finally { loadingUi = prev; }

            segDisplayMode.Enabled = !blocked;
            segDisplayUpdate.Enabled = !blocked && mode == DisplayPolicy.Independent;
            if (lblDisplayModeCap != null) lblDisplayModeCap.Enabled = !blocked;
            if (lblDisplayUpdateCap != null) lblDisplayUpdateCap.Enabled = !blocked && mode == DisplayPolicy.Independent;
            if (lblDisplayNote != null)
            {
                string key = span ? "disp.note.span"
                    : (mode != DisplayPolicy.Independent ? "disp.note.shared"
                        : (update == DisplayPolicy.Sequential
                            ? "disp.note.sequential" : "disp.note.independent"));
                lblDisplayNote.Text = Loc.T(key);
            }
            cardDisplayPolicy?.Relayout();
            SyncBindButtons();
            RefreshResetUi();
        }

        private bool SaveDisplaySettings()
        {
            bool ok = Config.Save();
            dirty = !ok;
            RefreshDirty();
            if (!ok)
            {
                SetStatus(delegate { return Loc.T("status.savefail"); }, true);
            }
            else
            {
                SyncDefaultSnapshotFromLive();
                RefreshSceneUi();
            }
            return ok;
        }

        private void NormalizeDisplayAfterStyleChange()
        {
            if (Config.Style == WallpaperStyle.Span && Config.DisplayMode == DisplayPolicy.Independent)
            {
                Config.DisplayMode = DisplayPolicy.Shared;
                Config.DisplayUpdate = DisplayPolicy.Together;
                SaveDisplaySettings();
                SyncDisplayControls();
                SyncHistoryTracks();
                RebuildHistory();
                RefreshNowCard();
                RefreshDisplayPreviews();
                SetStatus(delegate { return Loc.T("disp.span.forced"); });
                return;
            }
            SyncDisplayControls();
        }

        // ---- preview cards --------------------------------------------------

        private void RebuildDisplayCards()
        {
            if (displayPage == null || cardDisplayPreviews == null) return;
            CloseDisplaySources();
            foreach (DisplayCardView old in displayCards)
            {
                if (old.Preview != null)
                {
                    cardDisplayPreviews.RemoveChild(old.Preview);
                    try { old.Preview.Dispose(); } catch { }
                }
                if (old.Label != null)
                {
                    cardDisplayPreviews.RemoveChild(old.Label);
                    try { old.Label.Dispose(); } catch { }
                }
                if (old.File != null)
                {
                    cardDisplayPreviews.RemoveChild(old.File);
                    try { old.File.Dispose(); } catch { }
                }
                if (old.Source != null)
                {
                    cardDisplayPreviews.RemoveChild(old.Source);
                    try { old.Source.Dispose(); } catch { }
                }
                if (old.Bind != null)
                {
                    cardDisplayPreviews.RemoveChild(old.Bind);
                    try { old.Bind.Dispose(); } catch { }
                }
            }
            displayCards.Clear();
            List<MonitorInfo> list = new List<MonitorInfo>();
            foreach (MonitorInfo m in monitors)
            {
                if (m == null || string.IsNullOrEmpty(m.Id)) continue;
                list.Add(m);
            }
            int n = Math.Max(1, list.Count);
            int tileW = (684 - PreviewTileGap * (n - 1)) / n;
            if (tileW > PreviewTileMaxW) tileW = PreviewTileMaxW;
            if (tileW < 96) tileW = 96;
            int previewH = (int)Math.Round(tileW * 9.0 / 16.0);
            int yLabel = previewH + 6;
            int yFile = yLabel + 20;
            int ySource = yFile + 18;
            int yBind = ySource + 20;
            int contentH = yBind + Theme.BtnSmallH;

            for (int i = 0; i < list.Count; i++)
            {
                MonitorInfo m = list[i];
                int x = i * (tileW + PreviewTileGap);
                PreviewBox pv = cardDisplayPreviews.AddChild(
                    new PreviewBox(), x, 0, tileW, previewH);
                pv.EmptyText = Loc.T("ov.preview.none");
                pv.Pill = m.IsPrimary ? Loc.T("disp.primary") : "";
                KitLabel label = cardDisplayPreviews.AddChild(
                    Txt(LabelStyle.BodyBold), x, yLabel, tileW, 20);
                KitLabel file = cardDisplayPreviews.AddChild(
                    Txt(LabelStyle.Sub, true), x, yFile, tileW, 18);
                KitLabel source = cardDisplayPreviews.AddChild(
                    Txt(LabelStyle.Cap, true), x, ySource, tileW, 16);
                label.Ellipsis = true;
                file.Ellipsis = true;
                source.Ellipsis = true;
                string monitorId = m.Id;
                FlatButton bind = cardDisplayPreviews.AddChild(
                    new FlatButton(), x, yBind, tileW, Theme.BtnSmallH);
                bind.Kind = BtnKind.Secondary;
                bind.Compact = true;
                bind.Click += delegate { OpenDisplaySources(monitorId); };
                bind.MouseEnter += delegate
                {
                    if (!bind.Enabled && !UseIndependentMode) ShowBindTip(bind);
                };
                bind.MouseLeave += delegate { HideBindTip(); };
                pv.Visible = true;
                displayCards.Add(new DisplayCardView
                {
                    MonitorId = m.Id,
                    Preview = pv,
                    Label = label,
                    File = file,
                    Source = source,
                    Bind = bind
                });
            }
            cardDisplayPreviews.ApplyPlacements();
            Theme.ApplyTo(cardDisplayPreviews);
            displayPage.SetCardHeight(cardDisplayPreviews, 18 + 30 + contentH + 18);
            RefreshDisplayCardsTexts();
            displayPage.RefreshLayout();
        }

        private void RefreshDisplayCardsTexts()
        {
            if (displayCards.Count == 0) return;
            foreach (DisplayCardView v in displayCards)
            {
                MonitorInfo m = FindMonitor(v.MonitorId);
                if (m == null) continue;
                if (v.Label != null) v.Label.Text = MonitorLabel(m);
                if (v.Preview != null)
                {
                    v.Preview.EmptyText = Loc.T("ov.preview.none");
                    v.Preview.Pill = m.IsPrimary ? Loc.T("disp.primary") : "";
                }
            }
            SyncBindButtons();
            if (displayPage != null) displayPage.RefreshLayout();
        }

        // ---- per-monitor source bindings -----------------------------------

        private DisplaySourceForm bindForm;
        private HoverTip bindTip;

        private void OpenDisplaySources(string monitorId)
        {
            if (!UseIndependentMode || bindForm != null) return;
            MonitorInfo m = FindMonitor(monitorId);
            string label = m != null ? MonitorLabel(m) : "";
            Action synced = delegate
            {
                SyncBindButtons();
                SyncDefaultSnapshotFromLive();
                RefreshSceneUi();
            };
            using (DisplaySourceForm form = new DisplaySourceForm(monitorId, label, synced))
            {
                bindForm = form;
                try
                {
                    form.ShowDialog(this);
                }
                finally
                {
                    if (ReferenceEquals(bindForm, form)) bindForm = null;
                    SyncBindButtons();
                }
            }
        }

        private void CloseDisplaySources()
        {
            if (bindForm == null) return;
            DisplaySourceForm f = bindForm;
            bindForm = null;
            try { f.Close(); } catch { }
        }

        private void ShowBindTip(Control anchor)
        {
            if (anchor == null) return;
            if (bindTip == null) bindTip = new HoverTip();
            bindTip.ShowHint(Loc.T("disp.bind.sharedhint"), anchor.RectangleToScreen(anchor.ClientRectangle), anchor);
        }

        private void HideBindTip()
        {
            if (bindTip != null) bindTip.HideHint();
        }

        private void SyncBindButtons()
        {
            bool ready = UseIndependentMode && !busy;
            foreach (DisplayCardView v in displayCards)
            {
                if (v.Bind == null) continue;
                int n = EnabledBoundSourceCount(v.MonitorId);
                v.Bind.Text = n == 0 ? Loc.T("disp.bind.all") : Loc.F("disp.bind.count", n);
                v.Bind.AccessibleName = Loc.T("disp.bind.title");
                v.Bind.Enabled = ready;
                if (!ready) HideBindTip();
            }
        }

        // Folders bound to a monitor that are still configured and enabled.
        // Anything else (a removed or turned-off source, a monitor id that is
        // not plugged in right now) simply takes no part.
        internal static List<string> EnabledBoundSources(string monitorId)
        {
            List<string> result = new List<string>();
            foreach (string folder in Config.GetMonitorSources(monitorId))
            {
                if (!Config.IsSourceEnabled(folder)) continue;
                foreach (string f in Config.Folders)
                {
                    if (f != null && string.Equals(f.Trim(), folder.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        result.Add(folder);
                        break;
                    }
                }
            }
            return result;
        }

        // Enabled cloud subscriptions bound to a monitor, as canonical source
        // ids. Unknown or switched-off subscriptions take no part.
        internal static List<string> EnabledBoundCloudSourceIds(string monitorId)
        {
            List<string> result = new List<string>();
            foreach (string token in Config.GetMonitorSources(monitorId))
            {
                if (!Config.IsCloudBindingToken(token)) continue;
                string id = Config.CloudBindingId(token);
                CloudSourceConfig cs = Config.FindCloudSource(id);
                if (cs == null || !cs.Enabled) continue;
                if (result.Contains(cs.Id)) continue;
                result.Add(cs.Id);
            }
            return result;
        }

        internal static int EnabledBoundSourceCount(string monitorId)
        {
            return EnabledBoundSources(monitorId).Count + EnabledBoundCloudSourceIds(monitorId).Count;
        }

        // The rotation pool for one monitor: its bound local sources and/or
        // bound cloud subscriptions when it has any, otherwise the shared pool
        // the caller already built.
        private List<string> PoolForMonitor(MonitorInfo m, List<string> globalPool, bool recursive)
        {
            string id = m != null ? m.Id : "";
            List<string> bound = EnabledBoundSources(id);
            List<string> cloudIds = EnabledBoundCloudSourceIds(id);
            if (bound.Count == 0 && cloudIds.Count == 0) return globalPool;
            List<string> scan = bound.Count > 0
                ? ImageScanner.ScanMany(bound, recursive) : new List<string>();
            bool usedFallback;
            List<string> pool = BuildRotationPool(scan, out usedFallback, false);
            if (cloudIds.Count > 0 && Config.ManualPicked.Count == 0 && cloud != null)
            {
                HashSet<string> have = new HashSet<string>(pool, StringComparer.OrdinalIgnoreCase);
                foreach (string p in cloud.FreshRotationPaths(cloudIds))
                {
                    if (have.Add(p)) pool.Add(p);
                }
                if (pool.Count == 0)
                {
                    foreach (string p in cloud.ConsumedFallbackPaths(cloudIds))
                    {
                        if (have.Add(p)) pool.Add(p);
                    }
                }
            }
            return pool;
        }

        private void RefreshDisplayPreviews()
        {
            if (displayPage == null || !displayPage.Visible) return;
            foreach (DisplayCardView v in displayCards)
            {
                DisplayTrack tr = FindTrackById(v.MonitorId);
                string cur = tr != null && tr.History.Count > 0
                    ? tr.History[tr.History.Count - 1] : null;
                if (v.File != null)
                {
                    v.File.Text = string.IsNullOrEmpty(cur)
                        ? Loc.T("ov.preview.none") : Path.GetFileName(cur);
                }
                if (v.Source != null)
                {
                    v.Source.Text = string.IsNullOrEmpty(cur)
                        ? "" : Loc.T("ov.source") + " · " + SourceOf(cur);
                }
                if (v.Preview == null) continue;
                if (string.IsNullOrEmpty(cur))
                {
                    v.Preview.Image = null;
                    v.Preview.Caption = "";
                    v.LastPath = "";
                    continue;
                }
                if (string.Equals(v.LastPath, cur, StringComparison.OrdinalIgnoreCase)
                    && v.Preview.Image != null) continue;
                Image ready = PreviewThumb(cur);
                if (ready == null)
                {
                    RequestPreviewThumb(cur);
                    continue;
                }
                v.Preview.Caption = "";
                v.Preview.Image = ready;
                v.LastPath = cur;
            }
        }

        // ---- history tracks -------------------------------------------------

        private void SyncHistoryTracks()
        {
            if (histCard == null) return;
            for (int i = 0; i < extraTrackRows.Count; i++)
            {
                TrackRow row = extraTrackRows[i];
                histCard.RemoveChild(row.List);
                try { row.List.Dispose(); } catch { }
            }
            extraTrackRows.Clear();
            if (histList != null)
            {
                histList.CurrentTag = Loc.T("hist.cur");
                histList.UndoableTag = Loc.T("hist.undoable");
                histList.BackTag = Loc.T("hist.back");
                histList.EmptyText = Loc.T("hist.empty");
                histList.AccessibleName = Loc.T("hist.title");
            }
            if (UseIndependentMode)
            {
                int extra = 0;
                foreach (MonitorInfo m in monitors)
                {
                    if (m == null || string.IsNullOrEmpty(m.Id)) continue;
                    if (string.Equals(m.Id, primaryTrack.MonitorId, StringComparison.OrdinalIgnoreCase)) continue;
                    string key = m.Id;
                    HistoryList list = new HistoryList();
                    list.CurrentTag = Loc.T("hist.cur");
                    list.UndoableTag = Loc.T("hist.undoable");
                    list.BackTag = Loc.T("hist.back");
                    list.EmptyText = Loc.T("hist.empty");
                    list.AccessibleName = MonitorLabel(m) + " · " + Loc.T("hist.title");
                    list.ItemClicked += delegate { OnTrackHistoryClicked(key, list); };
                    extra++;
                    histCard.AddChild(list, 0, extra * TrackRowStep, 684, 106);
                    extraTrackRows.Add(new TrackRow { MonitorId = key, List = list });
                }
            }
            // The fixed window is as tall as the track list needs; this is the
            // single place the track rows change, so the height follows here.
            SyncWindowHeightToTracks();
        }

        // ---- independent rotation ------------------------------------------

        private void IndependentNext()
        {
            if (busy) { ReportBusy(); return; }
            if (!HasValidFolders())
            {
                SetStatus(delegate { return Loc.T("status.novalidfolder"); }, true);
                return;
            }
            StartIndependentRound(false, false);
        }

        private void IndependentAutoRotate()
        {
            if (busy) return;
            if (Config.RotationPaused) return;
            if (!HasValidFolders()) return;
            StartIndependentRound(true, false);
        }

        private void IndependentPrev()
        {
            if (busy) { ReportBusy(); return; }
            if (Config.DisplayUpdate == DisplayPolicy.Sequential)
            {
                StartIndependentRound(false, true);
                return;
            }
            bool any = false;
            foreach (MonitorInfo m in monitors)
            {
                DisplayTrack tr = FindTrackById(m.Id);
                if (tr != null && tr.History.Count >= 2) { any = true; break; }
            }
            if (!any)
            {
                SetStatus(delegate { return Loc.T("status.noprev"); }, true);
                return;
            }
            StartIndependentRound(false, true);
        }

        private void StartIndependentRound(bool auto, bool fromPrevious)
        {
            List<MonitorInfo> snapshot = new List<MonitorInfo>(monitors);
            if (snapshot.Count < 2)
            {
                NextWallpaper();
                return;
            }
            if (Config.DisplayUpdate == DisplayPolicy.Sequential)
            {
                StartSequentialStep(auto, fromPrevious, snapshot);
                return;
            }
            busy = true;
            SyncDisplayControls();
            List<string> folders = Config.EnabledFolders();
            bool recursive = Config.Recursive;

            if (fromPrevious)
            {
                List<RoundPlan> prevPlans = new List<RoundPlan>();
                foreach (MonitorInfo m in snapshot)
                {
                    DisplayTrack tr = FindTrackById(m.Id);
                    if (tr == null || tr.History.Count < 2) continue;
                    prevPlans.Add(new RoundPlan
                    {
                        Monitor = m,
                        Track = tr,
                        Path = tr.History[tr.History.Count - 2],
                        FromPrevious = true,
                        PoolCount = lastTotal
                    });
                }
                Task.Run(delegate { ApplyIndependentPlans(prevPlans); });
                return;
            }

            Task.Run(delegate
            {
                List<RoundPlan> plans = new List<RoundPlan>();
                int poolCount = 0;
                try
                {
                    bool needFresh = auto;
                    if (!needFresh)
                    {
                        foreach (MonitorInfo m in snapshot)
                        {
                            DisplayTrack tr = FindTrackById(m.Id);
                            if (tr != null && tr.Forward.Count == 0) { needFresh = true; break; }
                        }
                    }
                    List<string> pool = null;
                    if (needFresh)
                    {
                        List<string> imgs = ImageScanner.ScanMany(folders, recursive);
                        bool usedFallback;
                        pool = BuildRotationPool(imgs, out usedFallback);
                        poolCount = pool.Count;
                        if (poolCount == 0)
                        {
                            SafeUi(delegate
                            {
                                string cloudMsg = CloudEmptyStatus();
                                SetStatus(Config.ManualPicked.Count > 0
                                    ? Loc.T("status.manual.emptypool")
                                    : (cloudMsg ?? Loc.T("status.nopictures")));
                                busy = false;
                                SyncDisplayControls();
                            });
                            return;
                        }
                    }

                    HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (MonitorInfo m in snapshot)
                    {
                        DisplayTrack tr = FindTrackById(m.Id);
                        if (tr == null) continue;
                        if (!auto && tr.Forward.Count > 0)
                        {
                            string redoPath = tr.Forward[tr.Forward.Count - 1];
                            plans.Add(new RoundPlan
                            {
                                Monitor = m,
                                Track = tr,
                                Path = redoPath,
                                Redo = true,
                                PoolCount = poolCount > 0 ? poolCount : tr.LastTotal
                            });
                            used.Add(NormPath(redoPath));
                            continue;
                        }
                        if (pool == null) continue;
                        List<string> own = PoolForMonitor(m, pool, recursive);
                        if (own.Count == 0) continue;
                        HashSet<string> excluded = new HashSet<string>(used, StringComparer.OrdinalIgnoreCase);
                        AddCurrentWallpapersToExcluded(excluded, tr, snapshot);
                        string picked = PickFreshForTrack(tr,
                            NarrowPool(own, m, TrackCurrent(tr), !auto), excluded);
                        if (picked == null) continue;
                        plans.Add(new RoundPlan
                        {
                            Monitor = m,
                            Track = tr,
                            Path = picked,
                            PoolCount = own.Count
                        });
                        used.Add(NormPath(picked));
                    }
                }
                catch (Exception ex)
                {
                    Log.Write("display scan error: " + ex.Message);
                    SafeUi(delegate { busy = false; SyncDisplayControls(); });
                    return;
                }

                if (plans.Count == 0)
                {
                    SafeUi(delegate
                    {
                        SetStatus(delegate { return Loc.T("status.nothingnext"); }, true);
                        busy = false;
                        SyncDisplayControls();
                    });
                    return;
                }
                ApplyIndependentPlans(plans);
            });
        }

        // Long side of the screen a wallpaper is going to: the night filter
        // scales its copy to at most this size.
        internal static int MonitorLongSide(MonitorInfo m)
        {
            if (m == null) return 1920;
            int w = m.Bounds.Width, h = m.Bounds.Height;
            if (w < 64 || h < 64) return 1920;
            return Math.Max(w, h);
        }

        // Canonical form for the exclusion sets: tracks store full paths
        // (PushTrackHistory/Commit run Path.GetFullPath, which also expands
        // 8.3 aliases), while a scan can hand back the folder exactly as it
        // was configured, so both sides have to be compared in one spelling.
        private static string NormPath(string p)
        {
            if (string.IsNullOrEmpty(p)) return p ?? "";
            try { return Path.GetFullPath(p); }
            catch { return p; }
        }

        // What this track is showing right now: the newest history entry, or
        // the restored cursor when the track has no history yet.
        private static string TrackCurrent(DisplayTrack tr)
        {
            if (tr == null) return "";
            return tr.History.Count > 0 ? tr.History[tr.History.Count - 1] : (tr.LastApplied ?? "");
        }

        // Wallpapers that are on screen right now: this display's own and every
        // other display's. A fresh pick must steer clear of both - re-picking
        // its own is not a "next" at all, and handing display A the picture
        // display B is showing means that, once B moves on in the same round,
        // A is left showing what B had a moment ago. Only current wallpapers
        // are blocked (not a monitor's whole history): with a small pool,
        // blocking everything another screen ever showed leaves no candidate.
        private void AddCurrentWallpapersToExcluded(HashSet<string> excluded, DisplayTrack self,
            List<MonitorInfo> snapshot)
        {
            if (excluded == null) return;
            if (self != null)
            {
                string own = self.History.Count > 0 ? self.History[self.History.Count - 1] : self.LastApplied;
                if (!string.IsNullOrEmpty(own)) excluded.Add(NormPath(own));
            }
            if (snapshot == null) return;
            foreach (MonitorInfo m in snapshot)
            {
                if (m == null || string.IsNullOrEmpty(m.Id)) continue;
                DisplayTrack tr = FindTrackById(m.Id);
                if (tr == null || ReferenceEquals(tr, self)) continue;
                string cur = tr.History.Count > 0 ? tr.History[tr.History.Count - 1] : tr.LastApplied;
                if (!string.IsNullOrEmpty(cur)) excluded.Add(NormPath(cur));
            }
        }

        internal static bool SamePool(List<string> a, List<string> b)
        {
            if (a == null || b == null || a.Count != b.Count) return false;
            HashSet<string> set = new HashSet<string>(a, StringComparer.OrdinalIgnoreCase);
            foreach (string p in b) if (!set.Contains(p)) return false;
            return true;
        }

        private string PickFreshForTrack(DisplayTrack tr, List<string> imgs, HashSet<string> excluded)
        {
            if (tr == null || imgs == null || imgs.Count == 0) return null;
            if (Config.RandomOrder)
            {
                bool sameSet = SamePool(tr.WorkList, imgs);
                if (!sameSet || tr.WorkIndex >= tr.WorkList.Count)
                {
                    tr.WorkList.Clear();
                    tr.WorkList.AddRange(imgs);
                    ImageScanner.Shuffle(tr.WorkList, rng);
                    tr.WorkIndex = 0;
                    if (tr.WorkList.Count > 1 && !string.IsNullOrEmpty(tr.LastApplied)
                        && string.Equals(tr.WorkList[0], tr.LastApplied, StringComparison.OrdinalIgnoreCase))
                    {
                        string first = tr.WorkList[0];
                        tr.WorkList.RemoveAt(0);
                        tr.WorkList.Add(first);
                    }
                }
                string fallback = null;
                for (int i = 0; i < tr.WorkList.Count; i++)
                {
                    int deckAt = tr.WorkIndex;
                    tr.WorkIndex = (tr.WorkIndex + 1) % tr.WorkList.Count;
                    string p = tr.WorkList[deckAt];
                    if (fallback == null) fallback = p;
                    if (excluded == null || !excluded.Contains(NormPath(p))) return p;
                }
                return fallback;
            }

            List<string> ordered = SortCloudAwareByModTime(imgs, Config.RotateOrder == 1);
            string candidate = NextInOrder(ordered, tr.LastApplied);
            if (candidate == null) return null;
            if (excluded == null || !excluded.Contains(NormPath(candidate))) return candidate;
            int at = ordered.IndexOf(candidate);
            if (at >= 0)
            {
                for (int step = 1; step < ordered.Count; step++)
                {
                    string p = ordered[(at + step) % ordered.Count];
                    if (!excluded.Contains(NormPath(p))) return p;
                }
            }
            return candidate;
        }

        // Sequential mode advances one display per Next/Prev/timer tick,
        // cycling through the active monitors: A -> B -> C -> A. Every other
        // display is left exactly as it was.
        private void StartSequentialStep(bool auto, bool fromPrevious,
            List<MonitorInfo> snapshot)
        {
            int n = snapshot.Count;
            if (n == 0) { busy = false; SyncDisplayControls(); return; }
            int idx;
            if (fromPrevious)
                idx = sequentialStarted ? (sequentialCursor - 1 + n) % n : 0;
            else
                idx = ((sequentialCursor % n) + n) % n;
            MonitorInfo target = snapshot[idx];
            DisplayTrack tr = target == null ? null : FindTrackById(target.Id);
            if (tr == null) { busy = false; SyncDisplayControls(); return; }
            if (fromPrevious && tr.History.Count < 2)
            {
                SetStatus(delegate { return Loc.T("status.noprev"); }, true);
                return;
            }

            busy = true;
            SyncDisplayControls();
            List<string> folders = Config.EnabledFolders();
            bool recursive = Config.Recursive;

            Task.Run(delegate
            {
                RoundPlan plan = null;
                int poolCount = 0;
                try
                {
                    if (fromPrevious)
                    {
                        plan = new RoundPlan
                        {
                            Monitor = target,
                            Track = tr,
                            Path = tr.History[tr.History.Count - 2],
                            FromPrevious = true,
                            PoolCount = lastTotal
                        };
                    }
                    else if (!auto && tr.Forward.Count > 0)
                    {
                        plan = new RoundPlan
                        {
                            Monitor = target,
                            Track = tr,
                            Path = tr.Forward[tr.Forward.Count - 1],
                            Redo = true,
                            PoolCount = tr.LastTotal
                        };
                    }
                    else
                    {
                        List<string> imgs = ImageScanner.ScanMany(folders, recursive);
                        bool usedFallback;
                        List<string> pool = BuildRotationPool(imgs, out usedFallback);
                        poolCount = pool.Count;
                        if (poolCount == 0)
                        {
                            SafeUi(delegate
                            {
                                string cloudMsg = CloudEmptyStatus();
                                SetStatus(Config.ManualPicked.Count > 0
                                    ? Loc.T("status.manual.emptypool")
                                    : (cloudMsg ?? Loc.T("status.nopictures")));
                                busy = false;
                                SyncDisplayControls();
                            });
                            return;
                        }
                        HashSet<string> excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        AddCurrentWallpapersToExcluded(excluded, tr, snapshot);
                        List<string> own = PoolForMonitor(target, pool, recursive);
                        if (own.Count == 0)
                        {
                            SafeUi(delegate
                            {
                                SetStatus(delegate { return Loc.T("status.nothingnext"); }, true);
                                busy = false;
                                SyncDisplayControls();
                            });
                            return;
                        }
                        string picked = PickFreshForTrack(tr,
                            NarrowPool(own, target, TrackCurrent(tr), !auto), excluded);
                        if (picked == null)
                        {
                            SafeUi(delegate
                            {
                                SetStatus(delegate { return Loc.T("status.nothingnext"); }, true);
                                busy = false;
                                SyncDisplayControls();
                            });
                            return;
                        }
                        plan = new RoundPlan
                        {
                            Monitor = target,
                            Track = tr,
                            Path = picked,
                            PoolCount = own.Count
                        };
                    }
                }
                catch (Exception ex)
                {
                    Log.Write("display sequential error: " + ex.Message);
                    SafeUi(delegate { busy = false; SyncDisplayControls(); });
                    return;
                }

                bool ok = false;
                try
                {
                    ok = WallpaperEngine.ApplyMonitor(tr.MonitorId,
                        NightFilter.Prepare(plan.Path, MonitorLongSide(target)), Config.Style);
                }
                catch { ok = false; }
                RoundPlan applied = plan;
                List<RoundPlan> plans = new List<RoundPlan> { applied };
                int targetIdx = idx;
                bool wasPrev = fromPrevious;
                SafeUi(delegate
                {
                    if (ok)
                    {
                        CommitIndependentSuccess(applied, false);
                        sequentialStarted = true;
                        int nextIdx = wasPrev ? targetIdx : (targetIdx + 1) % n;
                        sequentialCursor = nextIdx;
                        MonitorInfo nextMon = snapshot[nextIdx];
                        Config.DisplayNext = nextMon != null ? (nextMon.Id ?? "") : "";
                    }
                    FinishIndependentRound(1, ok ? 1 : 0, plans);
                });
            });
        }

        private void ApplyIndependentPlans(List<RoundPlan> plans)
        {
            List<RoundResult> results = new List<RoundResult>();
            foreach (RoundPlan plan in plans)
            {
                bool ok = false;
                try
                {
                    MonitorInfo planMon = FindMonitor(plan.Track.MonitorId);
                    ok = WallpaperEngine.ApplyMonitor(plan.Track.MonitorId,
                        NightFilter.Prepare(plan.Path, MonitorLongSide(planMon)), Config.Style);
                }
                catch { ok = false; }
                results.Add(new RoundResult { Plan = plan, Ok = ok });
            }
            SafeUi(delegate
            {
                int okCount = 0;
                foreach (RoundResult r in results)
                {
                    if (!r.Ok) continue;
                    CommitIndependentSuccess(r.Plan, false);
                    okCount++;
                }
                Config.Save();
                FinishIndependentRound(plans.Count, okCount, plans);
            });
        }

        private void CommitIndependentSuccess(RoundPlan plan, bool save)
        {
            if (plan == null || plan.Track == null) return;
            DisplayTrack tr = plan.Track;
            string path = plan.Path;
            try { path = Path.GetFullPath(path); } catch { }
            if (plan.FromPrevious)
            {
                if (tr.History.Count < 2) return;
                string departed = tr.History[tr.History.Count - 1];
                tr.History.RemoveAt(tr.History.Count - 1);
                PushTrackForward(tr, departed);
                tr.SweepDirection = -1;
            }
            else
            {
                if (plan.Redo)
                {
                    if (tr.Forward.Count > 0) tr.Forward.RemoveAt(tr.Forward.Count - 1);
                }
                else
                {
                    tr.Forward.Clear();
                }
                PushTrackHistory(tr, path);
                tr.SweepDirection = 1;
            }
            tr.PendingSweep = true;
            tr.LastApplied = path;
            if (plan.PoolCount > 0) tr.LastTotal = plan.PoolCount;
            if (ReferenceEquals(tr, primaryTrack))
            {
                Config.LastApplied = path;
                lastTotal = plan.PoolCount > 0 ? plan.PoolCount : lastTotal;
            }
            Config.SetMonitorLastApplied(tr.MonitorId, path);
            if (cloud != null) cloud.OnApplied(path, CollectCurrentWallpaperPaths(path));
            SetStatus(delegate
            {
                return Loc.F(plan.FromPrevious ? "status.current.prev" : "status.current",
                    Path.GetFileName(path), plan.PoolCount > 0 ? plan.PoolCount : lastTotal);
            });
            if (save)
            {
                Config.Save();
                RebuildHistory();
                RefreshNowCard();
                RefreshDisplayPreviews();
                SyncDisplayControls();
            }
        }

        private void FinishIndependentRound(int total, int okCount, List<RoundPlan> plans)
        {
            busy = false;
            RebuildHistory();
            RefreshNowCard();
            RefreshDisplayPreviews();
            SyncDisplayControls();
            bool previous = plans.Count > 0 && plans[0].FromPrevious;
            if (okCount == 0)
            {
                SetStatus(delegate { return Loc.T("status.displays.fail"); }, true);
            }
            else if (okCount < total)
            {
                SetStatus(delegate { return Loc.F("status.displays.partial", okCount, total); }, true);
            }
            else
            {
                SetStatus(delegate
                {
                    return Loc.F(previous ? "status.displays.prev" : "status.displays.updated", okCount);
                });
            }
            SaveDisplaySettings();
        }

        private void PushTrackHistory(DisplayTrack tr, string path)
        {
            try { path = Path.GetFullPath(path); } catch { }
            int n = tr.History.Count;
            if (n > 0 && string.Equals(tr.History[n - 1], path, StringComparison.OrdinalIgnoreCase)) return;
            tr.History.Add(path);
            if (tr.History.Count > HistoryLimit)
                tr.History.RemoveRange(0, tr.History.Count - HistoryLimit);
        }

        private void PushTrackForward(DisplayTrack tr, string path)
        {
            try { path = Path.GetFullPath(path); } catch { }
            int n = tr.Forward.Count;
            if (n > 0 && string.Equals(tr.Forward[n - 1], path, StringComparison.OrdinalIgnoreCase)) return;
            tr.Forward.Add(path);
            if (tr.Forward.Count > HistoryLimit)
                tr.Forward.RemoveRange(0, tr.Forward.Count - HistoryLimit);
        }

        private void JumpTrackToTimeline(DisplayTrack tr, int target)
        {
            if (busy) { ReportBusy(); return; }
            if (tr == null) return;
            List<string> t = TimelineFor(tr);
            int cur = tr.History.Count - 1;
            if (target < 0 || target >= t.Count || target == cur) return;
            string path = t[target];
            if (cloud != null && cloud.IsHiddenPath(path))
            {
                SetStatus(delegate { return Loc.T("status.hidden.blocked"); });
                return;
            }
            busy = true;
            SyncDisplayControls();
            Task.Run(delegate
            {
                bool ok = false;
                try { ok = WallpaperEngine.ApplyMonitor(tr.MonitorId, path, Config.Style); }
                catch { ok = false; }
                SafeUi(delegate
                {
                    if (ok)
                    {
                        if (target < cur)
                        {
                            for (int k = cur; k > target; k--) tr.Forward.Add(t[k]);
                            tr.History.RemoveRange(target + 1, tr.History.Count - (target + 1));
                        }
                        else
                        {
                            for (int k = cur + 1; k <= target; k++) tr.History.Add(t[k]);
                            int drop = target - cur;
                            if (drop > 0 && tr.Forward.Count >= drop)
                                tr.Forward.RemoveRange(tr.Forward.Count - drop, drop);
                        }
                        tr.PendingSweep = true;
                        tr.SweepDirection = target < cur ? -1 : 1;
                        tr.LastApplied = path;
                        if (ReferenceEquals(tr, primaryTrack)) Config.LastApplied = path;
                        Config.SetMonitorLastApplied(tr.MonitorId, path);
                        if (cloud != null) cloud.OnApplied(path, CollectCurrentWallpaperPaths(path));
                        Config.Save();
                        RebuildHistory();
                        RefreshNowCard();
                        RefreshDisplayPreviews();
                        SetStatus(delegate
                        {
                            return Loc.F("status.current", Path.GetFileName(path), lastTotal);
                        });
                    }
                    else
                    {
                        SetStatus(delegate
                        {
                            return Loc.F("status.applyfail", Path.GetFileName(path));
                        }, true);
                    }
                    busy = false;
                    SyncDisplayControls();
                });
            });
        }

        private bool RunOnUiAndWait(Action action)
        {
            if (IsDisposed || Disposing) return false;
            try
            {
                if (InvokeRequired) Invoke(action);
                else action();
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
