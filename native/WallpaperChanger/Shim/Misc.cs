// Misc.cs — wf-shell
// Screen / Cursor / Cursors / SystemInformation / ToolTipIcon and a small
// raw-window host shared by the popup windows in Menus.cs / NativeControls.cs.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;

namespace System.Windows.Forms
{
    // ---------------------------------------------------------------------
    // ToolTipIcon (System.Windows.Forms.ToolTipIcon)
    // ---------------------------------------------------------------------
    public enum ToolTipIcon
    {
        None = 0,
        Info = 1,
        Warning = 2,
        Error = 3
    }

    // ---------------------------------------------------------------------
    // Cursor / Cursors
    // ---------------------------------------------------------------------
    public sealed class Cursor : IDisposable
    {
        private readonly IntPtr handle;

        internal Cursor(IntPtr handle)
        {
            this.handle = handle;
        }

        public IntPtr Handle
        {
            get { return handle; }
        }

        public static Cursor Current { get; set; }

        public void Dispose()
        {
            // Cursors are shared system resources (loaded with LoadCursor) — never destroyed.
        }

        public override bool Equals(object obj)
        {
            Cursor other = obj as Cursor;
            return other != null && other.handle == handle;
        }

        public override int GetHashCode()
        {
            return handle.GetHashCode();
        }
    }

    public static class Cursors
    {
        private const int IDC_ARROW = 32512;
        private const int IDC_IBEAM = 32513;
        private const int IDC_WAIT = 32514;
        private const int IDC_CROSS = 32515;
        private const int IDC_UPARROW = 32516;
        private const int IDC_SIZEALL = 32646;
        private const int IDC_SIZENWSE = 32642;
        private const int IDC_SIZENESW = 32643;
        private const int IDC_SIZEWE = 32644;
        private const int IDC_SIZENS = 32645;
        private const int IDC_NO = 32648;
        private const int IDC_HAND = 32649;
        private const int IDC_APPSTARTING = 32650;
        private const int IDC_HELP = 32651;

        public static readonly Cursor Default = Load(IDC_ARROW);
        public static readonly Cursor Arrow = Default;
        public static readonly Cursor IBeam = Load(IDC_IBEAM);
        public static readonly Cursor WaitCursor = Load(IDC_WAIT);
        public static readonly Cursor Cross = Load(IDC_CROSS);
        public static readonly Cursor UpArrow = Load(IDC_UPARROW);
        public static readonly Cursor SizeAll = Load(IDC_SIZEALL);
        public static readonly Cursor SizeNWSE = Load(IDC_SIZENWSE);
        public static readonly Cursor SizeNESW = Load(IDC_SIZENESW);
        public static readonly Cursor SizeWE = Load(IDC_SIZEWE);
        public static readonly Cursor SizeNS = Load(IDC_SIZENS);
        public static readonly Cursor No = Load(IDC_NO);
        public static readonly Cursor Hand = Load(IDC_HAND);
        public static readonly Cursor AppStarting = Load(IDC_APPSTARTING);
        public static readonly Cursor Help = Load(IDC_HELP);

        private static Cursor Load(int id)
        {
            IntPtr h = Win32.LoadCursorW(IntPtr.Zero, (IntPtr)id);
            return new Cursor(h);
        }
    }

    // ---------------------------------------------------------------------
    // Screen
    // ---------------------------------------------------------------------
    public sealed class Screen
    {
        private readonly IntPtr monitor;
        private readonly Rectangle bounds;
        private readonly Rectangle workingArea;
        private readonly string deviceName;
        private readonly bool primary;

        private Screen(IntPtr monitor, Rectangle bounds, Rectangle workingArea, string deviceName, bool primary)
        {
            this.monitor = monitor;
            this.bounds = bounds;
            this.workingArea = workingArea;
            this.deviceName = deviceName ?? string.Empty;
            this.primary = primary;
        }

        public Rectangle Bounds { get { return bounds; } }
        public Rectangle WorkingArea { get { return workingArea; } }
        public string DeviceName { get { return deviceName; } }
        public bool Primary { get { return primary; } }

        public static Screen PrimaryScreen
        {
            get
            {
                Screen[] all = LoadScreens();
                for (int i = 0; i < all.Length; i++) if (all[i].primary) return all[i];
                return all.Length > 0 ? all[0] : FallbackScreen();
            }
        }

        public static Screen[] AllScreens
        {
            get { return (Screen[])LoadScreens().Clone(); }
        }

        public static Screen FromControl(Control control)
        {
            if (control == null) return PrimaryScreen;
            try
            {
                Rectangle r = control.RectangleToScreen(control.ClientRectangle);
                return FromRectangle(r);
            }
            catch
            {
                return PrimaryScreen;
            }
        }

        public static Screen FromRectangle(Rectangle rect)
        {
            Screen[] all = LoadScreens();
            Screen best = null;
            long bestArea = 0;
            for (int i = 0; i < all.Length; i++)
            {
                Rectangle inter = Rectangle.Intersect(all[i].bounds, rect);
                long area = (long)inter.Width * inter.Height;
                if (area > bestArea)
                {
                    bestArea = area;
                    best = all[i];
                }
            }
            if (best != null) return best;
            return FromPoint(rect.Location);
        }

        public static Screen FromPoint(Point point)
        {
            Screen[] all = LoadScreens();
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].bounds.Contains(point)) return all[i];
            }
            return PrimaryScreen;
        }

        public static Screen FromHandle(IntPtr hwnd)
        {
            if (hwnd != IntPtr.Zero)
            {
                Win32.RECT rc;
                if (Win32.GetWindowRect(hwnd, out rc))
                {
                    Rectangle r = Rectangle.FromLTRB(rc.Left, rc.Top, rc.Right, rc.Bottom);
                    if (r.Width > 0 && r.Height > 0) return FromRectangle(r);
                }
                IntPtr mon = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
                Screen[] all = LoadScreens();
                for (int i = 0; i < all.Length; i++) if (all[i].monitor == mon) return all[i];
            }
            return PrimaryScreen;
        }

        public override string ToString()
        {
            return deviceName + " " + bounds.ToString();
        }

        // ---- enumeration -------------------------------------------------

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MONITORINFOEX
        {
            public int cbSize;
            public Win32.RECT rcMonitor;
            public Win32.RECT rcWork;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szDevice;
        }

        private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, IntPtr lprcMonitor, IntPtr dwData);

        [DllImport("user32.dll")]
        private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFOEX lpmi);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        private static readonly object s_lock = new object();
        private static Screen[] s_screens;
        private static List<Screen> s_collect;

        private static Screen[] LoadScreens()
        {
            Screen[] s = s_screens;
            if (s != null) return s;
            lock (s_lock)
            {
                if (s_screens != null) return s_screens;
                List<Screen> list = new List<Screen>();
                s_collect = list;
                try { EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, EnumProc, IntPtr.Zero); }
                catch { }
                finally { s_collect = null; }
                if (list.Count == 0) list.Add(FallbackScreen());
                s_screens = list.ToArray();
                return s_screens;
            }
        }

        private static readonly MonitorEnumProc EnumProc = new MonitorEnumProc(OnMonitor);

        private static bool OnMonitor(IntPtr hMonitor, IntPtr hdc, IntPtr lprc, IntPtr data)
        {
            try
            {
                MONITORINFOEX mi = new MONITORINFOEX();
                mi.cbSize = Marshal.SizeOf(typeof(MONITORINFOEX));
                if (GetMonitorInfoW(hMonitor, ref mi))
                {
                    Rectangle b = Rectangle.FromLTRB(mi.rcMonitor.Left, mi.rcMonitor.Top, mi.rcMonitor.Right, mi.rcMonitor.Bottom);
                    Rectangle w = Rectangle.FromLTRB(mi.rcWork.Left, mi.rcWork.Top, mi.rcWork.Right, mi.rcWork.Bottom);
                    string name = mi.szDevice;
                    bool prim = (mi.dwFlags & 1u) != 0;
                    List<Screen> l = s_collect;
                    if (l != null) l.Add(new Screen(hMonitor, b, w, name, prim));
                }
            }
            catch { }
            return true;
        }

        private static Screen FallbackScreen()
        {
            int vx = Win32.GetSystemMetrics(76); // SM_XVIRTUALSCREEN
            int vy = Win32.GetSystemMetrics(77);
            int vw = Win32.GetSystemMetrics(78);
            int vh = Win32.GetSystemMetrics(79);
            if (vw <= 0 || vh <= 0)
            {
                vx = 0; vy = 0;
                vw = Win32.GetSystemMetrics(0); // SM_CXSCREEN
                vh = Win32.GetSystemMetrics(1);
            }
            Rectangle r = new Rectangle(vx, vy, vw, vh);
            return new Screen(IntPtr.Zero, r, r, "DISPLAY", true);
        }
    }

    // ---------------------------------------------------------------------
    // SystemInformation
    // ---------------------------------------------------------------------
    public static class SystemInformation
    {
        private const int SM_CXSCREEN = 0;
        private const int SM_CYSCREEN = 1;
        private const int SM_CXVSCROLL = 2;
        private const int SM_CYHSCROLL = 3;
        private const int SM_CYCAPTION = 4;
        private const int SM_CXBORDER = 5;
        private const int SM_CYBORDER = 6;
        private const int SM_CXEDGE = 45;
        private const int SM_CYEDGE = 46;
        private const int SM_CXSMICON = 49;
        private const int SM_CYSMICON = 50;
        private const int SM_CXICON = 11;
        private const int SM_CYICON = 12;
        private const int SM_MOUSEPRESENT = 19;
        private const int SM_CXSIZE = 30;
        private const int SM_CYSIZE = 31;
        private const int SM_CXFRAME = 32;
        private const int SM_CYFRAME = 33;

        public static int VerticalScrollBarWidth { get { return Win32.GetSystemMetrics(SM_CXVSCROLL); } }
        public static int HorizontalScrollBarHeight { get { return Win32.GetSystemMetrics(SM_CYHSCROLL); } }
        public static int CaptionHeight { get { return Win32.GetSystemMetrics(SM_CYCAPTION); } }
        public static int BorderSize { get { return Win32.GetSystemMetrics(SM_CXBORDER); } }
        public static int SizingBorderWidth { get { return Win32.GetSystemMetrics(SM_CXFRAME); } }
        public static Size PrimaryMonitorSize { get { return new Size(Win32.GetSystemMetrics(SM_CXSCREEN), Win32.GetSystemMetrics(SM_CYSCREEN)); } }
        public static Size SmallIconSize { get { return new Size(Win32.GetSystemMetrics(SM_CXSMICON), Win32.GetSystemMetrics(SM_CYSMICON)); } }
        public static Size IconSize { get { return new Size(Win32.GetSystemMetrics(SM_CXICON), Win32.GetSystemMetrics(SM_CYICON)); } }
        public static bool MousePresent { get { return Win32.GetSystemMetrics(SM_MOUSEPRESENT) != 0; } }
        public static bool UserInteractive { get { return true; } }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        public static Rectangle VirtualScreen
        {
            get
            {
                int x = Win32.GetSystemMetrics(76);
                int y = Win32.GetSystemMetrics(77);
                int w = Win32.GetSystemMetrics(78);
                int h = Win32.GetSystemMetrics(79);
                if (w <= 0 || h <= 0)
                {
                    w = Win32.GetSystemMetrics(SM_CXSCREEN);
                    h = Win32.GetSystemMetrics(SM_CYSCREEN);
                    x = 0; y = 0;
                }
                return new Rectangle(x, y, w, h);
            }
        }

        public static Rectangle WorkingArea { get { return Screen.PrimaryScreen.WorkingArea; } }

        [DllImport("user32.dll")]
        private static extern uint GetDoubleClickTime();

        public static int DoubleClickTime { get { return (int)GetDoubleClickTime(); } }
        public static int MouseWheelScrollLines { get { return 3; } }

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int nIndex);
    }

    // ---------------------------------------------------------------------
    // ShimRawWindow — tiny shared host for owned popup windows
    // (the menu popup in Menus.cs and the combo-dropdown in NativeControls.cs).
    // One private window class; an instance delegates its wndproc to a Proc.
    // ---------------------------------------------------------------------
    internal static class ShimRawWindow
    {
        internal delegate IntPtr Proc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

        private const string ClassName = "WallpaperChangerShimPopup";
        private static readonly Dictionary<IntPtr, Proc> s_procs = new Dictionary<IntPtr, Proc>();
        private static Win32.WndProcDelegate s_entry;
        private static bool s_registered;
        private static IntPtr s_hinstance;

        internal static IntPtr Create(int exStyle, int style, int x, int y, int w, int h, Proc proc)
        {
            EnsureClass();
            IntPtr hwnd = Win32.CreateWindowExW((uint)exStyle, ClassName, "", style, x, y, w, h,
                IntPtr.Zero, IntPtr.Zero, s_hinstance, IntPtr.Zero);
            if (hwnd != IntPtr.Zero) s_procs[hwnd] = proc;
            return hwnd;
        }

        internal static void Release(IntPtr hwnd)
        {
            s_procs.Remove(hwnd);
        }

        private static void EnsureClass()
        {
            if (s_registered) return;
            s_hinstance = Win32.GetModuleHandleW(null);
            s_entry = Entry;
            Win32.WNDCLASSEXW wc = new Win32.WNDCLASSEXW();
            wc.cbSize = (uint)Marshal.SizeOf(typeof(Win32.WNDCLASSEXW));
            wc.style = 0;
            wc.lpfnWndProc = Marshal.GetFunctionPointerForDelegate(s_entry);
            wc.cbClsExtra = 0;
            wc.cbWndExtra = 0;
            wc.hInstance = s_hinstance;
            wc.hIcon = IntPtr.Zero;
            wc.hCursor = Win32.LoadCursorW(IntPtr.Zero, (IntPtr)32512);
            wc.hbrBackground = IntPtr.Zero;
            wc.lpszMenuName = null;
            wc.lpszClassName = ClassName;
            wc.hIconSm = IntPtr.Zero;
            Win32.RegisterClassExW(ref wc);
            s_registered = true;
        }

        private static IntPtr Entry(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            Proc proc;
            if (s_procs.TryGetValue(hwnd, out proc))
            {
                try { return proc(hwnd, msg, wParam, lParam); }
                catch { return IntPtr.Zero; }
            }
            return Win32.DefWindowProcW(hwnd, msg, wParam, lParam);
        }
    }
}
