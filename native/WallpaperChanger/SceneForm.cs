using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace WallpaperChanger
{
    // Small toggle chip used for weekday selection.
    internal sealed class SceneChipButton : Control, IThemed
    {
        private bool checkedState;
        private bool hover;

        public event EventHandler CheckedChanged;

        public SceneChipButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable, true);
            TabStop = true;
            Cursor = Cursors.Hand;
        }

        public bool Checked
        {
            get { return checkedState; }
            set
            {
                if (checkedState == value) return;
                checkedState = value;
                Invalidate();
                EventHandler h = CheckedChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        public void ApplyTheme() { Invalidate(); }

        internal override UiaInfo UiaDescribe()
        {
            UiaInfo i = new UiaInfo(UiaControlType.CheckBox);
            i.Name = UiaName(Text);
            i.Patterns = UiaPatterns.Toggle;
            i.Enabled = Enabled;
            i.ToggleState = checkedState ? 1 : 0;
            i.KeyboardFocusable = Enabled && Visible && TabStop;
            return i;
        }

        internal override bool UiaToggleAction()
        {
            if (!Enabled) return false;
            Checked = !Checked;
            return true;
        }

        protected override bool IsInputKey(Keys keyData)
        {
            if (keyData == Keys.Space || keyData == Keys.Enter) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!Enabled) return;
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                Checked = !Checked;
                e.Handled = true;
            }
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || !Enabled) return;
            if (CanFocus) Focus();
            Checked = !Checked;
        }

        protected override void OnPaintBackground(PaintEventArgs pevent) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Surface);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            float rad = Gfx.S(this, Theme.RadBtnSm);
            Color back = checkedState ? Theme.AccentSoft : (hover && Enabled ? Theme.Hover : Theme.InputBack);
            Color border = checkedState ? Theme.AccentRing : Theme.Border;
            Gfx.FillRound(g, r, rad, back);
            Gfx.StrokeRound(g, r, rad, border, 1f);
            Gfx.Text(g, Text ?? "", Theme.UiFont(this, Theme.FsSub, checkedState ? Theme.WeightSemiBold : Theme.WeightRegular),
                Enabled ? (checkedState ? Theme.AccentText : Theme.Fore) : Theme.DisabledText,
                ClientRectangle, Gfx.CenterMid);
            if (Focused && InputMode.Keyboard && Enabled)
                Gfx.FocusRing(g, r, rad, this);
        }
    }

    // 24-hour time input: two native EDIT boxes (hour / minute) with a drawn
    // colon between them, so the user types the digits on each side only.
    internal sealed class SceneTimePicker : Control, IThemed
    {
        private readonly TextBox hourBox = new TextBox();
        private readonly TextBox minuteBox = new TextBox();
        private string value = "00:00";
        private bool hover;
        private bool updating;

        public event EventHandler ValueChanged;

        internal TextBox HourBox { get { return hourBox; } }
        internal TextBox MinuteBox { get { return minuteBox; } }

        public SceneTimePicker()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = false;
            Cursor = Cursors.IBeam;
            SetupBox(hourBox);
            SetupBox(minuteBox);
            Controls.Add(hourBox);
            Controls.Add(minuteBox);
            ApplyBoxTheme();
            Height = 32;
        }

        private void SetupBox(TextBox box)
        {
            box.BorderStyle = BorderStyle.None;
            box.MaxLength = 2;
            box.TabStop = true;
            box.TextChanged += delegate { OnBoxTextChanged(box); };
            box.Leave += delegate { NormalizeBoxes(); };
            box.GotFocus += delegate { Invalidate(); };
            box.LostFocus += delegate { Invalidate(); };
        }

        public string Value
        {
            get { return value; }
            set
            {
                string v = value ?? "00:00";
                int mins;
                if (!SceneRules.TryParseHm(v, out mins)) mins = 0;
                this.value = SceneRules.FormatHm(mins);
                updating = true;
                try
                {
                    hourBox.Text = (mins / 60).ToString("00");
                    minuteBox.Text = (mins % 60).ToString("00");
                }
                finally { updating = false; }
                Invalidate();
            }
        }

        public void ApplyTheme()
        {
            ApplyBoxTheme();
            Invalidate();
        }

        private void ApplyBoxTheme()
        {
            BackColor = Theme.InputBack;
            TextBox[] boxes = new TextBox[] { hourBox, minuteBox };
            for (int i = 0; i < boxes.Length; i++)
            {
                boxes[i].BackColor = Theme.InputBack;
                boxes[i].ForeColor = Enabled ? Theme.Fore : Theme.DisabledText;
                boxes[i].Font = Theme.UiFont(this, Theme.FsDropDown);
            }
            string cap = AccessibleName ?? Loc.T("scene.form.time.start");
            hourBox.AccessibleName = cap + " " + Loc.T("scene.form.time.hour");
            minuteBox.AccessibleName = cap + " " + Loc.T("scene.form.time.min");
            LayoutBoxes();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyBoxTheme();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutBoxes();
            Invalidate();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            hourBox.Enabled = Enabled;
            minuteBox.Enabled = Enabled;
            ApplyBoxTheme();
        }

        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            ApplyBoxTheme();
        }

        internal override void UiaFocusAction()
        {
            if (hourBox.CanFocus) hourBox.Focus();
        }

        private void LayoutBoxes()
        {
            if (hourBox == null || Width <= 0 || Height <= 0) return;
            int pad = Gfx.S(this, 9);
            int colonW = Gfx.S(this, 12);
            int boxW = Math.Max(Gfx.S(this, 18), (Width - pad * 2 - colonW) / 2);
            Font f = hourBox.Font ?? Theme.UiFont(this, Theme.FsDropDown);
            int th = Math.Max(16, TextRenderer.MeasureText("00", f).Height);
            int maxH = Math.Max(16, Height - Gfx.S(this, 8));
            if (th > maxH) th = maxH;
            int top = Math.Max(1, (Height - th) / 2);
            hourBox.SetBounds(pad, top, boxW, th);
            minuteBox.SetBounds(Width - pad - boxW, top, boxW, th);
        }

        private static int ParseBox(string text)
        {
            if (string.IsNullOrEmpty(text)) return -1;
            int v = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c < '0' || c > '9') return -1;
                v = v * 10 + (c - '0');
            }
            return v;
        }

        private static int ClampBox(string text, int max)
        {
            int v = ParseBox(text);
            if (v < 0) return 0;
            return Math.Min(max, v);
        }

        private void OnBoxTextChanged(TextBox box)
        {
            if (updating) return;
            string raw = box.Text ?? "";
            string digits = "";
            for (int i = 0; i < raw.Length && digits.Length < 2; i++)
            {
                if (raw[i] >= '0' && raw[i] <= '9') digits += raw[i];
            }
            if (digits != raw)
            {
                updating = true;
                try { box.Text = digits; }
                finally { updating = false; }
            }
            if (object.ReferenceEquals(box, hourBox) && digits.Length == 2 && hourBox.Focused)
            {
                if (minuteBox.CanFocus)
                {
                    minuteBox.Focus();
                    minuteBox.SelectAll();
                }
            }
            CommitBoxes();
            Invalidate();
        }

        private void CommitBoxes()
        {
            int h = ParseBox(hourBox.Text);
            int m = ParseBox(minuteBox.Text);
            if (h < 0 || h > 23 || m < 0 || m > 59) return;
            string next = SceneRules.FormatHm(h * 60 + m);
            if (next == value) return;
            value = next;
            EventHandler handler = ValueChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        private void NormalizeBoxes()
        {
            if (updating) return;
            int h = ClampBox(hourBox.Text, 23);
            int m = ClampBox(minuteBox.Text, 59);
            string hs = h.ToString("00");
            string ms = m.ToString("00");
            if (hourBox.Text != hs || minuteBox.Text != ms)
            {
                updating = true;
                try
                {
                    hourBox.Text = hs;
                    minuteBox.Text = ms;
                }
                finally { updating = false; }
            }
            string next = SceneRules.FormatHm(h * 60 + m);
            if (next != value)
            {
                value = next;
                EventHandler handler = ValueChanged;
                if (handler != null) handler(this, EventArgs.Empty);
            }
            Invalidate();
        }

        internal override UiaInfo UiaDescribe()
        {
            UiaInfo i = new UiaInfo(UiaControlType.Edit);
            i.Name = UiaName(string.IsNullOrEmpty(AccessibleName) ? Loc.T("scene.form.time.start") : AccessibleName);
            i.Value = value;
            i.Patterns = UiaPatterns.Value;
            i.Enabled = Enabled;
            i.KeyboardFocusable = Enabled && Visible;
            return i;
        }

        internal override bool UiaSetValueAction(string text)
        {
            if (!Enabled) return false;
            int mins;
            if (!SceneRules.TryParseHm(text, out mins)) return false;
            string next = SceneRules.FormatHm(mins);
            if (next == value) return true;
            Value = next;
            EventHandler handler = ValueChanged;
            if (handler != null) handler(this, EventArgs.Empty);
            return true;
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || !Enabled) return;
            TextBox target = e.X > Width / 2 ? minuteBox : hourBox;
            if (target.CanFocus)
            {
                target.Focus();
                target.SelectAll();
            }
        }

        protected override void OnPaintBackground(PaintEventArgs pevent) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Surface);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            float rad = Gfx.S(this, Theme.RadBtnSm);
            bool focused = hourBox.Focused || minuteBox.Focused;
            Gfx.FillRound(g, r, rad, Theme.InputBack);
            Color border = focused ? Theme.Accent : (hover && Enabled ? Theme.ForeMuted : Theme.Border);
            Gfx.StrokeRound(g, r, rad, border, focused ? 1.4f : 1f);
            int colonGap = Math.Max(Gfx.S(this, 8), minuteBox.Left - hourBox.Right);
            Rectangle colonRect = new Rectangle(hourBox.Right, 3, colonGap, Height - 6);
            Gfx.Text(g, ":", Theme.UiFont(this, Theme.FsDropDown, Theme.WeightSemiBold),
                Enabled ? Theme.ForeMuted : Theme.DisabledText, colonRect, Gfx.CenterMid);
        }
    }

    // Vertical scroll host for SceneForm: paints the quiet right-edge thumb on the
    // FormBack lane outside the cards, and supports thumb dragging and track paging.
    internal sealed class SceneScrollHost : Panel, IThemed
    {
        internal Func<int> GetMaxScrollDesign;
        internal Func<int> GetScrollDesign;
        internal Action<int> SetScrollDesign;
        internal Action<int> AddScrollDesign;

        private bool dragging;
        private int dragStartMouseY;
        private int dragStartScroll;
        private Rectangle thumbRect;

        public SceneScrollHost()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = false;
            BackColor = Theme.FormBack;
        }

        public void ApplyTheme() { BackColor = Theme.FormBack; Invalidate(); }

        protected override void OnPaintBackground(PaintEventArgs pevent) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.FormBack);
            thumbRect = Rectangle.Empty;
            int maxS = GetMaxScrollDesign != null ? GetMaxScrollDesign() : 0;
            if (maxS <= 0) return;
            int curS = GetScrollDesign != null ? GetScrollDesign() : 0;
            int viewD = ViewHDesign();
            float frac = Math.Min(1f, (float)viewD / (viewD + maxS));
            int track = Math.Max(1, Height - Gfx.S(this, 12));
            int thumbH = Math.Max(Gfx.S(this, 32), (int)(track * frac));
            if (thumbH > track) thumbH = track;
            int thumbY = Gfx.S(this, 6) + (int)((track - thumbH) * (Math.Max(0, Math.Min(maxS, curS)) / (float)maxS));
            thumbRect = new Rectangle(Width - Gfx.S(this, 9), thumbY, Gfx.S(this, 5), thumbH);
            Color c = dragging ? Theme.ForeMuted : Color.FromArgb(110, Theme.Fore);
            Gfx.FillRound(g, new RectangleF(thumbRect.X, thumbRect.Y, thumbRect.Width, thumbRect.Height),
                thumbRect.Width / 2f, c);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int maxS = GetMaxScrollDesign != null ? GetMaxScrollDesign() : 0;
            if (maxS <= 0) return;
            if (thumbRect != Rectangle.Empty && thumbRect.Contains(e.Location))
            {
                dragging = true;
                dragStartMouseY = e.Y;
                dragStartScroll = GetScrollDesign != null ? GetScrollDesign() : 0;
                Capture = true;
                Invalidate();
            }
            else if (e.Y < thumbRect.Top) AddScrollDesign(-(int)(ViewHDesign() * 0.85));
            else if (e.Y > thumbRect.Bottom) AddScrollDesign((int)(ViewHDesign() * 0.85));
        }

        private int ViewHDesign()
        {
            int dpi = DeviceDpi > 0 ? DeviceDpi : 96;
            return Math.Max(1, Height * 96 / dpi);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!dragging) return;
            if (!Capture) { dragging = false; Invalidate(); return; }
            int dpi = DeviceDpi > 0 ? DeviceDpi : 96;
            int deltaDesign = (int)Math.Round((e.Y - dragStartMouseY) * 96.0 / dpi);
            if (SetScrollDesign != null) SetScrollDesign(dragStartScroll + deltaDesign);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (dragging) { dragging = false; Capture = false; Invalidate(); }
        }

    }

    internal enum ScenePanelTone { Card, Well, Error }

    // Rounded self-painted container that is also the real Parent of the rows
    // inside it, so KitLabel / FlatButton / KitDropdown clear against its fill.
    internal sealed class ScenePanel : Panel, IThemed
    {
        private ScenePanelTone tone = ScenePanelTone.Card;
        public ScenePanelTone Tone
        {
            get { return tone; }
            set { tone = value; BackColor = FillColor(); Invalidate(true); }
        }
        public int RadiusDesign = Theme.RadBtnSm;
        public int DividerInset = 18;
        public bool ErrorIcon;

        public ScenePanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = false;
            BackColor = Theme.Surface;
        }

        private Color FillColor()
        {
            switch (Tone)
            {
                case ScenePanelTone.Well: return Theme.InputBack;
                case ScenePanelTone.Error: return Theme.WarnSoft;
                default: return Theme.Surface;
            }
        }

        public void ApplyTheme()
        {
            BackColor = FillColor();
            ForeColor = Theme.Fore;
            Invalidate(true);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs pevent) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.FormBack);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            float rad = Gfx.S(this, RadiusDesign);
            Gfx.FillRound(g, r, rad, FillColor());
            Gfx.StrokeRound(g, r, rad, Tone == ScenePanelTone.Error ? Theme.Warn : Theme.Border, 1f);
            if (Tone == ScenePanelTone.Error && ErrorIcon)
            {
                // Fluent errors always carry an icon next to the message.
                float d = Gfx.S(this, 16);
                float x0 = Gfx.S(this, 14);
                float y0 = (Height - d) / 2f;
                using (Pen ring = new Pen(Theme.Warn, Math.Max(1.2f, Gfx.S(this, 1.5f))))
                {
                    g.DrawEllipse(ring, x0, y0, d, d);
                }
                using (Pen bar = new Pen(Theme.Warn, Math.Max(1.6f, Gfx.S(this, 1.8f))))
                using (SolidBrush dot = new SolidBrush(Theme.Warn))
                {
                    bar.StartCap = LineCap.Round;
                    bar.EndCap = LineCap.Round;
                    g.DrawLine(bar, x0 + d / 2f, y0 + d * 0.27f, x0 + d / 2f, y0 + d * 0.58f);
                    float dd = Math.Max(2f, Gfx.S(this, 2.4f));
                    g.FillEllipse(dot, x0 + d / 2f - dd / 2f, y0 + d * 0.70f, dd, dd);
                }
            }
        }
    }

    // Rounded name input frame: owns the native borderless TextBox, centres it
    // vertically (Win32 EDIT resizes its own height on WM_SETFONT), and keeps a
    // placeholder label above the HWND while it is empty and unfocused.
    internal sealed class SceneNameField : Panel, IThemed
    {
        private readonly TextBox box;
        private readonly KitLabel placeholder;
        public bool HasError;

        public SceneNameField(TextBox textBox)
        {
            box = textBox;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = false;
            BackColor = Theme.InputBack;
            box.BorderStyle = BorderStyle.None;
            box.BackColor = Theme.InputBack;
            box.ForeColor = Theme.InputFore;
            Controls.Add(box);

            placeholder = new KitLabel();
            placeholder.Style = LabelStyle.Body;
            placeholder.Ink = Theme.ForeMuted;
            placeholder.Ellipsis = true;
            placeholder.Cursor = Cursors.IBeam;
            placeholder.Click += delegate { if (box.Enabled && box.CanFocus) box.Focus(); };
            placeholder.MouseDown += delegate { if (box.Enabled && box.CanFocus) box.Focus(); };
            Controls.Add(placeholder);

            box.GotFocus += delegate { SyncPlaceholder(); Invalidate(); };
            box.LostFocus += delegate { SyncPlaceholder(); Invalidate(); };
            box.TextChanged += delegate { SyncPlaceholder(); Invalidate(); };
            LayoutBox();
        }

        private void SyncPlaceholder()
        {
            placeholder.Visible = string.IsNullOrEmpty(box.Text) && !box.Focused;
            if (placeholder.Visible) placeholder.BringToFront();
        }

        public void ApplyTheme()
        {
            BackColor = Theme.InputBack;
            box.BackColor = Theme.InputBack;
            box.ForeColor = Theme.InputFore;
            placeholder.Ink = Theme.ForeMuted;
            SyncPlaceholder();
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (box.Enabled && box.CanFocus) box.Focus();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutBox();
            Invalidate();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            LayoutBox();
        }

        private void LayoutBox()
        {
            if (box == null) return;
            box.Font = Theme.UiFont(this, Theme.FsBodySm);
            // Single-line EDIT sizes itself from its font; the shim TextBox's
            // own Height is whatever the last SetBounds said, so derive the
            // height from the text and keep the HWND clear of the frame.
            int th = Math.Max(18, TextRenderer.MeasureText("Ag", box.Font).Height);
            int maxH = Math.Max(18, Height - Gfx.S(this, 8));
            if (th > maxH) th = maxH;
            int left = Gfx.S(this, 12);
            int top = Math.Max(1, (Height - th) / 2);
            box.SetBounds(left, top, Math.Max(10, Width - Gfx.S(this, 24)), th);
            placeholder.Text = Loc.T("scene.form.name.placeholder");
            // Keep the placeholder clear of the 1px frame drawn on this panel:
            // an opaque label spanning the full height painted over the top and
            // bottom border lines, leaving only the two side arcs visible.
            int insetY = Math.Max(2, Gfx.S(this, 2));
            placeholder.SetBounds(Gfx.S(this, 12), insetY, Math.Max(0, Width - Gfx.S(this, 24)),
                Math.Max(0, Height - insetY * 2));
            SyncPlaceholder();
        }

        protected override void OnPaintBackground(PaintEventArgs pevent) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.FormBack);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            float rad = Gfx.S(this, Theme.RadBtnSm);
            Gfx.FillRound(g, r, rad, Theme.InputBack);
            Color border = HasError ? Theme.Warn : (box.Focused ? Theme.Accent : Theme.Border);
            Gfx.StrokeRound(g, r, rad, border, box.Focused || HasError ? 1.4f : 1f);
        }
    }

    // Compact pill for toggling one wallpaper source inside the scene form.
    internal sealed class SceneSourceChip : Control, IThemed
    {
        private const int BoxSize = 16;
        private bool checkedState;
        private bool hover;
        private readonly bool isCloud;

        public string Token { get; private set; }
        public event EventHandler Toggled;

        public bool Checked
        {
            get { return checkedState; }
            set { if (checkedState == value) return; checkedState = value; Invalidate(); }
        }

        public SceneSourceChip(string title, string token, bool cloud)
        {
            Text = title ?? "";
            Token = token ?? "";
            isCloud = cloud;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable, true);
            TabStop = true;
            Cursor = Cursors.Hand;
            Size = new Size(100, 34);
        }

        public void ApplyTheme() { Invalidate(); }

        public static int MeasureDesignWidth(string title)
        {
            Font f = Theme.UiFont(Theme.FsSub, Theme.WeightRegular, 96);
            int tw = TextRenderer.MeasureText(title ?? "", f).Width;
            return Math.Min(360, tw + 32 + BoxSize + 8 + 16);
        }

        private void Toggle()
        {
            if (!Enabled) return;
            checkedState = !checkedState;
            Invalidate();
            EventHandler h = Toggled;
            if (h != null) h(this, EventArgs.Empty);
        }

        internal override UiaInfo UiaDescribe()
        {
            UiaInfo i = new UiaInfo(UiaControlType.CheckBox);
            i.Name = UiaName(Text);
            i.Patterns = UiaPatterns.Toggle;
            i.Enabled = Enabled;
            i.ToggleState = checkedState ? 1 : 0;
            i.KeyboardFocusable = Enabled && Visible && TabStop;
            return i;
        }

        internal override bool UiaToggleAction() { Toggle(); return Enabled; }

        protected override bool IsInputKey(Keys keyData)
        {
            if (keyData == Keys.Space || keyData == Keys.Enter) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!Enabled) return;
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                Toggle();
                e.Handled = true;
            }
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || !Enabled) return;
            if (CanFocus) Focus();
            Toggle();
        }

        protected override void OnPaintBackground(PaintEventArgs pevent) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Surface);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            float rad = Gfx.S(this, Theme.RadBtnSm);
            Color back = !Enabled ? Theme.InputBack
                : checkedState ? Theme.AccentSoft : (hover ? Theme.Hover : Theme.InputBack);
            Color border = !Enabled ? Theme.DisabledBorder : (checkedState ? Theme.AccentRing : Theme.Border);
            Gfx.FillRound(g, r, rad, back);
            Gfx.StrokeRound(g, r, rad, border, 1f);

            // Fluent checkbox: 16px box, r_4; checked gets accent fill + tick.
            float bs = Gfx.S(this, BoxSize);
            float bx = Gfx.S(this, 12);
            float by = (Height - bs) / 2f;
            RectangleF br = new RectangleF(bx, by, bs, bs);
            float brad = Gfx.S(this, 3);
            if (checkedState && Enabled)
            {
                Gfx.FillRound(g, br, brad, Theme.Accent);
            }
            else
            {
                Gfx.FillRound(g, br, brad, Theme.InputBack);
                Gfx.StrokeRound(g, br, brad, Enabled ? Theme.ForeMuted : Theme.DisabledBorder, 1.2f);
            }
            if (checkedState && Enabled)
            {
                using (Pen p = new Pen(Theme.AccentFore, Math.Max(1.6f, Gfx.S(this, 1.8f))))
                {
                    p.StartCap = LineCap.Round;
                    p.EndCap = LineCap.Round;
                    p.LineJoin = LineJoin.Round;
                    g.DrawLines(p, new PointF[] {
                        new PointF(bx + bs * 0.24f, by + bs * 0.52f),
                        new PointF(bx + bs * 0.44f, by + bs * 0.72f),
                        new PointF(bx + bs * 0.78f, by + bs * 0.30f) });
                }
            }

            Color iconInk = !Enabled ? Theme.DisabledText : (checkedState ? Theme.AccentText : Theme.ForeMuted);
            float iconS = Gfx.S(this, 14);
            float iconX = bx + bs + Gfx.S(this, 8);
            IconPainter.Draw(g, isCloud ? IconKind.Cloud : IconKind.Folder,
                new RectangleF(iconX, (Height - iconS) / 2f, iconS, iconS),
                iconInk, Math.Max(1.3f, Gfx.Scale(this) * 1.5f));

            Font f = Theme.UiFont(this, Theme.FsSub, checkedState ? Theme.WeightSemiBold : Theme.WeightRegular);
            Color ink = !Enabled ? Theme.DisabledText : (checkedState ? Theme.Fore : Theme.MutedStrong);
            int tx = (int)(iconX + iconS + Gfx.S(this, 8));
            Gfx.Text(g, Text ?? "", f, ink,
                new Rectangle(tx, 0, Math.Max(0, Width - tx - Gfx.S(this, 12)), Height),
                Gfx.Ellipsis(Gfx.LeftMid));
            if (Focused && InputMode.Keyboard && Enabled) Gfx.FocusRing(g, r, rad, this);
        }
    }

    // New / edit scene dialog. Modal focus window (ShowDialog(owner)):
    // window shadow and owner dimming come from the shared modal path. The
    // dialog is a Fluent 2 (Windows 11) surface — 4px spacing grid, 20/15
    // semibold title hierarchy, 8px cards, 36px controls, Cancel left of the
    // accent action — and is deliberately as wide as the main window instead
    // of being squeezed into a narrow phone-shaped sheet.
    internal sealed class SceneForm : Form, IThemed, IMotionHost
    {
        private const int DesignW = 920;
        private const int DesignH = 780;
        private const int PadX = 32;
        private const int ContentW = DesignW - PadX * 2;
        private const int CardPad = 24;
        private const int InW = ContentW - CardPad * 2;
        private const int PlatePad = 16;
        private const int HeaderH = 96;
        private const int FooterH = 76;
        private const int SegW = 440;
        private const int CtlH = 36;

        private sealed class CondRow
        {
            public SceneCondition Model;
            public ScenePanel Plate;
            public KitLabel TitleLbl;
            public int Height;
            public int TopY;
            public int BottomY;
            public List<Control> All = new List<Control>();
            public SceneChipButton[] Days;
            public FlatButton[] Quick;
            public SceneTimePicker Start, End;
            public KitLabel LblStart, LblEnd, NextDay;
            public FlatButton Remove;
        }

        private readonly MainForm host;
        private readonly SceneDef existing;
        private readonly bool isDefault;
        private readonly bool isNew;
        private readonly string editId;

        internal bool Submitted;
        internal string ResultName = "";
        internal string ResultId = "";

        private SceneSnapshot draft;
        private List<SceneCondition> conditions = new List<SceneCondition>();
        private string combine = "all";
        private readonly List<MonitorInfo> monitors;

        private KitLabel lblTitle, lblSubtitle;
        private FlatButton btnClose;
        private SceneScrollHost contentHost;
        private SceneNameField nameField;
        private KitLabel lblNameCap, lblNameNote, lblNameErr, lblNameCount;
        private TextBox txtName;
        private FlatButton btnFillCurrent, btnCancel, btnSave;

        private ScenePanel cardTrig, cardWall, cardDisp;
        private FlatButton btnAddTime;
        private KitLabel lblTrigCap, lblTrigNote, lblDefaultTrig, lblTrigEmpty, lblCondLimit,
            lblCombineCap, lblCombineHint, lblErr;
        private ScenePanel errPanel;
        private SegmentedControl segCombine;

        private readonly List<SceneSourceChip> sourceRows = new List<SceneSourceChip>();
        private readonly List<string> sourceTokens = new List<string>();
        private KitLabel lblSnapCap, lblSnapNote, lblSourcesCap, lblSourceCount, lblSourceEmpty,
            lblStyleCap, lblIntervalCap, lblOrderCap, lblAspect, lblColorModeCap,
            lblDisplayCap, lblDisplayNote, lblDispModeCap, lblDispUpdateCap, lblDisplayHint, lblDiscHint;
        private KitDropdown cmbStyle, cmbInterval, cmbOrder;
        private ToggleSwitch swAspect, swColorMode;
        private readonly ToggleSwitch[] colorSwitches = new ToggleSwitch[3];
        private readonly KitLabel[] colorLabels = new KitLabel[3];
        private readonly List<string> colorTitleKeys = new List<string> {
            "scene.form.colorSlide", "scene.form.colorRhythm", "scene.form.colorDim" };
        private readonly List<string> colorNoteKeys = new List<string> {
            "gen.colorslide.note", "gen.rhythm.note", "gen.night.note" };
        private SegmentedControl segDispMode, segDispUpdate;
        private readonly Dictionary<string, FlatButton> bindButtons =
            new Dictionary<string, FlatButton>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, KitLabel> bindHints =
            new Dictionary<string, KitLabel>(StringComparer.OrdinalIgnoreCase);
        private readonly List<KitLabel> monitorLabels = new List<KitLabel>();
        private readonly List<CondRow> condRows = new List<CondRow>();
        private readonly List<Rule> divPool = new List<Rule>();
        private int divPoolUsed;
        private Rule ruleHeader, ruleFooter;

        private bool laidOut;
        private bool loading;
        private bool nameTouched;
        private bool initialFocusDone;
        private bool displayIndependent;
        private int scrollY;
        private int contentH;
        private int wallCardTopContent;
        private readonly Dictionary<Control, Rectangle> topLayout = new Dictionary<Control, Rectangle>();
        private bool topLayoutValid;
        private double wheelAccumDesign;
        private bool wheelScrolling;
        private double wheelPos;
        private double wheelTarget;
        private double lastWheelTick;

        internal SceneForm(MainForm host, SceneDef existing, bool isDefault, bool isNew)
        {
            this.host = host;
            this.existing = existing;
            this.isDefault = isDefault;
            this.isNew = isNew;
            editId = isNew ? null : (isDefault ? SceneDoc.DefaultId : (existing != null ? existing.Id : null));
            monitors = host != null ? host.SceneMonitors : new List<MonitorInfo>();

            if (existing != null && existing.Snapshot != null)
                draft = existing.Snapshot.Clone();
            else
                draft = SceneRules.CaptureSnapshot();
            SceneRules.NormalizeSnapshot(draft);
            if (existing != null && existing.Triggers != null)
            {
                combine = existing.Triggers.Combine;
                foreach (SceneCondition c in existing.Triggers.Conditions)
                {
                    if (c == null) continue;
                    string t = (c.Type ?? "").Trim().ToLowerInvariant();
                    if (t == "time") conditions.Add(c.Clone());
                }
            }

            Text = Loc.T(isNew ? "scene.form.new" : "scene.form.editTitle");
            FormBorderStyle = FormBorderStyle.None;
            ModalDragBandDesign = HeaderH;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(DesignW, DesignH);
            ShowInTaskbar = false;
            MaximizeBox = false;
            MinimizeBox = false;
            ControlBox = false;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.FormBack;
            Font = Theme.UiFont(this, Theme.FsBodySm);
            KeyPreview = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            BuildUi();
            Theme.ApplyTo(this);
            ValidateLive(false);
        }

        internal SceneSnapshot Test_Draft { get { return draft; } }
        internal List<SceneCondition> Test_Conditions { get { return conditions; } }
        internal TextBox Test_NameBox { get { return txtName; } }
        internal FlatButton Test_SaveButton { get { return btnSave; } }
        internal string Test_ErrorText
        {
            get
            {
                if (lblErr != null && !string.IsNullOrEmpty(lblErr.Text)) return lblErr.Text;
                return lblNameErr != null ? (lblNameErr.Text ?? "") : "";
            }
        }
        internal int Test_ConditionCount { get { return conditions.Count; } }
        internal bool Test_IsDefault { get { return isDefault; } }
        internal bool Test_IsNew { get { return isNew; } }
        internal string Test_Combine { get { return combine; } }
        internal string Test_DraftName { get { return txtName == null ? "" : (txtName.Text ?? ""); } }
        internal bool Test_Save() { return Save(); }
        internal void Test_FillCurrent() { FillFromCurrent(); }
        internal void Test_AddCondition(string type) { AddCondition(type); }
        internal void Test_SetScroll(int designY)
        {
            scrollY = Math.Max(0, Math.Min(MaxScrollY(), designY));
            RelayoutContent();
        }
        internal void Test_ScrollToBottom() { Test_SetScroll(MaxScrollY() + 100000); }
        internal int Test_ContentHeight { get { return contentH; } }
        internal void segDispModeTestIndependent() { segDispMode.SelectedIndex = 1; }

        internal List<string> Test_BindOptions(string monitorId)
        {
            List<string> list = new List<string>();
            if (string.IsNullOrEmpty(monitorId) || host == null) return list;
            DisplaySourceContext ctx = BuildBindContext(monitorId, null);
            foreach (DisplaySourceOption o in ctx.Options) list.Add(o.Token);
            return list;
        }

        internal bool Test_ApplyBind(string monitorId, List<string> tokens)
        {
            if (string.IsNullOrEmpty(monitorId) || host == null) return false;
            DisplaySourceContext ctx = BuildBindContext(monitorId, null);
            if (ctx.Apply == null) return false;
            ctx.Apply(tokens ?? new List<string>());
            return true;
        }

        public void ApplyTheme()
        {
            BackColor = Theme.FormBack;
            ForeColor = Theme.Fore;
            if (lblNameErr != null) lblNameErr.Ink = Theme.Warn;
            if (lblErr != null) lblErr.Ink = Theme.Warn;
            if (lblCombineHint != null) lblCombineHint.Ink = null;
            Invalidate(true);
        }

        private static KitLabel MakeLabel(LabelStyle style, bool muted, bool wrap)
        {
            KitLabel l = new KitLabel();
            l.Style = style;
            l.Muted = muted;
            l.Wrap = wrap;
            return l;
        }

        private static Font FontAt96(float fs, bool bold)
        {
            return Theme.UiFont(fs, bold ? Theme.WeightSemiBold : Theme.WeightRegular, 96);
        }

        private static int MeasureDesign(string text, Font f)
        {
            return TextRenderer.MeasureText(text ?? "", f).Width;
        }

        private int WrappedH(string text, int widthDesign, float fs, bool bold)
        {
            Font f = FontAt96(fs, bold);
            Size s = TextRenderer.MeasureText(text ?? "", f, new Size(Math.Max(10, widthDesign), 0),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            return Math.Max(18, s.Height);
        }

        private void BuildUi()
        {
            lblTitle = MakeLabel(LabelStyle.PageTitle, false, false);
            lblTitle.Text = Text;
            Controls.Add(lblTitle);
            lblSubtitle = MakeLabel(LabelStyle.Sub, true, false);
            lblSubtitle.Text = Loc.T("scene.form.subtitle");
            Controls.Add(lblSubtitle);

            btnClose = new FlatButton();
            btnClose.Kind = BtnKind.Ghost;
            btnClose.Icon = IconKind.Close;
            btnClose.Compact = true;
            btnClose.AccessibleName = Loc.T("scene.form.close");
            btnClose.Click += delegate { DialogResult = System.Windows.Forms.DialogResult.Cancel; };
            Controls.Add(btnClose);

            FocusWindowDrag.Attach(this, this, lblTitle, lblSubtitle);

            ruleHeader = new Rule();
            Controls.Add(ruleHeader);
            ruleFooter = new Rule();
            Controls.Add(ruleFooter);

            contentHost = new SceneScrollHost();
            contentHost.GetMaxScrollDesign = delegate { return MaxScrollY(); };
            contentHost.GetScrollDesign = delegate { return scrollY; };
            contentHost.SetScrollDesign = delegate (int y) { SetScrollDesign(y); };
            contentHost.AddScrollDesign = delegate (int dy) { SetScrollDesign(scrollY + dy); };
            Controls.Add(contentHost);

            errPanel = new ScenePanel();
            errPanel.Tone = ScenePanelTone.Error;
            errPanel.ErrorIcon = true;
            errPanel.RadiusDesign = Theme.RadBtnSm;
            errPanel.DividerInset = 0;
            errPanel.Visible = false;
            Controls.Add(errPanel);
            lblErr = MakeLabel(LabelStyle.Cap, false, true);
            lblErr.Ink = Theme.Warn;
            lblErr.Align = ContentAlignment.MiddleLeft;
            errPanel.Controls.Add(lblErr);

            // ---- name (directly on the FormBack canvas, above the cards)
            lblNameCap = MakeLabel(LabelStyle.BodyBold, false, false);
            lblNameCap.Text = Loc.T("scene.form.name");
            contentHost.Controls.Add(lblNameCap);
            lblNameCount = MakeLabel(LabelStyle.Cap, true, false);
            lblNameCount.Align = ContentAlignment.MiddleRight;
            contentHost.Controls.Add(lblNameCount);

            txtName = new TextBox();
            txtName.MaxLength = SceneRules.MaxNameLength;
            txtName.Text = existing != null && !isDefault ? (existing.Name ?? "") : "";
            if (isDefault)
            {
                txtName.Text = Loc.T("scene.default.name");
                txtName.ReadOnly = true;
                txtName.Enabled = false;
            }
            txtName.TextChanged += delegate { nameTouched = true; ValidateLive(true); };
            txtName.Leave += delegate { if (initialFocusDone && !nameTouched) { nameTouched = true; ValidateLive(true); } };
            nameField = new SceneNameField(txtName);
            nameField.Enabled = !isDefault;
            contentHost.Controls.Add(nameField);

            lblNameNote = MakeLabel(LabelStyle.Cap, true, true);
            lblNameNote.Text = Loc.T("scene.form.name.note");
            contentHost.Controls.Add(lblNameNote);
            lblNameErr = MakeLabel(LabelStyle.Cap, false, true);
            lblNameErr.Ink = Theme.Warn;
            lblNameErr.Text = "";
            contentHost.Controls.Add(lblNameErr);

            // ---- card: auto triggers (first card: the defining "when" of a scene)
            cardTrig = MakeCard();
            contentHost.Controls.Add(cardTrig);

            lblTrigCap = MakeLabel(LabelStyle.SectionTitle, false, false);
            lblTrigCap.Text = Loc.T("scene.form.triggers");
            cardTrig.Controls.Add(lblTrigCap);
            lblTrigNote = MakeLabel(LabelStyle.Cap, true, true);
            lblTrigNote.Text = Loc.T("scene.form.triggers.note");
            cardTrig.Controls.Add(lblTrigNote);

            lblDefaultTrig = MakeLabel(LabelStyle.Sub, true, true);
            lblDefaultTrig.Text = Loc.T("scene.form.defaultNoTriggers");
            cardTrig.Controls.Add(lblDefaultTrig);
            lblTrigEmpty = MakeLabel(LabelStyle.Sub, true, true);
            lblTrigEmpty.Text = Loc.T("scene.form.triggers.empty");
            cardTrig.Controls.Add(lblTrigEmpty);
            lblCondLimit = MakeLabel(LabelStyle.Cap, true, false);
            lblCondLimit.Text = Loc.T("scene.form.cond.limit");
            cardTrig.Controls.Add(lblCondLimit);

            btnAddTime = MakeAddTypeButton("scene.form.cond.time", "time");
            cardTrig.Controls.Add(btnAddTime);

            lblCombineCap = MakeLabel(LabelStyle.BodyBold, false, false);
            lblCombineCap.Text = Loc.T("scene.form.combine.cap");
            cardTrig.Controls.Add(lblCombineCap);
            lblCombineHint = MakeLabel(LabelStyle.Cap, true, false);
            cardTrig.Controls.Add(lblCombineHint);
            segCombine = new SegmentedControl();
            segCombine.Items = new string[] {
                Loc.T("scene.form.combine.all"), Loc.T("scene.form.combine.any") };
            segCombine.SelectedIndexChanged += delegate
            {
                if (loading) return;
                combine = segCombine.SelectedIndex == 1 ? "any" : "all";
                UpdateCombineHint();
                ValidateLive(true);
            };
            cardTrig.Controls.Add(segCombine);
            RebuildConditionRows();

            // ---- card: wallpaper settings
            cardWall = MakeCard();
            contentHost.Controls.Add(cardWall);

            lblSnapCap = MakeLabel(LabelStyle.SectionTitle, false, false);
            lblSnapCap.Text = Loc.T("scene.form.snapshot");
            cardWall.Controls.Add(lblSnapCap);
            lblSnapNote = MakeLabel(LabelStyle.Cap, true, true);
            lblSnapNote.Text = Loc.T("scene.form.snapshot.note");
            cardWall.Controls.Add(lblSnapNote);
            btnFillCurrent = new FlatButton();
            btnFillCurrent.Kind = BtnKind.Secondary;
            btnFillCurrent.Text = Loc.T("scene.form.fillCurrent");
            btnFillCurrent.Click += delegate { FillFromCurrent(); };
            cardWall.Controls.Add(btnFillCurrent);

            lblSourcesCap = MakeLabel(LabelStyle.BodyBold, false, false);
            lblSourcesCap.Text = Loc.T("scene.form.sources");
            cardWall.Controls.Add(lblSourcesCap);
            lblSourceCount = MakeLabel(LabelStyle.Cap, true, false);
            lblSourceCount.Align = ContentAlignment.MiddleRight;
            cardWall.Controls.Add(lblSourceCount);
            lblSourceEmpty = MakeLabel(LabelStyle.Sub, true, true);
            lblSourceEmpty.Text = Loc.T("scene.form.noSources");
            cardWall.Controls.Add(lblSourceEmpty);
            RebuildSourceRows();

            lblStyleCap = MakeLabel(LabelStyle.Cap, true, false);
            lblIntervalCap = MakeLabel(LabelStyle.Cap, true, false);
            lblOrderCap = MakeLabel(LabelStyle.Cap, true, false);
            cardWall.Controls.Add(lblStyleCap);
            cardWall.Controls.Add(lblIntervalCap);
            cardWall.Controls.Add(lblOrderCap);

            cmbStyle = new KitDropdown();
            cmbStyle.Items = Loc.StyleNames();
            cmbStyle.SelectedIndexChanged += delegate { if (!loading) OnSnapshotEdited(); };
            cmbInterval = new KitDropdown();
            cmbInterval.Items = Loc.IntervalNames();
            cmbInterval.SelectedIndexChanged += delegate { if (!loading) OnSnapshotEdited(); };
            cmbOrder = new KitDropdown();
            cmbOrder.Items = MainForm.OrderNames();
            cmbOrder.SelectedIndexChanged += delegate { if (!loading) OnSnapshotEdited(); };
            cardWall.Controls.Add(cmbStyle);
            cardWall.Controls.Add(cmbInterval);
            cardWall.Controls.Add(cmbOrder);

            lblAspect = MakeLabel(LabelStyle.Body, false, false);
            lblAspect.Text = Loc.T("scene.form.aspect");
            swAspect = new ToggleSwitch();
            swAspect.AccessibleName = Loc.T("scene.form.aspect");
            swAspect.CheckedChanged += delegate { if (!loading) OnSnapshotEdited(); };
            cardWall.Controls.Add(lblAspect);
            cardWall.Controls.Add(swAspect);

            lblColorModeCap = MakeLabel(LabelStyle.Body, false, false);
            lblColorModeCap.Text = Loc.T("scene.form.colorMode");
            swColorMode = new ToggleSwitch();
            swColorMode.AccessibleName = Loc.T("scene.form.colorMode");
            swColorMode.CheckedChanged += delegate
            {
                if (loading) return;
                SyncColorEnabled();
                OnSnapshotEdited();
            };
            cardWall.Controls.Add(lblColorModeCap);
            cardWall.Controls.Add(swColorMode);
            for (int i = 0; i < 3; i++)
            {
                colorLabels[i] = MakeLabel(LabelStyle.Body, false, false);
                colorLabels[i].Text = Loc.T(colorTitleKeys[i]);
                colorSwitches[i] = new ToggleSwitch();
                colorSwitches[i].AccessibleName = Loc.T(colorTitleKeys[i]);
                colorSwitches[i].AccessibleDescription = Loc.T(colorNoteKeys[i]);
                colorSwitches[i].CheckedChanged += delegate { if (!loading) OnSnapshotEdited(); };
                cardWall.Controls.Add(colorLabels[i]);
                cardWall.Controls.Add(colorSwitches[i]);
            }

            // ---- card: displays
            cardDisp = MakeCard();
            contentHost.Controls.Add(cardDisp);

            lblDisplayCap = MakeLabel(LabelStyle.SectionTitle, false, false);
            lblDisplayCap.Text = Loc.T("scene.form.display");
            cardDisp.Controls.Add(lblDisplayCap);
            lblDisplayNote = MakeLabel(LabelStyle.Cap, true, true);
            lblDisplayNote.Text = Loc.T("scene.form.display.note");
            cardDisp.Controls.Add(lblDisplayNote);
            lblDispModeCap = MakeLabel(LabelStyle.Body, false, false);
            lblDispModeCap.Text = Loc.T("scene.form.display.mode");
            cardDisp.Controls.Add(lblDispModeCap);

            segDispMode = new SegmentedControl();
            segDispMode.Items = new string[] {
                Loc.T("disp.mode.shared"), Loc.T("disp.mode.independent") };
            segDispMode.SelectedIndexChanged += delegate { if (!loading) { SyncDisplayEnabled(); OnSnapshotEdited(); } };
            cardDisp.Controls.Add(segDispMode);

            lblDispUpdateCap = MakeLabel(LabelStyle.Body, false, false);
            lblDispUpdateCap.Text = Loc.T("scene.form.display.update");
            cardDisp.Controls.Add(lblDispUpdateCap);
            segDispUpdate = new SegmentedControl();
            segDispUpdate.Items = new string[] {
                Loc.T("disp.update.together"), Loc.T("disp.update.sequential") };
            segDispUpdate.SelectedIndexChanged += delegate { if (!loading) OnSnapshotEdited(); };
            cardDisp.Controls.Add(segDispUpdate);
            lblDisplayHint = MakeLabel(LabelStyle.Cap, true, true);
            cardDisp.Controls.Add(lblDisplayHint);

            BuildMonitorRows();
            lblDiscHint = MakeLabel(LabelStyle.Cap, true, true);
            cardDisp.Controls.Add(lblDiscHint);

            // ---- footer
            btnCancel = new FlatButton();
            btnCancel.Kind = BtnKind.Secondary;
            btnCancel.Text = Loc.T("scene.form.cancel");
            btnCancel.Click += delegate { DialogResult = System.Windows.Forms.DialogResult.Cancel; };
            Controls.Add(btnCancel);
            btnSave = new FlatButton();
            btnSave.Kind = BtnKind.Primary;
            btnSave.Text = Loc.T("scene.form.save");
            btnSave.Click += delegate { Save(); };
            Controls.Add(btnSave);

            SyncSnapshotControls();
        }

        private ScenePanel MakeCard()
        {
            ScenePanel p = new ScenePanel();
            p.Tone = ScenePanelTone.Card;
            p.RadiusDesign = Theme.RadBtnSm;
            p.DividerInset = CardPad;
            return p;
        }

        private FlatButton MakeAddTypeButton(string key, string type)
        {
            FlatButton b = new FlatButton();
            b.Kind = BtnKind.Secondary;
            b.Icon = IconKind.Plus;
            b.Text = Loc.T(key);
            b.AccessibleName = Loc.T("scene.form.addCondition") + " · " + b.Text;
            b.Click += delegate { AddCondition(type); };
            return b;
        }

        private void SetScrollDesign(int designY)
        {
            int next = Math.Max(0, Math.Min(MaxScrollY(), designY));
            wheelScrolling = false;
            wheelPos = wheelTarget = next;
            if (next == scrollY) return;
            scrollY = next;
            ApplyContentScroll();
        }

        public bool StepMotion(double now)
        {
            if (!wheelScrolling) return false;
            double dt = now - lastWheelTick;
            lastWheelTick = now;
            if (dt <= 0) dt = 0.016;
            else if (dt > 0.08) dt = 0.08;
            double diff = wheelTarget - wheelPos;
            if (Math.Abs(diff) < 0.35)
            {
                wheelPos = wheelTarget;
                wheelScrolling = false;
            }
            else
            {
                wheelPos += diff * (1.0 - Math.Exp(-26.0 * dt));
            }
            int next = (int)Math.Round(Math.Max(0, Math.Min(MaxScrollY(), wheelPos)));
            if (next != scrollY)
            {
                scrollY = next;
                ApplyContentScroll();
            }
            return wheelScrolling;
        }

        // The name box is sized to hold the longest allowed name (worst case:
        // MaxNameLength full-width glyphs) so typing at the limit never scrolls
        // inside the field while the box still shows empty space.
        private int nameFieldWDesign;
        private int NameFieldWidthDesign()
        {
            if (nameFieldWDesign > 0) return nameFieldWDesign;
            Font f = Theme.UiFont(Theme.FsBodySm, Theme.WeightRegular, 96);
            Size m = TextRenderer.MeasureText(new string('\u5BBD', SceneRules.MaxNameLength), f,
                new Size(10000, 0), TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            int w = Math.Max(280, m.Width + 12 * 2 + 16);
            if (w > ContentW) w = ContentW;
            nameFieldWDesign = w;
            return w;
        }

        private void RebuildSourceRows()
        {
            foreach (SceneSourceChip r in sourceRows)
            {
                if (cardWall != null) cardWall.Controls.Remove(r);
                try { r.Dispose(); } catch { }
            }
            sourceRows.Clear();
            sourceTokens.Clear();
            if (host != null && cardWall != null)
            {
                List<string> choices = host.SceneSourceChoices();
                foreach (string token in choices)
                {
                    string title = MainForm.SceneSourceLabel(token);
                    SceneSourceChip chip = new SceneSourceChip(title, token, Config.IsCloudBindingToken(token));
                    chip.Checked = SourceRowOn(token);
                    chip.AccessibleName = Loc.T("scene.form.sources") + " · " + title;
                    chip.Toggled += delegate { OnSnapshotEdited(); };
                    sourceRows.Add(chip);
                    sourceTokens.Add(token);
                    cardWall.Controls.Add(chip);
                }
            }
            if (laidOut) LayoutUi();
            else RelayoutContent();
        }

        private bool SnapshotHasToken(string token)
        {
            if (draft == null || draft.Sources == null) return false;
            foreach (SceneSourceState s in draft.Sources)
            {
                if (s == null || string.IsNullOrEmpty(s.Key)) continue;
                if (string.Equals(s.Key.Trim(), token, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static bool CloudCurrentEnabled(string token)
        {
            CloudSourceConfig cs = Config.FindCloudSource(Config.CloudBindingId(token));
            return cs != null && cs.Enabled;
        }

        private bool SourceRowOn(string token)
        {
            if (SnapshotHasToken(token)) return host != null && host.SnapshotSourceOn(draft, token);
            return Config.IsCloudBindingToken(token) ? CloudCurrentEnabled(token) : Config.IsSourceEnabled(token);
        }

        private void BuildMonitorRows()
        {
            foreach (Control c in monitorLabels) c.Dispose();
            foreach (KeyValuePair<string, FlatButton> kv in bindButtons) kv.Value.Dispose();
            foreach (KeyValuePair<string, KitLabel> kv in bindHints) kv.Value.Dispose();
            monitorLabels.Clear();
            bindButtons.Clear();
            bindHints.Clear();

            if (cardDisp == null) return;
            for (int i = 0; i < monitors.Count; i++)
            {
                MonitorInfo m = monitors[i];
                string id = m.Id;
                KitLabel lbl = MakeLabel(LabelStyle.Body, false, false);
                lbl.Text = host != null ? host.SceneMonitorLabel(m) : (m.Id ?? "");
                KitLabel hint = MakeLabel(LabelStyle.Cap, true, true);
                hint.Text = "";
                FlatButton bind = new FlatButton();
                bind.Kind = BtnKind.Secondary;
                bind.Compact = true;
                bind.AccessibleName = Loc.T("disp.bind.title") + " · " + lbl.Text;
                bind.Click += delegate { OpenBindForMonitor(id); };
                monitorLabels.Add(lbl);
                bindButtons[id] = bind;
                bindHints[id] = hint;
                cardDisp.Controls.Add(lbl);
                cardDisp.Controls.Add(bind);
                cardDisp.Controls.Add(hint);
            }
        }

        private DisplaySourceContext BuildBindContext(string monitorId, Action<List<string>> apply)
        {
            MonitorInfo m = host != null ? host.SceneFindMonitor(monitorId) : null;
            DisplaySourceContext ctx = new DisplaySourceContext();
            ctx.MonitorLabel = m != null ? host.SceneMonitorLabel(m) : monitorId;
            ctx.Bound = DraftBinding(monitorId);
            if (host != null)
            {
                foreach (string token in host.SceneSourceChoices())
                {
                    if (!host.SnapshotSourceOn(draft, token)) continue;
                    ctx.Options.Add(new DisplaySourceOption
                    {
                        Token = token,
                        Title = MainForm.SceneSourceLabel(token),
                        Description = ""
                    });
                }
            }
            ctx.Apply = apply != null ? apply : delegate (List<string> selected)
            {
                SetDraftBinding(monitorId, selected);
                SyncBindButtons();
                OnSnapshotEdited();
            };
            return ctx;
        }

        private void OpenBindForMonitor(string monitorId)
        {
            if (string.IsNullOrEmpty(monitorId)) return;
            DisplaySourceContext ctx = BuildBindContext(monitorId, null);
            using (DisplaySourceForm form = new DisplaySourceForm(ctx))
            {
                form.Owner = this;
                form.ShowDialog(this);
            }
            SyncBindButtons();
        }

        internal List<string> DraftBinding(string monitorId)
        {
            List<string> list = new List<string>();
            if (draft.DisplaySources == null) return list;
            foreach (SceneMonitorBinding b in draft.DisplaySources)
            {
                if (b == null) continue;
                if (string.Equals(b.MonitorId, monitorId, StringComparison.OrdinalIgnoreCase))
                {
                    list.AddRange(b.Sources);
                    break;
                }
            }
            return list;
        }

        private void SetDraftBinding(string monitorId, List<string> tokens)
        {
            if (draft.DisplaySources == null) draft.DisplaySources = new List<SceneMonitorBinding>();
            SceneMonitorBinding found = null;
            foreach (SceneMonitorBinding b in draft.DisplaySources)
            {
                if (b != null && string.Equals(b.MonitorId, monitorId, StringComparison.OrdinalIgnoreCase))
                {
                    found = b;
                    break;
                }
            }
            if (tokens == null || tokens.Count == 0)
            {
                if (found != null) draft.DisplaySources.Remove(found);
                return;
            }
            if (found == null)
            {
                found = new SceneMonitorBinding { MonitorId = monitorId };
                draft.DisplaySources.Add(found);
            }
            found.Sources = new List<string>(tokens);
        }

        // ---- snapshot draft sync ------------------------------------------

        private void SyncSnapshotControls()
        {
            loading = true;
            try
            {
                string[] styles = Loc.StyleNames();
                int si = Math.Min(Math.Max((int)draft.Style, 0), styles.Length - 1);
                cmbStyle.SelectedIndex = si;
                draft.IntervalMinutes = SceneRules.NearestPresetInterval(draft.IntervalMinutes);
                cmbInterval.SelectedIndex = Math.Max(0, SceneRules.IntervalIndex(draft.IntervalMinutes));
                cmbOrder.SelectedIndex = Math.Max(0, Math.Min(2, draft.RotateOrder));
                swAspect.Checked = draft.AspectAware;
                swColorMode.Checked = draft.ColorMode;
                colorSwitches[0].Checked = draft.ColorSlide;
                colorSwitches[1].Checked = draft.ColorRhythm;
                colorSwitches[2].Checked = draft.ColorDim;
                segDispMode.SelectedIndex = draft.DisplayMode == DisplayPolicy.Independent ? 1 : 0;
                segDispUpdate.SelectedIndex = draft.DisplayUpdate == DisplayPolicy.Sequential ? 1 : 0;
                for (int i = 0; i < sourceRows.Count && i < sourceTokens.Count; i++)
                    sourceRows[i].Checked = SourceRowOn(sourceTokens[i]);
            }
            finally { loading = false; }
            SyncColorEnabled();
            SyncDisplayEnabled();
            SyncBindButtons();
            LayoutUi();
        }

        private void SyncColorEnabled()
        {
            bool on = swColorMode.Checked;
            for (int i = 0; i < 3; i++)
            {
                if (colorSwitches[i] != null) colorSwitches[i].Enabled = on;
                if (colorLabels[i] != null) colorLabels[i].Enabled = on;
            }
        }

        private void SyncDisplayEnabled()
        {
            if (segDispMode == null) return;
            bool span = cmbStyle.SelectedIndex == (int)WallpaperStyle.Span;
            bool single = monitors.Count < 2;
            bool independent = !span && segDispMode.SelectedIndex == 1;
            segDispMode.Enabled = !span;
            if (lblDispModeCap != null) lblDispModeCap.Enabled = !span;
            if (span)
            {
                loading = true;
                try
                {
                    segDispMode.SelectedIndex = 0;
                    segDispUpdate.SelectedIndex = 0;
                }
                finally { loading = false; }
                independent = false;
            }
            segDispUpdate.Enabled = independent;
            if (lblDispUpdateCap != null) lblDispUpdateCap.Enabled = independent;
            if (!independent)
            {
                loading = true;
                try { segDispUpdate.SelectedIndex = 0; }
                finally { loading = false; }
            }
            displayIndependent = independent;
            string hint;
            if (span) hint = Loc.T("scene.form.display.span");
            else if (single) hint = Loc.T("scene.form.display.single");
            else if (!independent) hint = Loc.T("scene.form.display.locked");
            else hint = Loc.T("scene.form.display.indepHint");
            lblDisplayHint.Text = hint;

            int connected = 0;
            if (draft != null && draft.DisplaySources != null)
            {
                foreach (SceneMonitorBinding b in draft.DisplaySources)
                {
                    if (b == null || string.IsNullOrEmpty(b.MonitorId)) continue;
                    bool connectedNow = host != null && host.SceneFindMonitor(b.MonitorId) != null;
                    if (!connectedNow && b.Sources != null && b.Sources.Count > 0) connected++;
                }
            }
            lblDiscHint.Text = connected > 0 ? Loc.F("scene.form.display.disconnected", connected) : "";
            SyncBindButtons();
            LayoutUi();
        }

        private void SyncBindButtons()
        {
            if (bindButtons == null) return;
            foreach (KeyValuePair<string, FlatButton> kv in bindButtons)
            {
                string id = kv.Key;
                FlatButton b = kv.Value;
                List<string> bound = DraftBinding(id);
                int n = 0;
                int disabled = 0;
                foreach (string tok in bound)
                {
                    bool exists = host != null && host.SnapshotSourceExists(tok);
                    if (!exists) { disabled++; continue; }
                    if (host != null && host.SnapshotSourceOn(draft, tok)) n++;
                    else disabled++;
                }
                b.Text = n == 0 ? Loc.T("scene.form.display.bindAll") : Loc.F("scene.form.display.boundN", n);
                b.Enabled = displayIndependent;
                b.Invalidate();
                KitLabel hint;
                if (bindHints.TryGetValue(id, out hint) && hint != null)
                    hint.Text = bound.Count > 0 && disabled > 0
                        ? Loc.F("scene.form.display.bindDisabled", disabled) : "";
            }
            if (laidOut) LayoutUi();
        }

        private void FillFromCurrent()
        {
            if (host == null) return;
            draft = SceneRules.CaptureSnapshot();
            loading = true;
            try { RebuildSourceRows(); }
            finally { loading = false; }
            SyncSnapshotControls();
            OnSnapshotEdited();
        }

        private void OnSnapshotEdited()
        {
            CollectSnapshotFields();
            SyncDisplayEnabled();
            ValidateLive(true);
        }

        private void CollectSnapshotFields()
        {
            if (draft == null) draft = new SceneSnapshot();
            draft.Style = (WallpaperStyle)Math.Max(0, Math.Min(5, cmbStyle.SelectedIndex));
            int idx = cmbInterval.SelectedIndex;
            int[] presets = SceneRules.IntervalPresets;
            draft.IntervalMinutes = idx >= 0 && idx < presets.Length
                ? presets[idx] : SceneRules.NearestPresetInterval(draft.IntervalMinutes);
            draft.RotateOrder = Math.Max(0, Math.Min(2, cmbOrder.SelectedIndex));
            draft.AspectAware = swAspect.Checked;
            draft.ColorMode = swColorMode.Checked;
            draft.ColorSlide = colorSwitches[0].Checked;
            draft.ColorRhythm = colorSwitches[1].Checked;
            draft.ColorDim = colorSwitches[2].Checked;
            draft.DisplayMode = segDispMode.SelectedIndex == 1 ? DisplayPolicy.Independent : DisplayPolicy.Shared;
            draft.DisplayUpdate = segDispUpdate.SelectedIndex == 1 ? DisplayPolicy.Sequential : DisplayPolicy.Together;
            List<SceneSourceState> srcs = new List<SceneSourceState>();
            for (int i = 0; i < sourceRows.Count && i < sourceTokens.Count; i++)
            {
                srcs.Add(new SceneSourceState { Key = sourceTokens[i], On = sourceRows[i].Checked });
            }
            draft.Sources = srcs;
            SceneRules.NormalizeSnapshot(draft);
            if (draft.Style == WallpaperStyle.Span)
            {
                draft.DisplayMode = DisplayPolicy.Shared;
                draft.DisplayUpdate = DisplayPolicy.Together;
            }
        }

        // ---- condition editor ---------------------------------------------

        private void RebuildConditionRows()
        {
            foreach (CondRow row in condRows)
            {
                if (cardTrig != null && row.Plate != null) cardTrig.Controls.Remove(row.Plate);
                if (row.Plate != null) { try { row.Plate.Dispose(); } catch { } }
                else
                {
                    foreach (Control c in row.All) { try { c.Dispose(); } catch { } }
                }
            }
            condRows.Clear();
            for (int i = 0; i < conditions.Count; i++)
            {
                CondRow row = BuildConditionRow(conditions[i], i);
                condRows.Add(row);
                if (cardTrig != null) cardTrig.Controls.Add(row.Plate);
            }
            if (laidOut) LayoutUi();
            else RelayoutContent();
        }

        private void UpdateCombineHint()
        {
            lblCombineHint.Text = Loc.T(combine == "any" ? "scene.form.combine.anyHint" : "scene.form.combine.allHint");
        }

        private FlatButton MakeRemoveButton(CondRow row)
        {
            FlatButton b = new FlatButton();
            b.Kind = BtnKind.DangerGhost;
            b.Icon = IconKind.Trash;
            b.Compact = true;
            b.AccessibleName = Loc.T("scene.form.cond.remove");
            b.Click += delegate
            {
                conditions.Remove(row.Model);
                if (conditions.Count < 2) combine = "all";
                RebuildConditionRows();
                ValidateLive(true);
            };
            return b;
        }

        private CondRow BuildConditionRow(SceneCondition model, int index)
        {
            CondRow row = new CondRow { Model = model };
            ScenePanel plate = new ScenePanel();
            plate.Tone = ScenePanelTone.Well;
            plate.RadiusDesign = Theme.RadBtnSm;
            plate.DividerInset = 0;
            row.Plate = plate;

            row.TitleLbl = MakeLabel(LabelStyle.BodyBold, false, false);
            row.TitleLbl.Text = Loc.T("scene.form.cond.time");
            plate.Controls.Add(row.TitleLbl);

            {
                row.Days = new SceneChipButton[7];
                for (int d = 0; d < 7; d++)
                {
                    SceneChipButton chip = new SceneChipButton();
                    chip.Text = SceneRules.DayShort(SceneRules.DayKeys[d]);
                    chip.Checked = HasDay(model, SceneRules.DayKeys[d]);
                    string key = SceneRules.DayKeys[d];
                    chip.AccessibleName = chip.Text;
                    chip.CheckedChanged += delegate
                    {
                        if (loading) return;
                        ApplyDayToggle(model, key, chip.Checked);
                        ValidateLive(true);
                    };
                    row.Days[d] = chip;
                    row.All.Add(chip);
                    plate.Controls.Add(chip);
                }

                row.LblStart = MakeLabel(LabelStyle.Cap, true, false);
                row.LblStart.Text = Loc.T("scene.form.time.start");
                row.LblEnd = MakeLabel(LabelStyle.Cap, true, false);
                row.LblEnd.Text = Loc.T("scene.form.time.end");
                row.Start = new SceneTimePicker();
                row.Start.Value = model.Start;
                row.Start.AccessibleName = Loc.T("scene.form.time.start");
                row.Start.ValueChanged += delegate { model.Start = row.Start.Value; UpdateNextDayHint(row); ValidateLive(true); };
                row.End = new SceneTimePicker();
                row.End.Value = model.End;
                row.End.AccessibleName = Loc.T("scene.form.time.end");
                row.End.ValueChanged += delegate { model.End = row.End.Value; UpdateNextDayHint(row); ValidateLive(true); };
                row.NextDay = MakeLabel(LabelStyle.Cap, false, false);
                row.NextDay.Ink = Theme.AccentText;
                plate.Controls.Add(row.LblStart);
                plate.Controls.Add(row.LblEnd);
                plate.Controls.Add(row.Start);
                plate.Controls.Add(row.End);
                plate.Controls.Add(row.NextDay);
                row.All.Add(row.Start.HourBox);
                row.All.Add(row.Start.MinuteBox);
                row.All.Add(row.End.HourBox);
                row.All.Add(row.End.MinuteBox);

                row.Quick = new FlatButton[3];
                string[] quickKeys = { "scene.day.every", "scene.day.weekdays", "scene.day.weekend" };
                for (int q = 0; q < 3; q++)
                {
                    FlatButton b = new FlatButton();
                    b.Kind = BtnKind.Ghost;
                    b.Compact = true;
                    b.Text = Loc.T(quickKeys[q]);
                    int qi = q;
                    b.Click += delegate
                    {
                        List<string> days = new List<string>();
                        if (qi == 0) days.AddRange(SceneRules.DayKeys);
                        else if (qi == 1) { for (int d = 0; d < 5; d++) days.Add(SceneRules.DayKeys[d]); }
                        else { days.Add("sat"); days.Add("sun"); }
                        model.Days = days;
                        SyncDayChips(row, model);
                        ValidateLive(true);
                    };
                    row.Quick[q] = b;
                    row.All.Add(b);
                    plate.Controls.Add(b);
                }
                UpdateNextDayHint(row);
            }
            row.Remove = MakeRemoveButton(row);
            plate.Controls.Add(row.Remove);
            row.All.Add(row.Remove);
            return row;
        }

        private static bool HasDay(SceneCondition model, string key)
        {
            if (model == null || model.Days == null) return false;
            foreach (string d in model.Days)
                if (string.Equals(d, key, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private void SyncDayChips(CondRow row, SceneCondition model)
        {
            for (int d = 0; d < 7; d++)
            {
                string key = SceneRules.DayKeys[d];
                bool on = model.Days != null && model.Days.Contains(key);
                bool prev = loading;
                loading = true;
                try { row.Days[d].Checked = on; }
                finally { loading = prev; }
            }
        }

        private static void ApplyDayToggle(SceneCondition model, string dayKey, bool on)
        {
            if (model.Days == null) model.Days = new List<string>();
            for (int i = model.Days.Count - 1; i >= 0; i--)
            {
                if (string.Equals(model.Days[i], dayKey, StringComparison.OrdinalIgnoreCase))
                    model.Days.RemoveAt(i);
            }
            if (on) model.Days.Add(dayKey);
            model.Days.Sort(delegate (string a, string b) { return SceneRules.DayIndex(a).CompareTo(SceneRules.DayIndex(b)); });
        }

        private void UpdateNextDayHint(CondRow row)
        {
            int s = 0, e = 0;
            bool ok = SceneRules.TryParseHm(row.Model.Start, out s) && SceneRules.TryParseHm(row.Model.End, out e);
            row.NextDay.Text = ok && s > e ? Loc.T("scene.form.time.nextDay") : "";
        }

        private bool HasConditionType(string type)
        {
            foreach (SceneCondition c in conditions)
            {
                if (c != null && string.Equals(c.Type, type, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private void AddCondition(string type)
        {
            if (isDefault || conditions.Count >= SceneRules.MaxConditions) return;
            if (type != "time") return;
            if (HasConditionType("time")) return;
            SceneCondition c = new SceneCondition { Type = "time" };
            c.Days = new List<string> { "mon", "tue", "wed", "thu", "fri" };
            c.Start = "09:00";
            c.End = "18:00";
            conditions.Add(c);
            RebuildConditionRows();
            ValidateLive(true);
            RelayoutContent();
            if (condRows.Count > 0)
            {
                Control target = FirstFocusableInRow(condRows[condRows.Count - 1]);
                if (target != null)
                {
                    EnsureVisibleInViewport(target);
                    RelayoutContent();
                    if (target.CanFocus) target.Focus();
                }
            }
        }

        // ---- validation ---------------------------------------------------

        private SceneDef BuildCandidate()
        {
            CollectSnapshotFields();
            SceneDef cand = new SceneDef
            {
                Id = isNew ? "" : (editId ?? ""),
                Name = isDefault ? Loc.T("scene.default.name") : (txtName.Text ?? "").Trim(),
                Snapshot = draft.Clone(),
                Triggers = new SceneTriggers { Combine = combine }
            };
            if (!isDefault)
            {
                foreach (SceneCondition c in conditions) cand.Triggers.Conditions.Add(c.Clone());
            }
            return cand;
        }

        private void ValidateLive(bool showErrors)
        {
            if (host == null) return;
            SceneDef cand = BuildCandidate();
            string self = isNew ? null : editId;
            SceneValidationResult r = SceneRules.Validate(cand, host.SceneDoc, self);
            if (lblNameErr != null)
                lblNameErr.Text = (showErrors || nameTouched) && r.NameError && r.Errors.Count > 0 ? r.Errors[0] : "";
            if (lblNameCount != null)
                lblNameCount.Text = Loc.F("scene.form.name.count",
                    txtName == null ? 0 : (txtName.Text ?? "").Length, SceneRules.MaxNameLength);
            if (!showErrors) { LayoutUi(); return; }
            int start = r.NameError && r.Errors.Count > 0 ? 1 : 0;
            List<string> msgs = new List<string>();
            for (int i = start; i < r.Errors.Count && msgs.Count < 3; i++) msgs.Add(r.Errors[i]);
            if (r.Errors.Count - start > 3) msgs.Add(Loc.F("scene.form.errMore", r.Errors.Count - start - 3));
            lblErr.Text = string.Join("\n", msgs.ToArray());
            lblErr.Invalidate();
            LayoutUi();
        }

        private bool Save()
        {
            SceneDef cand = BuildCandidate();
            if (conditions.Count > SceneRules.MaxConditions) return false;
            SceneValidationResult r;
            if (isNew)
            {
                string newId;
                if (!host.TryCreateScene(cand, out r, out newId))
                {
                    ShowSaveErrors(r);
                    return false;
                }
                ResultId = newId;
            }
            else if (isDefault)
            {
                if (!host.TryUpdateDefaultScene(cand.Snapshot, out r))
                {
                    ShowSaveErrors(r);
                    return false;
                }
                ResultId = SceneDoc.DefaultId;
            }
            else
            {
                if (!host.TryUpdateScene(editId, cand, out r))
                {
                    ShowSaveErrors(r);
                    return false;
                }
                ResultId = editId;
            }
            Submitted = true;
            ResultName = cand.Name;
            DialogResult = System.Windows.Forms.DialogResult.OK;
            return true;
        }

        private void ShowSaveErrors(SceneValidationResult r)
        {
            List<string> msgs = new List<string>();
            if (r != null && r.Errors != null)
            {
                foreach (string e in r.Errors)
                {
                    if (msgs.Count >= 3)
                    {
                        msgs.Add(Loc.F("scene.form.errMore", r.Errors.Count - 3));
                        break;
                    }
                    msgs.Add(e);
                }
            }
            nameTouched = true;
            if (r != null && r.NameError && r.Errors.Count > 0)
            {
                lblNameErr.Text = r.Errors[0];
                List<string> rest = new List<string>();
                foreach (string m in msgs) if (m != r.Errors[0]) rest.Add(m);
                lblErr.Text = string.Join("\n", rest.ToArray());
            }
            else lblErr.Text = string.Join("\n", msgs.ToArray());
            lblErr.Invalidate();

            LayoutUi();
            Control focusTarget = null;
            bool nameTarget = r != null && r.NameError;
            CondRow errorRow = null;
            if (!nameTarget && r != null && r.FirstErrorCondition >= 0 && r.FirstErrorCondition < condRows.Count)
                errorRow = condRows[r.FirstErrorCondition];
            if (nameTarget)
            {
                scrollY = 0;
                if (txtName != null && txtName.CanFocus) focusTarget = txtName;
            }
            else if (errorRow != null)
            {
                ScrollRangeIntoView(errorRow.TopY - 8, Math.Max(40, errorRow.BottomY - errorRow.TopY + 16));
                focusTarget = FirstFocusableInRow(errorRow);
            }
            else if (r != null && r.SourceError)
            {
                ScrollRangeIntoView(wallCardTopContent, 120);
            }
            RelayoutContent();
            if (focusTarget != null && focusTarget.CanFocus) focusTarget.Focus();
        }

        private static Control FirstFocusableInRow(CondRow row)
        {
            if (row == null) return null;
            if (row.Days != null && row.Days.Length > 0) return row.Days[0];
            if (row.Start != null && row.Start.HourBox != null) return row.Start.HourBox;
            return row.Remove;
        }

        // ---- scrolling / layout -------------------------------------------

        private int ViewHDesign()
        {
            if (contentHost != null && contentHost.Height > 0)
            {
                int dpi = DeviceDpi > 0 ? DeviceDpi : 96;
                return Math.Max(1, contentHost.Height * 96 / dpi);
            }
            return DesignH - HeaderH - FooterH;
        }

        private int MaxScrollY()
        {
            if (contentHost == null) return 0;
            int dpi = DeviceDpi > 0 ? DeviceDpi : 96;
            int over = Gfx.S(this, contentH) - contentHost.Height;
            if (over <= 0) return 0;
            return (int)Math.Ceiling(over * 96.0 / dpi);
        }

        private void ScrollRangeIntoView(int top, int height)
        {
            int view = ViewHDesign();
            if (top < scrollY || height >= view) scrollY = top;
            else if (top + height > scrollY + view) scrollY = top + height - view;
            if (scrollY < 0) scrollY = 0;
            if (scrollY > MaxScrollY()) scrollY = MaxScrollY();
        }

        private void EnsureVisibleInViewport(Control c)
        {
            if (c == null || contentHost == null) return;
            int top = 0;
            Control p = c;
            while (p != null && !object.ReferenceEquals(p, contentHost))
            {
                top += p.Top;
                p = p.Parent;
            }
            if (p == null) return;
            int pad = Gfx.S(this, 8);
            int view = contentHost.Height;
            int bottom = top + c.Height;
            int deltaPx = 0;
            if (top - pad < 0) deltaPx = top - pad;
            else if (bottom + pad > view) deltaPx = bottom + pad - view;
            if (deltaPx == 0) return;
            int dpi = DeviceDpi > 0 ? DeviceDpi : 96;
            int deltaDesign = (int)Math.Ceiling(deltaPx * 96.0 / dpi);
            SetScrollDesign(scrollY + deltaDesign);
        }

        private void PlaceTop(Control c, int xDesign, int yDesignContent, int wDesign, int hDesign)
        {
            topLayout[c] = new Rectangle(PadX + xDesign, yDesignContent, wDesign, hDesign);
            ApplyTopBounds(c);
        }

        private void ApplyTopBounds(Control c)
        {
            Rectangle r;
            if (!topLayout.TryGetValue(c, out r)) return;
            int x = Gfx.S(this, r.X);
            int y = Gfx.S(this, r.Y) - Gfx.S(this, scrollY);
            int w = Gfx.S(this, r.Width);
            int h = Gfx.S(this, r.Height);
            if (c.Left != x || c.Top != y || c.Width != w || c.Height != h)
                c.SetBounds(x, y, w, h);
        }

        private void ApplyContentScroll()
        {
            if (!laidOut || contentHost == null) return;
            if (!topLayoutValid) { RelayoutContent(); return; }
            foreach (KeyValuePair<Control, Rectangle> kv in topLayout)
            {
                if (object.ReferenceEquals(kv.Key.Parent, contentHost)) ApplyTopBounds(kv.Key);
            }
            contentHost.Invalidate();
        }

        private static void PutInCard(Control c, int lx, int ly, int w, int h)
        {
            c.SetBounds(Gfx.S(c.Parent, CardPad + lx), Gfx.S(c.Parent, ly), Gfx.S(c.Parent, w), Gfx.S(c.Parent, h));
        }

        private static void PutInPlate(Control c, int lx, int ly, int w, int h)
        {
            c.SetBounds(Gfx.S(c.Parent, PlatePad + lx), Gfx.S(c.Parent, ly), Gfx.S(c.Parent, w), Gfx.S(c.Parent, h));
        }

        // Fluent settings row: label left, 40x20 switch vertically centred on
        // the right, hairline separators drawn by the caller.
        private static void PutSwitchRow(Control label, Control sw, int rowTop, int rowH, int labelIndent)
        {
            PutInCard(label, labelIndent, rowTop, InW - labelIndent - 64, rowH);
            PutInCard(sw, InW - Theme.SwitchW, rowTop + (rowH - Theme.SwitchH) / 2, Theme.SwitchW, Theme.SwitchH);
        }

        private void LayoutConditionPlate(CondRow row, int PW)
        {
            row.TitleLbl.Text = Loc.T("scene.form.cond.time");
            PutInPlate(row.TitleLbl, 0, 16, PW - 48, 26);
            PutInPlate(row.Remove, PW - 36, 14, 32, 32);
            int py = 16 + 26 + 12;

            {
                int chipGap = 8;
                int cw = (PW - 6 * chipGap) / 7;
                for (int d = 0; d < 7; d++)
                {
                    int w = d == 6 ? PW - 6 * (cw + chipGap) : cw;
                    PutInPlate(row.Days[d], d * (cw + chipGap), py, w, 32);
                }
                py += 32 + 12;

                Font capF = FontAt96(Theme.FsCap, false);
                Font subF = FontAt96(Theme.FsSub, false);
                int[] qw = new int[3];
                int qTotal = 0;
                for (int q = 0; q < 3; q++)
                {
                    qw[q] = Math.Max(56, MeasureDesign(row.Quick[q].Text, subF) + 24);
                    qTotal += qw[q] + (q > 0 ? 4 : 0);
                }
                string startT = Loc.T("scene.form.time.start");
                string endT = Loc.T("scene.form.time.end");
                row.LblStart.Text = startT;
                row.LblEnd.Text = endT;
                int slw = Math.Max(24, MeasureDesign(startT, capF) + 6);
                int elw = Math.Max(24, MeasureDesign(endT, capF) + 6);
                int pickerW = 110;
                int timeGroupW = slw + 8 + pickerW + 20 + elw + 8 + pickerW;
                int nextW = string.IsNullOrEmpty(row.NextDay.Text) ? 0 : MeasureDesign(row.NextDay.Text, capF) + 16;

                if (qTotal + 16 + timeGroupW + 8 + nextW <= PW)
                {
                    int qx = 0;
                    for (int q = 0; q < 3; q++)
                    {
                        PutInPlate(row.Quick[q], qx, py, qw[q], 32);
                        qx += qw[q] + 4;
                    }
                    int tx = PW - timeGroupW;
                    PutInPlate(row.LblStart, tx, py, slw, 32);
                    PutInPlate(row.Start, tx + slw + 8, py, pickerW, 32);
                    int exL = tx + slw + 8 + pickerW + 20;
                    PutInPlate(row.LblEnd, exL, py, elw, 32);
                    PutInPlate(row.End, exL + elw + 8, py, pickerW, 32);
                    int nx = qx + 8;
                    int nw = Math.Max(0, tx - nx - 8);
                    if (nw > 20) PutInPlate(row.NextDay, nx, py, nw, 32);
                    else PutInPlate(row.NextDay, tx, py - 24, Math.Max(20, timeGroupW), 22);
                    py += 32;
                }
                else
                {
                    PutInPlate(row.LblStart, 0, py, slw, 32);
                    PutInPlate(row.Start, slw + 8, py, pickerW, 32);
                    int exL = slw + 8 + pickerW + 20;
                    PutInPlate(row.LblEnd, exL, py, elw, 32);
                    PutInPlate(row.End, exL + elw + 8, py, pickerW, 32);
                    int nx = timeGroupW + 12;
                    PutInPlate(row.NextDay, nx, py, Math.Max(0, PW - nx), 32);
                    py += 32 + 10;
                    int qx = 0;
                    for (int q = 0; q < 3; q++)
                    {
                        PutInPlate(row.Quick[q], qx, py, qw[q], 30);
                        qx += qw[q] + 4;
                    }
                    py += 30;
                }
                row.Height = py + 16;
            }
            row.Plate.SetBounds(row.Plate.Left, row.Plate.Top, Gfx.S(this, InW), Gfx.S(this, row.Height));
        }

        private void AddDiv(ScenePanel card, int localY)
        {
            Rule r;
            if (divPoolUsed < divPool.Count) r = divPool[divPoolUsed];
            else { r = new Rule(); divPool.Add(r); }
            divPoolUsed++;
            if (!object.ReferenceEquals(r.Parent, card))
            {
                if (r.Parent != null) r.Parent.Controls.Remove(r);
                card.Controls.Add(r);
            }
            r.Visible = true;
            r.SetBounds(Gfx.S(this, CardPad), Gfx.S(this, localY), Gfx.S(this, InW), Gfx.S(this, 1));
            r.BringToFront();
        }

        private void RelayoutContent()
        {
            if (!laidOut || contentHost == null) return;
            topLayoutValid = false;
            int contentTopStart = scrollY;

            // ---- name block (direct children of contentHost)
            int y = 24;
            lblNameCap.Text = Loc.T("scene.form.name");
            PlaceTop(lblNameCap, 0, y, 280, 20);
            lblNameCount.Visible = !isDefault;
            lblNameCount.Text = Loc.F("scene.form.name.count",
                txtName == null ? 0 : (txtName.Text ?? "").Length, SceneRules.MaxNameLength);
            int nameW = NameFieldWidthDesign();
            PlaceTop(lblNameCount, nameW - 120, y, 120, 20);
            y += 26;
            nameField.HasError = !string.IsNullOrEmpty(lblNameErr.Text);
            nameField.Invalidate();
            PlaceTop(nameField, 0, y, nameW, 40);
            y += 40 + 8;
            if (!string.IsNullOrEmpty(lblNameErr.Text))
            {
                lblNameNote.Visible = false;
                lblNameErr.Visible = true;
                int eh = WrappedH(lblNameErr.Text, ContentW, Theme.FsCap, false);
                PlaceTop(lblNameErr, 0, y, ContentW, eh);
                y += eh;
            }
            else if (isDefault)
            {
                lblNameErr.Visible = false;
                lblNameNote.Visible = false;
            }
            else
            {
                lblNameErr.Visible = false;
                lblNameNote.Visible = true;
                lblNameNote.Text = Loc.T("scene.form.name.note");
                int nh = WrappedH(lblNameNote.Text, ContentW, Theme.FsCap, false);
                PlaceTop(lblNameNote, 0, y, ContentW, nh);
                y += nh;
            }
            y += 20;

            // ---- card 1: auto triggers
            int trigCardY = y;
            divPoolUsed = 0;
            lblTrigCap.Text = Loc.T("scene.form.triggers");
            PutInCard(lblTrigCap, 0, 20, InW, 26);
            lblTrigNote.Text = Loc.T("scene.form.triggers.note");
            int tnh = WrappedH(lblTrigNote.Text, InW, Theme.FsCap, false);
            PutInCard(lblTrigNote, 0, 50, InW, tnh);
            int cy = 50 + tnh + 16;

            bool hasTime = HasConditionType("time");
            btnAddTime.Visible = !isDefault;
            lblCondLimit.Visible = false;
            lblDefaultTrig.Visible = isDefault;
            lblTrigEmpty.Visible = false;
            lblCombineCap.Visible = false;
            lblCombineHint.Visible = false;
            segCombine.Visible = false;

            if (isDefault)
            {
                lblDefaultTrig.Text = Loc.T("scene.form.defaultNoTriggers");
                int hh = WrappedH(lblDefaultTrig.Text, InW, Theme.FsSub, false);
                PutInCard(lblDefaultTrig, 0, cy, InW, hh);
                cy += hh;
            }
            else
            {
                btnAddTime.Text = Loc.T("scene.form.cond.time");
                btnAddTime.AccessibleName = Loc.T("scene.form.addCondition") + " · " + btnAddTime.Text;
                btnAddTime.Enabled = !hasTime;
                PutInCard(btnAddTime, 0, cy, InW, CtlH);
                cy += CtlH;
                if (hasTime)
                {
                    lblCondLimit.Visible = true;
                    lblCondLimit.Text = Loc.T("scene.form.cond.oneTime");
                    PutInCard(lblCondLimit, 0, cy + 8, InW, 18);
                    cy += 8 + 18;
                }

                if (conditions.Count == 0)
                {
                    lblTrigEmpty.Visible = true;
                    lblTrigEmpty.Text = Loc.T("scene.form.triggers.empty");
                    cy += 12;
                    int hh = WrappedH(lblTrigEmpty.Text, InW, Theme.FsSub, false);
                    PutInCard(lblTrigEmpty, 0, cy, InW, hh);
                    cy += hh;
                }

                bool showCombine = conditions.Count >= 2;
                if (showCombine)
                {
                    loading = true;
                    try
                    {
                        segCombine.Items = new string[] {
                            Loc.T("scene.form.combine.all"), Loc.T("scene.form.combine.any") };
                        segCombine.SelectedIndex = combine == "any" ? 1 : 0;
                    }
                    finally { loading = false; }
                    UpdateCombineHint();
                    cy += 20;
                    AddDiv(cardTrig, cy);
                    cy += 20;
                    lblCombineCap.Visible = true;
                    lblCombineHint.Visible = true;
                    segCombine.Visible = true;
                    lblCombineCap.Text = Loc.T("scene.form.combine.cap");
                    Font subF = FontAt96(Theme.FsSub, true);
                    int capW = Math.Min(200, MeasureDesign(lblCombineCap.Text, subF) + 16);
                    PutInCard(lblCombineCap, 0, cy, capW, 22);
                    PutInCard(lblCombineHint, capW + 12, cy, InW - capW - 12, 22);
                    cy += 28;
                    PutInCard(segCombine, 0, cy, SegW, CtlH);
                    cy += CtlH;
                }

                for (int i = 0; i < condRows.Count; i++)
                {
                    CondRow row = condRows[i];
                    LayoutConditionPlate(row, InW - PlatePad * 2);
                    cy += (i == 0 && !showCombine) ? 16 : 12;
                    row.Plate.SetBounds(Gfx.S(this, CardPad), Gfx.S(this, cy), Gfx.S(this, InW), Gfx.S(this, row.Height));
                    row.TopY = trigCardY + cy;
                    row.BottomY = row.TopY + row.Height;
                    cy += row.Height;
                }
            }
            cy += 24;
            int cardTrigH = cy;
            PlaceTop(cardTrig, 0, trigCardY, ContentW, cardTrigH);
            y = trigCardY + cardTrigH + 16;

            // ---- card 2: wallpaper settings
            int wallCardY = y;
            wallCardTopContent = wallCardY;

            lblSnapCap.Text = Loc.T("scene.form.snapshot");
            lblSnapNote.Text = Loc.T("scene.form.snapshot.note");
            btnFillCurrent.Text = Loc.T("scene.form.fillCurrent");
            Font subF2 = FontAt96(Theme.FsSub, false);
            int fillW = Math.Min(InW / 2, Math.Max(140, MeasureDesign(btnFillCurrent.Text, subF2) + 44));
            int snapNoteW = Math.Max(120, InW - fillW - 12);
            PutInCard(lblSnapCap, 0, 20, InW - fillW - 12, 26);
            PutInCard(btnFillCurrent, InW - fillW, 16, fillW, CtlH);
            int snh = WrappedH(lblSnapNote.Text, snapNoteW, Theme.FsCap, false);
            PutInCard(lblSnapNote, 0, 50, snapNoteW, snh);
            cy = 50 + snh + 16;

            lblSourcesCap.Text = Loc.T("scene.form.sources");
            PutInCard(lblSourcesCap, 0, cy, InW - 180, 20);
            int onCount = 0;
            foreach (SceneSourceChip chip in sourceRows) if (chip.Checked) onCount++;
            lblSourceCount.Visible = sourceRows.Count > 0;
            lblSourceCount.Text = Loc.F("scene.form.sources.count", onCount, sourceRows.Count);
            PutInCard(lblSourceCount, InW - 180, cy, 180, 20);
            cy += 28;

            if (sourceRows.Count == 0)
            {
                lblSourceEmpty.Visible = true;
                lblSourceEmpty.Text = Loc.T("scene.form.noSources");
                int hh = WrappedH(lblSourceEmpty.Text, InW, Theme.FsSub, false);
                PutInCard(lblSourceEmpty, 0, cy, InW, hh);
                cy += hh;
            }
            else
            {
                lblSourceEmpty.Visible = false;
                int cx = 0;
                const int chipH = 34;
                const int chipGap = 8;
                for (int i = 0; i < sourceRows.Count; i++)
                {
                    SceneSourceChip chip = sourceRows[i];
                    chip.Visible = true;
                    int cw = Math.Min(InW, SceneSourceChip.MeasureDesignWidth(chip.Text));
                    if (cx > 0 && cx + cw > InW) { cx = 0; cy += chipH + chipGap; }
                    chip.SetBounds(Gfx.S(this, CardPad + cx), Gfx.S(this, cy), Gfx.S(this, cw), Gfx.S(this, chipH));
                    cx += cw + chipGap;
                }
                cy += chipH;
            }

            cy += 20;
            AddDiv(cardWall, cy);
            cy += 20;

            int colGap = 16;
            int colW = (InW - colGap * 2) / 3;
            lblStyleCap.Text = Loc.T("scene.form.style");
            lblIntervalCap.Text = Loc.T("scene.form.interval");
            lblOrderCap.Text = Loc.T("scene.form.order");
            PutInCard(lblStyleCap, 0, cy, colW, 16);
            PutInCard(lblIntervalCap, colW + colGap, cy, colW, 16);
            PutInCard(lblOrderCap, 2 * (colW + colGap), cy, InW - 2 * (colW + colGap), 16);
            cy += 22;
            PutInCard(cmbStyle, 0, cy, colW, CtlH);
            PutInCard(cmbInterval, colW + colGap, cy, colW, CtlH);
            PutInCard(cmbOrder, 2 * (colW + colGap), cy, InW - 2 * (colW + colGap), CtlH);
            cy += CtlH + 20;
            AddDiv(cardWall, cy);
            cy += 16;

            lblAspect.Text = Loc.T("scene.form.aspect");
            PutSwitchRow(lblAspect, swAspect, cy, 48, 0);
            cy += 48;
            AddDiv(cardWall, cy);
            lblColorModeCap.Text = Loc.T("scene.form.colorMode");
            PutSwitchRow(lblColorModeCap, swColorMode, cy, 48, 0);
            cy += 48;
            AddDiv(cardWall, cy);
            for (int i = 0; i < 3; i++)
            {
                colorLabels[i].Text = Loc.T(colorTitleKeys[i]);
                colorLabels[i].AccessibleName = Loc.T(colorTitleKeys[i]);
                colorSwitches[i].AccessibleName = Loc.T(colorTitleKeys[i]);
                colorSwitches[i].AccessibleDescription = Loc.T(colorNoteKeys[i]);
                PutSwitchRow(colorLabels[i], colorSwitches[i], cy, 44, 20);
                cy += 44;
                if (i < 2) AddDiv(cardWall, cy);
            }
            cy += 24;
            int cardWallH = cy;
            PlaceTop(cardWall, 0, wallCardY, ContentW, cardWallH);
            y = wallCardY + cardWallH + 16;

            // ---- card 3: displays
            int dispCardY = y;
            lblDisplayCap.Text = Loc.T("scene.form.display");
            PutInCard(lblDisplayCap, 0, 20, InW, 26);
            lblDisplayNote.Text = Loc.T("scene.form.display.note");
            int dnh = WrappedH(lblDisplayNote.Text, InW, Theme.FsCap, false);
            PutInCard(lblDisplayNote, 0, 50, InW, dnh);
            cy = 50 + dnh + 16;

            int segW = Math.Min(SegW, InW / 2);
            int leftW = InW - segW - 24;
            lblDispModeCap.Text = Loc.T("scene.form.display.mode");
            PutInCard(lblDispModeCap, 0, cy, leftW, CtlH);
            PutInCard(segDispMode, InW - segW, cy, segW, CtlH);
            cy += CtlH;
            AddDiv(cardDisp, cy + 10);
            cy += 20;
            lblDispUpdateCap.Text = Loc.T("scene.form.display.update");
            PutInCard(lblDispUpdateCap, 0, cy, leftW, CtlH);
            PutInCard(segDispUpdate, InW - segW, cy, segW, CtlH);
            cy += CtlH + 16;

            lblDisplayHint.Visible = !string.IsNullOrEmpty(lblDisplayHint.Text);
            if (lblDisplayHint.Visible)
            {
                int hh = WrappedH(lblDisplayHint.Text, InW, Theme.FsCap, false);
                PutInCard(lblDisplayHint, 0, cy, InW, hh);
                cy += hh;
            }

            int uniformBindW = 150;
            foreach (KeyValuePair<string, FlatButton> kv in bindButtons)
                uniformBindW = Math.Max(uniformBindW, MeasureDesign(kv.Value.Text, subF2) + 36);
            uniformBindW = Math.Min(280, uniformBindW);

            if (displayIndependent && monitors.Count > 0)
            {
                cy += 16;
                AddDiv(cardDisp, cy);
                cy += 16;
            }
            for (int i = 0; i < monitors.Count; i++)
            {
                string id = monitors[i].Id;
                KitLabel lbl = monitorLabels[i];
                FlatButton bind = bindButtons[id];
                KitLabel hint = bindHints[id];
                lbl.Visible = displayIndependent;
                bind.Visible = displayIndependent;
                if (!displayIndependent) { hint.Visible = false; continue; }
                PutInCard(lbl, 0, cy, InW - uniformBindW - 16, 32);
                PutInCard(bind, InW - uniformBindW, cy, uniformBindW, 32);
                cy += 40;
                if (!string.IsNullOrEmpty(hint.Text))
                {
                    hint.Visible = true;
                    int hh = WrappedH(hint.Text, InW, Theme.FsCap, false);
                    PutInCard(hint, 0, cy, InW, hh);
                    cy += hh + 2;
                }
                else hint.Visible = false;
            }
            lblDiscHint.Visible = displayIndependent && !string.IsNullOrEmpty(lblDiscHint.Text);
            if (lblDiscHint.Visible)
            {
                cy += 8;
                int hh = WrappedH(lblDiscHint.Text, InW, Theme.FsCap, false);
                PutInCard(lblDiscHint, 0, cy, InW, hh);
                cy += hh;
            }
            cy += 24;
            int cardDispH = cy;
            PlaceTop(cardDisp, 0, dispCardY, ContentW, cardDispH);
            y = dispCardY + cardDispH + 16;

            contentH = y;
            int maxScroll = MaxScrollY();
            if (scrollY > maxScroll || scrollY < 0)
            {
                scrollY = Math.Max(0, Math.Min(maxScroll, scrollY));
                RelayoutContent();
                return;
            }
            if (contentTopStart != scrollY) { RelayoutContent(); return; }
            for (int i = divPoolUsed; i < divPool.Count; i++) divPool[i].Visible = false;
            for (int i = 0; i < divPoolUsed; i++) divPool[i].BringToFront();
            wheelScrolling = false;
            wheelPos = wheelTarget = scrollY;
            topLayoutValid = true;
            contentHost.Invalidate();
        }

        protected internal override bool HandleMouseWheel(int delta)
        {
            int maxScroll = MaxScrollY();
            if (maxScroll <= 0) { wheelScrolling = false; wheelAccumDesign = 0; return false; }
            if (delta == 0) return true;
            double step = -delta / 120.0 * 72.0;
            if (Motion.Reduced || !Motion.CanAnimate(this))
            {
                wheelScrolling = false;
                wheelAccumDesign += step;
                int move = (int)wheelAccumDesign;
                if (move == 0) return true;
                wheelAccumDesign -= move;
                SetScrollDesign(scrollY + move);
                return true;
            }
            if (!wheelScrolling)
            {
                wheelPos = scrollY;
                wheelTarget = scrollY;
            }
            wheelTarget = Math.Max(0, Math.Min(maxScroll, wheelTarget + step));
            if (wheelTarget == wheelPos) return true;
            wheelScrolling = true;
            lastWheelTick = Motion.Now;
            Motion.Pump(this);
            return true;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            HandleMouseWheel(e.Delta);
        }

        private void LayoutUi()
        {
            if (!IsHandleCreated) return;
            laidOut = true;
            int w = Gfx.S(this, DesignW);
            int maxH = Gfx.S(this, DesignH);
            Rectangle wa = Screen.FromControl(Owner != null ? Owner : this).WorkingArea;
            if (maxH > wa.Height - Gfx.S(this, 20)) maxH = Math.Max(Gfx.S(this, 420), wa.Height - Gfx.S(this, 20));

            lblTitle.Text = Text;
            lblSubtitle.Text = Loc.T("scene.form.subtitle");
            lblTitle.SetBounds(Gfx.S(this, PadX), Gfx.S(this, 22), w - Gfx.S(this, 2 * PadX + 56), Gfx.S(this, 32));
            lblSubtitle.SetBounds(Gfx.S(this, PadX), Gfx.S(this, 58), w - Gfx.S(this, 2 * PadX + 56), Gfx.S(this, 20));
            btnClose.SetBounds(w - Gfx.S(this, PadX + 32), Gfx.S(this, 24), Gfx.S(this, 32), Gfx.S(this, 32));
            ruleHeader.SetBounds(Gfx.S(this, PadX), Gfx.S(this, HeaderH - 1), Gfx.S(this, ContentW), Gfx.S(this, 1));

            int footY = maxH - Gfx.S(this, FooterH);
            ruleFooter.SetBounds(Gfx.S(this, PadX), footY, Gfx.S(this, ContentW), Gfx.S(this, 1));
            int bwSave = Math.Max(Gfx.S(this, 88), TextRenderer.MeasureText(btnSave.Text ?? "", Theme.UiFont(this, Theme.FsBodySm)).Width + Gfx.S(this, 48));
            int bwCancel = Math.Max(Gfx.S(this, 88), TextRenderer.MeasureText(btnCancel.Text ?? "", Theme.UiFont(this, Theme.FsBodySm)).Width + Gfx.S(this, 48));
            btnSave.SetBounds(w - Gfx.S(this, PadX) - bwSave, footY + Gfx.S(this, 20), bwSave, Gfx.S(this, CtlH));
            btnCancel.SetBounds(w - Gfx.S(this, PadX) - bwSave - Gfx.S(this, 12) - bwCancel, footY + Gfx.S(this, 20), bwCancel, Gfx.S(this, CtlH));

            bool hasErr = !string.IsNullOrEmpty(lblErr.Text);
            errPanel.Visible = hasErr;
            lblErr.Visible = hasErr;
            int viewBottom = footY - Gfx.S(this, 12);
            if (hasErr)
            {
                int textH = WrappedH(lblErr.Text, ContentW - 52, Theme.FsCap, false);
                int bh = Gfx.S(this, textH + 20);
                int bTop = footY - Gfx.S(this, 12) - bh;
                errPanel.SetBounds(Gfx.S(this, PadX), bTop, Gfx.S(this, ContentW), bh);
                lblErr.SetBounds(Gfx.S(this, 38), Gfx.S(this, 10), Math.Max(1, Gfx.S(this, ContentW - 52)), Math.Max(1, bh - Gfx.S(this, 20)));
                viewBottom = bTop - Gfx.S(this, 12);
            }
            contentHost.SetBounds(0, Gfx.S(this, HeaderH), w, Math.Max(Gfx.S(this, 120), viewBottom - Gfx.S(this, HeaderH)));
            if (Width != w || Height != maxH) Size = new Size(w, maxH);
            RelayoutContent();
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            LayoutUi();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible) LayoutUi();
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            if (laidOut) LayoutUi();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            LayoutUi();
            Activate();
            // Focus the name box only when the user actually needs to type a
            // name: a new scene or a blank draft. Editing an existing named
            // scene keeps the field at rest instead of drawing its accent
            // focus frame and prompting for input that is already there.
            bool promptForName = !isDefault && (isNew || string.IsNullOrWhiteSpace(txtName != null ? txtName.Text : ""));
            if (promptForName && txtName != null && txtName.CanFocus) txtName.Focus();
            else if (btnSave != null && btnSave.CanFocus) btnSave.Focus();
            else if (btnClose != null && btnClose.CanFocus) btnClose.Focus();
            BeginInvoke(new Action(delegate { initialFocusDone = true; }));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.FormBack);
            Gfx.Line(g, 0.5f, 0.5f, Width - 0.5f, 0.5f, Theme.Border, 1f);
            Gfx.Line(g, Width - 0.5f, 0.5f, Width - 0.5f, Height - 0.5f, Theme.Border, 1f);
            Gfx.Line(g, 0.5f, Height - 0.5f, Width - 0.5f, Height - 0.5f, Theme.Border, 1f);
            Gfx.Line(g, 0.5f, 0.5f, 0.5f, Height - 0.5f, Theme.Border, 1f);
        }

        private List<Control> FocusOrder()
        {
            List<Control> order = new List<Control>();
            Action<Control> add = delegate (Control c)
            {
                if (c == null) return;
                if (!c.TabStop || !c.Visible || !c.Enabled) return;
                order.Add(c);
            };
            add(txtName);
            add(btnAddTime);
            if (!isDefault && conditions.Count >= 2) add(segCombine);
            foreach (CondRow row in condRows)
                foreach (Control c in row.All) add(c);
            add(btnFillCurrent);
            foreach (SceneSourceChip r in sourceRows) add(r);
            add(cmbStyle);
            add(cmbInterval);
            add(cmbOrder);
            add(swAspect);
            add(swColorMode);
            for (int i = 0; i < colorSwitches.Length; i++) add(colorSwitches[i]);
            add(segDispMode);
            add(segDispUpdate);
            foreach (KeyValuePair<string, FlatButton> kv in bindButtons) add(kv.Value);
            add(btnCancel);
            add(btnSave);
            add(btnClose);
            return order;
        }

        private void MoveFocus(int step)
        {
            List<Control> order = FocusOrder();
            if (order.Count == 0) return;
            int at = -1;
            for (int i = 0; i < order.Count; i++)
            {
                if (order[i].Focused) { at = i; break; }
            }
            int next = at < 0 ? (step > 0 ? 0 : order.Count - 1)
                : (at + step + order.Count) % order.Count;
            Control target = order[next];
            if (target.CanFocus) target.Focus();
            EnsureVisibleInViewport(target);
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            Keys code = keyData & Keys.KeyCode;
            if (code == Keys.Escape)
            {
                DialogResult = System.Windows.Forms.DialogResult.Cancel;
                return true;
            }
            if (code == Keys.Tab)
            {
                MoveFocus((keyData & Keys.Shift) == Keys.Shift ? -1 : 1);
                return true;
            }
            if (code == Keys.Enter && txtName != null && txtName.Focused)
            {
                Save();
                return true;
            }
            return base.ProcessDialogKey(keyData);
        }
    }

    // Confirmation sheet for deleting a user scene.
    internal sealed class SceneDeleteConfirmForm : Form, IThemed
    {
        private const int DesignW = 520;
        private const int DesignH = 232;
        private KitLabel lblTitle;
        private KitLabel lblBody;
        private FlatButton btnClose, btnCancel, btnDelete;
        private Rule rule;
        private bool laidOut;

        public SceneDeleteConfirmForm(string sceneName)
        {
            string title = Loc.T("scene.delete.title");
            Text = title;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(DesignW, DesignH);
            ShowInTaskbar = false;
            MaximizeBox = false;
            MinimizeBox = false;
            ControlBox = false;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.Surface;
            Font = Theme.UiFont(this, Theme.FsBodySm);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            lblTitle = new KitLabel();
            lblTitle.Style = LabelStyle.PageTitle;
            lblTitle.Text = title;
            Controls.Add(lblTitle);

            btnClose = new FlatButton();
            btnClose.Kind = BtnKind.Ghost;
            btnClose.Icon = IconKind.Close;
            btnClose.Compact = true;
            btnClose.Click += delegate { DialogResult = System.Windows.Forms.DialogResult.Cancel; };
            Controls.Add(btnClose);

            rule = new Rule();
            FocusWindowDrag.Attach(this, this, lblTitle);
            Controls.Add(rule);

            lblBody = new KitLabel();
            lblBody.Style = LabelStyle.Sub;
            lblBody.Wrap = true;
            lblBody.Text = Loc.F("scene.delete.body", sceneName ?? "");
            Controls.Add(lblBody);

            btnCancel = new FlatButton();
            btnCancel.Kind = BtnKind.Ghost;
            btnCancel.Text = Loc.T("scene.form.cancel");
            btnCancel.Click += delegate { DialogResult = System.Windows.Forms.DialogResult.Cancel; };
            Controls.Add(btnCancel);

            btnDelete = new FlatButton();
            btnDelete.Kind = BtnKind.DangerGhost;
            btnDelete.Text = Loc.T("scene.delete.confirm");
            btnDelete.Click += delegate { DialogResult = System.Windows.Forms.DialogResult.OK; };
            Controls.Add(btnDelete);

            Theme.ApplyTo(this);
        }

        public void ApplyTheme()
        {
            BackColor = Theme.Surface;
            ForeColor = Theme.Fore;
            Invalidate();
        }

        private void LayoutUi()
        {
            if (!IsHandleCreated) return;
            laidOut = true;
            int w = Gfx.S(this, DesignW), h = Gfx.S(this, DesignH);
            if (Width != w || Height != h) Size = new Size(w, h);
            lblTitle.SetBounds(Gfx.S(this, 24), Gfx.S(this, 16), w - Gfx.S(this, 94), Gfx.S(this, 32));
            btnClose.SetBounds(w - Gfx.S(this, 58), Gfx.S(this, 15), Gfx.S(this, 34), Gfx.S(this, 30));
            rule.SetBounds(Gfx.S(this, 24), Gfx.S(this, 58), Math.Max(0, w - Gfx.S(this, 48)), Gfx.S(this, 1));
            lblBody.SetBounds(Gfx.S(this, 24), Gfx.S(this, 74), Math.Max(0, w - Gfx.S(this, 48)), Gfx.S(this, 84));
            int delW = Gfx.S(this, 104), cancelW = Gfx.S(this, 92), gap = Gfx.S(this, 10);
            int delX = w - Gfx.S(this, 24) - delW;
            btnDelete.SetBounds(delX, Gfx.S(this, 170), delW, Gfx.S(this, 38));
            btnCancel.SetBounds(delX - gap - cancelW, Gfx.S(this, 170), cancelW, Gfx.S(this, 38));
        }

        protected override void OnLoad(EventArgs e) { base.OnLoad(e); LayoutUi(); }
        protected override void OnDpiChanged(DpiChangedEventArgs e) { base.OnDpiChanged(e); if (laidOut) LayoutUi(); }
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Activate();
            if (btnCancel != null && btnCancel.CanFocus) btnCancel.Focus();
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
            if (code == Keys.Tab)
            {
                FlatButton[] order = { btnCancel, btnDelete, btnClose };
                int at = -1;
                for (int i = 0; i < order.Length; i++)
                    if (order[i] != null && order[i].Focused) { at = i; break; }
                bool back = (keyData & Keys.Shift) == Keys.Shift;
                int next = at < 0 ? (back ? order.Length - 1 : 0)
                    : (at + (back ? -1 : 1) + order.Length) % order.Length;
                if (order[next] != null && order[next].CanFocus) order[next].Focus();
                return true;
            }
            return base.ProcessDialogKey(keyData);
        }
    }
}
