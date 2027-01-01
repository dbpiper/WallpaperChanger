// NativeControls.cs — the System.Windows.Forms control shims used by the
// WallpaperChanger NativeAOT rewrite.
//
// These are the *only* named controls the app uses (mostly ManualPickerForm
// plus Theme.ApplyTo's is Button / is ComboBox / is TextBox branches):
//   Button, Label, TextBox, ComboBox, ScrollableControl, Panel, ToolTip.
//
// Owner: wf-shell. Do not edit other Shim files from here.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace System.Windows.Forms
{
    // ---------------------------------------------------------------------
    // Button
    // ---------------------------------------------------------------------
    public enum FlatStyle
    {
        Flat = 0,
        Popup = 1,
        Standard = 2,
        System = 3
    }

    public class FlatButtonAppearance
    {
        public int BorderSize { get; set; }
        public Color BorderColor { get; set; }
        public Color MouseOverBackColor { get; set; }
        public Color MouseDownBackColor { get; set; }
    }

    public class Button : Control
    {
        private readonly FlatButtonAppearance flatAppearance = new FlatButtonAppearance();
        private FlatStyle flatStyle = FlatStyle.Standard;
        private bool useVisualStyleBackColor = true;
        private bool hover;
        private bool down;

        public Button()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = true;
        }

        public FlatStyle FlatStyle
        {
            get { return flatStyle; }
            set { if (flatStyle != value) { flatStyle = value; Invalidate(); } }
        }

        public FlatButtonAppearance FlatAppearance { get { return flatAppearance; } }

        public bool UseVisualStyleBackColor
        {
            get { return useVisualStyleBackColor; }
            set { useVisualStyleBackColor = value; }
        }

        public DialogResult DialogResult { get; set; }

        public void PerformClick()
        {
            if (Enabled) OnClick(EventArgs.Empty);
        }

        internal override UiaInfo UiaDescribe()
        {
            UiaInfo i = new UiaInfo(UiaControlType.Button);
            i.Name = UiaName(Text);
            i.HelpText = AccessibleDescription ?? "";
            i.Patterns = UiaPatterns.Invoke;
            i.Enabled = Enabled;
            i.KeyboardFocusable = Enabled && Visible && TabStop;
            return i;
        }

        internal override bool UiaInvokeAction()
        {
            if (!Enabled) return false;
            if (CanFocus) Focus();
            PerformClick();
            return true;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!e.Handled && Enabled && (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space))
            {
                PerformClick();
                e.Handled = true;
            }
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; base.OnMouseLeave(e); Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; base.OnMouseDown(e); Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; base.OnMouseUp(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            int w = Width, h = Height;
            if (w <= 0 || h <= 0) return;

            Color back = BackColor;
            if (back.IsEmpty) back = SystemColors.Control;
            Color fore = ForeColor;
            if (fore.IsEmpty) fore = SystemColors.ControlText;

            if (Enabled)
            {
                if (down && !flatAppearance.MouseDownBackColor.IsEmpty) back = flatAppearance.MouseDownBackColor;
                else if (hover && !flatAppearance.MouseOverBackColor.IsEmpty) back = flatAppearance.MouseOverBackColor;
            }
            else
            {
                fore = WallpaperChanger.Theme.DisabledText;
            }

            using (SolidBrush b = new SolidBrush(back)) g.FillRectangle(b, 0, 0, w, h);

            int border = flatAppearance.BorderSize;
            if (border > 0)
            {
                Color bc = flatAppearance.BorderColor;
                if (bc.IsEmpty) bc = WallpaperChanger.Theme.Border;
                using (Pen p = new Pen(bc, border))
                {
                    float half = border / 2f;
                    g.DrawRectangle(p, half, half, w - border, h - border);
                }
            }

            if (!string.IsNullOrEmpty(Text))
            {
                TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                                        TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
                TextRenderer.DrawText(g, Text, ShimFonts.For(this), new Rectangle(2, 0, Math.Max(0, w - 4), h), fore, flags);
            }

            if (Focused)
            {
                using (Pen fp = new Pen(WallpaperChanger.Theme.FocusRing))
                    g.DrawRectangle(fp, 1, 1, w - 3, h - 3);
            }
        }
    }

    // ---------------------------------------------------------------------
    // Label — fully self-painted text
    // ---------------------------------------------------------------------
    public class Label : Control
    {
        private bool autoSize;
        private bool autoEllipsis;
        private ContentAlignment textAlign = ContentAlignment.MiddleLeft;
        private BorderStyle borderStyle = BorderStyle.None;

        public Label()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = false;
        }

        internal override UiaInfo UiaDescribe()
        {
            string name = UiaName(Text);
            if (string.IsNullOrEmpty(name)) return base.UiaDescribe();
            UiaInfo i = new UiaInfo(UiaControlType.Text);
            i.Name = name;
            i.HelpText = AccessibleDescription ?? "";
            i.Enabled = Enabled;
            return i;
        }

        public bool AutoSize
        {
            get { return autoSize; }
            set
            {
                if (autoSize == value) return;
                autoSize = value;
                if (autoSize) UpdateAutoSize();
                Invalidate();
            }
        }

        public bool AutoEllipsis
        {
            get { return autoEllipsis; }
            set { if (autoEllipsis != value) { autoEllipsis = value; Invalidate(); } }
        }

        public ContentAlignment TextAlign
        {
            get { return textAlign; }
            set { if (textAlign != value) { textAlign = value; Invalidate(); } }
        }

        public BorderStyle BorderStyle
        {
            get { return borderStyle; }
            set { if (borderStyle != value) { borderStyle = value; Invalidate(); } }
        }

        private void UpdateAutoSize()
        {
            if (!autoSize) return;
            if (string.IsNullOrEmpty(Text))
            {
                SetBounds(Left, Top, 0, 0);
                return;
            }
            Size sz = TextRenderer.MeasureText(Text, ShimFonts.For(this));
            SetBounds(Left, Top, Math.Max(1, sz.Width), Math.Max(1, sz.Height));
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            if (autoSize) UpdateAutoSize();
            Invalidate();
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            if (autoSize) UpdateAutoSize();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            int w = Width, h = Height;
            if (w <= 0 || h <= 0) return;

            TextFormatFlags flags = TextFormatFlags.NoPrefix;
            if (!autoEllipsis && Text != null && Text.IndexOf('\n') >= 0)
                flags |= TextFormatFlags.WordBreak;
            else
                flags |= TextFormatFlags.SingleLine;

            switch (textAlign)
            {
                case ContentAlignment.TopLeft: flags |= TextFormatFlags.Left; break;
                case ContentAlignment.TopCenter: flags |= TextFormatFlags.HorizontalCenter; break;
                case ContentAlignment.TopRight: flags |= TextFormatFlags.Right; break;
                case ContentAlignment.MiddleCenter: flags |= TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter; break;
                case ContentAlignment.MiddleRight: flags |= TextFormatFlags.Right | TextFormatFlags.VerticalCenter; break;
                case ContentAlignment.BottomLeft: flags |= TextFormatFlags.Left | TextFormatFlags.Bottom; break;
                case ContentAlignment.BottomCenter: flags |= TextFormatFlags.HorizontalCenter | TextFormatFlags.Bottom; break;
                case ContentAlignment.BottomRight: flags |= TextFormatFlags.Right | TextFormatFlags.Bottom; break;
                default: flags |= TextFormatFlags.Left | TextFormatFlags.VerticalCenter; break;
            }
            if (autoEllipsis) flags |= TextFormatFlags.EndEllipsis;

            Color fore = ForeColor;
            if (fore.IsEmpty) fore = SystemColors.ControlText;

            TextRenderer.DrawText(g, Text ?? string.Empty, ShimFonts.For(this), new Rectangle(0, 0, w, h), fore, flags);

            if (borderStyle != BorderStyle.None)
            {
                using (Pen p = new Pen(WallpaperChanger.Theme.Border))
                    g.DrawRectangle(p, 0, 0, w - 1, h - 1);
            }
        }
    }

    // ---------------------------------------------------------------------
    // TextBox — a real Win32 EDIT control (IME stays native).
    // ---------------------------------------------------------------------
    public enum BorderStyle
    {
        None = 0,
        FixedSingle = 1,
        Fixed3D = 2
    }

    public class TextBox : Control
    {
        private const int WM_PAINT = 0x000F;
        private const int WM_ERASEBKGND = 0x0014;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_KEYUP = 0x0101;
        private const int WM_CHAR = 0x0102;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_SYSKEYUP = 0x0105;
        private const int WM_COMMAND = 0x0111;
        private const int WM_CTLCOLOREDIT = 0x0133;
        private const int WM_MOUSEMOVE = 0x0200;
        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_LBUTTONUP = 0x0202;
        private const int WM_LBUTTONDBLCLK = 0x0203;
        private const int WM_RBUTTONDOWN = 0x0204;
        private const int WM_RBUTTONUP = 0x0205;
        private const int WM_RBUTTONDBLCLK = 0x0206;
        private const int WM_MOUSEWHEEL = 0x020A;

        private const int WM_CUT = 0x0300;
        private const int WM_COPY = 0x0301;
        private const int WM_PASTE = 0x0302;
        private const int EM_SETSEL = 0x00B1;
        private const int EM_GETSEL = 0x00B0;
        private const int EM_UNDO = 0x00C7;
        private const int EM_CANUNDO = 0x00C6;
        private const int EN_CHANGE = 0x0300;
        private const int EM_SETBKGNDCOLOR = 0x0443;
        private const int EM_LIMITTEXT = 0x00C5;
        private const int WM_SETFONT = 0x0030;
        private const int VK_SHIFT = 0x10;
        private const int VK_CONTROL = 0x11;
        private const int VK_MENU = 0x12;
        private const int VK_APPS = 0x5D;
        private const int WS_BORDER = 0x00800000;
        private const int ES_AUTOHSCROLL = 0x0080;
        private const int ES_MULTILINE = 0x0004;
        private const int ES_AUTOVSCROLL = 0x0040;
        private const int ES_WANTRETURN = 0x1000;

        private BorderStyle borderStyle = BorderStyle.Fixed3D;
        private bool multiline;
        private int maxLength = 32767;

        private IntPtr brush;
        private uint brushColor = 0xFFFFFFFF;

        public TextBox()
        {
            TabStop = true;
        }

        public BorderStyle BorderStyle
        {
            get { return borderStyle; }
            set { borderStyle = value; }
        }

        public bool Multiline
        {
            get { return multiline; }
            set { multiline = value; }
        }

        public int MaxLength
        {
            get { return maxLength; }
            set
            {
                maxLength = value < 0 ? 0 : value;
                if (IsHandleCreated) Win32.SendMessageW(Handle, EM_LIMITTEXT, (IntPtr)maxLength, IntPtr.Zero);
            }
        }

        public bool ReadOnly { get; set; }

        internal override UiaInfo UiaDescribe()
        {
            UiaInfo i = new UiaInfo(UiaControlType.Edit);
            i.Name = UiaName(Text);
            i.HelpText = AccessibleDescription ?? "";
            i.Value = Text ?? "";
            i.Patterns = UiaPatterns.Value;
            i.IsReadOnly = ReadOnly;
            i.Enabled = Enabled;
            i.KeyboardFocusable = Enabled && Visible && TabStop;
            return i;
        }

        internal override bool UiaSetValueAction(string value)
        {
            if (!Enabled || ReadOnly) return false;
            Text = value ?? "";
            return true;
        }

        public override string Text
        {
            get
            {
                if (IsHandleCreated)
                {
                    int len = Win32.GetWindowTextLengthW(Handle);
                    if (len <= 0) return string.Empty;
                    StringBuilder sb = new StringBuilder(len + 1);
                    Win32.GetWindowTextW(Handle, sb, sb.Capacity);
                    return sb.ToString();
                }
                return base.Text;
            }
            set
            {
                string v = value ?? string.Empty;
                // WM_SETTEXT ignores EM_LIMITTEXT, so enforce the limit here too
                // (programmatic fills and UIA SetValue take the same path).
                if (maxLength > 0 && v.Length > maxLength) v = v.Substring(0, maxLength);
                base.Text = v;
                if (IsHandleCreated) Win32.SetWindowTextW(Handle, v);
            }
        }

        public void SelectAll()
        {
            if (IsHandleCreated)
                Win32.SendMessageW(Handle, EM_SETSEL, IntPtr.Zero, new IntPtr(-1));
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassName = "EDIT";
                if (borderStyle != BorderStyle.None) cp.Style |= WS_BORDER;
                cp.Style |= ES_AUTOHSCROLL;
                if (multiline) cp.Style |= ES_MULTILINE | ES_AUTOVSCROLL | ES_WANTRETURN;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyFont();
            ApplyBackColor();
            ApplyMaxLength();
        }

        private void ApplyFont()
        {
            Font f = Font;
            if (f != null && IsHandleCreated)
                Win32.SendMessageW(Handle, WM_SETFONT, f.ToHfont(), new IntPtr(1));
        }

        private void ApplyBackColor()
        {
            if (!IsHandleCreated) return;
            Color c = BackColor;
            if (c.IsEmpty) return;
            Win32.SendMessageW(Handle, EM_SETBKGNDCOLOR, IntPtr.Zero, (IntPtr)(long)ToColorRef(c));
            Invalidate();
        }

        private void ApplyMaxLength()
        {
            if (IsHandleCreated) Win32.SendMessageW(Handle, EM_LIMITTEXT, (IntPtr)maxLength, IntPtr.Zero);
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            ApplyFont();
        }

        protected override void OnBackColorChanged(EventArgs e)
        {
            base.OnBackColorChanged(e);
            ApplyBackColor();
        }

        protected override void OnForeColorChanged(EventArgs e)
        {
            base.OnForeColorChanged(e);
            Invalidate();
        }

        private static uint ToColorRef(Color c)
        {
            return (uint)(c.R | (c.G << 8) | (c.B << 16));
        }

        private IntPtr BrushFor(Color c)
        {
            uint cr = ToColorRef(c);
            if (brush != IntPtr.Zero && brushColor == cr) return brush;
            if (brush != IntPtr.Zero) { ShimGdi.DeleteObject(brush); brush = IntPtr.Zero; }
            brush = ShimGdi.CreateSolidBrush(cr);
            brushColor = cr;
            return brush;
        }

        private bool HasSelection()
        {
            if (!IsHandleCreated) return false;
            long r = (long)Win32.SendMessageW(Handle, EM_GETSEL, IntPtr.Zero, IntPtr.Zero);
            int start = (int)(r & 0xFFFF);
            int end = (int)((r >> 16) & 0xFFFF);
            return start != end;
        }

        private bool HasUndo()
        {
            if (!IsHandleCreated) return false;
            return Win32.SendMessageW(Handle, EM_CANUNDO, IntPtr.Zero, IntPtr.Zero) != IntPtr.Zero;
        }

        // Standard edit context menu (the classic EDIT has none of its own;
        // every real text field offers Cut/Copy/Paste/Select all on right click).
        private void ShowEditMenu()
        {
            if (!IsHandleCreated) return;
            ContextMenuStrip menu = new ContextMenuStrip();
            bool sel = HasSelection();
            bool canEdit = Enabled && !ReadOnly;
            ToolStripMenuItem undo = menu.Items.Add(WallpaperChanger.Loc.T("edit.undo"));
            undo.Enabled = canEdit && HasUndo();
            undo.Click += delegate { Win32.SendMessageW(Handle, EM_UNDO, IntPtr.Zero, IntPtr.Zero); };
            menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem cut = menu.Items.Add(WallpaperChanger.Loc.T("edit.cut"));
            cut.Enabled = canEdit && sel;
            cut.Click += delegate { Win32.SendMessageW(Handle, WM_CUT, IntPtr.Zero, IntPtr.Zero); };
            ToolStripMenuItem copy = menu.Items.Add(WallpaperChanger.Loc.T("edit.copy"));
            copy.Enabled = sel;
            copy.Click += delegate { Win32.SendMessageW(Handle, WM_COPY, IntPtr.Zero, IntPtr.Zero); };
            ToolStripMenuItem paste = menu.Items.Add(WallpaperChanger.Loc.T("edit.paste"));
            paste.Enabled = canEdit && Win32.IsClipboardFormatAvailable(13);
            paste.Click += delegate { Win32.SendMessageW(Handle, WM_PASTE, IntPtr.Zero, IntPtr.Zero); };
            menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem all = menu.Items.Add(WallpaperChanger.Loc.T("edit.selectAll"));
            all.Enabled = Enabled;
            all.Click += delegate { Win32.SendMessageW(Handle, EM_SETSEL, IntPtr.Zero, new IntPtr(-1)); };
            Win32.POINT p;
            if (Win32.GetCursorPos(out p)) menu.Show(new Point(p.X, p.Y));
            menu.Dispose();
        }

        protected override void WndProc(ref Message m)
        {
            int msg = m.Msg;

            // A single-line EDIT eats Enter, Escape and Tab before the shim's
            // dialog-key chain sees them. Route those three keys through the
            // normal Control keyboard path so forms can handle them. The
            // clipboard chords are dispatched here explicitly: the classic
            // EDIT only handles some of them, never Select All, and never
            // opens a context menu on its own.
            if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)
            {
                int vk = (int)(m.WParam.ToInt64() & 0xFFFF);
                bool ctrl = (Win32.GetKeyState(VK_CONTROL) & 0x8000) != 0;
                bool alt = (Win32.GetKeyState(VK_MENU) & 0x8000) != 0;
                bool shift = (Win32.GetKeyState(VK_SHIFT) & 0x8000) != 0;
                // Classic EDIT handles Ctrl+C/X/V/Z itself in WM_CHAR; only
                // Select All (Ctrl+A) is missing from the native accelerator set.
                if (ctrl && !alt && vk == 0x41)
                {
                    Win32.SendMessageW(Handle, EM_SETSEL, IntPtr.Zero, new IntPtr(-1));
                    m.Result = IntPtr.Zero;
                    return;
                }
                if (vk == VK_APPS || (vk == 0x79 && shift))
                {
                    ShowEditMenu();
                    m.Result = IntPtr.Zero;
                    return;
                }
                // Single-line EDIT eats Enter, Escape and Tab before the shim's
                // dialog-key chain sees them. Route those keys through the normal
                // Control keyboard path so forms can handle them. Everything else
                // (Backspace, Delete, arrows, Ctrl+C/X/V/Z) stays with the EDIT.
                if (vk == 0x1B || vk == 0x09 || (vk == 0x0D && !multiline))
                {
                    base.WndProc(ref m);
                    return;
                }
            }
            if (msg == WM_CHAR)
            {
                int ch = (int)(m.WParam.ToInt64() & 0xFFFF);
                // The native EDIT handles Backspace (0x08) and the clipboard/undo
                // accelerators (0x03/0x16/0x18/0x1A) itself; those must pass through.
                // Single-line fields also must not receive dialog keys as text;
                // Ctrl+A was already consumed in WM_KEYDOWN, so drop its residual
                // 0x01 char, other control characters and DEL.
                bool pass = ch >= 0x20 && ch != 0x7F;
                if (ch == 0x08 || ch == 0x03 || ch == 0x16 || ch == 0x18 || ch == 0x1A) pass = true;
                if (multiline && ch == 0x0D) pass = true;
                if (!pass)
                {
                    m.Result = IntPtr.Zero;
                    return;
                }
            }
            if (msg == WM_RBUTTONUP)
            {
                if (Enabled && CanFocus) Focus();
                ShowEditMenu();
                m.Result = IntPtr.Zero;
                return;
            }

            if (msg == WM_CTLCOLOREDIT)
            {
                IntPtr hdc = m.WParam;
                Color fore = ForeColor; if (fore.IsEmpty) fore = SystemColors.WindowText;
                Color back = BackColor; if (back.IsEmpty) back = SystemColors.Window;
                ShimGdi.SetTextColor(hdc, ToColorRef(fore));
                ShimGdi.SetBkColor(hdc, ToColorRef(back));
                m.Result = BrushFor(back);
                return;
            }

            if (msg == WM_COMMAND)
            {
                int code = (int)(((long)m.WParam >> 16) & 0xFFFF);
                if (code == EN_CHANGE) OnTextChanged(EventArgs.Empty);
                return;
            }

            if (msg == WM_PAINT || msg == WM_ERASEBKGND || msg == WM_CHAR || msg == WM_KEYDOWN ||
                msg == WM_KEYUP || msg == WM_SYSKEYDOWN || msg == WM_SYSKEYUP ||
                msg == WM_MOUSEMOVE || msg == WM_LBUTTONDOWN || msg == WM_LBUTTONUP ||
                msg == WM_LBUTTONDBLCLK || msg == WM_RBUTTONDOWN || msg == WM_RBUTTONUP ||
                msg == WM_RBUTTONDBLCLK || msg == WM_MOUSEWHEEL)
            {
                DefWndProc(ref m);
                return;
            }

            base.WndProc(ref m);
        }

        protected override void Dispose(bool disposing)
        {
            if (brush != IntPtr.Zero) { try { ShimGdi.DeleteObject(brush); } catch { } brush = IntPtr.Zero; }
            base.Dispose(disposing);
        }
    }

    // ---------------------------------------------------------------------
    // ScrollableControl — self-drawn vertical scrollbar (no child window)
    // ---------------------------------------------------------------------
    public class ScrollableControl : Control
    {
        private const int WM_VSCROLL = 0x0115;
        private const int WM_HSCROLL = 0x0114;
        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_MOUSEMOVE = 0x0200;
        private const int WM_LBUTTONUP = 0x0202;

        private const int SB_LINEUP = 0;
        private const int SB_LINEDOWN = 1;
        private const int SB_PAGEUP = 2;
        private const int SB_PAGEDOWN = 3;
        private const int SB_THUMBTRACK = 5;

        private bool autoScroll;
        private Size autoScrollMinSize = Size.Empty;
        private int scrollX;
        private int scrollY;

        private bool dragging;
        private int dragOffset;

        public event ScrollEventHandler Scroll;

        public ScrollableControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        public bool AutoScroll
        {
            get { return autoScroll; }
            set
            {
                if (autoScroll == value) return;
                autoScroll = value;
                ClampScroll();
                Invalidate();
            }
        }

        public Size AutoScrollMinSize
        {
            get { return autoScrollMinSize; }
            set
            {
                if (autoScrollMinSize == value) return;
                autoScrollMinSize = value;
                ClampScroll();
                Invalidate();
            }
        }

        public Point AutoScrollPosition
        {
            get { return new Point(-scrollX, -scrollY); }
            set
            {
                int nx = Math.Abs(value.X);
                int ny = Math.Abs(value.Y);
                SetScroll(nx, ny, ScrollEventType.ThumbPosition);
            }
        }

        public int VerticalScrollBarWidth { get { return SystemInformation.VerticalScrollBarWidth; } }

        private int MaxScrollY
        {
            get { return autoScroll ? Math.Max(0, autoScrollMinSize.Height - ClientSize.Height) : 0; }
        }

        private int MaxScrollX
        {
            get { return autoScroll ? Math.Max(0, autoScrollMinSize.Width - ClientSize.Width) : 0; }
        }

        private bool HasVScroll { get { return MaxScrollY > 0; } }

        private int ThumbHeight
        {
            get
            {
                int ch = ClientSize.Height;
                int content = Math.Max(1, autoScrollMinSize.Height);
                if (content <= ch) return ch;
                int h = (int)((long)ch * ch / content);
                if (h < 24) h = 24;
                if (h > ch) h = ch;
                return h;
            }
        }

        private int ThumbTop
        {
            get
            {
                int span = ClientSize.Height - ThumbHeight;
                if (span <= 0 || MaxScrollY <= 0) return 0;
                return (int)((long)span * scrollY / MaxScrollY);
            }
        }

        private void ClampScroll()
        {
            int maxY = MaxScrollY;
            int maxX = MaxScrollX;
            int ny = Math.Min(scrollY, maxY);
            int nx = Math.Min(scrollX, maxX);
            if (ny != scrollY || nx != scrollX)
            {
                int oldY = scrollY;
                scrollX = nx; scrollY = ny;
                ScrollEventArgs se = new ScrollEventArgs(ScrollEventType.ThumbPosition, scrollY);
                se.OldValue = oldY;
                se.ScrollOrientation = ScrollOrientation.VerticalScroll;
                OnScroll(se);
                Invalidate();
            }
        }

        private void SetScroll(int nx, int ny, ScrollEventType type)
        {
            int maxY = MaxScrollY, maxX = MaxScrollX;
            if (ny > maxY) ny = maxY; if (ny < 0) ny = 0;
            if (nx > maxX) nx = maxX; if (nx < 0) nx = 0;
            int oldY = scrollY;
            scrollX = nx; scrollY = ny;
            ScrollEventArgs se = new ScrollEventArgs(type, scrollY);
            se.OldValue = oldY;
            se.ScrollOrientation = ScrollOrientation.VerticalScroll;
            OnScroll(se);
            Invalidate();
        }

        protected virtual void OnScroll(ScrollEventArgs se)
        {
            ScrollEventHandler h = Scroll;
            if (h != null) h(this, se);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!autoScroll || e.Delta == 0) return;
            int lines = SystemInformation.MouseWheelScrollLines;
            if (lines <= 0) lines = 3;
            int notches = e.Delta / 120;
            if (notches == 0) notches = e.Delta > 0 ? 1 : -1;
            int step = lines * 20;
            SetScroll(scrollX, scrollY - notches * step,
                notches > 0 ? ScrollEventType.SmallDecrement : ScrollEventType.SmallIncrement);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            ClampScroll();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (!HasVScroll) return;
            Graphics g = e.Graphics;
            int sw = SystemInformation.VerticalScrollBarWidth;
            int x = ClientSize.Width - sw;
            int h = ClientSize.Height;
            if (sw <= 0 || h <= 0) return;

            Color track = WallpaperChanger.Theme.FormBack;
            Color thumb = WallpaperChanger.Theme.MutedStrong;
            if (thumb.IsEmpty) thumb = WallpaperChanger.Theme.Border;

            using (SolidBrush tb = new SolidBrush(track)) g.FillRectangle(tb, x, 0, sw, h);
            int tt = ThumbTop, th = ThumbHeight;
            using (SolidBrush tb = new SolidBrush(thumb)) g.FillRectangle(tb, x + 2, tt + 1, Math.Max(1, sw - 4), Math.Max(1, th - 2));
        }

        protected override void WndProc(ref Message m)
        {
            int msg = m.Msg;

            if (msg == WM_VSCROLL)
            {
                int code = (int)((long)m.WParam & 0xFFFF);
                if (code == SB_LINEUP) SetScroll(scrollX, scrollY - 24, ScrollEventType.SmallDecrement);
                else if (code == SB_LINEDOWN) SetScroll(scrollX, scrollY + 24, ScrollEventType.SmallIncrement);
                else if (code == SB_PAGEUP) SetScroll(scrollX, scrollY - ClientSize.Height, ScrollEventType.LargeDecrement);
                else if (code == SB_PAGEDOWN) SetScroll(scrollX, scrollY + ClientSize.Height, ScrollEventType.LargeIncrement);
                else if (code == SB_THUMBTRACK) SetScroll(scrollX, Win32.HiWord(m.WParam), ScrollEventType.ThumbTrack);
                m.Result = IntPtr.Zero;
                return;
            }

            if (msg == WM_HSCROLL)
            {
                int code = (int)((long)m.WParam & 0xFFFF);
                if (code == SB_LINEUP) SetScroll(scrollX - 24, scrollY, ScrollEventType.SmallDecrement);
                else if (code == SB_LINEDOWN) SetScroll(scrollX + 24, scrollY, ScrollEventType.SmallIncrement);
                else if (code == SB_PAGEUP) SetScroll(scrollX - ClientSize.Width, scrollY, ScrollEventType.LargeDecrement);
                else if (code == SB_PAGEDOWN) SetScroll(scrollX + ClientSize.Width, scrollY, ScrollEventType.LargeIncrement);
                m.Result = IntPtr.Zero;
                return;
            }

            if (msg == WM_LBUTTONDOWN)
            {
                int lp = unchecked((int)(long)m.LParam);
                int x = unchecked((short)(lp & 0xFFFF));
                int y = unchecked((short)((lp >> 16) & 0xFFFF));
                int sw = SystemInformation.VerticalScrollBarWidth;
                if (HasVScroll && x >= ClientSize.Width - sw && y >= 0 && y < ClientSize.Height)
                {
                    int tt = ThumbTop, th = ThumbHeight;
                    if (y >= tt && y < tt + th)
                    {
                        dragging = true;
                        dragOffset = y - tt;
                        Win32.SetCapture(Handle);
                    }
                    else if (y < tt) SetScroll(scrollX, scrollY - ClientSize.Height, ScrollEventType.LargeDecrement);
                    else SetScroll(scrollX, scrollY + ClientSize.Height, ScrollEventType.LargeIncrement);
                    m.Result = IntPtr.Zero;
                    return;
                }
            }
            else if (msg == WM_MOUSEMOVE && dragging)
            {
                int lp = unchecked((int)(long)m.LParam);
                int y = unchecked((short)((lp >> 16) & 0xFFFF));
                int span = ClientSize.Height - ThumbHeight;
                int maxY = MaxScrollY;
                if (span <= 0) SetScroll(scrollX, 0, ScrollEventType.ThumbTrack);
                else
                {
                    int top = y - dragOffset;
                    if (top < 0) top = 0; if (top > span) top = span;
                    int ns = (int)((long)top * maxY / span);
                    SetScroll(scrollX, ns, ScrollEventType.ThumbTrack);
                }
                m.Result = IntPtr.Zero;
                return;
            }
            else if (msg == WM_LBUTTONUP && dragging)
            {
                dragging = false;
                Win32.ReleaseCapture();
                m.Result = IntPtr.Zero;
                return;
            }

            base.WndProc(ref m);
        }
    }

    public class Panel : ScrollableControl
    {
        public Panel()
        {
            TabStop = false;
        }

        public BorderStyle BorderStyle { get; set; }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (BorderStyle != BorderStyle.FixedSingle) return;
            using (Pen p = new Pen(WallpaperChanger.Theme.Border))
                e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        }
    }

    // ---------------------------------------------------------------------
    // ComboBox — self-painted closed field + owned popup list window
    // ---------------------------------------------------------------------
    public enum ComboBoxStyle
    {
        Simple = 0,
        DropDown = 1,
        DropDownList = 2
    }

    public class ComboBox : Control
    {
        private readonly ObjectCollection items;
        private int selectedIndex = -1;
        private ComboBoxStyle dropDownStyle = ComboBoxStyle.DropDownList;
        private int dropDownHeight = 0;
        private int dropDownWidth = 0;
        private bool integralHeight = true;
        private int maxDropDownItems = 8;
        private int updateCount;
        private UiaOption[] uiaOptions = new UiaOption[0];

        public event EventHandler SelectedIndexChanged;

        private sealed class UiaOption : UiaVirtualElement
        {
            private readonly ComboBox box;
            private readonly int index;
            internal UiaOption(ComboBox box, int index) : base(box) { this.box = box; this.index = index; }
            internal override UiaInfo UiaDescribe()
            {
                if (index < 0 || index >= box.Items.Count) return null;
                object item = box.Items[index];
                UiaInfo i = new UiaInfo(UiaControlType.ListItem);
                i.Name = item == null ? "" : Convert.ToString(item);
                i.Patterns = UiaPatterns.SelectionItem;
                i.Selected = box.SelectedIndex == index;
                i.Enabled = box.Enabled;
                i.Offscreen = true; // the popup is a transient native menu window
                return i;
            }
            internal override Rectangle UiaBounds() { return box.RectangleToScreen(box.ClientRectangle); }
            internal override bool UiaSelect() { return box.SelectForUia(index); }
            internal override void UiaFocus() { if (box.CanFocus) box.Focus(); }
            internal override bool UiaHasFocus() { return false; }
        }

        internal override UiaInfo UiaDescribe()
        {
            UiaInfo i = new UiaInfo(UiaControlType.ComboBox);
            i.Name = UiaName(SelectedText);
            i.HelpText = AccessibleDescription ?? "";
            i.Value = SelectedText ?? "";
            i.IsReadOnly = true;
            i.Patterns = UiaPatterns.Selection | UiaPatterns.Value;
            i.Enabled = Enabled;
            i.KeyboardFocusable = Enabled && Visible && TabStop;
            return i;
        }

        internal override IList<IUiaElement> UiaVirtualChildren()
        {
            int n = Items.Count;
            if (uiaOptions.Length < n)
            {
                UiaOption[] grown = new UiaOption[n];
                Array.Copy(uiaOptions, grown, uiaOptions.Length);
                uiaOptions = grown;
            }
            List<IUiaElement> list = new List<IUiaElement>(n);
            for (int k = 0; k < n; k++)
            {
                if (uiaOptions[k] == null) uiaOptions[k] = new UiaOption(this, k);
                list.Add(uiaOptions[k]);
            }
            return list;
        }

        internal override IList<IUiaElement> UiaSelectedElements()
        {
            if (selectedIndex < 0) return new List<IUiaElement>();
            UiaVirtualChildren();
            List<IUiaElement> one = new List<IUiaElement>(1);
            if (selectedIndex < uiaOptions.Length && uiaOptions[selectedIndex] != null) one.Add(uiaOptions[selectedIndex]);
            return one;
        }

        internal bool SelectForUia(int index)
        {
            if (!Enabled || index < 0 || index >= Items.Count) return false;
            if (CanFocus) Focus();
            if (selectedIndex != index) SelectedIndex = index;
            return true;
        }

        public ComboBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            items = new ObjectCollection(this);
            TabStop = true;
            Cursor = Cursors.Default;
        }

        public ObjectCollection Items { get { return items; } }

        public ComboBoxStyle DropDownStyle
        {
            get { return dropDownStyle; }
            set { dropDownStyle = value; Invalidate(); }
        }

        public int DropDownHeight
        {
            get { return dropDownHeight; }
            set { dropDownHeight = value; }
        }

        public int DropDownWidth
        {
            get { return dropDownWidth; }
            set { dropDownWidth = value; }
        }

        public bool IntegralHeight
        {
            get { return integralHeight; }
            set { integralHeight = value; }
        }

        public int MaxDropDownItems
        {
            get { return maxDropDownItems; }
            set { maxDropDownItems = value; }
        }

        public int SelectedIndex
        {
            get { return selectedIndex; }
            set
            {
                int v = value;
                if (v < -1) v = -1;
                if (v >= items.Count) v = -1;
                if (v == selectedIndex) return;
                selectedIndex = v;
                OnSelectedIndexChanged(EventArgs.Empty);
                Invalidate();
            }
        }

        public object SelectedItem
        {
            get
            {
                if (selectedIndex >= 0 && selectedIndex < items.Count) return items[selectedIndex];
                return null;
            }
            set { SelectedIndex = items.IndexOf(value); }
        }

        public string SelectedText
        {
            get
            {
                object it = SelectedItem;
                return it == null ? string.Empty : Convert.ToString(it);
            }
        }

        public override string Text
        {
            get { return SelectedText; }
            set
            {
                if (value == null) { SelectedIndex = -1; return; }
                SelectedIndex = items.IndexOf(value);
            }
        }

        public void BeginUpdate() { updateCount++; }
        public void EndUpdate() { if (updateCount > 0) updateCount--; Invalidate(); }

        protected virtual void OnSelectedIndexChanged(EventArgs e)
        {
            EventHandler h = SelectedIndexChanged;
            if (h != null) h(this, e);
        }

        internal void OnItemsChanged()
        {
            if (selectedIndex >= items.Count) selectedIndex = -1;
            Invalidate();
        }

        internal void OnItemsCleared()
        {
            if (selectedIndex != -1)
            {
                selectedIndex = -1;
                OnSelectedIndexChanged(EventArgs.Empty);
            }
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            int w = Width, h = Height;
            if (w <= 0 || h <= 0) return;

            Color back = BackColor; if (back.IsEmpty) back = SystemColors.Window;
            Color fore = ForeColor; if (fore.IsEmpty) fore = SystemColors.WindowText;

            using (SolidBrush b = new SolidBrush(back)) g.FillRectangle(b, 0, 0, w, h);

            Color border = Focused ? WallpaperChanger.Theme.Accent : WallpaperChanger.Theme.Border;
            using (Pen p = new Pen(border)) g.DrawRectangle(p, 0, 0, w - 1, h - 1);

            object sel = SelectedItem;
            string text = sel == null ? string.Empty : Convert.ToString(sel);
            TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                                    TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            Color tc = Enabled ? fore : WallpaperChanger.Theme.DisabledText;
            TextRenderer.DrawText(g, text, ShimFonts.For(this), new Rectangle(6, 0, Math.Max(0, w - 26), h), tc, flags);

            int ax = w - 16, ay = h / 2 - 2;
            using (Pen ap = new Pen(tc)) g.DrawLines(ap, new Point[] {
                new Point(ax, ay), new Point(ax + 4, ay + 4), new Point(ax + 8, ay) });
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && Enabled)
            {
                Focus();
                ShowDropDown();
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Down || e.KeyCode == Keys.F4)
            {
                ShowDropDown();
                e.Handled = true;
            }
        }

        public void ShowDropDown()
        {
            if (items.Count == 0) return;
            ComboDropDown d = new ComboDropDown(this);
            int picked = d.ShowAt();
            if (picked >= 0 && picked < items.Count)
                SelectedIndex = picked;
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
        }

        // ---- the item collection ------------------------------------------
        public class ObjectCollection : IEnumerable
        {
            private readonly ComboBox owner;
            internal readonly List<object> inner = new List<object>();

            internal ObjectCollection(ComboBox owner) { this.owner = owner; }

            public int Count { get { return inner.Count; } }

            public object this[int index]
            {
                get { return inner[index]; }
                set { inner[index] = value; owner.OnItemsChanged(); }
            }

            public int Add(object item)
            {
                inner.Add(item);
                owner.OnItemsChanged();
                return inner.Count - 1;
            }

            public void AddRange(object[] items)
            {
                if (items == null) return;
                for (int i = 0; i < items.Length; i++) inner.Add(items[i]);
                owner.OnItemsChanged();
            }

            public void AddRange(ObjectCollection items)
            {
                if (items == null) return;
                inner.AddRange(items.inner);
                owner.OnItemsChanged();
            }

            public void Insert(int index, object item)
            {
                inner.Insert(index, item);
                owner.OnItemsChanged();
            }

            public void Remove(object item)
            {
                if (inner.Remove(item)) owner.OnItemsChanged();
            }

            public void RemoveAt(int index)
            {
                inner.RemoveAt(index);
                owner.OnItemsChanged();
            }

            public void Clear()
            {
                inner.Clear();
                owner.OnItemsCleared();
            }

            public bool Contains(object item) { return inner.Contains(item); }
            public int IndexOf(object item) { return inner.IndexOf(item); }

            public IEnumerator GetEnumerator() { return inner.GetEnumerator(); }
        }

        // ---- the popup list ------------------------------------------------
        private sealed class ComboDropDown
        {
            private const int WM_PAINT = 0x000F;
            private const int WM_ERASEBKGND = 0x0014;
            private const int WM_MOUSEMOVE = 0x0200;
            private const int WM_LBUTTONDOWN = 0x0201;
            private const int WM_LBUTTONUP = 0x0202;
            private const int WM_KEYDOWN = 0x0100;
            private const int WM_MOUSEWHEEL = 0x020A;
            private const int WM_ACTIVATE = 0x0006;
            private const int WM_CLOSE = 0x0010;
            private const int WM_DESTROY = 0x0002;
            private const int VK_RETURN = 0x0D;
            private const int VK_ESCAPE = 0x1B;
            private const int VK_UP = 0x26;
            private const int VK_DOWN = 0x28;
            private const int SWP_SHOWWINDOW = 0x40;

            private readonly ComboBox owner;
            private IntPtr hwnd;
            private Font font;
            private int rowH;
            private int width;
            private int height;
            private int count;
            private int visibleRows;
            private int topIndex;
            private int hot;
            private int chosen = -1;
            private bool done;

            public ComboDropDown(ComboBox owner) { this.owner = owner; }

            public int ShowAt()
            {
                count = owner.Items.Count;
                if (count == 0) return -1;
                font = ShimFonts.For(owner);
                Size sz = TextRenderer.MeasureText("Ag", font);
                rowH = Math.Max(18, sz.Height + 4);

                int maxH = owner.DropDownHeight > 0 ? owner.DropDownHeight : int.MaxValue;
                int fit = maxH == int.MaxValue ? int.MaxValue : Math.Max(1, maxH / rowH);
                int md = owner.MaxDropDownItems > 0 ? owner.MaxDropDownItems : 8;
                visibleRows = Math.Min(count, Math.Min(md, fit));
                if (visibleRows < 1) visibleRows = 1;

                width = owner.DropDownWidth > 0 ? owner.DropDownWidth : owner.Width;
                if (width < 60) width = 60;
                height = visibleRows * rowH + 2;

                hot = owner.SelectedIndex;
                topIndex = 0;
                if (hot >= 0)
                {
                    topIndex = hot;
                    if (topIndex > count - visibleRows) topIndex = Math.Max(0, count - visibleRows);
                }

                Point bottom = owner.PointToScreen(new Point(0, owner.Height));
                Rectangle wa = Screen.FromControl(owner).WorkingArea;
                int x = bottom.X;
                int y = bottom.Y;
                if (y + height > wa.Bottom) y = owner.PointToScreen(Point.Empty).Y - height;
                if (y < wa.Top) y = wa.Top;
                if (x + width > wa.Right) x = wa.Right - width;
                if (x < wa.Left) x = wa.Left;

                hwnd = ShimRawWindow.Create(Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_TOPMOST,
                    unchecked((int)Win32.WS_POPUP), x, y, width, height, WndProc);
                if (hwnd == IntPtr.Zero) return -1;

                try
                {
                    Win32.SetWindowPos(hwnd, new IntPtr(-1), x, y, width, height, SWP_SHOWWINDOW);
                    Win32.SetForegroundWindow(hwnd);
                    Win32.SetFocus(hwnd);
                    Win32.InvalidateRect(hwnd, IntPtr.Zero, false);

                    Win32.MSG msg;
                    while (Win32.GetMessageW(out msg, IntPtr.Zero, 0, 0) > 0)
                    {
                        Win32.TranslateMessage(ref msg);
                        Win32.DispatchMessageW(ref msg);
                    }
                }
                finally
                {
                    if (hwnd != IntPtr.Zero)
                    {
                        try { Win32.DestroyWindow(hwnd); } catch { }
                        hwnd = IntPtr.Zero;
                    }
                }
                return chosen;
            }

            private string ItemText(int i)
            {
                object o = owner.Items[i];
                return o == null ? string.Empty : Convert.ToString(o);
            }

            private int RowAt(int y)
            {
                int i = (y - 1) / rowH;
                if (i < 0 || i >= visibleRows) return -1;
                int idx = topIndex + i;
                if (idx < 0 || idx >= count) return -1;
                return idx;
            }

            private void EnsureVisible(int idx)
            {
                if (idx < topIndex) topIndex = idx;
                if (idx >= topIndex + visibleRows) topIndex = idx - visibleRows + 1;
                if (topIndex < 0) topIndex = 0;
                if (topIndex > count - visibleRows) topIndex = Math.Max(0, count - visibleRows);
            }

            private void MoveHot(int dir)
            {
                if (count == 0) return;
                int i = hot;
                for (int n = 0; n < count; n++)
                {
                    i = (i + dir + count) % count;
                    hot = i;
                    EnsureVisible(i);
                    Win32.InvalidateRect(hwnd, IntPtr.Zero, false);
                    return;
                }
            }

            private void CloseWith(int idx)
            {
                if (done) return;
                done = true;
                chosen = idx;
                if (hwnd != IntPtr.Zero) Win32.DestroyWindow(hwnd);
            }

            private IntPtr WndProc(IntPtr hwndIn, uint msg, IntPtr wParam, IntPtr lParam)
            {
                switch (msg)
                {
                    case WM_PAINT: Paint(hwndIn); return IntPtr.Zero;
                    case WM_ERASEBKGND: return new IntPtr(1);
                    case WM_MOUSEMOVE:
                        {
                            int y = unchecked((short)(((long)lParam >> 16) & 0xFFFF));
                            int r = RowAt(y);
                            if (r >= 0 && r != hot) { hot = r; Win32.InvalidateRect(hwnd, IntPtr.Zero, false); }
                            return IntPtr.Zero;
                        }
                    case WM_LBUTTONDOWN:
                        {
                            int y = unchecked((short)(((long)lParam >> 16) & 0xFFFF));
                            int r = RowAt(y);
                            if (r >= 0) CloseWith(r); else CloseWith(-1);
                            return IntPtr.Zero;
                        }
                    case WM_KEYDOWN:
                        {
                            int vk = (int)((long)wParam & 0xFFFF);
                            if (vk == VK_DOWN) { MoveHot(1); return IntPtr.Zero; }
                            if (vk == VK_UP) { MoveHot(-1); return IntPtr.Zero; }
                            if (vk == VK_RETURN) { CloseWith(hot); return IntPtr.Zero; }
                            if (vk == VK_ESCAPE) { CloseWith(-1); return IntPtr.Zero; }
                            return IntPtr.Zero;
                        }
                    case WM_MOUSEWHEEL:
                        {
                            int delta = unchecked((short)(((long)wParam >> 16) & 0xFFFF));
                            topIndex += delta > 0 ? -1 : 1;
                            if (topIndex < 0) topIndex = 0;
                            if (topIndex > count - visibleRows) topIndex = Math.Max(0, count - visibleRows);
                            Win32.InvalidateRect(hwnd, IntPtr.Zero, false);
                            return IntPtr.Zero;
                        }
                    case WM_ACTIVATE:
                        if ((int)((long)wParam & 0xFFFF) == 0) CloseWith(-1);
                        return IntPtr.Zero;
                    case WM_CLOSE: CloseWith(-1); return IntPtr.Zero;
                    case WM_DESTROY:
                        ShimRawWindow.Release(hwndIn);
                        Win32.PostQuitMessage(0);
                        return IntPtr.Zero;
                    default:
                        return Win32.DefWindowProcW(hwndIn, msg, wParam, lParam);
                }
            }

            private void Paint(IntPtr hwndIn)
            {
                Win32.PAINTSTRUCT ps;
                IntPtr hdc = Win32.BeginPaint(hwndIn, out ps);
                try
                {
                    using (Graphics g = Graphics.FromHdc(hdc))
                    {
                        Color back = WallpaperChanger.Theme.MenuBack;
                        Color fore = WallpaperChanger.Theme.MenuFore;
                        Color hover = WallpaperChanger.Theme.MenuHover;
                        Color sep = WallpaperChanger.Theme.MenuSeparator;

                        using (SolidBrush b = new SolidBrush(back)) g.FillRectangle(b, 0, 0, width, height);

                        for (int i = 0; i < visibleRows; i++)
                        {
                            int idx = topIndex + i;
                            if (idx < 0 || idx >= count) break;
                            int y = 1 + i * rowH;
                            if (idx == hot)
                                using (SolidBrush hb = new SolidBrush(hover)) g.FillRectangle(hb, 1, y, width - 2, rowH);
                            TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                                                    TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
                            TextRenderer.DrawText(g, ItemText(idx), font,
                                new Rectangle(6, y, width - 12, rowH), fore, flags);
                        }

                        using (Pen p = new Pen(sep)) g.DrawRectangle(p, 0, 0, width - 1, height - 1);
                    }
                }
                finally
                {
                    Win32.EndPaint(hwndIn, ref ps);
                }
            }
        }
    }

    // ---------------------------------------------------------------------
    // ToolTip — minimal, stores tooltip text; no popup needed.
    // ---------------------------------------------------------------------
    public class ToolTip : IDisposable
    {
        private readonly Dictionary<Control, string> texts = new Dictionary<Control, string>();

        public int AutoPopDelay { get; set; }
        public int InitialDelay { get; set; }
        public int ReshowDelay { get; set; }
        public bool ShowAlways { get; set; }

        public ToolTip()
        {
            AutoPopDelay = 5000;
            InitialDelay = 500;
            ReshowDelay = 100;
        }

        public void SetToolTip(Control control, string caption)
        {
            if (control == null) return;
            texts[control] = caption ?? string.Empty;
        }

        public string GetToolTip(Control control)
        {
            if (control == null) return string.Empty;
            string s;
            return texts.TryGetValue(control, out s) ? (s ?? string.Empty) : string.Empty;
        }

        public void Hide(Control control) { }
        public void Dispose() { texts.Clear(); }
    }

    // ---------------------------------------------------------------------
    // Small helpers shared by the controls in this file
    // ---------------------------------------------------------------------
    internal static class ShimFonts
    {
        private static Font fallback;

        public static Font For(Control c)
        {
            Font f = c != null ? c.Font : null;
            if (f != null) return f;
            if (fallback == null) fallback = new Font("Microsoft YaHei UI", 9f);
            return fallback;
        }
    }

    internal static class ShimGdi
    {
        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateSolidBrush(uint crColor);

        [DllImport("gdi32.dll")]
        public static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll")]
        public static extern uint SetTextColor(IntPtr hdc, uint crColor);

        [DllImport("gdi32.dll")]
        public static extern uint SetBkColor(IntPtr hdc, uint crColor);
    }
}
