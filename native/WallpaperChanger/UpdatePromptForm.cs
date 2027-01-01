using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace WallpaperChanger
{
    internal enum UpdatePromptResult
    {
        Later,
        Update,
        OpenPage,
        Skip
    }

    // "New version available" dialog: version, changelog, and the three
    // decisions a user expects from an update prompt - install now, skip this
    // version (remembered in Config.SkipVersion), or wait until later.
    //
    // Self-painted like the main window: no native MessageBox, because its
    // buttons cannot say "Skip this version" or carry the app's language and
    // theme, and no native title bar on a modal popup that may open while the
    // main window is hidden in the tray.
    internal sealed class UpdatePromptForm : Form, IThemed
    {
        private const int DesignW = 580;
        private const int DesignH = 420;

        private readonly UpdateInfo info;
        private readonly string currentVersion;
        private readonly bool installedCopy;
        private readonly bool canAutoInstall;

        private KitLabel lblTitle;
        private KitLabel lblCurrent;
        private KitLabel lblHint;
        private KitLabel lblNotesCaption;
        private Rule rule;
        private NotesView notesView;
        private FlatButton btnClose;
        private FlatButton btnPrimary;
        private FlatButton btnSkip;
        private FlatButton btnLater;

        private UpdatePromptResult result = UpdatePromptResult.Later;
        private bool laidOut;

        public UpdatePromptResult Result { get { return result; } }

        public UpdatePromptForm(UpdateInfo info, string currentVersion,
            bool installedCopy, bool canAutoInstall)
        {
            this.info = info ?? new UpdateInfo();
            this.currentVersion = currentVersion ?? "";
            this.installedCopy = installedCopy;
            this.canAutoInstall = canAutoInstall;

            Text = Loc.T("update.title");
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(DesignW, DesignH);
            ShowInTaskbar = false;
            MaximizeBox = false;
            MinimizeBox = false;
            ControlBox = false;
            AutoScaleMode = AutoScaleMode.None;
            TopMost = true;
            BackColor = Theme.Surface;
            Font = new Font("Microsoft YaHei UI", 9F);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            BuildUi();
            Theme.ApplyTo(this);
        }

        public void ApplyTheme()
        {
            BackColor = Theme.Surface;
            ForeColor = Theme.Fore;
            Invalidate();
        }

        private void BuildUi()
        {
            lblTitle = new KitLabel();
            lblTitle.Style = LabelStyle.PageTitle;
            lblTitle.Text = Loc.F("update.popup.title", info.Version);
            Controls.Add(lblTitle);
            FocusWindowDrag.Attach(this, this, lblTitle);

            btnClose = new FlatButton();
            btnClose.Kind = BtnKind.Ghost;
            btnClose.Icon = IconKind.Close;
            btnClose.Compact = true;
            btnClose.Click += delegate
            {
                result = UpdatePromptResult.Later;
                Close();
            };
            Controls.Add(btnClose);

            lblCurrent = new KitLabel();
            lblCurrent.Style = LabelStyle.Sub;
            lblCurrent.Muted = true;
            lblCurrent.Text = Loc.F("update.popup.current", currentVersion);
            Controls.Add(lblCurrent);

            lblHint = new KitLabel();
            lblHint.Style = LabelStyle.Cap;
            lblHint.Muted = true;
            if (!installedCopy) lblHint.Text = Loc.T("update.popup.portable");
            else if (!canAutoInstall) lblHint.Text = Loc.T("update.popup.noverify");
            else lblHint.Text = "";
            Controls.Add(lblHint);

            rule = new Rule();
            Controls.Add(rule);

            lblNotesCaption = new KitLabel();
            lblNotesCaption.Style = LabelStyle.BodyBold;
            lblNotesCaption.Text = Loc.T("update.popup.notes");
            Controls.Add(lblNotesCaption);

            notesView = new NotesView();
            notesView.Notes = info.Notes;
            Controls.Add(notesView);

            btnLater = new FlatButton();
            btnLater.Kind = BtnKind.Ghost;
            btnLater.Text = Loc.T("update.popup.later");
            btnLater.Click += delegate
            {
                result = UpdatePromptResult.Later;
                Close();
            };
            Controls.Add(btnLater);

            btnSkip = new FlatButton();
            btnSkip.Kind = BtnKind.Secondary;
            btnSkip.Text = Loc.T("update.popup.skip");
            btnSkip.Click += delegate
            {
                result = UpdatePromptResult.Skip;
                Close();
            };
            Controls.Add(btnSkip);

            btnPrimary = new FlatButton();
            btnPrimary.Kind = BtnKind.Primary;
            btnPrimary.Text = Loc.T(canAutoInstall ? "update.install" : "update.openpage");
            btnPrimary.Click += delegate
            {
                result = canAutoInstall ? UpdatePromptResult.Update : UpdatePromptResult.OpenPage;
                Close();
            };
            Controls.Add(btnPrimary);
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

            lblTitle.SetBounds(S(24), S(18), w - S(94), S(30));
            btnClose.SetBounds(w - S(58), S(16), S(34), S(30));
            lblCurrent.SetBounds(S(24), S(52), w - S(48), S(18));
            lblHint.SetBounds(S(24), S(72), w - S(48), S(18));
            rule.SetBounds(S(24), S(100), Math.Max(0, w - S(48)), S(1));
            lblNotesCaption.SetBounds(S(24), S(112), w - S(48), S(20));
            notesView.SetBounds(S(24), S(138), Math.Max(0, w - S(48)), S(198));

            int primaryW = S(154);
            int skipW = S(168);
            int laterW = S(92);
            int gap = S(12);
            int primaryX = w - S(24) - primaryW;
            int skipX = primaryX - gap - skipW;
            int laterX = skipX - gap - laterW;
            btnPrimary.SetBounds(primaryX, S(356), primaryW, S(38));
            btnSkip.SetBounds(skipX, S(356), skipW, S(38));
            btnLater.SetBounds(laterX, S(356), laterW, S(38));
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            LayoutUi();
            // Position after the scaled size is known, otherwise the dialog is
            // centred at the design size and then drifts off-centre at 150%.
            CenterToScreen();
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
            if (btnPrimary != null && btnPrimary.Enabled) btnPrimary.Focus();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // Hairline frame: the window is borderless so the dialog would
            // otherwise blend into a light desktop.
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
                result = UpdatePromptResult.Later;
                Close();
                return true;
            }
            if (code == Keys.Enter)
            {
                if (btnPrimary != null && btnPrimary.Enabled) btnPrimary.PerformClick();
                return true;
            }
            if (code == Keys.Tab)
            {
                Control[] order = { btnClose, btnLater, btnSkip, btnPrimary };
                int at = -1;
                for (int i = 0; i < order.Length; i++)
                {
                    if (order[i] != null && order[i].Focused) { at = i; break; }
                }
                bool back = (keyData & Keys.Shift) == Keys.Shift;
                int next = at < 0
                    ? (back ? order.Length - 1 : 0)
                    : (at + (back ? order.Length - 1 : 1)) % order.Length;
                if (order[next] != null) order[next].Focus();
                return true;
            }
            return base.ProcessDialogKey(keyData);
        }
    }

    // Scrollable changelog area: wrapped text on a faint inset panel with a
    // slim thumb when the notes overflow. Implemented here instead of a native
    // TextBox so it follows the app theme and DPI like the rest of the UI.
    internal sealed class NotesView : Control, IThemed
    {
        private string notes = "";
        private int scrollY;
        private int contentHeight;
        private int maxScroll;

        public string Notes
        {
            get { return notes; }
            set
            {
                notes = value ?? "";
                scrollY = 0;
                Recalc();
                Invalidate();
            }
        }

        public NotesView()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Surface;
            TabStop = false;
        }

        public void ApplyTheme()
        {
            Invalidate();
        }

        private string BodyText()
        {
            return notes.Length > 0 ? notes : Loc.T("update.popup.nonotes");
        }

        private int Pad { get { return Gfx.S(this, 14); } }

        private int TextWidth
        {
            get { return Math.Max(1, Width - Pad * 2 - Gfx.S(this, 12)); }
        }

        private void Recalc()
        {
            if (Width <= 0 || Height <= 0)
            {
                contentHeight = 0;
                maxScroll = 0;
                scrollY = 0;
                return;
            }
            Font f = Theme.UiFont(this, Theme.FsBodySm);
            Size need = TextRenderer.MeasureText(BodyText(), f,
                new Size(TextWidth, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            contentHeight = need.Height;
            int view = Math.Max(1, Height - Pad * 2);
            maxScroll = Math.Max(0, contentHeight - view);
            if (scrollY > maxScroll) scrollY = maxScroll;
            if (scrollY < 0) scrollY = 0;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Recalc();
            Invalidate();
        }

        private void ScrollBy(int delta)
        {
            if (maxScroll <= 0) return;
            int step = Gfx.S(this, 42) * Math.Sign(-delta);
            int next = Math.Max(0, Math.Min(maxScroll, scrollY + step));
            if (next == scrollY) return;
            scrollY = next;
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            ScrollBy(e.Delta);
        }

        protected internal override bool HandleMouseWheel(int delta)
        {
            if (maxScroll <= 0) return false;
            ScrollBy(delta);
            return true;
        }

        protected override void OnPaintBackground(PaintEventArgs pevent)
        {
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Surface);
            Recalc();

            float rad = Gfx.S(this, Theme.RadInput);
            RectangleF box = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            Gfx.FillRound(g, box, rad, Theme.FormBack);
            Gfx.StrokeRound(g, box, rad, Theme.Border, 1f);

            int pad = Pad;
            Rectangle clip = new Rectangle(pad, pad,
                Math.Max(1, Width - pad * 2), Math.Max(1, Height - pad * 2));
            GraphicsState st = g.Save();
            try
            {
                g.SetClip(clip);
                Font f = Theme.UiFont(this, Theme.FsBodySm);
                Color ink = notes.Length > 0 ? Theme.Fore : Theme.ForeMuted;
                Gfx.Text(g, BodyText(), f, ink,
                    new Rectangle(pad, pad - scrollY, TextWidth, Math.Max(contentHeight, clip.Height)),
                    Gfx.LeftTop);
            }
            finally
            {
                g.Restore(st);
            }

            if (maxScroll > 0)
            {
                int trackW = Gfx.S(this, 4);
                int trackX = Width - pad - trackW + Gfx.S(this, 4);
                int trackTop = pad;
                int trackH = Math.Max(1, Height - pad * 2);
                float thumbH = Math.Max(Gfx.S(this, 24),
                    trackH * (float)trackH / (trackH + maxScroll));
                float thumbY = trackTop + (trackH - thumbH) * scrollY / maxScroll;
                Gfx.FillRound(g,
                    new RectangleF(trackX, trackTop, trackW, trackH),
                    trackW / 2f, Theme.Border);
                Gfx.FillRound(g,
                    new RectangleF(trackX, thumbY, trackW, thumbH),
                    trackW / 2f, Theme.ForeMuted);
            }
        }
    }
}
