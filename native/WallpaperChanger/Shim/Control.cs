// Control.cs — wf-core
// A minimal, HWND-backed re-implementation of the System.Windows.Forms control
// model used by WallpaperChanger: Control / ControlCollection / CreateParams /
// message dispatch / painting / mouse+keyboard input.
//
// It is deliberately small: no designer support, no AutoScale engine (the
// application does its own DPI scaling through Gfx.S), no layout panels.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;

namespace System.Windows.Forms
{
    // ---------------------------------------------------------------------
    // Interfaces / Message
    // ---------------------------------------------------------------------
    public interface IWin32Window
    {
        IntPtr Handle { get; }
    }

    public interface IMessageFilter
    {
        bool PreFilterMessage(ref Message m);
    }

    public struct Message
    {
        public IntPtr HWnd;
        public int Msg;
        public IntPtr WParam;
        public IntPtr LParam;
        public IntPtr Result;

        public static Message Create(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam)
        {
            Message m;
            m.HWnd = hWnd;
            m.Msg = msg;
            m.WParam = wParam;
            m.LParam = lParam;
            m.Result = IntPtr.Zero;
            return m;
        }

        public override string ToString()
        {
            return "msg=0x" + Msg.ToString("X4") + " hwnd=0x" + HWnd.ToInt64().ToString("X")
                + " wparam=0x" + WParam.ToInt64().ToString("X") + " lparam=0x" + LParam.ToInt64().ToString("X")
                + " result=0x" + Result.ToInt64().ToString("X");
        }
    }

    // ---------------------------------------------------------------------
    // Enums
    // ---------------------------------------------------------------------
    public enum DialogResult
    {
        None = 0,
        OK = 1,
        Cancel = 2,
        Abort = 3,
        Retry = 4,
        Ignore = 5,
        Yes = 6,
        No = 7
    }

    public enum FormBorderStyle
    {
        None = 0,
        FixedSingle = 1,
        Fixed3D = 2,
        FixedDialog = 3,
        Sizable = 4,
        FixedToolWindow = 5,
        SizableToolWindow = 6
    }

    public enum FormStartPosition
    {
        Manual = 0,
        CenterScreen = 1,
        WindowsDefaultLocation = 2,
        WindowsDefaultBounds = 3,
        CenterParent = 4
    }

    public enum FormWindowState
    {
        Normal = 0,
        Minimized = 1,
        Maximized = 2
    }

    public enum AutoScaleMode
    {
        None = 0,
        Font = 1,
        Dpi = 2,
        Inherit = 3
    }

    public enum DockStyle
    {
        None = 0,
        Top = 1,
        Bottom = 2,
        Left = 3,
        Right = 4,
        Fill = 5
    }

    public enum CloseReason
    {
        None = 0,
        WindowsShutDown = 1,
        MdiFormClosing = 2,
        UserClosing = 3,
        TaskManagerClosing = 4,
        FormOwnerClosing = 5,
        ApplicationExitCall = 6
    }

    public enum HighDpiMode
    {
        DpiUnaware = 0,
        SystemAware = 1,
        PerMonitorAware = 2,
        PerMonitorV2 = 3,
        PerMonitorAwareV2 = 3,
        DpiUnawareGdiScaled = 4
    }

    public enum UnhandledExceptionMode
    {
        Automatic = 0,
        ThrowException = 1,
        CatchException = 2
    }

    [Flags]
    public enum Keys
    {
        None = 0,
        KeyCode = 0x0000FFFF,

        Back = 0x08,
        Tab = 0x09,
        Enter = 0x0D,
        ShiftKey = 0x10,
        ControlKey = 0x11,
        AltKey = 0x12,
        Pause = 0x13,
        CapsLock = 0x14,
        Escape = 0x1B,
        Space = 0x20,
        PageUp = 0x21,
        PageDown = 0x22,
        End = 0x23,
        Home = 0x24,
        Left = 0x25,
        Up = 0x26,
        Right = 0x27,
        Down = 0x28,
        Select = 0x29,
        Print = 0x2A,
        Execute = 0x2B,
        PrintScreen = 0x2C,
        Insert = 0x2D,
        Delete = 0x2E,
        Help = 0x2F,

        D0 = 0x30,
        D1 = 0x31,
        D2 = 0x32,
        D3 = 0x33,
        D4 = 0x34,
        D5 = 0x35,
        D6 = 0x36,
        D7 = 0x37,
        D8 = 0x38,
        D9 = 0x39,

        A = 0x41,
        B = 0x42,
        C = 0x43,
        D = 0x44,
        E = 0x45,
        F = 0x46,
        G = 0x47,
        H = 0x48,
        I = 0x49,
        J = 0x4A,
        K = 0x4B,
        L = 0x4C,
        M = 0x4D,
        N = 0x4E,
        O = 0x4F,
        P = 0x50,
        Q = 0x51,
        R = 0x52,
        S = 0x53,
        T = 0x54,
        U = 0x55,
        V = 0x56,
        W = 0x57,
        X = 0x58,
        Y = 0x59,
        Z = 0x5A,

        NumPad0 = 0x60,
        NumPad1 = 0x61,
        NumPad2 = 0x62,
        NumPad3 = 0x63,
        NumPad4 = 0x64,
        NumPad5 = 0x65,
        NumPad6 = 0x66,
        NumPad7 = 0x67,
        NumPad8 = 0x68,
        NumPad9 = 0x69,
        Multiply = 0x6A,
        Add = 0x6B,
        Separator = 0x6C,
        Subtract = 0x6D,
        Decimal = 0x6E,
        Divide = 0x6F,

        F1 = 0x70,
        F2 = 0x71,
        F3 = 0x72,
        F4 = 0x73,
        F5 = 0x74,
        F6 = 0x75,
        F7 = 0x76,
        F8 = 0x77,
        F9 = 0x78,
        F10 = 0x79,
        F11 = 0x7A,
        F12 = 0x7B,

        Shift = 0x00010000,
        Control = 0x00020000,
        Alt = 0x00040000,
        Modifiers = unchecked((int)0xFFFF0000)
    }

    [Flags]
    public enum MouseButtons
    {
        None = 0,
        Left = 0x00100000,
        Right = 0x00200000,
        Middle = 0x00400000,
        XButton1 = 0x00800000,
        XButton2 = 0x01000000
    }

    public enum ScrollOrientation
    {
        VerticalScroll = 0,
        HorizontalScroll = 1
    }

    // ---------------------------------------------------------------------
    // Event args / delegates
    // ---------------------------------------------------------------------
    public class KeyEventArgs : EventArgs
    {
        private readonly Keys keyData;
        private bool handled;

        public KeyEventArgs(Keys keyData)
        {
            this.keyData = keyData;
        }

        public Keys KeyData { get { return keyData; } }
        public Keys KeyCode { get { return keyData & Keys.KeyCode; } }
        public int KeyValue { get { return (int)(keyData & Keys.KeyCode); } }
        public bool Alt { get { return (keyData & Keys.Alt) == Keys.Alt; } }
        public bool Control { get { return (keyData & Keys.Control) == Keys.Control; } }
        public bool Shift { get { return (keyData & Keys.Shift) == Keys.Shift; } }
        public bool Handled { get { return handled; } set { handled = value; } }
        public bool SuppressKeyPress { get; set; }
    }

    public class KeyPressEventArgs : EventArgs
    {
        private readonly char keyChar;
        public KeyPressEventArgs(char keyChar) { this.keyChar = keyChar; }
        public char KeyChar { get { return keyChar; } }
        public bool Handled { get; set; }
    }

    public delegate void KeyEventHandler(object sender, KeyEventArgs e);
    public delegate void KeyPressEventHandler(object sender, KeyPressEventArgs e);

    public class MouseEventArgs : EventArgs
    {
        private readonly MouseButtons button;
        private readonly int clicks;
        private readonly int x;
        private readonly int y;
        private readonly int delta;

        public MouseEventArgs(MouseButtons button, int clicks, int x, int y, int delta)
        {
            this.button = button;
            this.clicks = clicks;
            this.x = x;
            this.y = y;
            this.delta = delta;
        }

        public MouseButtons Button { get { return button; } }
        public int Clicks { get { return clicks; } }
        public int X { get { return x; } }
        public int Y { get { return y; } }
        public int Delta { get { return delta; } }
        public Point Location { get { return new Point(x, y); } }
    }

    public delegate void MouseEventHandler(object sender, MouseEventArgs e);

    public class PaintEventArgs : EventArgs, IDisposable
    {
        private readonly Graphics graphics;
        private readonly Rectangle clipRect;

        public PaintEventArgs(Graphics graphics, Rectangle clipRect)
        {
            this.graphics = graphics;
            this.clipRect = clipRect;
        }

        public Graphics Graphics { get { return graphics; } }
        public Rectangle ClipRectangle { get { return clipRect; } }

        public void Dispose()
        {
        }
    }

    public delegate void PaintEventHandler(object sender, PaintEventArgs e);

    public class FormClosingEventArgs : System.ComponentModel.CancelEventArgs
    {
        private readonly CloseReason closeReason;
        public FormClosingEventArgs(CloseReason closeReason, bool cancel) : base(cancel)
        {
            this.closeReason = closeReason;
        }
        public CloseReason CloseReason { get { return closeReason; } }
    }

    public class FormClosedEventArgs : EventArgs
    {
        private readonly CloseReason closeReason;
        public FormClosedEventArgs(CloseReason closeReason) { this.closeReason = closeReason; }
        public CloseReason CloseReason { get { return closeReason; } }
    }

    public delegate void FormClosingEventHandler(object sender, FormClosingEventArgs e);
    public delegate void FormClosedEventHandler(object sender, FormClosedEventArgs e);

    public class DpiChangedEventArgs : EventArgs
    {
        private readonly int oldDpi;
        private readonly int newDpi;
        public DpiChangedEventArgs(int oldDpi, int newDpi) { this.oldDpi = oldDpi; this.newDpi = newDpi; }
        public int DeviceDpiOld { get { return oldDpi; } }
        public int DeviceDpiNew { get { return newDpi; } }
    }

    public delegate void DpiChangedEventHandler(object sender, DpiChangedEventArgs e);

    public class ScrollEventArgs : EventArgs
    {
        public ScrollEventArgs(ScrollEventType type, int newPosition)
        {
            Type = type;
            NewValue = newPosition;
        }
        public ScrollEventType Type { get; private set; }
        public int NewValue { get; set; }
        public int OldValue { get; set; }
        public ScrollOrientation ScrollOrientation { get; set; }
    }

    public enum ScrollEventType
    {
        SmallDecrement = 0,
        SmallIncrement = 1,
        LargeDecrement = 2,
        LargeIncrement = 3,
        ThumbPosition = 4,
        ThumbTrack = 5,
        First = 6,
        Last = 7,
        EndScroll = 8
    }

    public delegate void ScrollEventHandler(object sender, ScrollEventArgs e);

    // ---------------------------------------------------------------------
    // ControlStyles / CreateParams
    // ---------------------------------------------------------------------
    [Flags]
    public enum ControlStyles
    {
        UserPaint = 0x0001,
        StandardClick = 0x0002,
        Selectable = 0x0004,
        UserMouse = 0x0008,
        SupportsTransparentBackColor = 0x0010,
        Opaque = 0x0040,
        StandardDoubleClick = 0x0800,
        AllPaintingInWmPaint = 0x2000,
        CacheText = 0x4000,
        EnableNotifyMessage = 0x8000,
        DoubleBuffer = 0x00010000,
        OptimizedDoubleBuffer = 0x00020000,
        UseTextForAccessibility = 0x00040000,
        ResizeRedraw = 0x00080000
    }

    [Flags]
    public enum BoundsSpecified
    {
        None = 0,
        X = 1,
        Y = 2,
        Width = 4,
        Height = 8,
        All = 15
    }

    public class CreateParams
    {
        public string ClassName { get; set; }
        public string Caption { get; set; }
        public int Style { get; set; }
        public int ExStyle { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public IntPtr Parent { get; set; }
        public object Param { get; set; }
    }

    // ---------------------------------------------------------------------
    // ControlCollection
    // ---------------------------------------------------------------------
    public class ControlCollection : IEnumerable
    {
        private readonly Control owner;
        private readonly Control[] _unused = null;
        internal readonly List<Control> items = new List<Control>();

        internal ControlCollection(Control owner)
        {
            this.owner = owner;
        }

        public int Count { get { return items.Count; } }

        public Control this[int index] { get { return items[index]; } }

        public Control this[string key]
        {
            get
            {
                for (int i = 0; i < items.Count; i++)
                    if (items[i].Name == key) return items[i];
                return null;
            }
        }

        public void Add(Control value)
        {
            if (value == null) return;
            if (value.parent != null) value.parent.Controls.Remove(value);
            value.parent = owner;
            items.Add(value);
            if (owner.IsHandleCreated) value.CreateHandle();
            value.InheritDpiFromParent();
            if (value.dock != DockStyle.None || owner.HasAnyDockedChild()) owner.PerformDockLayout();
        }

        public void AddRange(Control[] controls)
        {
            if (controls == null) return;
            for (int i = 0; i < controls.Length; i++) Add(controls[i]);
        }

        public void Remove(Control value)
        {
            if (value == null) return;
            if (items.Remove(value))
            {
                if (value.parent == owner) value.parent = null;
                if (value.IsHandleCreated) value.DestroyHandleInternal();
                if (value.dock != DockStyle.None) owner.PerformDockLayout();
            }
        }

        public void RemoveAt(int index)
        {
            if (index < 0 || index >= items.Count) return;
            Remove(items[index]);
        }

        public void Clear()
        {
            for (int i = items.Count - 1; i >= 0; i--) Remove(items[i]);
        }

        public bool Contains(Control c)
        {
            return items.Contains(c);
        }

        public int IndexOf(Control c)
        {
            return items.IndexOf(c);
        }

        public IEnumerator GetEnumerator()
        {
            return items.GetEnumerator();
        }
    }

    // ---------------------------------------------------------------------
    // Control
    // ---------------------------------------------------------------------
    public class Control : IDisposable, IWin32Window, IUiaElement
    {
        // ---- shared handle table ----------------------------------------
        internal static readonly object HandleLock = new object();
        internal static readonly Dictionary<IntPtr, Control> HandleTable = new Dictionary<IntPtr, Control>();

        public static Control FromHandle(IntPtr h)
        {
            if (h == IntPtr.Zero) return null;
            lock (HandleLock)
            {
                Control c;
                if (HandleTable.TryGetValue(h, out c)) return c;
                return null;
            }
        }

        // ---- state -------------------------------------------------------
        internal IntPtr handle;
        internal Control parent;
        private ControlCollection controls;
        private string text = "";
        private string name = "";
        private object tag;
        private int x, y, width = 100, height = 100;
        private bool visible = true;
        private bool enabled = true;
        private bool tabStop = false;
        private int tabIndex = 0;
        private Color backColor = Color.Empty;
        private Color foreColor = Color.Empty;
        private Font font;
        private Cursor cursor;
        private Region region;
        private int deviceDpi = 0;
        private bool disposed;
        private bool creatingHandle;
        private bool externalWindowClass;
        private bool isMouseOver;
        private IntPtr oldWndProc = IntPtr.Zero;
        private int styles;
        private Size minimumSize = Size.Empty;
        private Size maximumSize = Size.Empty;

        // WinForms default for a plain Control is visible; Form hides this.
        internal bool defaultVisible = true;

        private static Font defaultFont;

        public static Font DefaultFont
        {
            get
            {
                if (defaultFont == null) defaultFont = new Font("Microsoft YaHei UI", 9F);
                return defaultFont;
            }
            set { defaultFont = value; }
        }

        public static Keys ModifierKeys
        {
            get
            {
                int m = 0;
                if ((Win32.GetKeyState(0x10) & 0x8000) != 0) m |= (int)Keys.Shift;
                if ((Win32.GetKeyState(0x11) & 0x8000) != 0) m |= (int)Keys.Control;
                if ((Win32.GetKeyState(0x12) & 0x8000) != 0) m |= (int)Keys.Alt;
                return (Keys)m;
            }
        }

        public Control()
        {
            Application.EnsureUiThread();
            styles = (int)(ControlStyles.UserPaint | ControlStyles.StandardClick | ControlStyles.Selectable | ControlStyles.UserMouse);
        }

        // ---- identity / lifetime ----------------------------------------
        public IntPtr Handle
        {
            get
            {
                if (handle == IntPtr.Zero) CreateHandle();
                return handle;
            }
        }

        public bool IsHandleCreated { get { return handle != IntPtr.Zero; } }
        public bool IsDisposed { get { return disposed; } }
        public bool Disposing { get { return disposed; } }

        public string Name { get { return name; } set { name = value ?? ""; } }
        // Localized accessible name/description supplied by the app when no
        // visible Text already names the control.  Uia.cs reads these live.
        public string AccessibleName { get; set; }
        public string AccessibleDescription { get; set; }
        protected string UiaName(string fallback)
        {
            return string.IsNullOrEmpty(AccessibleName) ? (fallback ?? "") : AccessibleName;
        }
        public object Tag { get { return tag; } set { tag = value; } }
        public int TabIndex { get { return tabIndex; } set { tabIndex = value; } }
        public bool TabStop { get { return tabStop; } set { tabStop = value; } }

        public virtual string Text
        {
            get { return text; }
            set
            {
                value = value ?? "";
                if (text == value) return;
                text = value;
                if (handle != IntPtr.Zero) Win32.SetWindowTextW(handle, text);
                OnTextChanged(EventArgs.Empty);
            }
        }

        // ---- bounds ------------------------------------------------------
        public int Left { get { return x; } set { SetBounds(value, y, width, height); } }
        public int Top { get { return y; } set { SetBounds(x, value, width, height); } }
        public int Width { get { return width; } set { SetBounds(x, y, value, height); } }
        public int Height { get { return height; } set { SetBounds(x, y, width, value); } }
        public int Right { get { return x + width; } }
        public int Bottom { get { return y + height; } }

        public Point Location
        {
            get { return new Point(x, y); }
            set { SetBounds(value.X, value.Y, width, height); }
        }

        public Size Size
        {
            get { return new Size(width, height); }
            set { SetBounds(x, y, value.Width, value.Height); }
        }

        public Rectangle Bounds
        {
            get { return new Rectangle(x, y, width, height); }
            set { SetBounds(value.X, value.Y, value.Width, value.Height); }
        }

        public Rectangle ClientRectangle
        {
            get
            {
                int cw, ch;
                GetClientSize(out cw, out ch);
                return new Rectangle(0, 0, cw, ch);
            }
        }

        public Size ClientSize
        {
            get
            {
                int cw, ch;
                GetClientSize(out cw, out ch);
                return new Size(cw, ch);
            }
            set
            {
                // Grow the window so its client area becomes the requested size.
                int cw, ch;
                GetClientSize(out cw, out ch);
                int dw = value.Width - cw;
                int dh = value.Height - ch;
                SetBounds(x, y, width + dw, height + dh);
            }
        }

        private void GetClientSize(out int cw, out int ch)
        {
            if (handle != IntPtr.Zero)
            {
                Win32.RECT rc;
                if (Win32.GetClientRect(handle, out rc))
                {
                    cw = rc.Right - rc.Left;
                    ch = rc.Bottom - rc.Top;
                    return;
                }
            }
            cw = width;
            ch = height;
        }

        public virtual void SetBounds(int x, int y, int width, int height)
        {
            int oldX = this.x, oldY = this.y, oldW = this.width, oldH = this.height;
            bool changed = oldX != x || oldY != y || oldW != width || oldH != height;
            this.x = x;
            this.y = y;
            this.width = width;
            this.height = height;
            if (handle != IntPtr.Zero)
            {
                Win32.SetWindowPos(handle, IntPtr.Zero, x, y, width, height,
                    Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
                // Moving or shrinking a child can leave its old pixels behind in
                // the parent; invalidate the vacated rectangle explicitly so the
                // owner-painted parent repaints it.
                if (changed && parent != null)
                    parent.InvalidateArea(oldX, oldY, oldW, oldH);
            }
            else
            {
                OnLocationChanged(EventArgs.Empty);
                OnSizeChanged(EventArgs.Empty);
                OnResize(EventArgs.Empty);
            }
            OnLayoutChanged();
        }

        public void SetBounds(int x, int y, int width, int height, BoundsSpecified specified)
        {
            SetBounds(x, y, width, height);
        }

        public Size MinimumSize { get { return minimumSize; } set { minimumSize = value; } }
        public Size MaximumSize { get { return maximumSize; } set { maximumSize = value; } }

        public Padding Padding { get; set; }
        public Padding Margin { get; set; }

        internal DockStyle dock = DockStyle.None;
        public DockStyle Dock { get { return dock; } set { if (dock != value) { dock = value; if (parent != null) parent.OnDockChanged(); } } }

        private bool inDockLayout;

        internal bool HasAnyDockedChild()
        {
            if (controls == null) return false;
            for (int i = 0; i < controls.items.Count; i++)
                if (controls.items[i].dock != DockStyle.None) return true;
            return false;
        }

        internal void OnDockChanged()
        {
            if (dock != DockStyle.None || HasAnyDockedChild()) PerformDockLayout();
        }

        // Called when our bounds changed: re-dock children; if we are ourselves
        // docked, tell the parent to re-flow (covers resized Right/Bottom siblings).
        internal void OnLayoutChanged()
        {
            PerformDockLayout();
            if (parent != null && dock != DockStyle.None) parent.PerformDockLayout();
        }

        // Minimal WinForms-like Dock layout: walk children from the last in the
        // collection (front-most in WinForms z-order) to the first, carve space
        // out of the remaining client rectangle, and set the child's bounds.
        // Single Fill child is the common case in WallpaperChanger (PageStack).
        internal void PerformDockLayout()
        {
            if (inDockLayout) return;
            if (controls == null || controls.items.Count == 0) { if (parent != null) parent.PerformDockLayout(); return; }
            bool any = false;
            for (int i = 0; i < controls.items.Count; i++)
                if (controls.items[i].dock != DockStyle.None) { any = true; break; }
            if (!any) return;
            inDockLayout = true;
            try
            {
                int cw, ch;
                GetClientSize(out cw, out ch);
                int left = Padding.Left, top = Padding.Top;
                int right = cw - Padding.Right, bottom = ch - Padding.Bottom;
                for (int i = controls.items.Count - 1; i >= 0; i--)
                {
                    Control c = controls.items[i];
                    // Nested containers lay their own children out on WM_SIZE/SetBounds.
                    DockStyle d = c.dock;
                    if (d == DockStyle.None) continue;
                    int x = left, y = top, w = 0, h = 0;
                    int remW = Math.Max(0, right - left), remH = Math.Max(0, bottom - top);
                    if (d == DockStyle.Fill) { x = left; y = top; w = remW; h = remH; }
                    else if (d == DockStyle.Top) { w = remW; h = c.height; bottom -= h; }
                    else if (d == DockStyle.Bottom) { h = c.height; y = bottom - h; w = remW; bottom -= h; }
                    else if (d == DockStyle.Left) { w = c.width; h = remH; right -= w; }
                    else if (d == DockStyle.Right) { w = c.width; x = right - w; h = remH; right -= w; }
                    if (w < 0) w = 0;
                    if (h < 0) h = 0;
                    if (c.x != x || c.y != y || c.width != w || c.height != h)
                        c.SetBounds(x, y, w, h);
                }
            }
            finally { inDockLayout = false; }
        }

        // ---- visibility / enabled ---------------------------------------
        public bool Visible
        {
            get
            {
                if (!visible) return false;
                if (parent != null && !parent.Visible) return false;
                return true;
            }
            set { SetVisibleCore(value); }
        }

        protected virtual bool ShowWithoutActivation { get { return false; } }

        protected virtual void SetVisibleCore(bool value)
        {
            if (value == visible) return;
            if (value && !disposed && !IsHandleCreated) CreateHandle();
            visible = value;
            if (handle != IntPtr.Zero)
                Win32.ShowWindow(handle, value ? (ShowWithoutActivation ? Win32.SW_SHOWNOACTIVATE : Win32.SW_SHOW) : Win32.SW_HIDE);
            OnVisibleChanged(EventArgs.Empty);
        }

        public bool Enabled
        {
            get { return enabled; }
            set
            {
                if (enabled == value) return;
                enabled = value;
                if (handle != IntPtr.Zero) Win32.EnableWindow(handle, value);
                OnEnabledChanged(EventArgs.Empty);
            }
        }

        // ---- colors / font / cursor ------------------------------------
        public virtual Color BackColor
        {
            get
            {
                if (!backColor.IsEmpty) return backColor;
                if (parent != null) return parent.BackColor;
                return SystemColors.Control;
            }
            set
            {
                if (backColor != value)
                {
                    backColor = value;
                    OnBackColorChanged(EventArgs.Empty);
                    Invalidate();
                }
            }
        }

        public virtual Color ForeColor
        {
            get
            {
                if (!foreColor.IsEmpty) return foreColor;
                if (parent != null) return parent.ForeColor;
                return SystemColors.ControlText;
            }
            set
            {
                if (foreColor != value)
                {
                    foreColor = value;
                    OnForeColorChanged(EventArgs.Empty);
                    Invalidate();
                }
            }
        }

        public virtual Font Font
        {
            get
            {
                if (font != null) return font;
                if (parent != null) return parent.Font;
                return null;
            }
            set
            {
                if (font != value)
                {
                    font = value;
                    OnFontChanged(EventArgs.Empty);
                    Invalidate();
                }
            }
        }

        public virtual Cursor Cursor
        {
            get
            {
                if (cursor != null) return cursor;
                if (parent != null) return parent.Cursor;
                return Cursors.Default;
            }
            set { cursor = value; }
        }

        public Region Region
        {
            get { return region; }
            set
            {
                region = value;
                if (handle != IntPtr.Zero) ApplyRegion();
            }
        }

        private void ApplyRegion()
        {
            if (handle == IntPtr.Zero) return;
            if (region == null)
            {
                Win32.SetWindowRgn(handle, IntPtr.Zero, true);
                return;
            }
            using (Graphics g = Graphics.FromHwnd(handle))
            {
                IntPtr hrgn = region.GetHrgn(g);
                Win32.SetWindowRgn(handle, hrgn, true);
            }
        }

        public int DeviceDpi
        {
            get
            {
                if (deviceDpi > 0) return deviceDpi;
                Control p = parent;
                while (p != null)
                {
                    if (p.deviceDpi > 0) return p.deviceDpi;
                    p = p.parent;
                }
                return 96;
            }
        }

        internal void SetDeviceDpi(int dpi)
        {
            if (dpi > 0) deviceDpi = dpi;
        }

        // True only once some control on this ancestry has a real DPI
        // measurement (from GetDpiForWindow or a DPI message). DeviceDpi's
        // 96 fallback before that is not a measurement and must not be cached
        // on children: the MainForm constructor adds every control before the
        // form has an HWND, and at 150% / 200% the form then resolves to
        // 144 / 192 while children that had cached the 96 fallback kept it
        // for their whole life (tiny text in a full-size window on a fresh
        // launch at non-96 system DPI).
        internal bool HasResolvedDpi
        {
            get
            {
                Control p = this;
                while (p != null)
                {
                    if (p.deviceDpi > 0) return true;
                    p = p.parent;
                }
                return false;
            }
        }

        internal void InheritDpiFromParent()
        {
            if (parent != null && deviceDpi == 0 && parent.HasResolvedDpi)
                deviceDpi = parent.DeviceDpi;
        }

        // ---- tree / z-order ---------------------------------------------
        public Control Parent { get { return parent; } set { } }

        public ControlCollection Controls
        {
            get
            {
                if (controls == null) controls = new ControlCollection(this);
                return controls;
            }
        }

        public Form FindForm()
        {
            Control c = this;
            while (c != null)
            {
                Form f = c as Form;
                if (f != null) return f;
                c = c.parent;
            }
            return null;
        }

        public void BringToFront()
        {
            if (handle != IntPtr.Zero)
                Win32.SetWindowPos(handle, Win32.HWND_TOP, 0, 0, 0, 0,
                    Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
        }

        public void SendToBack()
        {
            if (handle != IntPtr.Zero)
                Win32.SetWindowPos(handle, Win32.HWND_BOTTOM, 0, 0, 0, 0,
                    Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
        }

        // ---- coordinate conversion --------------------------------------
        public Point PointToScreen(Point p)
        {
            if (handle != IntPtr.Zero)
            {
                Win32.POINT pt;
                pt.X = p.X;
                pt.Y = p.Y;
                Win32.ClientToScreen(handle, ref pt);
                return new Point(pt.X, pt.Y);
            }
            Point basePt = parent != null ? parent.PointToScreen(new Point(0, 0)) : new Point(0, 0);
            return new Point(basePt.X + x + p.X, basePt.Y + y + p.Y);
        }

        public Point PointToClient(Point p)
        {
            if (handle != IntPtr.Zero)
            {
                Win32.POINT pt;
                pt.X = p.X;
                pt.Y = p.Y;
                Win32.ScreenToClient(handle, ref pt);
                return new Point(pt.X, pt.Y);
            }
            Point basePt = parent != null ? parent.PointToClient(new Point(0, 0)) : new Point(0, 0);
            return new Point(basePt.X - x + p.X, basePt.Y - y + p.Y);
        }

        public Rectangle RectangleToScreen(Rectangle r)
        {
            Point pt = PointToScreen(new Point(r.X, r.Y));
            return new Rectangle(pt.X, pt.Y, r.Width, r.Height);
        }

        public Rectangle RectangleToClient(Rectangle r)
        {
            Point pt = PointToClient(new Point(r.X, r.Y));
            return new Rectangle(pt.X, pt.Y, r.Width, r.Height);
        }

        // ---- focus --------------------------------------------------------
        public bool CanFocus
        {
            get { return IsHandleCreated && Visible && Enabled; }
        }

        public bool Focused
        {
            get { return handle != IntPtr.Zero && Win32.GetFocus() == handle; }
        }

        public bool ContainsFocus
        {
            get
            {
                if (handle == IntPtr.Zero) return false;
                IntPtr f = Win32.GetFocus();
                if (f == handle) return true;
                Control c = FromHandle(f);
                while (c != null)
                {
                    if (c == this) return true;
                    c = c.parent;
                }
                return false;
            }
        }

        public bool Focus()
        {
            if (!IsHandleCreated) return false;
            Win32.SetFocus(handle);
            return Win32.GetFocus() == handle;
        }

        public void Select()
        {
            if (CanFocus) Focus();
        }

        public bool Capture
        {
            get { return handle != IntPtr.Zero && Win32.GetCapture() == handle; }
            set
            {
                if (value) Win32.SetCapture(handle);
                else Win32.ReleaseCapture();
            }
        }

        // ---- styles -------------------------------------------------------
        protected void SetStyle(ControlStyles flag, bool value)
        {
            if (value) styles |= (int)flag;
            else styles &= ~(int)flag;
        }

        protected bool GetStyle(ControlStyles flag)
        {
            return (styles & (int)flag) != 0;
        }

        public void UpdateStyles()
        {
            if (handle != IntPtr.Zero)
            {
                IntPtr st = Win32.GetWindowLongPtrW(handle, Win32.GWL_STYLE);
                Win32.SetWindowLongPtrW(handle, Win32.GWL_STYLE, st);
            }
        }

        // ---- creation -----------------------------------------------------
        protected virtual CreateParams CreateParams
        {
            get
            {
                CreateParams cp = new CreateParams();
                cp.Caption = text;
                cp.X = x;
                cp.Y = y;
                cp.Width = width;
                cp.Height = height;
                int style = 0;
                if (parent != null)
                {
                    style |= Win32.WS_CHILD;
                    // Without WS_CLIPSIBLINGS a repainting child (notably the
                    // native EDIT for the picker's filter box) can paint over
                    // an adjacent sibling's surface. Real WinForms child
                    // controls carry this style by default.
                    style |= Win32.WS_CLIPSIBLINGS;
                }
                if (this is Form || (controls != null && controls.Count > 0))
                    style |= Win32.WS_CLIPCHILDREN;
                if (visible) style |= Win32.WS_VISIBLE;
                if (tabStop) style |= Win32.WS_TABSTOP;
                cp.Style = style;
                cp.ExStyle = 0;
                if (parent != null) cp.Parent = parent.Handle;
                return cp;
            }
        }

        public void CreateHandle()
        {
            if (handle != IntPtr.Zero) return;
            if (creatingHandle) return;
            creatingHandle = true;
            try
            {
                CreateParams cp = CreateParams;
                string cls = cp.ClassName;
                bool externalClass = !string.IsNullOrEmpty(cls);
                externalWindowClass = externalClass;
                if (!externalClass) cls = ShimWindowProc.ControlClassName;

                ShimWindowProc.EnsureRegistered();

                IntPtr parentHwnd = cp.Parent;
                if (parentHwnd == IntPtr.Zero && parent != null) parentHwnd = parent.Handle;

                GCHandle gc = GCHandle.Alloc(this, GCHandleType.Normal);
                IntPtr hwnd = Win32.CreateWindowExW(
                    unchecked((uint)cp.ExStyle), cls, cp.Caption ?? "", cp.Style,
                    cp.X, cp.Y, cp.Width, cp.Height, parentHwnd, IntPtr.Zero,
                    Win32.GetModuleHandleW(null), GCHandle.ToIntPtr(gc));

                if (hwnd == IntPtr.Zero)
                {
                    gc.Free();
                    throw new InvalidOperationException("CreateHandle failed (class=" + cls + ")");
                }

                if (externalClass)
                {
                    lock (HandleLock) { HandleTable[hwnd] = this; this.handle = hwnd; }
                }
                else if (this.handle == IntPtr.Zero)
                {
                    lock (HandleLock) { HandleTable[hwnd] = this; this.handle = hwnd; }
                }
                gc.Free();

                // Layout can run re-entrantly while CreateWindowExW is still
                // dispatching creation messages: a Dock/Resize pass updates
                // the managed bounds before `handle` is published, so those
                // SetBounds calls take the no-hwnd branch and never reach
                // SetWindowPos. When the constructor returns, the real window
                // can still be at its default 100x100 while Bounds already
                // says 768x572 - and the next PerformDockLayout skips
                // SetBounds because the fields match, freezing the HWND at
                // the wrong size (overview page collapsed to a sliver).
                // Reconcile the real window with the final managed bounds.
                if (!(this is Form))
                {
                    Win32.RECT crc;
                    if (Win32.GetClientRect(hwnd, out crc) &&
                        (crc.Right - crc.Left != width || crc.Bottom - crc.Top != height))
                    {
                        Win32.SetWindowPos(hwnd, IntPtr.Zero, x, y, width, height,
                            Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
                    }
                }

                if (externalClass)
                {
                    oldWndProc = Win32.SetWindowLongPtrW(hwnd, Win32.GWLP_WNDPROC, ShimWindowProc.Pointer);
                }
                else
                {
                    // Self-drawn windows take no text input: detach the thread's
                    // default IME context so an IME never opens over custom-drawn
                    // UI. Native text controls (EDIT) keep theirs and get IME.
                    try { Win32.ImmAssociateContext(hwnd, IntPtr.Zero); } catch { }
                }

                // A handle's own DPI is authoritative. Do not keep a value
                // cached earlier in the control's life: before the first
                // handle exists DeviceDpi can only fall back to 96, and a
                // fresh launch on a 150% / 200% primary monitor would then
                // leave every child frozen at 100% inside a form that sized
                // itself from the real DPI. InheritDpiFromParent no longer
                // caches that fallback, and this refresh fixes any stale
                // value a recreated handle or reparenting could leave behind.
                int d = (int)Win32.GetDpiForWindow(hwnd);
                if (d > 0) deviceDpi = d;
                else if (deviceDpi <= 0 && parent != null) deviceDpi = parent.DeviceDpi;

                OnHandleCreated(EventArgs.Empty);

                if (controls != null)
                {
                    for (int i = 0; i < controls.items.Count; i++)
                    {
                        if (!controls.items[i].IsHandleCreated) controls.items[i].CreateHandle();
                    }
                }

                if (region != null) ApplyRegion();
            }
            finally
            {
                creatingHandle = false;
            }
        }

        internal void DestroyHandleInternal()
        {
            if (handle != IntPtr.Zero) Win32.DestroyWindow(handle);
        }

        public void DestroyHandle()
        {
            DestroyHandleInternal();
        }

        // The application sometimes needs to force WM_PAINT to happen right
        // now (e.g. after a synchronous layout change).
        public void Update()
        {
            if (handle != IntPtr.Zero) Win32.UpdateWindow(handle);
        }

        // ---- invalidation / painting -------------------------------------
        public void Invalidate()
        {
            Invalidate(true);
        }

        public void Invalidate(bool invalidateChildren)
        {
            if (handle == IntPtr.Zero) return;
            Win32.InvalidateRect(handle, IntPtr.Zero, true);
            if (invalidateChildren && controls != null)
                for (int i = 0; i < controls.items.Count; i++) controls.items[i].Invalidate(true);
        }

        public void Invalidate(Rectangle rc)
        {
            if (handle == IntPtr.Zero) return;
            Win32.InvalidateRect(handle, IntPtr.Zero, true);
        }

        public void Invalidate(Rectangle rc, bool invalidateChildren)
        {
            Invalidate(invalidateChildren);
        }

        internal void InvalidateArea(int x, int y, int width, int height)
        {
            if (handle == IntPtr.Zero || width <= 0 || height <= 0) return;
            Win32.RECT rc = new Win32.RECT();
            rc.Left = x;
            rc.Top = y;
            rc.Right = x + width;
            rc.Bottom = y + height;
            unsafe { Win32.InvalidateRect(handle, (IntPtr)(&rc), true); }
        }

        public void Refresh()
        {
            Invalidate(true);
            Update();
        }

        public Graphics CreateGraphics()
        {
            if (handle == IntPtr.Zero) CreateHandle();
            return Graphics.FromHwnd(handle);
        }

        public void DrawToBitmap(Bitmap bitmap, Rectangle targetBounds)
        {
            if (bitmap == null) return;
            int bw = bitmap.Width;
            int bh = bitmap.Height;
            if (bw <= 0 || bh <= 0) return;
            IntPtr screen = Win32.GetDC(IntPtr.Zero);
            if (screen == IntPtr.Zero) return;
            IntPtr memDc = Win32.CreateCompatibleDC(screen);
            IntPtr memBmp = Win32.CreateCompatibleBitmap(screen, bw, bh);
            IntPtr old = Win32.SelectObject(memDc, memBmp);
            Win32.PatBlt(memDc, 0, 0, bw, bh, 0x00FF0062 | 0x00CC0020);
            try
            {
                int flags = Win32.PRF_CLIENT | Win32.PRF_CHILDREN | Win32.PRF_ERASEBKGND;
                Win32.SendMessageW(Handle, Win32.WM_PRINT, memDc, (IntPtr)flags);
                // Copy the rendered HBITMAP into the managed bitmap via GDI+ (no HDC borrow
                // on the GpBitmap: GdipGetImageGraphicsContext is disposed before reading).
                using (Graphics g = Graphics.FromImage(bitmap))
                {
                    IntPtr hdc = g.GetHdc();
                    try
                    {
                        Win32.BitBlt(hdc, 0, 0, bw, bh, memDc, 0, 0, 0x00CC0020);
                        Win32.GdiFlush();
                    }
                    finally
                    {
                        g.ReleaseHdc(hdc);
                    }
                }
            }
            finally
            {
                Win32.SelectObject(memDc, old);
                Win32.DeleteObject(memBmp);
                Win32.DeleteDC(memDc);
                Win32.ReleaseDC(IntPtr.Zero, screen);
            }
        }

        protected virtual void OnPaint(PaintEventArgs e)
        {
        }

        protected virtual void OnPaintBackground(PaintEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(BackColor))
            {
                e.Graphics.FillRectangle(b, ClientRectangle);
            }
        }

        // ---- paint plumbing ----------------------------------------------
        private void WmPaint(ref Message m)
        {
            Win32.PAINTSTRUCT ps;
            IntPtr hdc = Win32.BeginPaint(handle, out ps);
            if (hdc == IntPtr.Zero) { m.Result = IntPtr.Zero; return; }
            try
            {
                PaintDoubleBuffered(hdc);
            }
            finally
            {
                Win32.EndPaint(handle, ref ps);
            }
            m.Result = IntPtr.Zero;
        }

        private void PaintDoubleBuffered(IntPtr hdc)
        {
            int cw, ch;
            GetClientSize(out cw, out ch);
            if (cw <= 0 || ch <= 0) return;

            IntPtr memDc = Win32.CreateCompatibleDC(hdc);
            if (memDc == IntPtr.Zero) return;
            IntPtr bmp = Win32.CreateCompatibleBitmap(hdc, cw, ch);
            IntPtr old = Win32.SelectObject(memDc, bmp);
            try
            {
                using (Graphics g = Graphics.FromHdc(memDc))
                {
                    Exception pex = InvokeOnPaint(g, new Rectangle(0, 0, cw, ch), true);
                    if (pex != null) LastPaintException = pex;
                }
                Win32.BitBlt(hdc, 0, 0, cw, ch, memDc, 0, 0, 0x00CC0020);
            }
            finally
            {
                Win32.SelectObject(memDc, old);
                Win32.DeleteObject(bmp);
                Win32.DeleteDC(memDc);
            }
        }

        // GDI+ caches drawing until GdipFlush / GdipDeleteGraphics (end of the using block),
        // so the caller HDC only receives the pixels after the Graphics object is disposed.
        private Exception InvokeOnPaint(Graphics g, Rectangle clip, bool eraseBackground)
        {
            PaintEventArgs pe = new PaintEventArgs(g, clip);
            try
            {
                if (eraseBackground) OnPaintBackground(pe);
                OnPaint(pe);
            }
            catch (Exception ex)
            {
                Application.RaiseThreadException(ex);
                return ex;
            }
            return null;
        }
        internal Exception LastPaintException;
        private void WmPrint(ref Message m)
        {
            IntPtr hdc = m.WParam;
            int flags = (int)m.LParam.ToInt64();
            if (hdc == IntPtr.Zero) { m.Result = IntPtr.Zero; return; }
            PaintToHdc(hdc, flags, true);
            m.Result = IntPtr.Zero;
        }

        private void WmPrintClient(ref Message m)
        {
            IntPtr hdc = m.WParam;
            int flags = (int)m.LParam.ToInt64();
            if (hdc == IntPtr.Zero) { m.Result = IntPtr.Zero; return; }
            PaintToHdc(hdc, flags, false);
            m.Result = IntPtr.Zero;
        }

        private void PaintToHdc(IntPtr hdc, int flags, bool children)
        {
            int cw, ch;
            GetClientSize(out cw, out ch);
            if (cw <= 0 || ch <= 0) return;

            int saved = Win32.SaveDC(hdc);
            try
            {
                Win32.IntersectClipRect(hdc, 0, 0, cw, ch);
                using (Graphics g = Graphics.FromHdc(hdc))
                {
                    Exception pex = InvokeOnPaint(g, new Rectangle(0, 0, cw, ch), (flags & Win32.PRF_ERASEBKGND) != 0);
                    if (pex != null) LastPaintException = pex;
                }
            }
            finally
            {
                Win32.RestoreDC(hdc, saved);
            }

            if (children && (flags & Win32.PRF_CHILDREN) != 0 && controls != null)
            {
                for (int i = 0; i < controls.items.Count; i++)
                {
                    Control c = controls.items[i];
                    if (c.handle == IntPtr.Zero) continue;
                    if (!c.visible) continue;
                    Win32.POINT oldOrg;
                    Win32.GetViewportOrgEx(hdc, out oldOrg);
                    Win32.SetViewportOrgEx(hdc, oldOrg.X + c.x, oldOrg.Y + c.y, out oldOrg);
                    Win32.SendMessageW(c.handle, Win32.WM_PRINT, hdc, (IntPtr)flags);
                    Win32.POINT dummy;
                    Win32.SetViewportOrgEx(hdc, oldOrg.X, oldOrg.Y, out dummy);
                }
            }
        }

        // ---- message dispatch ---------------------------------------------
        internal void WndProcFromShim(ref Message m) { WndProc(ref m); }

        protected virtual void WndProc(ref Message m)
        {
            uint msg = unchecked((uint)m.Msg);

            // Native UI Automation: hand out the real control provider, never
            // the generic HWND-pane shim.  wParam/lParam are passed through as
            // UiaReturnRawElementProvider requires (MSAA and UIA clients).
            // Only the UIA root object id is answered here; MSAA/other object
            // ids keep the default window procedure so legacy clients are not
            // handed a provider they cannot use.
            if (msg == Win32.WM_GETOBJECT && m.LParam == new IntPtr(-25))
            {
                IntPtr uiaResult;
                if (UiaProvider.HandleWmGetObject(handle, m.WParam, m.LParam, out uiaResult))
                {
                    m.Result = uiaResult;
                    return;
                }
            }

            if (msg == Win32.WM_PAINT) { WmPaint(ref m); return; }
            if (msg == Win32.WM_PRINT) { WmPrint(ref m); return; }
            if (msg == Win32.WM_PRINTCLIENT) { WmPrintClient(ref m); return; }
            if (msg == Win32.WM_ERASEBKGND) { m.Result = (IntPtr)1; return; }

            if (msg == Win32.WM_NCDESTROY)
            {
                UiaProvider.ForgetWindow(handle);
                OnHandleDestroyed(EventArgs.Empty);
                this.handle = IntPtr.Zero;
                DefWndProc(ref m);
                return;
            }

            if (msg == Win32.WM_SIZE)
            {
                int w = Win32.LoWord(m.LParam);
                int h = Win32.HiWord(m.LParam);
                if (this is Form)
                {
                    Win32.RECT r;
                    if (Win32.GetWindowRect(handle, out r))
                    {
                        width = r.Right - r.Left;
                        height = r.Bottom - r.Top;
                    }
                }
                else
                {
                    width = w;
                    height = h;
                }
                OnSizeChanged(EventArgs.Empty);
                OnResize(EventArgs.Empty);
                if (this is Form) ((Form)this).HandleSizeChanged();
                OnLayoutChanged();
                if (externalWindowClass)
                {
                    // Native window classes (EDIT, ComboBox, ...) maintain their
                    // own layout on WM_SIZE: the edit control recomputes its
                    // formatting width so text scrolls only at the real edge.
                    DefWndProc(ref m);
                    return;
                }
                m.Result = IntPtr.Zero;
                return;
            }

            if (msg == Win32.WM_MOVE)
            {
                if (this is Form)
                {
                    Win32.RECT r;
                    if (Win32.GetWindowRect(handle, out r)) { x = r.Left; y = r.Top; }
                }
                else
                {
                    x = Win32.LoWord(m.LParam);
                    y = Win32.HiWord(m.LParam);
                }
                OnLocationChanged(EventArgs.Empty);
                if (externalWindowClass)
                {
                    DefWndProc(ref m);
                    return;
                }
                m.Result = IntPtr.Zero;
                return;
            }

            if (msg == Win32.WM_SETFOCUS)
            {
                OnGotFocus(EventArgs.Empty);
                OnEnter(EventArgs.Empty);
                Invalidate();
                DefWndProc(ref m);
                return;
            }

            if (msg == Win32.WM_KILLFOCUS)
            {
                OnLostFocus(EventArgs.Empty);
                OnLeave(EventArgs.Empty);
                Invalidate();
                DefWndProc(ref m);
                return;
            }

            if (msg == Win32.WM_ENABLE)
            {
                OnEnabledChanged(EventArgs.Empty);
                DefWndProc(ref m);
                return;
            }

            if (msg == Win32.WM_SETCURSOR)
            {
                Cursor cur = this.Cursor;
                if (cur != null && cur.Handle != IntPtr.Zero) Win32.SetCursor(cur.Handle);
                m.Result = (IntPtr)1;
                return;
            }

            if (msg == Win32.WM_MOUSEMOVE)
            {
                if (!isMouseOver)
                {
                    isMouseOver = true;
                    Win32.TRACKMOUSEEVENT t = new Win32.TRACKMOUSEEVENT();
                    t.cbSize = (uint)Marshal.SizeOf(typeof(Win32.TRACKMOUSEEVENT));
                    t.dwFlags = Win32.TME_LEAVE;
                    t.hwndTrack = handle;
                    Win32.TrackMouseEvent(ref t);
                    OnMouseEnter(EventArgs.Empty);
                }
                MouseEventArgs me = MakeMouseArgs(MouseButtons.None, 0, m.LParam, 0);
                OnMouseMove(me);
                m.Result = IntPtr.Zero;
                return;
            }

            if (msg == Win32.WM_MOUSELEAVE)
            {
                isMouseOver = false;
                OnMouseLeave(EventArgs.Empty);
                m.Result = IntPtr.Zero;
                return;
            }

            if (msg == Win32.WM_LBUTTONDOWN) { WmMouseDown(ref m, MouseButtons.Left, 1); return; }
            if (msg == Win32.WM_LBUTTONDBLCLK) { WmMouseDown(ref m, MouseButtons.Left, 2); OnDoubleClick(EventArgs.Empty); return; }
            if (msg == Win32.WM_RBUTTONDOWN) { WmMouseDown(ref m, MouseButtons.Right, 1); return; }
            if (msg == Win32.WM_RBUTTONDBLCLK) { WmMouseDown(ref m, MouseButtons.Right, 2); OnDoubleClick(EventArgs.Empty); return; }
            if (msg == Win32.WM_MBUTTONDOWN) { WmMouseDown(ref m, MouseButtons.Middle, 1); return; }
            if (msg == Win32.WM_MBUTTONDBLCLK) { WmMouseDown(ref m, MouseButtons.Middle, 2); OnDoubleClick(EventArgs.Empty); return; }

            if (msg == Win32.WM_LBUTTONUP) { WmMouseUp(ref m, MouseButtons.Left); return; }
            if (msg == Win32.WM_RBUTTONUP) { WmMouseUp(ref m, MouseButtons.Right); return; }
            if (msg == Win32.WM_MBUTTONUP) { WmMouseUp(ref m, MouseButtons.Middle); return; }

            if (msg == Win32.WM_MOUSEWHEEL)
            {
                int delta = Win32.HiWord(m.WParam);
                Win32.POINT pt;
                pt.X = Win32.LoWord(m.LParam);
                pt.Y = Win32.HiWord(m.LParam);
                Win32.ScreenToClient(handle, ref pt);
                // Windows sends the wheel message only to the focused window.
                // Route it from the control under the cursor up its parent
                // chain, so hovered scrollable panels scroll without focus.
                Win32.POINT screenPt;
                screenPt.X = Win32.LoWord(m.LParam);
                screenPt.Y = Win32.HiWord(m.LParam);
                Control under = FromHandle(Win32.WindowFromPoint(screenPt));
                for (Control c = under; c != null; c = c.parent)
                {
                    if (c.HandleMouseWheel(delta)) { m.Result = IntPtr.Zero; return; }
                }
                OnMouseWheel(new MouseEventArgs(MouseButtons.None, 0, pt.X, pt.Y, delta));
                m.Result = IntPtr.Zero;
                return;
            }

            if (msg == Win32.WM_KEYDOWN || msg == Win32.WM_SYSKEYDOWN)
            {
                KeyEventArgs ke = MakeKeyEventArgs(m.WParam);
                OnKeyDown(ke);
                if (!ke.Handled)
                {
                    if (!ProcessDialogKey(ke.KeyData)) { /* fall through to default */ }
                }
                m.Result = IntPtr.Zero;
                return;
            }

            if (msg == Win32.WM_KEYUP || msg == Win32.WM_SYSKEYUP)
            {
                OnKeyUp(MakeKeyEventArgs(m.WParam));
                m.Result = IntPtr.Zero;
                return;
            }

            if (msg == Win32.WM_CHAR)
            {
                KeyPressEventArgs kp = new KeyPressEventArgs((char)(m.WParam.ToInt64() & 0xFFFF));
                OnKeyPress(kp);
                m.Result = IntPtr.Zero;
                return;
            }

            if (msg == Win32.WM_COMMAND)
            {
                if (m.LParam != IntPtr.Zero)
                {
                    Control child = FromHandle(m.LParam);
                    if (child != null) { child.WndProc(ref m); return; }
                }
                DefWndProc(ref m);
                return;
            }

            if (msg == Win32.WM_CTLCOLOREDIT || msg == Win32.WM_CTLCOLORSTATIC ||
                msg == Win32.WM_CTLCOLORLISTBOX || msg == Win32.WM_CTLCOLORBTN)
            {
                Control child = FromHandle(m.LParam);
                if (child != null && !object.ReferenceEquals(child, this))
                {
                    child.WndProc(ref m);
                    return;
                }
                DefWndProc(ref m);
                return;
            }

            if (msg == Win32.WM_CLOSE)
            {
                Form f = this as Form;
                if (f != null) f.HandleCloseRequest();
                else { }
                m.Result = IntPtr.Zero;
                return;
            }

            // Restart Manager (used by installers to close apps holding files)
            // asks every top-level window whether it may end the session, then
            // sends WM_ENDSESSION. A tray app that hides on ordinary WM_CLOSE
            // must still agree here, otherwise the installer waits for the
            // Restart Manager timeout before it can replace the exe.
            if (msg == Win32.WM_QUERYENDSESSION)
            {
                m.Result = new IntPtr(1);
                return;
            }
            if (msg == Win32.WM_ENDSESSION)
            {
                if (m.WParam != IntPtr.Zero) Application.Exit();
                m.Result = IntPtr.Zero;
                return;
            }

            if (msg == Win32.WM_DPICHANGED)
            {
                int newDpi = Win32.LoWord(m.WParam);
                int oldDpi = deviceDpi;
                if (newDpi > 0) deviceDpi = newDpi;
                // The new DPI has to reach the descendants before OnDpiChanged
                // runs: SyncToCurrentDpi -> LayoutChrome lays the chrome out
                // synchronously, and a control that caches scaled rects in
                // OnSizeChanged (NavRail rows, TitleBar window buttons) would
                // freeze them at the old scale while painting already uses the
                // new fonts. PropagateDpiToChildren still fires the
                // after-parent callbacks once the form has handled the change.
                if (newDpi > 0) SetDescendantDpi(newDpi);
                if (this is Form)
                {
                    Win32.RECT suggested;
                    suggested.Left = 0; suggested.Top = 0; suggested.Right = 0; suggested.Bottom = 0;
                    if (m.LParam != IntPtr.Zero)
                    {
                        suggested = (Win32.RECT)Marshal.PtrToStructure(m.LParam, typeof(Win32.RECT));
                        Win32.SetWindowPos(handle, IntPtr.Zero, suggested.Left, suggested.Top,
                            suggested.Right - suggested.Left, suggested.Bottom - suggested.Top,
                            Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
                    }
                }
                OnDpiChanged(new DpiChangedEventArgs(oldDpi, newDpi));
                PropagateDpiToChildren(newDpi);
                m.Result = IntPtr.Zero;
                return;
            }

            if (msg == Win32.WM_DPICHANGED_AFTERPARENT)
            {
                int d = (int)Win32.GetDpiForWindow(handle);
                if (d <= 0 && parent != null) d = parent.DeviceDpi;
                if (d > 0) deviceDpi = d;
                OnDpiChangedAfterParent(EventArgs.Empty);
                m.Result = IntPtr.Zero;
                return;
            }

            if (msg == Win32.WM_ACTIVATE)
            {
                int lo = Win32.LoWord(m.WParam);
                Form frm = this as Form;
                if (frm != null)
                {
                    if (lo == 0) frm.RaiseDeactivate();
                    else frm.RaiseActivated();
                }
                DefWndProc(ref m);
                return;
            }

            if (msg == Win32.WM_SETTEXT)
            {
                string s = m.LParam == IntPtr.Zero ? "" : Marshal.PtrToStringUni(m.LParam);
                if (s == null) s = "";
                if (text != s)
                {
                    text = s;
                    OnTextChanged(EventArgs.Empty);
                }
                DefWndProc(ref m);
                return;
            }

            if (msg == Win32.WM_GETMINMAXINFO)
            {
                if (m.LParam != IntPtr.Zero)
                {
                    Win32.MINMAXINFO mmi = (Win32.MINMAXINFO)Marshal.PtrToStructure(m.LParam, typeof(Win32.MINMAXINFO));
                    if (!minimumSize.IsEmpty)
                    {
                        mmi.ptMinTrackSize.X = minimumSize.Width;
                        mmi.ptMinTrackSize.Y = minimumSize.Height;
                    }
                    if (!maximumSize.IsEmpty)
                    {
                        mmi.ptMaxTrackSize.X = maximumSize.Width;
                        mmi.ptMaxTrackSize.Y = maximumSize.Height;
                    }
                    Marshal.StructureToPtr(mmi, m.LParam, false);
                    m.Result = IntPtr.Zero;
                    return;
                }
            }

            DefWndProc(ref m);
        }

        private void SetDescendantDpi(int dpi)
        {
            if (controls == null) return;
            for (int i = 0; i < controls.items.Count; i++)
            {
                Control c = controls.items[i];
                c.deviceDpi = dpi;
                c.SetDescendantDpi(dpi);
            }
        }

        private void PropagateDpiToChildren(int dpi)
        {
            if (controls == null) return;
            for (int i = 0; i < controls.items.Count; i++)
            {
                Control c = controls.items[i];
                c.deviceDpi = dpi;
                c.OnDpiChangedAfterParent(EventArgs.Empty);
                c.PropagateDpiToChildren(dpi);
            }
        }

        private void WmMouseDown(ref Message m, MouseButtons button, int clicks)
        {
            Control target = this;
            if (button == MouseButtons.Left) Win32.SetFocus(handle);
            MouseEventArgs me = MakeMouseArgs(button, clicks, m.LParam, 0);
            target.OnMouseDown(me);
            m.Result = IntPtr.Zero;
        }

        private void WmMouseUp(ref Message m, MouseButtons button)
        {
            MouseEventArgs me = MakeMouseArgs(button, 1, m.LParam, 0);
            OnMouseUp(me);
            if (IsInsideClient(m.LParam))
            {
                OnMouseClick(me);
                OnClick(EventArgs.Empty);
            }
            m.Result = IntPtr.Zero;
        }

        private bool IsInsideClient(IntPtr lParam)
        {
            int px = Win32.LoWord(lParam);
            int py = Win32.HiWord(lParam);
            int cw, ch;
            GetClientSize(out cw, out ch);
            return px >= 0 && py >= 0 && px < cw && py < ch;
        }

        private static MouseEventArgs MakeMouseArgs(MouseButtons button, int clicks, IntPtr lParam, int delta)
        {
            return new MouseEventArgs(button, clicks, Win32.LoWord(lParam), Win32.HiWord(lParam), delta);
        }

        private static KeyEventArgs MakeKeyEventArgs(IntPtr wParam)
        {
            Keys key = (Keys)((int)wParam.ToInt64() & 0xFFFF);
            if ((Win32.GetKeyState(0x10) & 0x8000) != 0) key |= Keys.Shift;
            if ((Win32.GetKeyState(0x11) & 0x8000) != 0) key |= Keys.Control;
            if ((Win32.GetKeyState(0x12) & 0x8000) != 0) key |= Keys.Alt;
            return new KeyEventArgs(key);
        }

        protected void DefWndProc(ref Message m)
        {
            if (oldWndProc != IntPtr.Zero)
                m.Result = Win32.CallWindowProcW(oldWndProc, m.HWnd, unchecked((uint)m.Msg), m.WParam, m.LParam);
            else
                m.Result = Win32.DefWindowProcW(m.HWnd, unchecked((uint)m.Msg), m.WParam, m.LParam);
        }

        // ---- keyboard overridables ---------------------------------------
        protected virtual bool IsInputKey(Keys keyData) { return false; }
        protected virtual bool ProcessDialogKey(Keys keyData)
        {
            // A Form is the end of the dialog-key chain; forwarding to itself
            // here recursed until the stack overflowed whenever an unhandled
            // Enter/Escape reached a leaf control.
            if (this is Form) return false;
            Keys code = keyData & Keys.KeyCode;
            if (code == Keys.Enter || code == Keys.Escape || code == Keys.Tab)
            {
                Form f = FindForm();
                if (f != null && !object.ReferenceEquals(f, this)) return f.ProcessDialogKey(keyData);
            }
            return false;
        }

        // ---- events -------------------------------------------------------
        public event EventHandler Click;
        public event EventHandler DoubleClick;
        public event MouseEventHandler MouseDown;
        public event MouseEventHandler MouseUp;
        public event MouseEventHandler MouseMove;
        public event MouseEventHandler MouseClick;
        public event MouseEventHandler MouseWheel;
        public event EventHandler MouseEnter;
        public event EventHandler MouseLeave;
        public event KeyEventHandler KeyDown;
        public event KeyEventHandler KeyUp;
        public event KeyPressEventHandler KeyPress;
        public event PaintEventHandler Paint;
        public event EventHandler Resize;
        public event EventHandler SizeChanged;
        public event EventHandler LocationChanged;
        public event EventHandler Enter;
        public event EventHandler Leave;
        public event EventHandler GotFocus;
        public event EventHandler LostFocus;
        public event EventHandler TextChanged;
        public event EventHandler VisibleChanged;
        public event EventHandler EnabledChanged;
        public event EventHandler HandleCreated;
        public event EventHandler HandleDestroyed;
        public event EventHandler DpiChangedAfterParent;
        public event DpiChangedEventHandler DpiChanged;
        public event EventHandler BackColorChanged;
        public event EventHandler ForeColorChanged;
        public event EventHandler FontChanged;

        protected virtual void OnClick(EventArgs e) { EventHandler h = Click; if (h != null) h(this, e); }
        protected virtual void OnDoubleClick(EventArgs e) { EventHandler h = DoubleClick; if (h != null) h(this, e); }
        protected virtual void OnMouseDown(MouseEventArgs e) { MouseEventHandler h = MouseDown; if (h != null) h(this, e); }
        protected virtual void OnMouseUp(MouseEventArgs e) { MouseEventHandler h = MouseUp; if (h != null) h(this, e); }
        protected virtual void OnMouseMove(MouseEventArgs e) { MouseEventHandler h = MouseMove; if (h != null) h(this, e); }
        protected virtual void OnMouseClick(MouseEventArgs e) { MouseEventHandler h = MouseClick; if (h != null) h(this, e); }
        protected virtual void OnMouseWheel(MouseEventArgs e) { MouseEventHandler h = MouseWheel; if (h != null) h(this, e); }
        // Opt-in hook used by the shim's pointer-routed mouse wheel dispatch.
        protected internal virtual bool HandleMouseWheel(int delta) { return false; }
        protected virtual void OnMouseEnter(EventArgs e) { EventHandler h = MouseEnter; if (h != null) h(this, e); }
        protected virtual void OnMouseLeave(EventArgs e) { EventHandler h = MouseLeave; if (h != null) h(this, e); }
        protected virtual void OnKeyDown(KeyEventArgs e) { KeyEventHandler h = KeyDown; if (h != null) h(this, e); }
        protected virtual void OnKeyUp(KeyEventArgs e) { KeyEventHandler h = KeyUp; if (h != null) h(this, e); }
        protected virtual void OnKeyPress(KeyPressEventArgs e) { KeyPressEventHandler h = KeyPress; if (h != null) h(this, e); }
        protected virtual void OnResize(EventArgs e) { EventHandler h = Resize; if (h != null) h(this, e); }
        protected virtual void OnSizeChanged(EventArgs e) { EventHandler h = SizeChanged; if (h != null) h(this, e); }
        protected virtual void OnLocationChanged(EventArgs e) { EventHandler h = LocationChanged; if (h != null) h(this, e); }
        protected virtual void OnEnter(EventArgs e) { EventHandler h = Enter; if (h != null) h(this, e); }
        protected virtual void OnLeave(EventArgs e) { EventHandler h = Leave; if (h != null) h(this, e); }
        protected virtual void OnGotFocus(EventArgs e) { EventHandler h = GotFocus; if (h != null) h(this, e); }
        protected virtual void OnLostFocus(EventArgs e) { EventHandler h = LostFocus; if (h != null) h(this, e); }
        protected virtual void OnTextChanged(EventArgs e) { EventHandler h = TextChanged; if (h != null) h(this, e); }
        protected virtual void OnVisibleChanged(EventArgs e) { EventHandler h = VisibleChanged; if (h != null) h(this, e); }
        protected virtual void OnEnabledChanged(EventArgs e) { EventHandler h = EnabledChanged; if (h != null) h(this, e); }
        protected virtual void OnHandleCreated(EventArgs e) { EventHandler h = HandleCreated; if (h != null) h(this, e); }
        protected virtual void OnHandleDestroyed(EventArgs e) { EventHandler h = HandleDestroyed; if (h != null) h(this, e); }
        protected virtual void OnDpiChangedAfterParent(EventArgs e) { EventHandler h = DpiChangedAfterParent; if (h != null) h(this, e); }
        protected virtual void OnDpiChanged(DpiChangedEventArgs e) { DpiChangedEventHandler h = DpiChanged; if (h != null) h(this, e); }
        protected virtual void OnBackColorChanged(EventArgs e) { EventHandler h = BackColorChanged; if (h != null) h(this, e); }
        protected virtual void OnForeColorChanged(EventArgs e) { EventHandler h = ForeColorChanged; if (h != null) h(this, e); }
        protected virtual void OnFontChanged(EventArgs e) { EventHandler h = FontChanged; if (h != null) h(this, e); }

        // ---- cross-thread invoke ----------------------------------------
        public bool InvokeRequired
        {
            get { return Thread.CurrentThread.ManagedThreadId != Application.UiThreadId; }
        }

        public object Invoke(Delegate method)
        {
            return Invoke(method, null);
        }

        public object Invoke(Delegate method, params object[] args)
        {
            if (method == null) return null;
            if (!InvokeRequired) return method.DynamicInvoke(args);
            object result = null;
            Exception error = null;
            System.Threading.ManualResetEventSlim done = new System.Threading.ManualResetEventSlim(false);
            Application.PostInvoke(delegate
            {
                try { result = method.DynamicInvoke(args); }
                catch (Exception ex) { error = ex; }
                finally { done.Set(); }
            });
            done.Wait();
            if (error != null) throw error;
            return result;
        }

        public IAsyncResult BeginInvoke(Delegate method)
        {
            return BeginInvoke(method, null);
        }

        public IAsyncResult BeginInvoke(Delegate method, params object[] args)
        {
            ShimAsyncResult ar = new ShimAsyncResult();
            if (method == null) { ar.Completed = true; return ar; }
            Application.PostInvoke(delegate
            {
                try { ar.Result = method.DynamicInvoke(args); }
                catch (Exception ex) { ar.Error = ex; }
                ar.Completed = true;
            });
            return ar;
        }

        public void EndInvoke(IAsyncResult result)
        {
        }

        // ---- disposal -----------------------------------------------------
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (disposed) return;
            disposed = true;
            if (disposing)
            {
                if (handle != IntPtr.Zero)
                {
                    IntPtr h = handle;
                    Win32.DestroyWindow(h);
                    handle = IntPtr.Zero;
                }
                if (controls != null)
                {
                    for (int i = controls.items.Count - 1; i >= 0; i--)
                        controls.items[i].Dispose();
                }
            }
        }

        // ---- UI Automation semantics --------------------------------------
        // A null description means this HWND is paint/layout only and is not
        // exposed as a control in its own right.  Concrete widgets override
        // these methods with their real role, state and command.
        internal virtual UiaInfo UiaDescribe()
        {
            // Paint-only layout containers still answer UIA so the native HWND
            // proxy never replaces them with a generic pane.  Marking them as
            // non-control/non-content lets Control and Content views promote
            // the real widgets underneath.
            UiaInfo i = new UiaInfo(UiaControlType.Pane);
            i.Enabled = Enabled;
            return i;
        }
        internal virtual IList<IUiaElement> UiaVirtualChildren() { return null; }
        internal virtual IList<IUiaElement> UiaSelectedElements() { return null; }
        internal virtual bool UiaInvokeAction() { return false; }
        internal virtual bool UiaToggleAction() { return false; }
        internal virtual bool UiaSetValueAction(string value) { return false; }
        internal virtual bool UiaSelectAction() { return false; }
        internal virtual bool UiaExpandAction() { return false; }
        internal virtual bool UiaCollapseAction() { return false; }
        internal virtual void UiaFocusAction() { if (CanFocus) Focus(); }

        UiaInfo IUiaElement.Describe() { return UiaDescribe(); }
        Rectangle IUiaElement.GetBounds()
        {
            Win32.RECT r;
            if (IsHandleCreated && Win32.GetWindowRect(handle, out r))
                return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
            return RectangleToScreen(ClientRectangle);
        }
        IList<IUiaElement> IUiaElement.GetChildren()
        {
            List<IUiaElement> result = new List<IUiaElement>();
            IList<IUiaElement> virtualKids = UiaVirtualChildren();
            if (virtualKids != null) result.AddRange(virtualKids);
            // Real child controls are separate HWND fragment roots stitched
            // together by UIA Core; only this HWND's virtual children belong here.
            return result;
        }
        private static void CollectUiaChildren(Control container, List<IUiaElement> result)
        {
            if (container.controls == null) return;
            for (int i = 0; i < container.controls.items.Count; i++)
            {
                Control child = container.controls.items[i];
                if (!child.Visible) continue;
                IUiaElement e = child as IUiaElement;
                if (e == null) continue;
                if (e.Describe() != null) result.Add(e);
                else CollectUiaChildren(child, result);
            }
        }
        bool IUiaElement.HasFocus() { return UiaProvider.IsFocused(this); }
        bool IUiaElement.InvokeAction() { return UiaInvokeAction(); }
        bool IUiaElement.ToggleAction() { return UiaToggleAction(); }
        bool IUiaElement.SetValueAction(string value) { return UiaSetValueAction(value); }
        bool IUiaElement.SelectAction() { return UiaSelectAction(); }
        bool IUiaElement.ExpandAction() { return UiaExpandAction(); }
        bool IUiaElement.CollapseAction() { return UiaCollapseAction(); }
        void IUiaElement.FocusAction() { UiaFocusAction(); }
        IList<IUiaElement> IUiaElement.SelectedItems() { return UiaSelectedElements(); }

        // ---- protected internals for Form ---------------------------------
        internal void SetVisibleRaw(bool value)
        {
            visible = value;
            if (handle != IntPtr.Zero) Win32.ShowWindow(handle, value ? Win32.SW_SHOW : Win32.SW_HIDE);
        }

        internal bool visibleField { get { return visible; } }
        internal int xField { get { return x; } }
        internal int yField { get { return y; } }
        internal int widthField { get { return width; } }
        internal int heightField { get { return height; } }
    }

    // ---------------------------------------------------------------------
    // Async result for BeginInvoke
    // ---------------------------------------------------------------------
    internal sealed class ShimAsyncResult : IAsyncResult
    {
        public object AsyncState { get { return null; } }
        public System.Threading.WaitHandle AsyncWaitHandle { get { return null; } }
        public bool CompletedSynchronously { get { return false; } }
        public bool IsCompleted { get { return Completed; } }
        public bool Completed;
        public object Result;
        public Exception Error;
    }

    // ---------------------------------------------------------------------
    // Window class registration + the static wndproc that routes messages
    // to the owning Control.
    // ---------------------------------------------------------------------
    internal static class ShimWindowProc
    {
        public const string ControlClassName = "WallpaperChangerShimControl";

        private static bool registered;
        // Keep the delegate rooted forever: the window class stores a raw
        // function pointer and would call into collected memory otherwise.
        private static readonly Win32.WndProcDelegate procDelegate = StaticWindowProc;
        private static IntPtr procPointer = IntPtr.Zero;
        private static readonly object regLock = new object();

        public static IntPtr Pointer
        {
            get
            {
                EnsureRegistered();
                return procPointer;
            }
        }

        public static void EnsureRegistered()
        {
            if (registered) return;
            lock (regLock)
            {
                if (registered) return;
                procPointer = Marshal.GetFunctionPointerForDelegate(procDelegate);

                Win32.WNDCLASSEXW wc = new Win32.WNDCLASSEXW();
                wc.cbSize = (uint)Marshal.SizeOf(typeof(Win32.WNDCLASSEXW));
                wc.style = Win32.CS_DBLCLKS | Win32.CS_HREDRAW | Win32.CS_VREDRAW;
                wc.lpfnWndProc = procPointer;
                wc.hInstance = Win32.GetModuleHandleW(null);
                wc.hCursor = Win32.LoadCursorW(IntPtr.Zero, (IntPtr)32512);
                wc.hbrBackground = IntPtr.Zero;
                wc.lpszClassName = ControlClassName;
                wc.hIcon = IntPtr.Zero;
                wc.hIconSm = IntPtr.Zero;

                ushort atom = Win32.RegisterClassExW(ref wc);
                if (atom == 0)
                {
                    int err = Marshal.GetLastWin32Error();
                    // ERROR_CLASS_ALREADY_EXISTS = 1410: fine, another load registered it.
                    if (err != 1410) throw new InvalidOperationException("RegisterClassExW failed: " + err);
                }
                registered = true;
            }
        }

        private static IntPtr StaticWindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            if (msg == Win32.WM_NCCREATE)
            {
                Control nc = null;
                try
                {
                    if (lParam != IntPtr.Zero)
                    {
                        GCHandle gch = GCHandle.FromIntPtr(lParam);
                        nc = gch.Target as Control;
                    }
                }
                catch
                {
                }
                if (nc != null)
                {
                    nc.handle = hwnd;
                    lock (Control.HandleLock) Control.HandleTable[hwnd] = nc;
                }
            }

            Control ctl = null;
            lock (Control.HandleLock) Control.HandleTable.TryGetValue(hwnd, out ctl);
            if (ctl == null) return Win32.DefWindowProcW(hwnd, msg, wParam, lParam);

            Message m = Message.Create(hwnd, unchecked((int)msg), wParam, lParam);
            try
            {
                ctl.WndProcFromShim(ref m);
            }
            catch (Exception ex)
            {
                Application.RaiseThreadException(ex);
            }
            if (msg == Win32.WM_NCDESTROY)
            {
                lock (Control.HandleLock)
                {
                    Control cur;
                    if (Control.HandleTable.TryGetValue(hwnd, out cur) && object.ReferenceEquals(cur, ctl))
                        Control.HandleTable.Remove(hwnd);
                }
            }
            return m.Result;
        }
    }

    public struct Padding
    {
        public int Left, Top, Right, Bottom;

        public Padding(int all) { Left = Top = Right = Bottom = all; }
        public Padding(int left, int top, int right, int bottom)
        {
            Left = left; Top = top; Right = right; Bottom = bottom;
        }
        public static Padding Empty { get { return new Padding(0); } }
    }
}

namespace System.Drawing
{
    public static class SystemColors
    {
        public static Color Control { get { return Color.FromArgb(240, 240, 240); } }
        public static Color ControlText { get { return Color.FromArgb(0, 0, 0); } }
        public static Color ControlDark { get { return Color.FromArgb(160, 160, 160); } }
        public static Color ControlDarkDark { get { return Color.FromArgb(105, 105, 105); } }
        public static Color ControlLight { get { return Color.FromArgb(227, 227, 227); } }
        public static Color ControlLightLight { get { return Color.FromArgb(255, 255, 255); } }
        public static Color Window { get { return Color.FromArgb(255, 255, 255); } }
        public static Color WindowText { get { return Color.FromArgb(0, 0, 0); } }
        public static Color Highlight { get { return Color.FromArgb(0, 120, 215); } }
        public static Color HighlightText { get { return Color.FromArgb(255, 255, 255); } }
        public static Color GrayText { get { return Color.FromArgb(109, 109, 109); } }
        public static Color ButtonFace { get { return Color.FromArgb(240, 240, 240); } }
        public static Color ButtonText { get { return Color.FromArgb(0, 0, 0); } }
        public static Color ActiveCaption { get { return Color.FromArgb(153, 180, 209); } }
        public static Color InactiveCaption { get { return Color.FromArgb(191, 205, 219); } }
        public static Color CaptionText { get { return Color.FromArgb(0, 0, 0); } }
        public static Color Info { get { return Color.FromArgb(255, 255, 225); } }
        public static Color InfoText { get { return Color.FromArgb(0, 0, 0); } }
    }
}
