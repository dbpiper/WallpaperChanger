using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;

namespace WallpaperChanger
{
    internal sealed class ShellMonitor
    {
        public string Id;
        public int Left, Top, Right, Bottom;
    }

    internal sealed class MonitorInfo
    {
        public string Id;
        public string GdiName = "";
        public Rectangle Bounds;
        public bool IsPrimary;
        public int Number;

        public string Key
        {
            get { return Id ?? ""; }
        }

        public bool IsPortrait
        {
            get { return Bounds.Height > Bounds.Width; }
        }
    }

    internal static class DisplayTopology
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MONITORINFOEX
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szDevice;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc,
            IntPtr lprcMonitor, IntPtr dwData);

        [DllImport("user32.dll")]
        private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip,
            MonitorEnumProc lpfnEnum, IntPtr dwData);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFOEX lpmi);

        private sealed class GdiMonitor
        {
            public string Name;
            public Rectangle Bounds;
            public bool Primary;
        }

        private static List<GdiMonitor> EnumerateGdi()
        {
            List<GdiMonitor> result = new List<GdiMonitor>();
            try
            {
                EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate (IntPtr h, IntPtr hdc,
                    IntPtr clip, IntPtr data)
                {
                    MONITORINFOEX mi = new MONITORINFOEX();
                    mi.cbSize = Marshal.SizeOf(typeof(MONITORINFOEX));
                    if (GetMonitorInfoW(h, ref mi))
                    {
                        result.Add(new GdiMonitor
                        {
                            Name = mi.szDevice ?? "",
                            Bounds = Rectangle.FromLTRB(mi.rcMonitor.Left, mi.rcMonitor.Top,
                                mi.rcMonitor.Right, mi.rcMonitor.Bottom),
                            Primary = (mi.dwFlags & 1u) != 0
                        });
                    }
                    return true;
                }, IntPtr.Zero);
            }
            catch
            {
            }
            return result;
        }

        public static List<MonitorInfo> Discover()
        {
            if (TestHooks.MonitorOverride != null)
                return Clone(TestHooks.MonitorOverride);

            List<ShellMonitor> shell = WallpaperEngine.GetMonitorDevices();
            List<GdiMonitor> gdi = EnumerateGdi();
            List<MonitorInfo> result = new List<MonitorInfo>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ShellMonitor sm in shell)
            {
                if (sm == null || string.IsNullOrEmpty(sm.Id) || !seen.Add(sm.Id)) continue;
                Rectangle bounds = Rectangle.FromLTRB(sm.Left, sm.Top, sm.Right, sm.Bottom);
                if (bounds.Width <= 0 || bounds.Height <= 0) continue;

                GdiMonitor match = null;
                foreach (GdiMonitor gm in gdi)
                {
                    if (gm.Bounds == bounds) { match = gm; break; }
                }
                // A shell entry with no active GDI desktop path is a detached
                // or ghost monitor, not something the user can see.
                if (gdi.Count > 0 && match == null) continue;

                result.Add(new MonitorInfo
                {
                    Id = sm.Id,
                    GdiName = match != null ? match.Name : "",
                    Bounds = bounds,
                    IsPrimary = match != null && match.Primary
                });
            }

            Sort(result);
            return result;
        }

        public static List<MonitorInfo> Fake(int count)
        {
            return Fake(count, 0, 0);
        }

        // width/height 0 keeps the default 1920x1080 landscape geometry; a
        // test asks for other sizes to model a rotated screen.
        public static List<MonitorInfo> Fake(int count, int width, int height)
        {
            if (count < 1) count = 1;
            int w = width > 0 ? width : 1920;
            int h = height > 0 ? height : 1080;
            List<MonitorInfo> result = new List<MonitorInfo>();
            for (int i = 0; i < count; i++)
            {
                result.Add(new MonitorInfo
                {
                    Id = "mock-display-" + (i + 1),
                    GdiName = "\\\\.\\DISPLAY" + (i + 1),
                    Bounds = new Rectangle(i * w, 0, w, h),
                    IsPrimary = i == 0,
                    Number = i + 1
                });
            }
            return result;
        }

        public static List<MonitorInfo> Clone(List<MonitorInfo> source)
        {
            List<MonitorInfo> copy = new List<MonitorInfo>();
            if (source == null) return copy;
            foreach (MonitorInfo m in source)
            {
                if (m == null) continue;
                copy.Add(new MonitorInfo
                {
                    Id = m.Id,
                    GdiName = m.GdiName ?? "",
                    Bounds = m.Bounds,
                    IsPrimary = m.IsPrimary,
                    Number = m.Number
                });
            }
            Sort(copy);
            return copy;
        }

        private static void Sort(List<MonitorInfo> list)
        {
            list.Sort(delegate (MonitorInfo a, MonitorInfo b)
            {
                if (a.IsPrimary != b.IsPrimary) return a.IsPrimary ? -1 : 1;
                int c = a.Bounds.X.CompareTo(b.Bounds.X);
                if (c != 0) return c;
                c = a.Bounds.Y.CompareTo(b.Bounds.Y);
                if (c != 0) return c;
                return string.Compare(a.Id, b.Id, StringComparison.OrdinalIgnoreCase);
            });
            for (int i = 0; i < list.Count; i++) list[i].Number = i + 1;
        }
    }

    internal static class DisplayPolicy
    {
        public const int Shared = 0;
        public const int Independent = 1;
        public const int Together = 0;
        public const int Sequential = 1;

        public static void Normalize(ref int mode, ref int update)
        {
            if (mode != Shared && mode != Independent) mode = Shared;
            if (update != Together && update != Sequential) update = Together;
            if (mode == Shared) update = Together;
        }

        public static bool IsIndependent(int mode, WallpaperStyle style, int activeCount)
        {
            return mode == Independent && style != WallpaperStyle.Span && activeCount >= 2;
        }
    }

    // One display's share of the browser-style timeline. The primary
    // display's track is the one exposed through MainForm's existing history
    // properties, so all existing navigation code keeps operating on it.
    internal sealed class DisplayTrack
    {
        public string MonitorId;
        public readonly List<string> History = new List<string>();
        public readonly List<string> Forward = new List<string>();
        public readonly List<string> WorkList = new List<string>();
        public int WorkIndex;
        public string LastApplied = "";
        public int LastTotal;
        public int HistHi = -1;
        public int HistLo = -1;
        public bool Initialized;
        public bool PendingSweep;
        public int SweepDirection = 1;
    }
}
