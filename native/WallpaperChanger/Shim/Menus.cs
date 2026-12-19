// Menus.cs — wf-shell
// ContextMenuStrip / ToolStripMenuItem / ToolStripSeparator / NotifyIcon.
// The menu is drawn by us (dark/light theme aware); NotifyIcon uses Shell_NotifyIconW.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;

namespace System.Windows.Forms
{
    // ---------------------------------------------------------------------
    // ToolStripItem / ToolStripMenuItem / ToolStripSeparator
    // ---------------------------------------------------------------------
    public abstract class ToolStripItem : IDisposable
    {
        private string text = string.Empty;
        private bool enabled = true;
        private bool visible = true;
        private bool isChecked;
        private object tag;

        public string Text
        {
            get { return text; }
            set { text = value ?? string.Empty; }
        }

        public bool Enabled
        {
            get { return enabled; }
            set { enabled = value; }
        }

        public bool Visible
        {
            get { return visible; }
            set { visible = value; }
        }

        public bool Checked
        {
            get { return isChecked; }
            set { isChecked = value; }
        }

        public object Tag
        {
            get { return tag; }
            set { tag = value; }
        }

        public string Name { get; set; }

        public event EventHandler Click;

        public void PerformClick()
        {
            if (!enabled || !visible) return;
            EventHandler h = Click;
            if (h != null) h(this, EventArgs.Empty);
        }

        internal virtual bool IsSeparator { get { return false; } }

        public void Dispose()
        {
            Dispose(true);
        }

        protected virtual void Dispose(bool disposing)
        {
        }

        public override string ToString()
        {
            return text;
        }
    }

    public class ToolStripMenuItem : ToolStripItem
    {
        public ToolStripMenuItem()
        {
        }

        public ToolStripMenuItem(string text)
        {
            Text = text;
        }

        public ToolStripMenuItem(string text, EventHandler onClick)
        {
            Text = text;
            if (onClick != null) Click += onClick;
        }

        // Optional submenu (not used by WallpaperChanger, kept for WinForms parity).
        private ToolStripItemCollection dropdownItems;

        public ToolStripItemCollection DropDownItems
        {
            get
            {
                if (dropdownItems == null) dropdownItems = new ToolStripItemCollection();
                return dropdownItems;
            }
        }

        public bool HasDropDownItems
        {
            get { return dropdownItems != null && dropdownItems.Count > 0; }
        }
    }

    public class ToolStripSeparator : ToolStripItem
    {
        internal override bool IsSeparator { get { return true; } }
    }

    public class ToolStripItemCollection : IEnumerable
    {
        private readonly List<ToolStripItem> items = new List<ToolStripItem>();

        public int Count { get { return items.Count; } }

        public ToolStripItem this[int index]
        {
            get { return items[index]; }
            set { items[index] = value; }
        }

        public ToolStripItem Add(ToolStripItem item)
        {
            if (item == null) throw new ArgumentNullException("item");
            items.Add(item);
            return item;
        }

        public ToolStripMenuItem Add(string text)
        {
            ToolStripMenuItem mi = new ToolStripMenuItem(text);
            items.Add(mi);
            return mi;
        }

        public ToolStripMenuItem Add(string text, EventHandler onClick)
        {
            ToolStripMenuItem mi = new ToolStripMenuItem(text, onClick);
            items.Add(mi);
            return mi;
        }

        public void AddRange(ToolStripItem[] itemsToAdd)
        {
            if (itemsToAdd == null) return;
            for (int i = 0; i < itemsToAdd.Length; i++) Add(itemsToAdd[i]);
        }

        public void Insert(int index, ToolStripItem item)
        {
            items.Insert(index, item);
        }

        public void Remove(ToolStripItem item)
        {
            items.Remove(item);
        }

        public void RemoveAt(int index)
        {
            items.RemoveAt(index);
        }

        public void Clear()
        {
            items.Clear();
        }

        public bool Contains(ToolStripItem item)
        {
            return items.Contains(item);
        }

        public int IndexOf(ToolStripItem item)
        {
            return items.IndexOf(item);
        }

        public IEnumerator GetEnumerator()
        {
            return items.GetEnumerator();
        }
    }

    // ---------------------------------------------------------------------
    // ContextMenuStrip — self-drawn themed popup menu
    // ---------------------------------------------------------------------
    public class ContextMenuStrip : IDisposable
    {
        private readonly ToolStripItemCollection items = new ToolStripItemCollection();
        private bool disposed;

        public ContextMenuStrip()
        {
        }

        public ToolStripItemCollection Items { get { return items; } }

        public event EventHandler Opening;
        public event EventHandler Opened;
        public event EventHandler Closed;

        public bool IsDisposed { get { return disposed; } }

        // Called by Theme.ApplyMenuStrip. Our palette is read from Theme at paint time.
        public void ApplyTheme()
        {
        }

        public void Show(Point screenLocation)
        {
            if (disposed) return;
            EventHandler opening = Opening;
            if (opening != null) opening(this, EventArgs.Empty);

            // Snapshot visible items into rows at show time (Opening handlers may have changed them).
            List<ToolStripItem> snapshot = new List<ToolStripItem>();
            foreach (ToolStripItem it in items)
            {
                if (it == null) continue;
                if (!it.Visible) continue;
                snapshot.Add(it);
            }
            if (snapshot.Count == 0) return;

            MenuPopup popup = new MenuPopup(snapshot);
            ToolStripItem chosen = popup.ShowAt(screenLocation);
            EventHandler opened = Opened;
            if (opened != null) opened(this, EventArgs.Empty);
            try
            {
                if (chosen != null && chosen.Enabled) chosen.PerformClick();
            }
            finally
            {
                EventHandler closed = Closed;
                if (closed != null) closed(this, EventArgs.Empty);
            }
        }

        public void Show(Control control, Point point)
        {
            Point screen;
            try { screen = control.PointToScreen(point); }
            catch { screen = point; }
            Show(screen);
        }

        public void Close()
        {
        }

        public void Dispose()
        {
            disposed = true;
        }

        // ---- the actual popup window ------------------------------------

        private sealed class MenuPopup
        {
            private sealed class Row
            {
                public ToolStripItem Item;
                public int Top;
                public int Height;
                public bool Separator;
            }

            private const int SWP_SHOWWINDOW = 0x40;
            private const int WM_ACTIVATE = 0x0006;
            private const int WM_CLOSE = 0x0010;
            private const int WM_DESTROY = 0x0002;
            private const int WM_PAINT = 0x000F;
            private const int WM_ERASEBKGND = 0x0014;
            private const int WM_MOUSEMOVE = 0x0200;
            private const int WM_LBUTTONDOWN = 0x0201;
            private const int WM_LBUTTONUP = 0x0202;
            private const int WM_RBUTTONDOWN = 0x0204;
            private const int WM_RBUTTONUP = 0x0205;
            private const int WM_KEYDOWN = 0x0100;
            private const int WM_CHAR = 0x0102;
            private const int VK_RETURN = 0x0D;
            private const int VK_ESCAPE = 0x1B;
            private const int VK_UP = 0x26;
            private const int VK_DOWN = 0x28;

            private readonly List<ToolStripItem> source;
            private readonly List<Row> rows = new List<Row>();
            private IntPtr hwnd;
            private Font font;
            private int width;
            private int height;
            private int hot = -1;
            private int selected = -1;
            private ToolStripItem chosen;
            private bool done;
            private int scalePct = 100;

            public MenuPopup(List<ToolStripItem> source)
            {
                this.source = source;
            }

            public ToolStripItem ShowAt(Point screenLocation)
            {
                hwnd = ShimRawWindow.Create(
                    Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_TOPMOST,
                    unchecked((int)Win32.WS_POPUP),
                    screenLocation.X, screenLocation.Y, 10, 10, WndProc);
                if (hwnd == IntPtr.Zero) return null;
                try
                {
                    // Identify our own popup so synthesized callbacks (tests) can find it; harmless to Windows.
                    int dpi = (int)Win32.GetDpiForWindow(hwnd);
                    if (dpi <= 0) dpi = 96;
                    scalePct = dpi;
                    // The popup is a raw PerMonitorV2 window: rows are measured
                    // in physical pixels, so the type must be scaled here too.
                    // A point-sized Font stays at 96 DPI under TextRenderer,
                    // which left the text tiny inside 2x-tall rows at 200%.
                    font = new Font("Microsoft YaHei UI", 12f * dpi / 96f,
                        FontStyle.Regular, GraphicsUnit.Pixel);
                    MeasureRows();

                    Rectangle wa = Screen.FromPoint(screenLocation).WorkingArea;
                    int x = screenLocation.X;
                    int y = screenLocation.Y;
                    if (x + width > wa.Right) x = wa.Right - width;
                    if (y + height > wa.Bottom) y = wa.Bottom - height;
                    if (x < wa.Left) x = wa.Left;
                    if (y < wa.Top) y = wa.Top;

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
                    if (font != null) { try { font.Dispose(); } catch { } font = null; }
                }
                return chosen;
            }

            private void MeasureRows()
            {
                int padV = Math.Max(2, scalePct * 4 / 96);
                int itemH = Math.Max(16, scalePct * 26 / 96);
                int sepH = Math.Max(5, scalePct * 8 / 96);
                int textLeft = Math.Max(8, scalePct * 34 / 96);   // check column + left padding
                int rightPad = Math.Max(8, scalePct * 14 / 96);

                int maxText = 0;
                for (int i = 0; i < source.Count; i++)
                {
                    ToolStripItem it = source[i];
                    Row r = new Row();
                    r.Item = it;
                    r.Separator = it is ToolStripSeparator;
                    r.Height = r.Separator ? sepH : itemH;
                    rows.Add(r);
                    if (!r.Separator)
                    {
                        string t = it.Text ?? string.Empty;
                        Size sz = TextRenderer.MeasureText(t, font);
                        if (sz.Width > maxText) maxText = sz.Width;
                    }
                }
                width = Math.Max(Math.Max(120, scalePct * 150 / 96), textLeft + maxText + rightPad);

                int y = padV;
                for (int i = 0; i < rows.Count; i++)
                {
                    rows[i].Top = y;
                    y += rows[i].Height;
                }
                height = y + padV;
            }

            private int RowAt(int x, int y)
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    Row r = rows[i];
                    if (y >= r.Top && y < r.Top + r.Height) return i;
                }
                return -1;
            }

            private void SetHot(int index)
            {
                if (hot == index) return;
                hot = index;
                if (hwnd != IntPtr.Zero) Win32.InvalidateRect(hwnd, IntPtr.Zero, false);
            }

            private void CloseWith(ToolStripItem item)
            {
                if (done) return;
                done = true;
                chosen = item;
                if (hwnd != IntPtr.Zero) Win32.DestroyWindow(hwnd);
            }

            private void MoveSelection(int dir)
            {
                if (rows.Count == 0) return;
                int i = selected;
                for (int n = 0; n < rows.Count; n++)
                {
                    i = (i + dir + rows.Count) % rows.Count;
                    if (!rows[i].Separator && rows[i].Item.Enabled)
                    {
                        selected = i;
                        hot = i;
                        if (hwnd != IntPtr.Zero) Win32.InvalidateRect(hwnd, IntPtr.Zero, false);
                        return;
                    }
                }
            }

            private IntPtr WndProc(IntPtr hwndIn, uint msg, IntPtr wParam, IntPtr lParam)
            {
                switch (msg)
                {
                    case WM_PAINT:
                        Paint(hwndIn);
                        return IntPtr.Zero;
                    case WM_ERASEBKGND:
                        return new IntPtr(1);
                    case WM_MOUSEMOVE:
                        {
                            int x = unchecked((short)((long)lParam & 0xFFFF));
                            int y = unchecked((short)(((long)lParam >> 16) & 0xFFFF));
                            int r = RowAt(x, y);
                            if (r >= 0 && rows[r].Separator) r = -1;
                            if (r >= 0 && !rows[r].Item.Enabled) r = -1;
                            SetHot(r);
                            return IntPtr.Zero;
                        }
                    case WM_LBUTTONDOWN:
                        {
                            int x = unchecked((short)((long)lParam & 0xFFFF));
                            int y = unchecked((short)(((long)lParam >> 16) & 0xFFFF));
                            int r = RowAt(x, y);
                            if (r >= 0 && !rows[r].Separator && rows[r].Item.Enabled)
                            {
                                CloseWith(rows[r].Item);
                            }
                            else if (r < 0)
                            {
                                CloseWith(null);
                            }
                            return IntPtr.Zero;
                        }
                    case WM_RBUTTONDOWN:
                        CloseWith(null);
                        return IntPtr.Zero;
                    case WM_KEYDOWN:
                            int vk = (int)((long)wParam & 0xFFFF);
                        {
                            if (vk == VK_DOWN) { MoveSelection(1); return IntPtr.Zero; }
                            if (vk == VK_UP) { MoveSelection(-1); return IntPtr.Zero; }
                            if (vk == VK_RETURN)
                            {
                                if (selected >= 0 && selected < rows.Count && rows[selected].Item.Enabled) CloseWith(rows[selected].Item);
                                return IntPtr.Zero;
                            }
                            if (vk == VK_ESCAPE) { CloseWith(null); return IntPtr.Zero; }
                            return IntPtr.Zero;
                        }
                    case WM_ACTIVATE:
                        {
                            int what = (int)((long)wParam & 0xFFFF);
                            if (what == 0) CloseWith(null);   // WA_INACTIVE
                            return IntPtr.Zero;
                        }
                    case WM_CLOSE:
                        CloseWith(null);
                        return IntPtr.Zero;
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
                        Color disabled = WallpaperChanger.Theme.DisabledText;

                        using (SolidBrush bg = new SolidBrush(back)) g.FillRectangle(bg, 0, 0, width, height);

                        int padV = Math.Max(2, scalePct * 4 / 96);
                        int textLeft = Math.Max(8, scalePct * 34 / 96);
                        int rightPad = Math.Max(8, scalePct * 14 / 96);

                        for (int i = 0; i < rows.Count; i++)
                        {
                            Row r = rows[i];
                            if (r.Separator)
                            {
                                int ty = r.Top + r.Height / 2;
                                using (Pen p = new Pen(sep)) g.DrawLine(p, textLeft - Math.Max(4, scalePct * 8 / 96), ty, width - rightPad, ty);
                                continue;
                            }
                            if (i == hot || i == selected)
                            {
                                using (SolidBrush hb = new SolidBrush(hover)) g.FillRectangle(hb, 1, r.Top, width - 2, r.Height);
                            }
                            if (r.Item.Checked)
                            {
                                Color ac = WallpaperChanger.Theme.Accent;
                                int d = Math.Max(4, scalePct * 5 / 96);
                                int cx = textLeft - Math.Max(8, scalePct * 16 / 96);
                                int cy = r.Top + (r.Height - d) / 2;
                                using (SolidBrush cb = new SolidBrush(ac)) g.FillEllipse(cb, cx, cy, d, d);
                            }
                            Color c = r.Item.Enabled ? fore : disabled;
                            TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
                            TextRenderer.DrawText(g, r.Item.Text ?? string.Empty, font,
                                new Rectangle(textLeft, r.Top, width - textLeft - rightPad, r.Height), c, flags);
                        }

                        using (Pen border = new Pen(sep)) g.DrawRectangle(border, 0, 0, width - 1, height - 1);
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
    // NotifyIcon — Shell_NotifyIconW tray icon
    // ---------------------------------------------------------------------
    public sealed class NotifyIcon : IDisposable
    {
        private const uint NIM_ADD = 0x00000000;
        private const uint NIM_MODIFY = 0x00000001;
        private const uint NIM_DELETE = 0x00000002;
        private const uint NIM_SETVERSION = 0x00000004;

        private const uint NIF_MESSAGE = 0x00000001;
        private const uint NIF_ICON = 0x00000002;
        private const uint NIF_TIP = 0x00000004;
        private const uint NIF_INFO = 0x00000010;
        private const uint NIF_SHOWTIP = 0x00000080;

        private const uint NIM_CALLBACK_MESSAGE = 0x8001; // WM_APP + 1
        private const uint NOTIFYICON_VERSION_4 = 4;

        private const uint NIN_SELECT = 0x0400;
        private const uint NIN_KEYSELECT = 0x0401;
        private const uint WM_CONTEXTMENU = 0x007B;
        private const uint WM_LBUTTONDOWN = 0x0201;
        private const uint WM_LBUTTONUP = 0x0202;
        private const uint WM_LBUTTONDBLCLK = 0x0203;
        private const uint WM_RBUTTONDOWN = 0x0204;
        private const uint WM_RBUTTONUP = 0x0205;
        private const uint WM_RBUTTONDBLCLK = 0x0206;
        private const uint WM_MOUSEMOVE = 0x0200;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct NOTIFYICONDATAW
        {
            public int cbSize;
            public IntPtr hWnd;
            public uint uID;
            public uint uFlags;
            public uint uCallbackMessage;
            public IntPtr hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
            public uint dwState;
            public uint dwStateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
            public uint uTimeoutOrVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
            public uint dwInfoFlags;
            public Guid guidItem;
            public IntPtr hBalloonIcon;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint RegisterWindowMessageW(string lpString);

        private static readonly uint WM_TASKBARCREATED = RegisterWindowMessageW("TaskbarCreated");

        private Icon icon;
        private string text = string.Empty;
        private bool visible;
        private bool disposed;
        private IntPtr hwnd;
        private ContextMenuStrip contextMenuStrip;
        private bool added;

        public NotifyIcon()
        {
        }

        public Icon Icon
        {
            get { return icon; }
            set
            {
                icon = value;
                if (visible) ModifyIcon();
            }
        }

        public string Text
        {
            get { return text; }
            set
            {
                text = value ?? string.Empty;
                if (visible) ModifyTip();
            }
        }

        public ContextMenuStrip ContextMenuStrip
        {
            get { return contextMenuStrip; }
            set { contextMenuStrip = value; }
        }

        public bool Visible
        {
            get { return visible; }
            set
            {
                if (visible == value) return;
                visible = value;
                if (value) AddIcon();
                else RemoveIcon();
            }
        }

        public object Tag { get; set; }

        public string BalloonTipTitle { get; set; }
        public string BalloonTipText { get; set; }
        public ToolTipIcon BalloonTipIcon { get; set; }

        public event MouseEventHandler MouseClick;
        public event MouseEventHandler MouseDoubleClick;
        public event MouseEventHandler MouseMove;
        public event MouseEventHandler MouseDown;
        public event MouseEventHandler MouseUp;
        public event EventHandler DoubleClick;

        public void ShowBalloonTip(int timeout)
        {
            ShowBalloonTip(timeout, BalloonTipTitle ?? text, BalloonTipText ?? string.Empty, BalloonTipIcon);
        }

        public void ShowBalloonTip(int timeout, string tipTitle, string tipText)
        {
            ShowBalloonTip(timeout, tipTitle, tipText, ToolTipIcon.None);
        }

        public void ShowBalloonTip(int timeout, string tipTitle, string tipText, ToolTipIcon tipIcon)
        {
            if (disposed) return;
            EnsureWindow();
            NOTIFYICONDATAW d = NewData();
            d.uFlags = NIF_INFO;
            d.szInfo = Truncate(tipText ?? string.Empty, 255);
            d.szInfoTitle = Truncate(tipTitle ?? string.Empty, 63);
            d.dwInfoFlags = (uint)tipIcon;
            d.uTimeoutOrVersion = (uint)(timeout < 0 ? 0 : timeout);
            Shell_NotifyIconW(NIM_MODIFY, ref d);
        }

        private static string Truncate(string s, int max)
        {
            if (s == null) return string.Empty;
            return s.Length <= max ? s : s.Substring(0, max);
        }

        private void EnsureWindow()
        {
            if (hwnd != IntPtr.Zero) return;
            hwnd = ShimRawWindow.Create(0, unchecked((int)Win32.WS_POPUP), 0, 0, 0, 0, WndProc);
        }

        private NOTIFYICONDATAW NewData()
        {
            NOTIFYICONDATAW d = new NOTIFYICONDATAW();
            d.cbSize = Marshal.SizeOf(typeof(NOTIFYICONDATAW));
            d.hWnd = hwnd;
            d.uID = 1;
            d.uCallbackMessage = NIM_CALLBACK_MESSAGE;
            d.szTip = Truncate(text, 127);
            d.szInfo = string.Empty;
            d.szInfoTitle = string.Empty;
            d.hIcon = icon != null ? icon.Handle : IntPtr.Zero;
            d.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP;
            return d;
        }

        private void AddIcon()
        {
            if (disposed) return;
            EnsureWindow();
            NOTIFYICONDATAW d = NewData();
            added = Shell_NotifyIconW(NIM_ADD, ref d);
            if (added)
            {
                NOTIFYICONDATAW v = NewData();
                v.uFlags = 0;
                v.uTimeoutOrVersion = NOTIFYICON_VERSION_4;
                Shell_NotifyIconW(NIM_SETVERSION, ref v);
            }
        }

        private void RemoveIcon()
        {
            if (hwnd == IntPtr.Zero) { added = false; return; }
            NOTIFYICONDATAW d = NewData();
            d.uFlags = 0;
            Shell_NotifyIconW(NIM_DELETE, ref d);
            added = false;
        }

        private void ModifyIcon()
        {
            if (hwnd == IntPtr.Zero) return;
            NOTIFYICONDATAW d = NewData();
            Shell_NotifyIconW(NIM_MODIFY, ref d);
        }

        private void ModifyTip()
        {
            if (hwnd == IntPtr.Zero) return;
            NOTIFYICONDATAW d = NewData();
            Shell_NotifyIconW(NIM_MODIFY, ref d);
        }

        private void ShowContextMenu()
        {
            ContextMenuStrip menu = contextMenuStrip;
            if (menu == null) return;
            Win32.POINT p;
            if (!Win32.GetCursorPos(out p)) { p.X = 0; p.Y = 0; }
            menu.Show(new Point(p.X, p.Y));
        }

        private void Raise(MouseEventHandler h, MouseButtons button, int clicks)
        {
            if (h == null) return;
            Win32.POINT p; Win32.GetCursorPos(out p);
            h(this, new MouseEventArgs(button, clicks, p.X, p.Y, 0));
        }

        private IntPtr WndProc(IntPtr hwndIn, uint msg, IntPtr wParam, IntPtr lParam)
        {
            if (WM_TASKBARCREATED != 0 && msg == WM_TASKBARCREATED)
            {
                if (visible)
                {
                    added = false;
                    AddIcon();
                }
                return IntPtr.Zero;
            }
            if (msg != NIM_CALLBACK_MESSAGE) return Win32.DefWindowProcW(hwndIn, msg, wParam, lParam);

            uint evt;
            if (NOTIFYICON_VERSION_4 == 4)
            {
                // In NOTIFYICON_VERSION_4 mode lParam's LOWORD is the notification code.
                evt = (uint)((long)lParam & 0xFFFF);
                // Some older shells still deliver bare WM_* mouse messages; accept both.
                if (evt == 0) evt = (uint)((long)lParam & 0xFFFF);
            }
            else
            {
                evt = (uint)((long)lParam & 0xFFFF);
            }

            switch (evt)
            {
                case WM_CONTEXTMENU:
                    ShowContextMenu();
                    return IntPtr.Zero;
                case NIN_SELECT:
                case NIN_KEYSELECT:
                case WM_LBUTTONUP:
                    Raise(MouseClick, MouseButtons.Left, 1);
                    return IntPtr.Zero;
                case WM_LBUTTONDOWN:
                    Raise(MouseDown, MouseButtons.Left, 1);
                    return IntPtr.Zero;
                case WM_LBUTTONDBLCLK:
                    Raise(MouseDoubleClick, MouseButtons.Left, 2);
                    if (DoubleClick != null) DoubleClick(this, EventArgs.Empty);
                    Raise(MouseClick, MouseButtons.Left, 2);
                    return IntPtr.Zero;
                case WM_RBUTTONDOWN:
                    Raise(MouseDown, MouseButtons.Right, 1);
                    return IntPtr.Zero;
                case WM_MOUSEMOVE:
                    Raise(MouseMove, MouseButtons.None, 0);
                    return IntPtr.Zero;
                default:
                    return IntPtr.Zero;
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (visible) { visible = false; RemoveIcon(); }
            if (hwnd != IntPtr.Zero)
            {
                try { Win32.DestroyWindow(hwnd); } catch { }
                hwnd = IntPtr.Zero;
            }
        }
    }
}
