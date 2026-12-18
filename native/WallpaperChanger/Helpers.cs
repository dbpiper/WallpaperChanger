using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace WallpaperChanger
{
    // Launches this same program as a short-lived helper. Under the AOT /
    // apphost exe Environment.ProcessPath is WallpaperChanger.exe itself; when
    // the JIT debug build is started as "dotnet WallpaperChanger.dll" it is
    // dotnet.exe, which needs the dll path in front of the helper arguments.
    internal static class SelfHost
    {
        public static ProcessStartInfo Create(params string[] args)
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            string exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe))
                exe = Process.GetCurrentProcess().MainModule.FileName;
            psi.FileName = exe;
            string dll = Path.Combine(AppContext.BaseDirectory, "WallpaperChanger.dll");
            if (string.Equals(Path.GetFileNameWithoutExtension(exe), "dotnet",
                    StringComparison.OrdinalIgnoreCase) && File.Exists(dll))
                psi.ArgumentList.Add(dll);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            for (int i = 0; i < args.Length; i++) psi.ArgumentList.Add(args[i]);
            return psi;
        }
    }

    // Startup-folder shortcut management (delete the .lnk to disable).
    public static class AutoStartHelper
    {
        // Test seam: only ever set through reflection by the test harness, so
        // the shortcut writer can be exercised against a scratch folder.
        private static string lnkPathOverride = null;

        private static string LnkPath
        {
            get
            {
                if (!string.IsNullOrEmpty(lnkPathOverride)) return lnkPathOverride;
                string startup = AppPaths.KnownFolder(Environment.SpecialFolder.Startup);
                return Path.Combine(startup, "WallpaperChanger.lnk");
            }
        }

        public static bool AutoStartExists()
        {
            try { return File.Exists(LnkPath); }
            catch { return false; }
        }

        // True only when the Startup shortcut already targets THIS executable
        // with the tray argument. AutoStartExists() alone is not enough for
        // the UI checkbox: a shortcut left behind by another copy (installed
        // build, portable build, test copy) must not make this copy believe
        // autostart is on -- SaveFromUi would turn that into auto_start=1 and
        // the next start would silently repoint the user's shortcut here.
        public static bool AutoStartPointsHere()
        {
            try
            {
                string lnk = LnkPath;
                if (!File.Exists(lnk)) return false;
                ProcessStartInfo psi = MakeHelperInfo("/lnkcheck", lnk, Application.ExecutablePath);
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return false;
                    if (!p.WaitForExit(8000))
                    {
                        try { p.Kill(); } catch { }
                        return false;
                    }
                    return p.ExitCode == 0;
                }
            }
            catch { return false; }
        }

        // Passed by the Startup shortcut so the program comes up in the tray
        // instead of dropping a window in the middle of the screen at boot.
        public const string TrayArgument = "/tray";

        public static void SetAutoStart(bool enable)
        {
            try
            {
                string lnk = LnkPath;
                if (!enable)
                {
                    if (File.Exists(lnk)) File.Delete(lnk);
                    return;
                }
                ProcessStartInfo psi = MakeHelperInfo("/lnkset", lnk, Application.ExecutablePath);
                using (Process p = Process.Start(psi))
                {
                    if (p != null) p.WaitForExit(8000);
                }
            }
            catch
            {
            }
        }

        private static ProcessStartInfo MakeHelperInfo(params string[] args)
        {
            return SelfHost.Create(args);
        }

        // Entry point for the short-lived shell-link helpers. IShellLinkW lives
        // in the shell stack: creating it maps shell32/windows.storage (and
        // their proxy stubs) into the calling process for its whole lifetime.
        // The tray process therefore only spawns these helpers; the DLLs die
        // with the child.
        internal static int RunHelper(string[] args)
        {
            if (args == null || args.Length < 2) return 2;
            string mode = args[0] ?? "";
            if (mode.Equals("/lnkcheck", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Length < 3) return 2;
                return ShortcutMatchesInProcess(args[1], args[2]) ? 0 : 1;
            }
            if (mode.Equals("/lnkset", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Length < 3) return 2;
                SetAutoStartInProcess(args[1], args[2]);
                return 0;
            }
            return 2;
        }

        // Rewrite only when the shortcut is missing or stale (old install
        // without the tray argument, or a moved executable).
        private static void SetAutoStartInProcess(string lnk, string exe)
        {
            try
            {
                if (ShortcutMatchesInProcess(lnk, exe)) return;
                IntPtr link = CreateShellLink();
                if (link == IntPtr.Zero) return;
                try
                {
                    if (ShellLinkSetPath(link, exe) != 0) return;
                    ShellLinkSetWorkingDirectory(link, Path.GetDirectoryName(exe));
                    ShellLinkSetArguments(link, TrayArgument);
                    ShellLinkSetDescription(link, "WallpaperChanger auto rotate");

                    IntPtr persist = ShellLinkQueryInterface(link, IID_IPersistFile);
                    if (persist == IntPtr.Zero) return;
                    try
                    {
                        PersistFileSave(persist, lnk);
                    }
                    finally
                    {
                        ComRelease(persist);
                    }
                }
                finally
                {
                    ComRelease(link);
                }
            }
            catch
            {
            }
        }

        // True when an existing shortcut already points at this executable
        // with the tray argument.
        private static bool ShortcutMatchesInProcess(string lnk, string exe)
        {
            if (!File.Exists(lnk)) return false;
            try
            {
                IntPtr link = CreateShellLink();
                if (link == IntPtr.Zero) return false;
                try
                {
                    IntPtr persist = ShellLinkQueryInterface(link, IID_IPersistFile);
                    if (persist == IntPtr.Zero) return false;
                    try
                    {
                        if (PersistFileLoad(persist, lnk) != 0) return false;
                    }
                    finally
                    {
                        ComRelease(persist);
                    }

                    string target = ShellLinkGetPath(link);
                    string arguments = ShellLinkGetArguments(link);
                    return string.Equals(target, exe, StringComparison.OrdinalIgnoreCase)
                        && string.Equals((arguments ?? "").Trim(), TrayArgument, StringComparison.OrdinalIgnoreCase);
                }
                finally
                {
                    ComRelease(link);
                }
            }
            catch
            {
                return false;
            }
        }

        // ---- NativeAOT-safe shell-link COM interop -------------------------
        // The old WScript.Shell (IDispatch) path needs reflection and silently
        // fails under NativeAOT (IL2072/IL2075). Call IShellLinkW / IPersistFile
        // directly through their vtables instead.

        private const int CLSCTX_INPROC_SERVER = 0x1;

        private static readonly Guid CLSID_ShellLink =
            new Guid("00021401-0000-0000-C000-000000000046");
        private static readonly Guid IID_IShellLinkW =
            new Guid("000214F9-0000-0000-C000-000000000046");
        private static readonly Guid IID_IPersistFile =
            new Guid("0000010b-0000-0000-C000-000000000046");

        [DllImport("ole32.dll")]
        private static extern int CoCreateInstance(ref Guid rclsid, IntPtr pUnkOuter,
            int dwClsContext, ref Guid riid, out IntPtr ppv);

        private static IntPtr CreateShellLink()
        {
            Guid clsid = CLSID_ShellLink;
            Guid iid = IID_IShellLinkW;
            IntPtr ppv;
            int hr = CoCreateInstance(ref clsid, IntPtr.Zero, CLSCTX_INPROC_SERVER, ref iid, out ppv);
            return hr == 0 ? ppv : IntPtr.Zero;
        }

        private static IntPtr VtableEntry(IntPtr self, int slot)
        {
            IntPtr vtbl = Marshal.ReadIntPtr(self);
            return Marshal.ReadIntPtr(vtbl, slot * IntPtr.Size);
        }

        private static unsafe void ComRelease(IntPtr self)
        {
            if (self == IntPtr.Zero) return;
            var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint>)VtableEntry(self, 2);
            fn(self);
        }

        private static unsafe IntPtr ShellLinkQueryInterface(IntPtr self, Guid iid)
        {
            Guid want = iid;
            IntPtr ppv;
            var fn = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)VtableEntry(self, 0);
            int hr = fn(self, &want, &ppv);
            return hr == 0 ? ppv : IntPtr.Zero;
        }

        private static unsafe int ShellLinkSetString(IntPtr self, int slot, string value)
        {
            fixed (char* p = value ?? "")
            {
                var fn = (delegate* unmanaged[Stdcall]<IntPtr, char*, int>)VtableEntry(self, slot);
                return fn(self, p);
            }
        }

        private static int ShellLinkSetPath(IntPtr self, string value) { return ShellLinkSetString(self, 20, value); }
        private static int ShellLinkSetDescription(IntPtr self, string value) { return ShellLinkSetString(self, 7, value); }
        private static int ShellLinkSetWorkingDirectory(IntPtr self, string value) { return ShellLinkSetString(self, 9, value); }
        private static int ShellLinkSetArguments(IntPtr self, string value) { return ShellLinkSetString(self, 11, value); }

        private static unsafe string ShellLinkGetPath(IntPtr self)
        {
            char* buf = stackalloc char[1024];
            buf[0] = '\0';
            var fn = (delegate* unmanaged[Stdcall]<IntPtr, char*, int, IntPtr, uint, int>)VtableEntry(self, 3);
            int hr = fn(self, buf, 1024, IntPtr.Zero, 0);
            return hr == 0 ? new string(buf) : null;
        }

        private static unsafe string ShellLinkGetArguments(IntPtr self)
        {
            char* buf = stackalloc char[1024];
            buf[0] = '\0';
            var fn = (delegate* unmanaged[Stdcall]<IntPtr, char*, int, int>)VtableEntry(self, 10);
            int hr = fn(self, buf, 1024);
            return hr == 0 ? new string(buf) : null;
        }

        private static unsafe int PersistFileLoad(IntPtr self, string path)
        {
            fixed (char* p = path)
            {
                var fn = (delegate* unmanaged[Stdcall]<IntPtr, char*, uint, int>)VtableEntry(self, 5);
                return fn(self, p, 0); // STGM_READ
            }
        }

        private static unsafe int PersistFileSave(IntPtr self, string path)
        {
            fixed (char* p = path)
            {
                var fn = (delegate* unmanaged[Stdcall]<IntPtr, char*, int, int>)VtableEntry(self, 6);
                return fn(self, p, 1); // fRemember = TRUE
            }
        }
    }
    // Friendly name for a wallpaper source folder: its last path segment
    // ("D:\Walls\Nature" -> "Nature"), falling back to the full path for
    // drive roots and the like.
    public static class SourceNames
    {
        public static string Display(string folder)
        {
            if (string.IsNullOrEmpty(folder)) return "";
            try
            {
                string n = Path.GetFileName(folder.TrimEnd('\\', '/'));
                if (!string.IsNullOrEmpty(n)) return n;
            }
            catch
            {
            }
            return folder;
        }
    }

    // Append-only log (same adaptive location as the config); failures are
    // silently ignored.
    public static class Log
    {
        private static readonly object LockObj = new object();

        // Rotate at 4 MB. The log had no ceiling at all: on a tray app that runs
        // for weeks, one line per hotkey press and per switch adds up to
        // hundreds of megabytes eventually, and nothing ever removed it. One
        // rename per 4 MB is negligible next to the append itself.
        private const long MaxBytes = 4L * 1024 * 1024;
        private static int writesSinceCheck;

        public static void Write(string msg)
        {
            try
            {
                lock (LockObj)
                {
                    string path = Path.Combine(AppPaths.DataDir, "WallpaperChanger.log");
                    // Stat once every 256 lines instead of on every append: the
                    // common case is a handful of writes a minute, and this keeps
                    // the hot path to a single append.
                    if ((++writesSinceCheck & 0xFF) == 0) RotateIfNeeded(path);
                    File.AppendAllText(path,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + Environment.NewLine,
                        new UTF8Encoding(false));
                }
            }
            catch
            {
            }
        }

        // Keeps the file under MaxBytes by moving it aside once. Only one previous
        // log is kept: this is a diagnostic trace, not an audit trail.
        private static void RotateIfNeeded(string path)
        {
            try
            {
                FileInfo cur = new FileInfo(path);
                if (!cur.Exists || cur.Length < MaxBytes) return;
                string old = path + ".old";
                try { if (File.Exists(old)) File.Delete(old); } catch { }
                try { File.Move(path, old); } catch { }
            }
            catch
            {
            }
        }
    }
}
