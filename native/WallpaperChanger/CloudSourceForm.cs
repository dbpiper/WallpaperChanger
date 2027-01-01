using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace WallpaperChanger
{
    // Small selectable pill used for the curated topic tags.
    internal sealed class CloudChip : Control, IThemed, IMotionHost
    {
        private bool selected;
        private bool hover;
        private bool showCheck;
        private readonly MotionValue hoverT = new MotionValue(0f);

        public event EventHandler Activated;

        public bool Selected
        {
            get { return selected; }
            set { if (selected == value) return; selected = value; Invalidate(); }
        }

        public bool ShowCheck
        {
            get { return showCheck; }
            set { showCheck = value; Invalidate(); }
        }

        public CloudChip(string text)
        {
            Text = text ?? "";
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable, true);
            TabStop = true;
            Cursor = Cursors.Hand;
        }

        public void ApplyTheme() { Invalidate(); }

        internal override UiaInfo UiaDescribe()
        {
            UiaInfo i = new UiaInfo(UiaControlType.CheckBox);
            i.Name = UiaName(Text);
            i.HelpText = AccessibleDescription ?? "";
            i.Patterns = UiaPatterns.Toggle;
            i.Enabled = Enabled;
            i.ToggleState = selected ? 1 : 0;
            i.KeyboardFocusable = Enabled && Visible && TabStop;
            return i;
        }

        internal override bool UiaToggleAction()
        {
            if (!Enabled) return false;
            if (CanFocus) Focus();
            RaiseActivated();
            return true;
        }

        internal override void UiaFocusAction() { if (CanFocus) Focus(); }

        public bool StepMotion(double now)
        {
            bool live = hoverT.Step(now);
            if (live) Invalidate();
            return live;
        }

        private void RaiseActivated()
        {
            EventHandler h = Activated;
            if (h != null) h(this, EventArgs.Empty);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            hover = true;
            if (hoverT.To(1f, 140f, MotionEase.OutCubic)) Motion.Pump(this);
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hover = false;
            if (hoverT.To(0f, 140f, MotionEase.OutCubic)) Motion.Pump(this);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!Enabled) return;
            Focus();
            RaiseActivated();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!Enabled) return;
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
            {
                RaiseActivated();
                e.Handled = true;
            }
        }

        protected override void OnPaintBackground(PaintEventArgs pevent) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Surface);

            float hv = Gfx.Clamp01(hoverT.Value);
            float rad = Gfx.S(this, Theme.RadBtnSm);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            Color back = selected ? Theme.AccentSoft : Gfx.Mix(Theme.InputBack, Theme.Hover, hv);
            Color border = selected ? Theme.Accent : Theme.Border;
            Gfx.FillRound(g, r, rad, back);
            Gfx.StrokeRound(g, r, rad, border, 1f);

            int checkW = Gfx.S(this, 14);
            int textX = Gfx.S(this, 12) + (showCheck ? checkW + Gfx.S(this, 4) : 0);
            if (showCheck && selected)
            {
                IconPainter.Draw(g, IconKind.Check,
                    new RectangleF(Gfx.S(this, 12), (Height - checkW) / 2f, checkW, checkW),
                    Theme.AccentText, 1.8f);
            }
            Font f = Theme.UiFont(this, Theme.FsBodySm, selected ? Theme.WeightSemiBold : Theme.WeightRegular);
            Color ink = selected ? Theme.AccentText : (Enabled ? Theme.Fore : Theme.DisabledText);
            Gfx.Text(g, Text, f, ink,
                new Rectangle(textX, 0, Math.Max(0, Width - textX - Gfx.S(this, 10)), Height),
                Gfx.Ellipsis(Gfx.LeftMid));
            if (InputMode.Keyboard && Focused) Gfx.FocusRing(g, r, rad, this);
        }
    }

    // One source row in the subscription dialog: checkbox + title + one-line
    // explanation. The title stays a hyperlink to the source's official site.
    internal sealed class CloudPickRow : Control, IThemed, IMotionHost
    {
        private bool hover;
        private bool linkHover;
        private bool checkedState;
        private bool showCheck = true;
        private readonly string description;
        private readonly string linkUrl;
        private readonly MotionValue hoverT = new MotionValue(0f);

        public event EventHandler Activated;
        public event EventHandler LinkActivated;

        public string LinkUrl { get { return linkUrl; } }

        public bool Checked
        {
            get { return checkedState; }
            set { if (checkedState == value) return; checkedState = value; Invalidate(); }
        }

        public bool ShowCheck
        {
            get { return showCheck; }
            set { showCheck = value; Invalidate(); }
        }

        public CloudPickRow(string title, string description, string linkUrl)
        {
            Text = title ?? "";
            this.description = description ?? "";
            this.linkUrl = linkUrl ?? "";
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable, true);
            TabStop = true;
            Cursor = Cursors.Hand;
        }

        public void ApplyTheme() { Invalidate(); }

        private Font TitleFont()
        {
            return Theme.UiFont(Theme.FsBodySm, Theme.WeightSemiBold, DeviceDpi);
        }

        private int BoxSize() { return Gfx.S(this, 18); }

        private int TitleX()
        {
            int x = Gfx.S(this, 16);
            if (showCheck) x += BoxSize() + Gfx.S(this, 12);
            return x;
        }

        private RectangleF CheckRect()
        {
            int box = BoxSize();
            int titleH = Gfx.S(this, 22);
            int titleY = Gfx.S(this, 13);
            return new RectangleF(Gfx.S(this, 16), titleY + (titleH - box) / 2f, box, box);
        }

        private Rectangle TitleLinkRect()
        {
            if (string.IsNullOrEmpty(linkUrl)) return Rectangle.Empty;
            int px = TitleX();
            int titleW = TextRenderer.MeasureText(Text ?? "", TitleFont()).Width;
            int icon = Gfx.S(this, 15);
            int gap = Gfx.S(this, 5);
            return new Rectangle(px - Gfx.S(this, 3), Gfx.S(this, 11),
                titleW + gap + icon + Gfx.S(this, 8), Gfx.S(this, 28));
        }

        private sealed class UiaLink : UiaVirtualElement
        {
            private readonly CloudPickRow row;
            internal UiaLink(CloudPickRow row) : base(row) { this.row = row; }
            internal override UiaInfo UiaDescribe()
            {
                UiaInfo i = new UiaInfo(UiaControlType.Hyperlink);
                i.Name = Loc.T("cloud.form.official") + " · " + row.Text;
                i.HelpText = row.linkUrl;
                i.Patterns = UiaPatterns.Invoke;
                i.Enabled = row.Enabled;
                i.KeyboardFocusable = false;
                return i;
            }
            internal override Rectangle UiaBounds() { return row.RectangleToScreen(row.TitleLinkRect()); }
            internal override bool UiaInvoke()
            {
                if (!row.Enabled) return false;
                row.RaiseLinkActivated();
                return true;
            }
        }

        internal override UiaInfo UiaDescribe()
        {
            UiaInfo i = new UiaInfo(showCheck ? UiaControlType.CheckBox : UiaControlType.Button);
            i.Name = UiaName(Text);
            i.HelpText = description;
            i.Patterns = showCheck ? UiaPatterns.Toggle : UiaPatterns.Invoke;
            i.Enabled = Enabled;
            if (showCheck) i.ToggleState = checkedState ? 1 : 0;
            i.KeyboardFocusable = Enabled && Visible && TabStop;
            return i;
        }

        internal override bool UiaToggleAction()
        {
            if (!Enabled) return false;
            if (CanFocus) Focus();
            RaiseActivated();
            return true;
        }

        internal override bool UiaInvokeAction()
        {
            if (!Enabled) return false;
            if (CanFocus) Focus();
            RaiseActivated();
            return true;
        }

        internal override IList<IUiaElement> UiaVirtualChildren()
        {
            if (string.IsNullOrEmpty(linkUrl)) return null;
            return new List<IUiaElement>(1) { new UiaLink(this) };
        }

        internal override void UiaFocusAction() { if (CanFocus) Focus(); }

        public bool StepMotion(double now)
        {
            bool live = hoverT.Step(now);
            if (live) Invalidate();
            return live;
        }

        private void RaiseActivated()
        {
            EventHandler h = Activated;
            if (h != null) h(this, EventArgs.Empty);
        }

        private void RaiseLinkActivated()
        {
            EventHandler h = LinkActivated;
            if (h != null) h(this, EventArgs.Empty);
        }

        internal void Test_ClickTitle()
        {
            if (!string.IsNullOrEmpty(linkUrl)) RaiseLinkActivated();
        }

        internal void Test_ClickRow()
        {
            RaiseActivated();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            hover = true;
            if (hoverT.To(1f, 140f, MotionEase.OutCubic)) Motion.Pump(this);
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hover = false;
            linkHover = false;
            if (hoverT.To(0f, 140f, MotionEase.OutCubic)) Motion.Pump(this);
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool over = !string.IsNullOrEmpty(linkUrl) && TitleLinkRect().Contains(e.Location);
            if (over != linkHover) { linkHover = over; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!Enabled) return;
            Focus();
            if (!string.IsNullOrEmpty(linkUrl) && TitleLinkRect().Contains(e.Location))
            {
                RaiseLinkActivated();
                return;
            }
            RaiseActivated();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!Enabled) return;
            if ((e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) && !(e.Control))
            {
                RaiseActivated();
                e.Handled = true;
            }
            else if (e.Control && e.KeyCode == Keys.Enter && !string.IsNullOrEmpty(linkUrl))
            {
                RaiseLinkActivated();
                e.Handled = true;
            }
        }

        protected override void OnPaintBackground(PaintEventArgs pevent) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Surface);

            float hv = Gfx.Clamp01(hoverT.Value);
            float rad = Gfx.S(this, Theme.RadInput);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            bool on = showCheck && checkedState;
            Color fill = on ? Gfx.Mix(Theme.InputBack, Theme.AccentSoft, 0.55f + 0.45f * hv)
                : Gfx.Mix(Theme.InputBack, Theme.Hover, hv);
            Gfx.FillRound(g, r, rad, fill);
            Gfx.StrokeRound(g, r, rad,
                on ? Gfx.Mix(Theme.Accent, Theme.AccentText, 0.25f) : Gfx.Mix(Theme.Border, Theme.Accent, hv), 1f);

            if (showCheck)
            {
                RectangleF box = CheckRect();
                Gfx.FillRound(g, box, Gfx.S(this, 4), on ? Theme.Accent : Theme.InputBack);
                Gfx.StrokeRound(g, box, Gfx.S(this, 4), on ? Theme.Accent : Gfx.Mix(Theme.Border, Theme.MutedStrong, 0.35f), 1f);
                if (on)
                {
                    float ck = box.Width * 0.62f;
                    IconPainter.Draw(g, IconKind.Check,
                        new RectangleF(box.X + (box.Width - ck) / 2f, box.Y + (box.Height - ck) / 2f, ck, ck),
                        Color.White, 1.9f);
                }
            }

            Font ft = TitleFont();
            Font fd = Theme.UiFont(this, Theme.FsCardNote);
            int px = TitleX();
            int titleY = Gfx.S(this, 13);
            int titleH = Gfx.S(this, 22);
            int right = Math.Max(0, Width - px - Gfx.S(this, 18));
            bool hasLink = !string.IsNullOrEmpty(linkUrl);
            if (hasLink)
            {
                int titleW = Math.Min(right, TextRenderer.MeasureText(Text ?? "", ft).Width);
                int icon = Gfx.S(this, 15);
                int gap = Gfx.S(this, 5);
                Color ink = Gfx.Mix(Theme.AccentText, Theme.Accent, linkHover ? 0.65f : 0f);
                Gfx.Text(g, Text, ft, ink, new Rectangle(px, titleY, Math.Max(0, titleW + Gfx.S(this, 2)), titleH), Gfx.Ellipsis(Gfx.LeftMid));
                float uy = titleY + titleH - Gfx.S(this, 4);
                Gfx.Line(g, px, uy, px + titleW, uy, ink, Math.Max(1f, Gfx.S(this, 1)));
                IconPainter.Draw(g, IconKind.External,
                    new RectangleF(px + titleW + gap, titleY + (titleH - icon) / 2f, icon, icon),
                    ink, 1.7f);
            }
            else
            {
                Gfx.Text(g, Text, ft, Theme.Fore,
                    new Rectangle(px, titleY, right, titleH), Gfx.Ellipsis(Gfx.LeftMid));
            }
            Gfx.Text(g, description, fd, Theme.MutedStrong,
                new Rectangle(px, Gfx.S(this, 40), right, Gfx.S(this, 20)),
                Gfx.Ellipsis(Gfx.LeftMid));
            if (InputMode.Keyboard && Focused) Gfx.FocusRing(g, r, rad, this);
        }
    }

    // Focused confirmation sheet for clearing the cloud cache.
    internal sealed class CloudConfirmForm : Form, IThemed
    {
        private const int DesignW = 480;
        private const int DesignH = 240;

        private KitLabel lblTitle;
        private KitLabel lblBody;
        private Rule rule;
        private FlatButton btnClose;
        private FlatButton btnCancel;
        private FlatButton btnOk;
        private bool laidOut;

        public CloudConfirmForm(string title, string body, string okText)
        {
            Text = title ?? "";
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

            lblTitle = new KitLabel();
            lblTitle.Style = LabelStyle.PageTitle;
            lblTitle.Text = title ?? "";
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
            lblBody.Text = body ?? "";
            Controls.Add(lblBody);

            btnCancel = new FlatButton();
            btnCancel.Kind = BtnKind.Ghost;
            btnCancel.Text = Loc.T("cloud.form.cancel");
            btnCancel.Click += delegate { DialogResult = System.Windows.Forms.DialogResult.Cancel; };
            Controls.Add(btnCancel);

            btnOk = new FlatButton();
            btnOk.Kind = BtnKind.Primary;
            btnOk.Text = okText ?? "";
            btnOk.Click += delegate { DialogResult = System.Windows.Forms.DialogResult.OK; };
            Controls.Add(btnOk);

            Theme.ApplyTo(this);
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
            lblBody.SetBounds(S(24), S(76), Math.Max(0, w - S(48)), S(96));
            int cancelW = S(92);
            int okW = S(132);
            int gap = S(10);
            btnOk.SetBounds(w - S(24) - okW, S(180), okW, S(38));
            btnCancel.SetBounds(w - S(24) - okW - gap - cancelW, S(180), cancelW, S(38));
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
                Control[] order = { btnCancel, btnOk, btnClose };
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

    // Single-page subscription dialog: enabled tags on top, enabled wallpaper
    // sources below, then Cancel / Save. No per-source secondary screens.
    internal sealed class CloudSourceForm : Form, IThemed
    {
        private const int DesignW = 600;
        private const int DesignH = 480;
        internal const string OfficialCommonsUrl = "https://commons.wikimedia.org/";
        internal const string OfficialWallhavenUrl = "https://wallhaven.cc/";
        internal static readonly string[] TagTokens = CloudTopics.Tokens;

        private bool submitted;
        private bool laidOut;

        private string resultTags = "";
        private readonly bool[] resultKinds = new bool[2];

        private KitLabel lblTitle;
        private KitLabel lblSubtitle;
        private Rule ruleTop;
        private Rule ruleFoot;
        private FlatButton btnClose;
        private FlatButton btnCancel;
        private FlatButton btnSubmit;

        private KitLabel lblTags;
        private KitLabel lblTagsNote;
        private KitLabel lblTagsError;
        private CloudChip[] tagChips;

        private KitLabel lblSources;
        private KitLabel lblSourcesNote;
        private KitLabel lblSourcesError;
        private CloudPickRow[] sourceRows;

        public bool Submitted { get { return submitted; } }
        public string ResultTags { get { return resultTags; } }
        public bool ResultKind(CloudKind k) { return resultKinds[(int)k]; }

        // ---- test-mode accessors -------------------------------------------
        internal string Test_Error(string field)
        {
            if (field == "tags") return lblTagsError.Text;
            if (field == "sources") return lblSourcesError.Text;
            return "";
        }
        internal CloudChip[] Test_TagChips { get { return tagChips; } }
        internal CloudPickRow[] Test_SourceRows { get { return sourceRows; } }
        internal string Test_SelectedTags()
        {
            List<string> picked = new List<string>();
            for (int i = 0; i < tagChips.Length; i++)
                if (tagChips[i].Selected) picked.Add(TagTokens[i]);
            return string.Join(" ", picked.ToArray());
        }
        internal bool Test_SourceChecked(CloudKind k) { return sourceRows[(int)k].Checked; }
        internal string Test_SubmitText { get { return btnSubmit.Text; } }

        public CloudSourceForm(IList<CloudSourceConfig> current)
        {
            Text = Loc.T("cloud.form.title");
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

            BuildUi();
            Theme.ApplyTo(this);
            Backfill(current);
        }

        private KitLabel MakeLabel(LabelStyle style, bool muted, bool wrap)
        {
            KitLabel l = new KitLabel();
            l.Style = style;
            l.Muted = muted;
            l.Wrap = wrap;
            return l;
        }

        private static FlatButton MakeButton(BtnKind kind, IconKind? icon, string text, bool compact)
        {
            FlatButton b = new FlatButton();
            b.Kind = kind;
            if (icon.HasValue) b.Icon = icon.Value;
            b.Text = text ?? "";
            b.Compact = compact;
            return b;
        }

        private void BuildUi()
        {
            lblTitle = MakeLabel(LabelStyle.PageTitle, false, false);
            lblTitle.Text = Loc.T("cloud.form.title");
            Controls.Add(lblTitle);

            lblSubtitle = MakeLabel(LabelStyle.Sub, true, false);
            lblSubtitle.Text = Loc.T("cloud.form.hint");
            Controls.Add(lblSubtitle);
            FocusWindowDrag.Attach(this, this, lblTitle, lblSubtitle);

            btnClose = MakeButton(BtnKind.Ghost, IconKind.Close, "", true);
            btnClose.AccessibleName = Loc.T("win.close");
            btnClose.Click += delegate { CloseCancel(); };
            Controls.Add(btnClose);

            ruleTop = new Rule();
            Controls.Add(ruleTop);
            ruleFoot = new Rule();
            Controls.Add(ruleFoot);

            lblTags = MakeLabel(LabelStyle.BodyBold, false, false);
            lblTags.Text = Loc.T("cloud.form.tags");
            Controls.Add(lblTags);

            lblTagsNote = MakeLabel(LabelStyle.CardNote, true, false);
            lblTagsNote.Text = Loc.T("cloud.form.tags.note");
            Controls.Add(lblTagsNote);

            tagChips = new CloudChip[TagTokens.Length];
            for (int i = 0; i < TagTokens.Length; i++)
            {
                string token = TagTokens[i];
                CloudChip chip = new CloudChip(CloudTopics.Label(token));
                chip.ShowCheck = true;
                chip.AccessibleDescription = token;
                chip.Activated += delegate
                {
                    chip.Selected = !chip.Selected;
                    lblTagsError.Text = "";
                };
                tagChips[i] = chip;
                Controls.Add(chip);
            }

            lblTagsError = MakeLabel(LabelStyle.CardNote, false, false);
            lblTagsError.Ink = Theme.Warn;
            Controls.Add(lblTagsError);

            lblSources = MakeLabel(LabelStyle.BodyBold, false, false);
            lblSources.Text = Loc.T("cloud.form.sources");
            Controls.Add(lblSources);

            lblSourcesNote = MakeLabel(LabelStyle.CardNote, true, false);
            lblSourcesNote.Text = Loc.T("cloud.form.sources.note");
            Controls.Add(lblSourcesNote);

            string[] titles = {
                Loc.T("cloud.source.commons"), Loc.T("cloud.source.wallhaven")
            };
            string[] descs = {
                Loc.T("cloud.form.commons.desc"), Loc.T("cloud.form.wallhaven.desc")
            };
            string[] urls = { OfficialCommonsUrl, OfficialWallhavenUrl };
            sourceRows = new CloudPickRow[2];
            for (int i = 0; i < 2; i++)
            {
                CloudPickRow row = new CloudPickRow(titles[i], descs[i], urls[i]);
                row.ShowCheck = true;
                row.Activated += delegate
                {
                    row.Checked = !row.Checked;
                    lblSourcesError.Text = "";
                };
                row.LinkActivated += delegate { OpenCloudUrl(row.LinkUrl); };
                sourceRows[i] = row;
                Controls.Add(row);
            }

            lblSourcesError = MakeLabel(LabelStyle.CardNote, false, false);
            lblSourcesError.Ink = Theme.Warn;
            Controls.Add(lblSourcesError);

            btnCancel = MakeButton(BtnKind.Secondary, null, Loc.T("cloud.form.cancel"), false);
            btnCancel.Click += delegate { CloseCancel(); };
            Controls.Add(btnCancel);

            btnSubmit = MakeButton(BtnKind.Primary, null, Loc.T("cloud.form.submit"), false);
            btnSubmit.Click += delegate { TrySubmit(); };
            Controls.Add(btnSubmit);
        }

        private void Backfill(IList<CloudSourceConfig> current)
        {
            bool any = current != null && current.Count > 0;
            if (!any)
            {
                // Minimal first-run setup: every tag and both sources are
                // pre-checked, so one click on 保存订阅配置 is enough.
                for (int i = 0; i < tagChips.Length; i++)
                    tagChips[i].Selected = true;
                foreach (CloudPickRow row in sourceRows) row.Checked = true;
                return;
            }
            List<string> tagParts = new List<string>();
            List<string> allTagParts = new List<string>();
            for (int i = 0; i < sourceRows.Length; i++)
            {
                bool kindEnabled = false;
                for (int j = 0; j < current.Count; j++)
                {
                    CloudSourceConfig cs = current[j];
                    if (cs == null || (int)cs.Kind != i) continue;
                    if (cs.Enabled) kindEnabled = true;
                    string tags = CloudTopics.Normalize(cs.Tags);
                    if (tags.Length == 0) tags = CloudTopics.InferLegacy(cs.Kind, cs.Query);
                    if (tags.Length > 0)
                    {
                        allTagParts.Add(tags);
                        if (cs.Enabled) tagParts.Add(tags);
                    }
                }
                sourceRows[i].Checked = kindEnabled;
            }
            bool anyEnabled = false;
            foreach (CloudPickRow row in sourceRows) if (row.Checked) anyEnabled = true;
            string merged = CloudTopics.Normalize(string.Join(" ", (anyEnabled ? tagParts : allTagParts).ToArray()));
            if (merged.Length == 0) merged = CloudTopics.Popular;
            for (int i = 0; i < tagChips.Length; i++)
                tagChips[i].Selected = CloudTopics.Has(merged, TagTokens[i]);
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

        private void CloseCancel()
        {
            submitted = false;
            DialogResult = System.Windows.Forms.DialogResult.Cancel;
        }

        private static void OpenCloudUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return;
            if (Program.TestMode)
            {
                TestHooks.LastOpenedCloudUrl = url;
                return;
            }
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = url;
                psi.UseShellExecute = true;
                using (Process p = Process.Start(psi)) { }
            }
            catch { }
        }

        private void LayoutUi()
        {
            if (!IsHandleCreated) return;
            laidOut = true;
            int w = S(DesignW);
            int W = w;
            int innerW = Math.Max(0, W - S(56));

            lblTitle.SetBounds(S(28), S(18), Math.Max(0, W - S(120)), S(30));
            lblSubtitle.SetBounds(S(28), S(52), Math.Max(0, W - S(110)), S(20));
            btnClose.SetBounds(W - S(58), S(14), S(34), S(30));
            ruleTop.SetBounds(S(28), S(82), innerW, S(1));

            lblTags.SetBounds(S(28), S(98), innerW, S(20));
            lblTagsNote.SetBounds(S(28), S(120), innerW, S(18));
            // The chip grid wraps with the localized labels, so everything
            // below it (and the dialog height) flows from the measured bottom.
            int chipsBottom = LayoutChips(tagChips, 28, 142, DesignW - 56, 78, 36, 8);
            int errY = chipsBottom + S(4);
            lblTagsError.SetBounds(S(28), errY, innerW, S(18));

            int sy = errY + S(22);
            lblSources.SetBounds(S(28), sy, innerW, S(20));
            lblSourcesNote.SetBounds(S(28), sy + S(22), innerW, S(18));
            int y = sy + S(48);
            for (int i = 0; i < sourceRows.Length; i++)
            {
                sourceRows[i].SetBounds(S(28), y, innerW, S(72));
                y += S(80);
            }
            lblSourcesError.SetBounds(S(28), y - S(8), innerW, S(18));

            int footY = y + S(16);
            ruleFoot.SetBounds(S(28), footY, innerW, S(1));
            int by = footY + S(12);
            int bh = S(38);
            btnSubmit.SetBounds(W - S(28) - S(168), by, S(168), bh);
            btnCancel.SetBounds(W - S(28) - S(168) - S(10) - S(92), by, S(92), bh);

            int h = by + bh + S(18);
            if (Width != w || Height != h) Size = new Size(w, h);
        }

        // Returns the pixel bottom edge of the last chip row.
        private int LayoutChips(CloudChip[] chips, int x, int y, int maxW, int padW, int h, int gap)
        {
            int bottom = S(y);
            if (chips == null || chips.Length == 0) return bottom;
            Font f = Theme.UiFont(Theme.FsBodySm, Theme.WeightRegular, DeviceDpi);
            int cx = S(x);
            int cy = S(y);
            int right = S(x) + S(maxW);
            bool first = true;
            foreach (CloudChip c in chips)
            {
                if (c == null) continue;
                int textW = TextRenderer.MeasureText(c.Text, f).Width;
                int extra = c.ShowCheck ? S(26) : 0;
                int cw = Math.Max(S(padW), textW + S(24) + extra);
                if (cx + cw > right && cx > S(x))
                {
                    cx = S(x);
                    cy += S(h) + S(gap);
                }
                c.SetBounds(cx, cy, cw, S(h));
                cx += cw + S(gap);
                if (first || cy + S(h) > bottom) bottom = cy + S(h);
                first = false;
            }
            return bottom;
        }

        private void FocusFirst()
        {
            if (!IsHandleCreated || !Visible) return;
            for (int i = 0; i < tagChips.Length; i++)
            {
                if (tagChips[i] != null) { tagChips[i].Focus(); return; }
            }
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
            FocusFirst();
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

        private void TrySubmit()
        {
            lblTagsError.Text = "";
            lblSourcesError.Text = "";
            List<string> picked = new List<string>();
            for (int i = 0; i < tagChips.Length; i++)
                if (tagChips[i].Selected) picked.Add(TagTokens[i]);
            string tags = string.Join(" ", picked.ToArray());
            bool anyKind = false;
            for (int i = 0; i < sourceRows.Length; i++)
            {
                resultKinds[i] = sourceRows[i].Checked;
                if (resultKinds[i]) anyKind = true;
            }
            if (!anyKind)
            {
                lblSourcesError.Text = Loc.T("cloud.form.sources.required");
                sourceRows[0].Focus();
                return;
            }
            if (tags.Length == 0)
            {
                lblTagsError.Text = Loc.T("cloud.form.tags.required");
                tagChips[0].Focus();
                return;
            }
            resultTags = tags;
            submitted = true;
            DialogResult = System.Windows.Forms.DialogResult.OK;
            if (!Visible) Invalidate();
        }

        // ---- test-mode entry points ---------------------------------------
        internal void Test_ToggleTag(int index)
        {
            if (tagChips == null || index < 0 || index >= tagChips.Length) return;
            tagChips[index].Selected = !tagChips[index].Selected;
            lblTagsError.Text = "";
        }
        internal void Test_ToggleSource(CloudKind kind)
        {
            int i = (int)kind;
            if (sourceRows == null || i < 0 || i >= sourceRows.Length) return;
            sourceRows[i].Checked = !sourceRows[i].Checked;
            lblSourcesError.Text = "";
        }
        internal void Test_Submit() { TrySubmit(); }
        internal void Test_Cancel() { CloseCancel(); }
        internal string Test_OpenLink(string target)
        {
            TestHooks.LastOpenedCloudUrl = null;
            switch (target)
            {
                case "commons.title":
                    if (sourceRows != null) sourceRows[(int)CloudKind.Commons].Test_ClickTitle();
                    break;
                case "wallhaven.title":
                    if (sourceRows != null) sourceRows[(int)CloudKind.Wallhaven].Test_ClickTitle();
                    break;
                default:
                    return null;
            }
            return TestHooks.LastOpenedCloudUrl;
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            Keys code = keyData & Keys.KeyCode;
            if (code == Keys.Escape)
            {
                CloseCancel();
                return true;
            }
            if (code == Keys.Enter)
            {
                if (btnSubmit != null && btnSubmit.Visible && btnSubmit.Enabled)
                {
                    btnSubmit.PerformClick();
                    return true;
                }
            }
            if (code == Keys.Tab)
            {
                CycleFocus((keyData & Keys.Shift) == Keys.Shift);
                return true;
            }
            return base.ProcessDialogKey(keyData);
        }

        private void CycleFocus(bool back)
        {
            List<Control> order = new List<Control>();
            foreach (CloudChip chip in tagChips) if (chip.Visible && chip.Enabled) order.Add(chip);
            foreach (CloudPickRow row in sourceRows) if (row.Visible && row.Enabled) order.Add(row);
            if (btnCancel.Visible && btnCancel.Enabled) order.Add(btnCancel);
            if (btnSubmit.Visible && btnSubmit.Enabled) order.Add(btnSubmit);
            if (btnClose.Visible && btnClose.Enabled) order.Add(btnClose);
            if (order.Count == 0) return;
            int at = -1;
            for (int i = 0; i < order.Count; i++)
            {
                if (order[i].Focused) { at = i; break; }
            }
            int next = at < 0 ? (back ? order.Count - 1 : 0)
                : (at + (back ? order.Count - 1 : 1)) % order.Count;
            order[next].Focus();
        }
    }
}
