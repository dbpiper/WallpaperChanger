using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace WallpaperChanger
{
    // Defaults and reset affordances.
    //
    // Every preference the user can see is one row in a registry. The row
    // carries the live value, the default from ConfigDefaults, and the words
    // that explain the default value to the user. Comparison, single-row reset,
    // the "reset all" count and undo all read the same registry, so none of
    // them can drift from the defaults declared in ConfigDefaults.
    public partial class MainForm
    {
        internal enum SettingScope { Preference, UserData, WindowsIntegration }

        internal sealed class SettingRow
        {
            public string Id = "";
            public string TitleKey = "";
            public SettingScope Scope = SettingScope.Preference;
            public Func<object> Get;
            public Action<object> Set;
            public object Default;
            public Func<object, string> Words;
            public CardPanel Card;
            public GroupPlate Plate;
            public int PlateRow = -1;
            public bool HeaderOnly;
            public ResetButton Button;
            public Control FocusAfter;

            public bool Differs { get { return !Equals(Get(), Default); } }
            public string Title { get { return Loc.T(TitleKey); } }
            public string DefaultWords { get { return Words(Default); } }

            public Rectangle RowRect()
            {
                if (Plate != null && PlateRow >= 0)
                {
                    int top = Gfx.S(Plate, PlateRow * ColorRowH);
                    return Plate.RectangleToScreen(new Rectangle(0, top, Plate.Width,
                        Gfx.S(Plate, ColorRowH)));
                }
                if (Card != null)
                {
                    if (HeaderOnly)
                    {
                        int h = Math.Max(1, Card.Body.Y);
                        return Card.RectangleToScreen(new Rectangle(0, 0, Card.Width, h));
                    }
                    return Card.RectangleToScreen(Card.ClientRectangle);
                }
                return Rectangle.Empty;
            }
        }

        private readonly List<SettingRow> resetRows = new List<SettingRow>();
        private readonly Dictionary<string, SettingRow> resetRowById =
            new Dictionary<string, SettingRow>(StringComparer.Ordinal);
        private List<KeyValuePair<SettingRow, object>> resetUndoRows;
        private int resetUndoneCount;

        private CardPanel cardReset;
        private KitLabel lblResetDiff;
        private FlatButton btnResetAll;
        private KitLabel lblResetDone;
        private FlatButton btnUndoReset;
        private ResetButton btnResetTheme;
        private ResetButton btnResetLang;
        private ResetButton btnResetAspect;
        private ResetButton btnResetColorMode;
        private ResetButton[] btnResetColorRows;
        private ResetButton btnResetUpdate;

        private static string EffectiveLanguage()
        {
            return string.IsNullOrEmpty(Config.Language) ? Loc.DefaultLanguage() : Config.Language;
        }

        private static string OnOffWords(object v)
        {
            return (v is bool && (bool)v) ? Loc.T("gen.reset.words.on") : Loc.T("gen.reset.words.off");
        }

        private ResetButton AddHeaderReset(CardPanel card, string id)
        {
            ResetButton b = new ResetButton();
            card.AddHeaderControl(b, 24, 26);
            b.ResetRequested += delegate { ResetSettingById(id); };
            return b;
        }

        // Called once the pages exist, so the registry can point at the real
        // cards and controls.
        private void BuildSettingRegistry()
        {
            resetRows.Clear();
            resetRowById.Clear();

            AddRow(new SettingRow
            {
                Id = "overview.style", TitleKey = "ov.strip.style",
                Get = delegate { return Config.Style; },
                Set = delegate (object v) { Config.Style = (WallpaperStyle)v; },
                Default = ConfigDefaults.Style,
                Words = delegate (object v)
                {
                    string[] names = Loc.StyleNames();
                    int i = (int)v;
                    return names[Math.Max(0, Math.Min(names.Length - 1, i))];
                },
                FocusAfter = cmbStyle
            });
            AddRow(new SettingRow
            {
                Id = "overview.interval", TitleKey = "ov.strip.interval",
                Get = delegate { return Config.IntervalMinutes; },
                Set = delegate (object v) { Config.IntervalMinutes = (int)v; },
                Default = ConfigDefaults.IntervalMinutes,
                Words = delegate (object v)
                {
                    int i = IndexOfInterval((int)v);
                    string[] names = Loc.IntervalNames();
                    return names[i < 0 ? 0 : i];
                },
                FocusAfter = cmbInterval
            });
            AddRow(new SettingRow
            {
                Id = "overview.order", TitleKey = "ov.strip.order",
                Get = delegate { return Config.RotateOrder; },
                Set = delegate (object v) { Config.RotateOrder = (int)v; },
                Default = ConfigDefaults.RotateOrder,
                Words = delegate (object v)
                {
                    string[] names = OrderNames();
                    int i = (int)v;
                    return names[Math.Max(0, Math.Min(names.Length - 1, i))];
                },
                FocusAfter = cmbOrder
            });

            AddRow(new SettingRow
            {
                Id = "general.theme", TitleKey = "gen.appearance",
                Get = delegate { return Config.ThemeMode; },
                Set = delegate (object v) { Config.ThemeMode = (AppTheme)v; },
                Default = ConfigDefaults.ThemeMode,
                Words = delegate (object v)
                {
                    return (AppTheme)v == AppTheme.Dark ? Loc.T("gen.dark") : Loc.T("gen.light");
                },
                Card = cardLookReset, Button = btnResetTheme, FocusAfter = segTheme
            });
            AddRow(new SettingRow
            {
                Id = "general.language", TitleKey = "gen.language.title",
                Get = delegate { return EffectiveLanguage(); },
                Set = delegate (object v) { Config.Language = (string)v; },
                Default = ConfigDefaults.DefaultLanguage,
                Words = delegate (object v)
                {
                    string lang = v as string ?? "";
                    for (int i = 0; i < Loc.LanguageCodes.Length; i++)
                    {
                        if (string.Equals(Loc.LanguageCodes[i], lang, StringComparison.OrdinalIgnoreCase))
                            return Loc.LanguageDisplayNames[i];
                    }
                    return lang;
                },
                Card = cardLangReset, Button = btnResetLang, FocusAfter = cmbLang
            });
            AddRow(new SettingRow
            {
                Id = "general.aspectAware", TitleKey = "gen.aspect.title",
                Get = delegate { return Config.AspectAware; },
                Set = delegate (object v) { Config.AspectAware = (bool)v; },
                Default = ConfigDefaults.AspectAware, Words = OnOffWords,
                Card = cardAspect, Button = btnResetAspect, FocusAfter = swAspectAware
            });
            AddRow(new SettingRow
            {
                Id = "general.colorMode", TitleKey = "gen.colormode.title",
                Get = delegate { return Config.ColorMode; },
                Set = delegate (object v) { Config.ColorMode = (bool)v; },
                Default = ConfigDefaults.ColorMode, Words = OnOffWords,
                Card = cardColor, Button = btnResetColorMode, FocusAfter = swColorMode,
                HeaderOnly = true
            });
            AddRow(new SettingRow
            {
                Id = "general.colorSlide", TitleKey = "gen.colorslide.title",
                Get = delegate { return Config.ColorSlide; },
                Set = delegate (object v) { Config.ColorSlide = (bool)v; },
                Default = ConfigDefaults.ColorSlide, Words = OnOffWords,
                Plate = colorPlate, PlateRow = 0,
                Button = btnResetColorRows != null ? btnResetColorRows[0] : null,
                FocusAfter = swColorSlide
            });
            AddRow(new SettingRow
            {
                Id = "general.colorRhythm", TitleKey = "gen.rhythm.title",
                Get = delegate { return Config.ColorRhythm; },
                Set = delegate (object v) { Config.ColorRhythm = (bool)v; },
                Default = ConfigDefaults.ColorRhythm, Words = OnOffWords,
                Plate = colorPlate, PlateRow = 1,
                Button = btnResetColorRows != null ? btnResetColorRows[1] : null,
                FocusAfter = swColorRhythm
            });
            AddRow(new SettingRow
            {
                Id = "general.colorDim", TitleKey = "gen.night.title",
                Get = delegate { return Config.ColorDim; },
                Set = delegate (object v) { Config.ColorDim = (bool)v; },
                Default = ConfigDefaults.ColorDim, Words = OnOffWords,
                Plate = colorPlate, PlateRow = 2,
                Button = btnResetColorRows != null ? btnResetColorRows[2] : null,
                FocusAfter = swColorDim
            });
            AddRow(new SettingRow
            {
                Id = "general.updateCheck", TitleKey = "update.auto",
                Get = delegate { return Config.CheckUpdates; },
                Set = delegate (object v) { Config.CheckUpdates = (bool)v; },
                Default = ConfigDefaults.CheckUpdates, Words = OnOffWords,
                Card = cardUpdate, Button = btnResetUpdate, FocusAfter = swUpdateCheck
            });

            AddRow(new SettingRow
            {
                Id = "display.mode", TitleKey = "disp.mode.cap",
                Get = delegate { return Config.DisplayMode; },
                Set = delegate (object v) { Config.DisplayMode = (int)v; },
                Default = ConfigDefaults.DisplayMode,
                Words = delegate (object v)
                {
                    return (int)v == DisplayPolicy.Independent
                        ? Loc.T("disp.mode.independent") : Loc.T("disp.mode.shared");
                },
                FocusAfter = segDisplayMode
            });
            AddRow(new SettingRow
            {
                Id = "display.update", TitleKey = "disp.update.cap",
                Get = delegate { return Config.DisplayUpdate; },
                Set = delegate (object v) { Config.DisplayUpdate = (int)v; },
                Default = ConfigDefaults.DisplayUpdate,
                Words = delegate (object v)
                {
                    return (int)v == DisplayPolicy.Sequential
                        ? Loc.T("disp.update.sequential") : Loc.T("disp.update.together");
                },
                FocusAfter = segDisplayUpdate
            });

            HookResetHover(cardLookReset);
            HookResetHover(cardLangReset);
            HookResetHover(cardAspect);
            HookResetHover(cardColor);
            HookResetHover(cardUpdate);
            HookResetHover(cardReset);
            FocusHooks(segTheme);
            FocusHooks(cmbLang);
            FocusHooks(swAspectAware);
            FocusHooks(swColorMode);
            FocusHooks(swColorSlide);
            FocusHooks(swColorRhythm);
            FocusHooks(swColorDim);
            FocusHooks(swUpdateCheck);
            RefreshResetUi();
        }

        // CardPanel fields used by the registry; kept as fields so the rows do
        // not depend on locals inside BuildGeneralPage.
        private CardPanel cardLookReset;
        private CardPanel cardLangReset;

        private void AddRow(SettingRow row)
        {
            resetRows.Add(row);
            if (!string.IsNullOrEmpty(row.Id)) resetRowById[row.Id] = row;
        }

        // Pointer crossing into and out of a row has to reveal or hide its
        // reset button at once; the one-second tick is only a safety net.
        private void HookResetHover(Control root)
        {
            if (root == null) return;
            EventHandler update = delegate { RefreshResetUi(); };
            root.MouseEnter += update;
            root.MouseLeave += update;
            foreach (Control c in root.Controls)
            {
                HookResetHover(c);
                if (c is ResetButton)
                {
                    c.MouseEnter += update;
                    c.MouseLeave += update;
                    c.GotFocus += delegate { RefreshResetUi(); };
                    c.LostFocus += delegate { RefreshResetUi(); };
                }
            }
        }

        private void FocusHooks(Control c)
        {
            if (c == null) return;
            c.GotFocus += delegate { RefreshResetUi(); };
            c.LostFocus += delegate { RefreshResetUi(); };
        }

        private bool RowDiffers(string id)
        {
            SettingRow row;
            return resetRowById.TryGetValue(id, out row) && row.Differs;
        }

        private SettingRow RowById(string id)
        {
            SettingRow row;
            return resetRowById.TryGetValue(id, out row) ? row : null;
        }

        private static bool CursorIn(Rectangle screenRect)
        {
            if (screenRect.Width <= 0 || screenRect.Height <= 0) return false;
            Win32.POINT p;
            if (!Win32.GetCursorPos(out p)) return false;
            return screenRect.Contains(p.X, p.Y);
        }

        private int ChangedCount()
        {
            int n = 0;
            for (int i = 0; i < resetRows.Count; i++)
            {
                SettingRow row = resetRows[i];
                if (row.Scope == SettingScope.Preference && row.Differs) n++;
            }
            return n;
        }

        private void RefreshResetUi()
        {
            if (resetRows.Count == 0 || btnResetAll == null) return;
            for (int i = 0; i < resetRows.Count; i++)
            {
                SettingRow row = resetRows[i];
                bool diff = row.Scope == SettingScope.Preference && row.Differs;
                if (row.Button != null)
                {
                    row.Button.SetAvailable(diff);
                    if (diff)
                    {
                        row.Button.TipText = Loc.F("gen.reset.tip", row.Title);
                        row.Button.DefaultWords = row.DefaultWords;
                        row.Button.RowTitle = row.Title;
                    }
                    bool focused = row.Button.Focused
                        || (row.FocusAfter != null && row.FocusAfter.ContainsFocus);
                    Rectangle rr = diff ? row.RowRect() : Rectangle.Empty;
                    bool hover = diff && (focused || CursorIn(rr));
                    row.Button.SetShown(hover);
                }
            }

            if (cardLookReset != null) SetCardRowModified(cardLookReset, RowDiffers("general.theme"));
            if (cardLangReset != null) SetCardRowModified(cardLangReset, RowDiffers("general.language"));
            if (cardAspect != null) SetCardRowModified(cardAspect, RowDiffers("general.aspectAware"));
            if (cardColor != null) SetCardRowModified(cardColor, RowDiffers("general.colorMode"));
            if (cardUpdate != null) SetCardRowModified(cardUpdate, RowDiffers("general.updateCheck"));
            if (colorPlate != null)
            {
                colorPlate.ApplyResetState(0, RowDiffers("general.colorSlide"));
                colorPlate.ApplyResetState(1, RowDiffers("general.colorRhythm"));
                colorPlate.ApplyResetState(2, RowDiffers("general.colorDim"));
            }

            int count = ChangedCount();
            lblResetDiff.Text = count > 0
                ? Loc.F("gen.reset.diff", count) : Loc.T("gen.reset.same");
            btnResetAll.Text = Loc.T("gen.reset.all");
            btnResetAll.Enabled = count > 0;
            bool hasUndo = resetUndoRows != null && resetUndoRows.Count > 0;
            lblResetDone.Visible = hasUndo;
            btnUndoReset.Visible = hasUndo;
            if (hasUndo)
            {
                lblResetDone.Text = Loc.F("gen.reset.done", resetUndoneCount);
                btnUndoReset.Text = Loc.T("gen.reset.undo");
            }
            lblResetDone.Invalidate();
            btnUndoReset.Invalidate();
        }

        private static void SetCardRowModified(CardPanel card, bool modified)
        {
            if (card != null && card.RowModified != modified) card.RowModified = modified;
        }

        private void ResetSettingById(string id)
        {
            SettingRow row = RowById(id);
            if (row == null) return;
            ResetSetting(row);
        }

        private void ResetSetting(SettingRow row)
        {
            if (row == null || row.Scope != SettingScope.Preference) return;
            row.Set(row.Default);
            SyncUiFromConfig(row.Id == "general.language");
            Control focus = row.FocusAfter ?? (Control)row.Button;
            if (focus != null && focus.CanFocus) focus.Focus();
            RefreshResetUi();
        }

        // Push the in-memory Config into every control after a reset (or undo)
        // without triggering the change handlers, then persist once.
        private void SyncUiFromConfig(bool languageChanged)
        {
            bool prev = loadingUi;
            loadingUi = true;
            try
            {
                string eff = EffectiveLanguage();
                bool langSwitch = languageChanged
                    || !string.Equals(Loc.Language, eff, StringComparison.OrdinalIgnoreCase);
                if (Config.Style == WallpaperStyle.Span
                    && Config.DisplayMode == DisplayPolicy.Independent)
                {
                    Config.DisplayMode = DisplayPolicy.Shared;
                    Config.DisplayUpdate = DisplayPolicy.Together;
                }
                DisplayPolicy.Normalize(ref Config.DisplayMode, ref Config.DisplayUpdate);
                if (langSwitch)
                {
                    Loc.SetLanguage(eff);
                    Config.Language = eff;
                    ClearNotice();
                    SyncLanguageCombo();
                    ApplyTexts();
                }
                Theme.Set(Config.ThemeMode);
                Theme.ApplyTo(this);
                ApplyTheme();
                SyncThemeSeg();
                LoadSettingsIntoUi();
                SyncDisplayControls();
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
            bool ok = Config.Save();
            dirty = !ok;
            RefreshDirty();
            if (!ok) SetStatus(delegate { return Loc.T("status.savefail"); }, true);
            RefreshResetUi();
            SyncDefaultSnapshotFromLive();
            RefreshSceneUi();
        }

        private void ResetAllSettings()
        {
            List<SettingRow> changed = new List<SettingRow>();
            for (int i = 0; i < resetRows.Count; i++)
            {
                SettingRow row = resetRows[i];
                if (row.Scope == SettingScope.Preference && row.Differs && !changed.Contains(row))
                    changed.Add(row);
            }
            if (changed.Count == 0)
            {
                if (btnResetAll.CanFocus) btnResetAll.Focus();
                return;
            }
            if (!Program.TestMode)
            {
                ResetConfirmForm dlg = new ResetConfirmForm(changed.Count, changed);
                dlg.Owner = this;
                if (dlg.ShowDialog(this) != System.Windows.Forms.DialogResult.OK)
                {
                    if (btnResetAll.CanFocus) btnResetAll.Focus();
                    return;
                }
            }
            List<KeyValuePair<SettingRow, object>> snapshot =
                new List<KeyValuePair<SettingRow, object>>();
            bool lang = false;
            for (int i = 0; i < changed.Count; i++)
            {
                SettingRow row = changed[i];
                snapshot.Add(new KeyValuePair<SettingRow, object>(row, row.Get()));
                if (row.Id == "general.language") lang = true;
                row.Set(row.Default);
            }
            resetUndoRows = snapshot;
            resetUndoneCount = snapshot.Count;
            SyncUiFromConfig(lang);
            if (btnUndoReset.Visible && btnUndoReset.CanFocus) btnUndoReset.Focus();
            else if (btnResetAll.CanFocus) btnResetAll.Focus();
            RefreshResetUi();
        }

        private void UndoResetAll()
        {
            List<KeyValuePair<SettingRow, object>> snapshot = resetUndoRows;
            if (snapshot == null || snapshot.Count == 0) return;
            resetUndoRows = null;
            resetUndoneCount = 0;
            bool lang = false;
            for (int i = 0; i < snapshot.Count; i++)
            {
                SettingRow row = snapshot[i].Key;
                if (row.Id == "general.language") lang = true;
                row.Set(snapshot[i].Value);
            }
            SyncUiFromConfig(lang);
            if (btnResetAll != null && btnResetAll.CanFocus) btnResetAll.Focus();
            RefreshResetUi();
        }
    }

    // Confirmation sheet for "reset all settings". It lists the names that
    // will change, explains what stays (sources, picks, subscriptions,
    // hotkeys, startup, display bindings), and can export a backup of the
    // current ini before the user confirms.
    internal sealed class ResetConfirmForm : Form, IThemed
    {
        private const int DesignW = 540;
        private const int DesignH = 328;

        private KitLabel lblTitle;
        private KitLabel lblBody;
        private KitLabel lblStatus;
        private Rule rule;
        private FlatButton btnClose;
        private FlatButton btnCancel;
        private FlatButton btnBackup;
        private FlatButton btnOk;
        private bool laidOut;

        public ResetConfirmForm(int count, List<MainForm.SettingRow> rows)
        {
            string title = Loc.F("gen.reset.confirm.title", count);
            Text = title;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(DesignW, DesignH);
            ShowInTaskbar = false;
            MaximizeBox = false;
            MinimizeBox = false;
            ControlBox = false;
            AutoScaleMode = AutoScaleMode.None;
            TopMost = true;
            BackColor = Theme.Surface;
            Font = Theme.UiFont(this, Theme.FsBodySm);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            List<string> names = new List<string>();
            int shownMax = Math.Min(5, rows.Count);
            for (int i = 0; i < shownMax; i++) names.Add(rows[i].Title);
            string sep = Loc.Language == Loc.En ? ", " : "、";
            string body = Loc.F("gen.reset.confirm.intro", string.Join(sep, names.ToArray()));
            if (rows.Count > shownMax)
                body += " " + Loc.F("gen.reset.confirm.more", rows.Count - shownMax);
            body += "\n" + Loc.T("gen.reset.confirm.keep");

            lblTitle = new KitLabel();
            lblTitle.Style = LabelStyle.PageTitle;
            lblTitle.Text = title;
            Controls.Add(lblTitle);
            FocusWindowDrag.Attach(this, this, lblTitle);

            btnClose = new FlatButton();
            btnClose.Kind = BtnKind.Ghost;
            btnClose.Icon = IconKind.Close;
            btnClose.Compact = true;
            btnClose.Click += delegate { DialogResult = System.Windows.Forms.DialogResult.Cancel; };
            Controls.Add(btnClose);

            rule = new Rule();
            Controls.Add(rule);

            lblBody = new KitLabel();
            lblBody.Style = LabelStyle.Sub;
            lblBody.Wrap = true;
            lblBody.Text = body;
            Controls.Add(lblBody);

            lblStatus = new KitLabel();
            lblStatus.Style = LabelStyle.Cap;
            lblStatus.Wrap = true;
            lblStatus.Text = "";
            lblStatus.Visible = false;
            Controls.Add(lblStatus);

            btnCancel = new FlatButton();
            btnCancel.Kind = BtnKind.Ghost;
            btnCancel.Text = Loc.T("gen.reset.confirm.cancel");
            btnCancel.Click += delegate { DialogResult = System.Windows.Forms.DialogResult.Cancel; };
            Controls.Add(btnCancel);

            btnBackup = new FlatButton();
            btnBackup.Kind = BtnKind.Secondary;
            btnBackup.Text = Loc.T("gen.reset.confirm.backup");
            btnBackup.Click += delegate { ExportBackup(); };
            Controls.Add(btnBackup);

            btnOk = new FlatButton();
            btnOk.Kind = BtnKind.Primary;
            btnOk.Text = Loc.T("gen.reset.confirm.ok");
            btnOk.Click += delegate { DialogResult = System.Windows.Forms.DialogResult.OK; };
            Controls.Add(btnOk);

            Theme.ApplyTo(this);
        }

        private void ExportBackup()
        {
            string path;
            bool ok = Config.ExportBackup(out path);
            lblStatus.Text = ok
                ? Loc.F("gen.reset.backup.done", path)
                : Loc.F("gen.reset.backup.fail", path ?? "");
            lblStatus.Visible = true;
            lblStatus.Invalidate();
            btnBackup.Focus();
        }

        public void ApplyTheme()
        {
            BackColor = Theme.Surface;
            ForeColor = Theme.Fore;
            Invalidate();
        }

        private int S(float v)
        {
            int dpi = DeviceDpi > 0 ? DeviceDpi : 96;
            return (int)Math.Round(v * dpi / 96f);
        }

        private void LayoutUi()
        {
            if (!IsHandleCreated) return;
            laidOut = true;
            int w = S(DesignW);
            int h = S(DesignH);
            if (Width != w || Height != h) Size = new Size(w, h);
            lblTitle.SetBounds(S(24), S(16), w - S(94), S(32));
            btnClose.SetBounds(w - S(58), S(15), S(34), S(30));
            rule.SetBounds(S(24), S(58), Math.Max(0, w - S(48)), S(1));
            lblBody.SetBounds(S(24), S(74), Math.Max(0, w - S(48)), S(130));
            lblStatus.SetBounds(S(24), S(208), Math.Max(0, w - S(48)), S(40));
            int okW = S(104);
            int backupW = S(150);
            int cancelW = S(92);
            int gap = S(10);
            int okX = w - S(24) - okW;
            int backupX = okX - gap - backupW;
            int cancelX = backupX - gap - cancelW;
            btnOk.SetBounds(okX, S(264), okW, S(38));
            btnBackup.SetBounds(backupX, S(264), backupW, S(38));
            btnCancel.SetBounds(cancelX, S(264), cancelW, S(38));
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            LayoutUi();
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            if (laidOut) LayoutUi();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Activate();
            if (btnOk != null) btnOk.Focus();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Gfx.Line(g, 0.5f, 0.5f, Width - 0.5f, 0.5f, Theme.Border, 1f);
            Gfx.Line(g, Width - 0.5f, 0.5f, Width - 0.5f, Height - 0.5f, Theme.Border, 1f);
            Gfx.Line(g, 0.5f, Height - 0.5f, Width - 0.5f, Height - 0.5f, Theme.Border, 1f);
            Gfx.Line(g, 0.5f, 0.5f, 0.5f, Height - 0.5f, Theme.Border, 1f);
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            Keys code = keyData & Keys.KeyCode;
            if (code == Keys.Escape)
            {
                DialogResult = System.Windows.Forms.DialogResult.Cancel;
                return true;
            }
            if (code == Keys.Enter)
            {
                if (btnOk != null && btnOk.Enabled) btnOk.PerformClick();
                return true;
            }
            if (code == Keys.Tab)
            {
                Control[] order = { btnCancel, btnBackup, btnOk, btnClose };
                int at = -1;
                for (int i = 0; i < order.Length; i++)
                    if (order[i] != null && order[i].Focused) { at = i; break; }
                bool back = (keyData & Keys.Shift) == Keys.Shift;
                int next = at < 0 ? (back ? order.Length - 1 : 0)
                    : (at + (back ? order.Length - 1 : 1)) % order.Length;
                if (order[next] != null) order[next].Focus();
                return true;
            }
            return base.ProcessDialogKey(keyData);
        }
    }
}
