using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using Microsoft.Win32;

namespace WallpaperChanger
{
    // Sets the wallpaper on every monitor.
    //
    // SystemParametersInfo(SPI_SETDESKWALLPAPER) is the path that actually
    // repaints the desktop, so it is tried FIRST. IDesktopWallpaper is used only
    // where the legacy call cannot express the request (Span across monitors) or
    // when it fails.
    //
    // That ordering and the verification rules below were learned the hard
    // way. IDesktopWallpaper.SetWallpaper can return S_OK while the screen
    // still shows the old picture, and its read-back can name the new file
    // before anything repainted. A timestamp is no proof either: it moved when
    // nothing was repainted. So success needs the transcoded content hash to
    // change (corroborated by every monitor's read-back), or, when the target
    // was already displayed, an acknowledged legacy SPI call. Measured on this
    // machine 2026-12-24: COM does repaint asynchronously (~250 ms), and
    // switching back to a cached image restores an OLDER transcode mtime, so
    // both the async wait and the hash-only rule are required.
    public static class WallpaperEngine
    {
        // ---- IDesktopWallpaper COM ----
        // NativeAOT has no working built-in COM RCW path: Type.GetTypeFromCLSID +
        // Activator.CreateInstance and Marshal.GetObjectForIUnknown both fail
        // there ("COM Interop requires ComWrapper instance registered for
        // marshalling"), which silently degraded every COM caller. The vtable
        // (shobjidl_core.h) is stable, so the five methods this app uses are
        // invoked directly through function pointers - identical on JIT and AOT.
        private interface IDesktopWallpaper
        {
            void SetWallpaper(string monitorID, string wallpaper);
            string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorID);
            void GetMonitorDevicePathAt(uint monitorIndex, out IntPtr monitorID);
            void GetMonitorDevicePathCount(out uint count);
            int GetMonitorRECT(string monitorID, out RECT displayRect);
            void SetPosition(int position);
        }

        private sealed unsafe class DesktopWallpaperCom : IDesktopWallpaper
        {
            private readonly IntPtr _punk;

            internal DesktopWallpaperCom(IntPtr punk) { _punk = punk; }

            private IntPtr Slot(int index)
            {
                return *(IntPtr*)(*(IntPtr*)_punk + index * IntPtr.Size);
            }

            public void SetWallpaper(string monitorID, string wallpaper)
            {
                fixed (char* m = monitorID)
                fixed (char* w = wallpaper)
                {
                    int hr = ((delegate* unmanaged[Stdcall]<IntPtr, char*, char*, int>)Slot(3))(_punk, m, w);
                    if (hr < 0) Marshal.ThrowExceptionForHR(hr);
                }
            }

            public string GetWallpaper(string monitorID)
            {
                IntPtr buf;
                fixed (char* m = monitorID)
                {
                    int hr = ((delegate* unmanaged[Stdcall]<IntPtr, char*, out IntPtr, int>)Slot(4))(_punk, m, out buf);
                    if (hr < 0) Marshal.ThrowExceptionForHR(hr);
                }
                if (buf == IntPtr.Zero) return null;
                try { return Marshal.PtrToStringUni(buf); }
                finally { Marshal.FreeCoTaskMem(buf); }
            }

            public void GetMonitorDevicePathAt(uint monitorIndex, out IntPtr monitorID)
            {
                int hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, out IntPtr, int>)Slot(5))(_punk, monitorIndex, out monitorID);
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);
            }

            public void GetMonitorDevicePathCount(out uint count)
            {
                int hr = ((delegate* unmanaged[Stdcall]<IntPtr, out uint, int>)Slot(6))(_punk, out count);
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);
            }

            public int GetMonitorRECT(string monitorID, out RECT displayRect)
            {
                fixed (char* m = monitorID)
                {
                    RECT rect;
                    int hr = ((delegate* unmanaged[Stdcall]<IntPtr, char*, out RECT, int>)Slot(7))(_punk, m, out rect);
                    displayRect = rect;
                    return hr;
                }
            }

            // DESKTOP_WALLPAPER_POSITION is passed as int; see the original
            // note: the enum overload tripped the marshaler. The interface has
            // no per-monitor position parameter, so this is one global call.
            public void SetPosition(int position)
            {
                int hr = ((delegate* unmanaged[Stdcall]<IntPtr, int, int>)Slot(10))(_punk, position);
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);
            }
        }

        private enum DWP { Center = 0, Tile = 1, Stretch = 2, Fit = 3, Fill = 4, Span = 5 }
        private enum DSS { Forward = 0, Backward = 1 }
        private enum DSSO { None = 0, ShuffleImages = 0x01 }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        // DesktopWallpaper coclass
        private static readonly Guid CLSID_DesktopWallpaper = new Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD");

        // ---- user32 ----
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, string pvParam, uint fWinIni);

        [DllImport("ole32.dll")]
        private static extern int CoCreateInstance(ref Guid rclsid, IntPtr pUnkOuter,
            uint dwClsContext, ref Guid riid, out IntPtr ppv);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, UIntPtr wParam,
            string lParam, uint fuFlags, uint uTimeout, out UIntPtr lpdwResult);

        private const uint SPI_SETDESKWALLPAPER = 20;
        private const uint SPIF_UPDATEINIFILE = 0x01;
        private const uint SPIF_SENDCHANGE = 0x02;
        private const uint WM_SETTINGCHANGE = 0x001A;
        private const uint SMTO_ABORTIFHUNG = 0x0002;
        private static readonly IntPtr HWND_BROADCAST = new IntPtr(0xFFFF);

        // How long to let the shell settle after a write before calling it a
        // failure. Legacy SPI normally lands before it returns; COM updates the
        // desktop asynchronously (measured ~250 ms), so give it more room.
        private const int LegacyVerifyWaitMs = 1500;
        private const int ComVerifyWaitMs = 2500;
        private const int FailedVerifyWaitMs = 500;

        public static bool Apply(string imagePath, WallpaperStyle style)
        {
            // The only seam for tests: null in production, a dry-run recorder in
            // --test-mode. No SPI/COM/registry call happens below when set.
            if (TestHooks.ApplyOverride != null) return TestHooks.ApplyOverride(imagePath, style);
            if (string.IsNullOrEmpty(imagePath) || !System.IO.File.Exists(imagePath)) return false;

            // Keep Windows from re-extracting the accent color from this new
            // wallpaper before writing it.
            EnsureAutoAccentDisabled();

            // Phase timings, or null when nobody is measuring. Set by the
            // /flowtest diagnostic; a null check per phase costs nothing.
            List<string> trace = null;
            System.Diagnostics.Stopwatch sw = null;
            if (MeasureTrace != null)
            {
                trace = new List<string>();
                sw = System.Diagnostics.Stopwatch.StartNew();
            }

            // Baseline the shell's transcoded content BEFORE the first call.
            // Its timestamp is not evidence: a cached image comes back with an
            // older stamp, and the shell may bump the stamp without repainting.
            TranscodeState baseline = TranscodeState.Capture();

            try
            {
                // The legacy call first: it is the one that actually repaints
                // the desktop, and it covers every style except Span.
                if (style != WallpaperStyle.Span)
                {
                    NotifySettingChange();
                    Mark(trace, sw, "notify");
                    if (!PersistStyleRegistry(style)) Mark(trace, sw, "reg:FAILED");
                    Mark(trace, sw, "reg");
                    bool spiAck = ApplyViaSystemParameters(imagePath, trace, sw);
                    if (spiAck && VerifyApplied(imagePath, baseline, true, LegacyVerifyWaitMs, trace, sw))
                    {
                        Mark(trace, sw, "spi:ok");
                        Finish(trace);
                        return true;
                    }
                    if (!spiAck) Mark(trace, sw, "spi:FAIL");
                    Mark(trace, sw, "spi:unverified");
                }

                IDesktopWallpaper dw = CreateDesktopWallpaper();
                if (dw == null)
                {
                    // No COM at all: the legacy call is all that ran, so ask the
                    // verifier rather than announcing success unconditionally.
                    bool ack = FallbackApply(imagePath, style, trace, sw);
                    Mark(trace, sw, "fallback");
                    bool okNoCom = VerifyApplied(imagePath, baseline, ack,
                        ack ? LegacyVerifyWaitMs : FailedVerifyWaitMs, trace, sw);
                    Finish(trace);
                    return okNoCom;
                }
                Mark(trace, sw, "com");

                // Announce the change before the COM write; that is what makes
                // the desktop pick it up.
                NotifySettingChange();
                Mark(trace, sw, "notify2");

                if (style == WallpaperStyle.Span)
                {
                    // empty monitor id = whole virtual desktop (span across monitors)
                    dw.SetWallpaper("", imagePath);
                    Mark(trace, sw, "set");
                    TrySetPosition(dw, ToDWP(style), trace, sw, "sp");
                }
                else
                {
                    uint count;
                    dw.GetMonitorDevicePathCount(out count);
                    Mark(trace, sw, "cnt" + count);
                    if (count == 0)
                    {
                        dw.SetWallpaper("", imagePath);
                        Mark(trace, sw, "set");
                    }
                    else
                    {
                        for (uint i = 0; i < count; i++)
                        {
                            IntPtr idPtr;
                            dw.GetMonitorDevicePathAt(i, out idPtr);
                            string id = Marshal.PtrToStringUni(idPtr);
                            Marshal.FreeCoTaskMem(idPtr);
                            dw.SetWallpaper(id, imagePath);
                            Mark(trace, sw, "set" + i);
                            TrySetPosition(dw, ToDWP(style), trace, sw, "pos" + i);
                        }
                    }
                }

                if (!PersistStyleRegistry(style)) Mark(trace, sw, "reg2:FAILED");
                Mark(trace, sw, "reg2");

                // COM returns S_OK before the repaint is visible; poll for real
                // output instead of trusting its return code or a read-back.
                bool comOk = VerifyApplied(imagePath, baseline, false, ComVerifyWaitMs, trace, sw);
                if (comOk)
                {
                    Finish(trace);
                    return true;
                }
                Mark(trace, sw, "com:unverified");

                // COM did not produce verifiable output. The legacy call is the
                // actual repaint path, so try it before reporting failure.
                bool fallbackAck = FallbackApply(imagePath, style, trace, sw);
                Mark(trace, sw, "fallback");
                bool ok = VerifyApplied(imagePath, baseline, fallbackAck,
                    fallbackAck ? LegacyVerifyWaitMs : FailedVerifyWaitMs, trace, sw);
                Finish(trace);
                return ok;
            }
            catch (Exception ex)
            {
                // The COM route failing is not fatal - the legacy call still
                // sets the wallpaper - but it was completely silent, which hid
                // the fact that the fast path never ran. Record everything that
                // identifies it: type, HRESULT, message, first frames.
                Mark(trace, sw, "EX:" + ex.GetType().Name + "/0x"
                    + Marshal.GetHRForException(ex).ToString("X8") + "/" + ex.Message);
                try
                {
                    Mark(trace, sw, "st:" + (ex.StackTrace ?? "").Replace("\r", " ").Replace("\n", " ").Substring(0,
                        Math.Min(160, (ex.StackTrace ?? "").Length)));
                }
                catch { }
                try
                {
                    bool ack = FallbackApply(imagePath, style, trace, sw);
                    Mark(trace, sw, "fallback");
                    bool okCatch = VerifyApplied(imagePath, baseline, ack,
                        ack ? LegacyVerifyWaitMs : FailedVerifyWaitMs, trace, sw);
                    Finish(trace);
                    return okCatch;
                }
                catch (Exception ex2)
                {
                    Mark(trace, sw, "EX2:" + ex2.GetType().Name);
                    Finish(trace);
                    return false;
                }
            }
        }

        // The sole success predicate. It needs positive evidence from the live
        // shell, not a missing exception:
        //   - the transcoded content changed from the baseline, AND every
        //     monitor's API read-back names the requested file; or
        //   - content is unchanged (the picture was already displayed) and the
        //     legacy SPI call, the one API that actually repaints, acknowledged
        //     this request, AND the read-back names the requested file.
        // Timestamps are deliberately absent: cached images come back with old
        // stamps. A read-back alone is absent too: a lie from COM is exactly
        // how a failed write used to be reported as success.
        internal static bool EvidenceConfirms(string baselineHash, string currentHash,
            bool apiShowsTarget, bool legacyAcknowledged)
        {
            if (!apiShowsTarget || string.IsNullOrEmpty(currentHash)) return false;
            if (!string.Equals(baselineHash ?? "", currentHash, StringComparison.OrdinalIgnoreCase)) return true;
            return legacyAcknowledged;
        }

        // True only when the desktop really shows this image. Poll briefly: COM
        // updates the transcoded file and read-back asynchronously (~250 ms on
        // the test machine), and a half-written transcode must not count, so
        // the same content hash/length/mtime must be seen twice with the API
        // naming the target on every monitor.
        private static bool VerifyApplied(string imagePath, TranscodeState baseline,
            bool legacyAcknowledged, int timeoutMs, List<string> trace, System.Diagnostics.Stopwatch sw)
        {
            System.Diagnostics.Stopwatch wait = System.Diagnostics.Stopwatch.StartNew();
            TranscodeState previous = default(TranscodeState);
            bool havePrevious = false;
            string lastReason = "no-output";
            int polls = 0;

            while (true)
            {
                polls++;
                TranscodeState now = TranscodeState.Capture();
                bool verified = false;
                if (now.Present && !string.IsNullOrEmpty(now.Hash))
                {
                    bool pathOk = ApiShowsTarget(imagePath);
                    if (EvidenceConfirms(baseline.Hash, now.Hash, pathOk, legacyAcknowledged))
                    {
                        if (havePrevious && now.Same(previous))
                        {
                            verified = true;
                        }
                        else
                        {
                            lastReason = "settling";
                        }
                    }
                    else
                    {
                        lastReason = !string.Equals(baseline.Hash, now.Hash, StringComparison.OrdinalIgnoreCase)
                            ? "path-not-confirmed"
                            : "no-change";
                    }
                }
                else
                {
                    lastReason = "no-transcoded-file";
                }

                if (verified)
                {
                    bool changed = !string.Equals(baseline.Hash ?? "", now.Hash, StringComparison.OrdinalIgnoreCase);
                    Mark(trace, sw, changed ? "verify:hash+path" : "verify:legacy+path");
                    return true;
                }
                previous = now;
                havePrevious = true;
                if (wait.ElapsedMilliseconds >= timeoutMs) break;
                Thread.Sleep(40);
            }

            Mark(trace, sw, "verify:failed[" + lastReason + ":" + polls + "]");
            return false;
        }

        private static bool ApiShowsTarget(string imagePath)
        {
            IDesktopWallpaper dw = CreateDesktopWallpaper();
            if (dw == null) return false;
            try
            {
                return AllMonitorsShow(dw, imagePath);
            }
            catch
            {
                return false;
            }
        }

        // Per-monitor read-back decision, kept pure so /wallverifytest covers it.
        // The shell can enumerate a phantom/absent display entry whose device
        // path is empty; it cannot be queried per monitor, so its only read-back
        // is the shell's global wallpaper (empty id). Rejecting such an entry
        // made every apply report failure on machines that expose one, even
        // though the desktop had switched. Named monitors still require their
        // own read-back.
        internal static bool ReadbackShowsTarget(string monitorId, string reportedPath,
            string globalPath, string targetPath)
        {
            return SameFile(string.IsNullOrEmpty(monitorId) ? globalPath : reportedPath, targetPath);
        }

        private static bool AllMonitorsShow(IDesktopWallpaper dw, string imagePath)
        {
            uint count;
            dw.GetMonitorDevicePathCount(out count);
            if (count == 0) return SameFile(dw.GetWallpaper(""), imagePath);
            for (uint i = 0; i < count; i++)
            {
                IntPtr idPtr;
                dw.GetMonitorDevicePathAt(i, out idPtr);
                string id = Marshal.PtrToStringUni(idPtr);
                Marshal.FreeCoTaskMem(idPtr);
                bool phantom = string.IsNullOrEmpty(id);
                string reported = phantom ? null : dw.GetWallpaper(id);
                string global = phantom ? dw.GetWallpaper("") : null;
                // Never let unreadable entries be skipped: each one must be
                // confirmed through the read-back the shell offers for it.
                if (!ReadbackShowsTarget(id, reported, global, imagePath)) return false;
            }
            return true;
        }

        // A diagnostic hook: when set, Apply() records how long each phase took
        // and hands the finished list to this action. Nothing in the product
        // sets it, so the normal path is one null check per phase.
        public static Action<List<string>> MeasureTrace;

        private static bool SameFile(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            try
            {
                return string.Equals(System.IO.Path.GetFullPath(a), System.IO.Path.GetFullPath(b),
                    StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
            }
        }

        private static void Mark(List<string> trace, System.Diagnostics.Stopwatch sw, string phase)
        {
            if (trace == null) return;
            trace.Add(phase + "=" + sw.ElapsedMilliseconds);
        }

        private static void Finish(List<string> trace)
        {
            if (trace == null) return;
            Action<List<string>> h = MeasureTrace;
            MeasureTrace = null;
            if (h != null) h(trace);
        }

        // SetPosition is the one call the shell refuses on some setups
        // (E_INVALIDARG from the marshaler, seen on a three-monitor desktop
        // where SetWallpaper on the same id succeeds). The wallpaper is applied
        // either way and the style is written to the registry, so a refusal
        // here is recorded and stepped over - it must never cost a second
        // full application of the image.
        private static void TrySetPosition(IDesktopWallpaper dw, DWP position,
            List<string> trace, System.Diagnostics.Stopwatch sw, string tag)
        {
            try
            {
                dw.SetPosition((int)position);
                Mark(trace, sw, tag);
            }
            catch (Exception ex)
            {
                Mark(trace, sw, tag + "!failed:" + ex.GetType().Name + "/0x"
                    + Marshal.GetHRForException(ex).ToString("X8"));
            }
        }

        private static IDesktopWallpaper CreateDesktopWallpaper()
        {
            // CLSCTX_LOCAL_SERVER (0x4) is the context the shell's out-of-proc
            // DesktopWallpaper coclass registers under; CLSCTX_INPROC_SERVER
            // returns REGDB_E_CLASSNOTREG. Works under both JIT and NativeAOT.
            Guid clsid = CLSID_DesktopWallpaper;
            Guid iid = new Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B");
            IntPtr punk;
            int hr = CoCreateInstance(ref clsid, IntPtr.Zero, 0x4 /* CLSCTX_LOCAL_SERVER */,
                ref iid, out punk);
            if (hr != 0 || punk == IntPtr.Zero) return null;
            return new DesktopWallpaperCom(punk);
        }

        private static DWP ToDWP(WallpaperStyle s)
        {
            switch (s)
            {
                case WallpaperStyle.Fit: return DWP.Fit;
                case WallpaperStyle.Stretch: return DWP.Stretch;
                case WallpaperStyle.Tile: return DWP.Tile;
                case WallpaperStyle.Center: return DWP.Center;
                case WallpaperStyle.Span: return DWP.Span;
                default: return DWP.Fill;
            }
        }

        // The legacy path. Its BOOL return is part of the evidence: ignoring it
        // was how a rejected legacy write still reached the old "no exception"
        // success path.
        private static bool ApplyViaSystemParameters(string imagePath, List<string> trace,
            System.Diagnostics.Stopwatch sw)
        {
            bool ok = SystemParametersInfo(SPI_SETDESKWALLPAPER, 0, imagePath,
                SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);
            if (ok) Mark(trace, sw, "spi");
            else Mark(trace, sw, "spi!failed:" + Marshal.GetLastWin32Error());
            return ok;
        }

        // Legacy path: SystemParametersInfo sets the wallpaper on every monitor.
        private static bool FallbackApply(string imagePath, WallpaperStyle style)
        {
            return FallbackApply(imagePath, style, null, null);
        }

        private static bool FallbackApply(string imagePath, WallpaperStyle style,
            List<string> trace, System.Diagnostics.Stopwatch sw)
        {
            if (!PersistStyleRegistry(style)) Mark(trace, sw, "reg:FAILED");
            Mark(trace, sw, "reg");
            bool ack = ApplyViaSystemParameters(imagePath, trace, sw);
            NotifyShell();
            Mark(trace, sw, "notify");
            return ack;
        }

        // Snapshot of the shell's transcoded wallpaper. Only Hash and Present
        // are evidence; Length/WriteUtc make sure two consecutive polls saw the
        // same finished file rather than a write in progress. Timestamps are
        // explicitly NOT evidence: switching back to a cached image restores an
        // older mtime (measured: target written earlier than baseline), while
        // the shell can update the stamp again asynchronously afterwards.
        internal struct TranscodeState
        {
            public bool Present;
            public long Length;
            public DateTime WriteUtc;
            public string Hash;

            public bool Same(TranscodeState other)
            {
                return Present && other.Present
                    && Length == other.Length
                    && WriteUtc == other.WriteUtc
                    && string.Equals(Hash, other.Hash, StringComparison.OrdinalIgnoreCase);
            }

            public static TranscodeState Capture()
            {
                string tp = TranscodePath();
                for (int attempt = 0; attempt < 8; attempt++)
                {
                    try
                    {
                        if (!File.Exists(tp)) return default(TranscodeState);
                        using (FileStream fs = new FileStream(tp, FileMode.Open, FileAccess.Read,
                            FileShare.ReadWrite | FileShare.Delete, 65536, FileOptions.SequentialScan))
                        using (SHA256 sha = SHA256.Create())
                        {
                            byte[] digest = sha.ComputeHash(fs);
                            TranscodeState state = new TranscodeState();
                            state.Present = true;
                            state.Length = fs.Length;
                            state.WriteUtc = File.GetLastWriteTimeUtc(tp);
                            state.Hash = Convert.ToHexString(digest);
                            return state;
                        }
                    }
                    catch (IOException)
                    {
                        Thread.Sleep(10);   // shell was replacing the file; retry the snapshot
                    }
                    catch (UnauthorizedAccessException)
                    {
                        Thread.Sleep(10);
                    }
                    catch
                    {
                        return default(TranscodeState);
                    }
                }
                return default(TranscodeState);
            }
        }

        private static string TranscodePath()
        {
            return System.IO.Path.Combine(
            AppPaths.KnownFolder(Environment.SpecialFolder.ApplicationData),
                "Microsoft", "Windows", "Themes", "TranscodedWallpaper");
        }

        // Read the current wallpaper path on every monitor (raw file path,
        // not the transcoded cache). Empty list on failure.
        public static List<string> GetCurrentWallpaperPaths()
        {
            List<string> result = new List<string>();
            try
            {
                IDesktopWallpaper dw = CreateDesktopWallpaper();
                if (dw == null) return result;

                uint count;
                dw.GetMonitorDevicePathCount(out count);
                if (count == 0)
                {
                    string p = dw.GetWallpaper("");
                    if (!string.IsNullOrEmpty(p)) result.Add(p);
                }
                else
                {
                    for (uint i = 0; i < count; i++)
                    {
                        IntPtr idPtr;
                        dw.GetMonitorDevicePathAt(i, out idPtr);
                        string id = Marshal.PtrToStringUni(idPtr);
                        Marshal.FreeCoTaskMem(idPtr);
                        if (string.IsNullOrEmpty(id)) continue;
                        string p = dw.GetWallpaper(id);
                        if (!string.IsNullOrEmpty(p)) result.Add(p);
                    }
                }
            }
            catch
            {
            }
            return result;
        }

        // Active shell monitors only. GetMonitorRECT returns S_FALSE and an
        // empty rectangle for a detached monitor that the shell still keeps a
        // wallpaper assignment for; those must never become timeline slots.
        internal static List<ShellMonitor> GetMonitorDevices()
        {
            List<ShellMonitor> result = new List<ShellMonitor>();
            try
            {
                IDesktopWallpaper dw = CreateDesktopWallpaper();
                if (dw == null) return result;
                uint count;
                dw.GetMonitorDevicePathCount(out count);
                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (uint i = 0; i < count; i++)
                {
                    IntPtr idPtr;
                    dw.GetMonitorDevicePathAt(i, out idPtr);
                    string id = idPtr == IntPtr.Zero ? null : Marshal.PtrToStringUni(idPtr);
                    if (idPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(idPtr);
                    if (string.IsNullOrEmpty(id) || !seen.Add(id)) continue;
                    RECT r;
                    int hr = dw.GetMonitorRECT(id, out r);
                    if (hr != 0 || r.Right <= r.Left || r.Bottom <= r.Top) continue;
                    result.Add(new ShellMonitor
                    {
                        Id = id,
                        Left = r.Left,
                        Top = r.Top,
                        Right = r.Right,
                        Bottom = r.Bottom
                    });
                }
            }
            catch
            {
            }
            return result;
        }

        public static string GetMonitorWallpaper(string monitorId)
        {
            if (string.IsNullOrEmpty(monitorId)) return null;
            try
            {
                IDesktopWallpaper dw = CreateDesktopWallpaper();
                if (dw == null) return null;
                return dw.GetWallpaper(monitorId);
            }
            catch
            {
                return null;
            }
        }

        private static string SafeGetWallpaper(IDesktopWallpaper dw, string monitorId)
        {
            try { return dw.GetWallpaper(monitorId); }
            catch { return null; }
        }

        // Write one active monitor without touching any other monitor. SPI is
        // deliberately absent here: it can only target the whole desktop.
        public static bool ApplyMonitor(string monitorId, string imagePath, WallpaperStyle style)
        {
            if (TestHooks.MonitorApplyOverride != null)
                return TestHooks.MonitorApplyOverride(monitorId, imagePath, style);
            if (string.IsNullOrEmpty(monitorId) || string.IsNullOrEmpty(imagePath)
                || !System.IO.File.Exists(imagePath)) return false;

            EnsureAutoAccentDisabled();
            try
            {
                IDesktopWallpaper dw = CreateDesktopWallpaper();
                if (dw == null) return false;
                // Writing the picture that is already there would produce no
                // observable change and cannot satisfy the evidence predicate.
                if (SameFile(SafeGetWallpaper(dw, monitorId), imagePath))
                {
                    TrySetPosition(dw, ToDWP(style), null, null, "pos-noop");
                    return true;
                }

                // IDesktopWallpaper::SetWallpaper repaints the target monitor
                // on its own. Broadcasting WM_SETTINGCHANGE here took 0.7-1.4 s
                // per call with HWND_BROADCAST (timeout applies per top-level
                // window), twice per monitor, which delayed the history update
                // by several seconds in independent mode.
                dw.SetWallpaper(monitorId, imagePath);
                TrySetPosition(dw, ToDWP(style), null, null, "pos");
                PersistStyleRegistry(style);
                bool ok = VerifyMonitorApplied(dw, monitorId, imagePath);
                if (!ok) Log.Write("applymonitor: verify failed for " + monitorId);
                return ok;
            }
            catch (Exception ex)
            {
                Log.Write("applymonitor: error for " + monitorId + ": " + ex.Message);
                return false;
            }
        }

        // The global transcode file is the shell's composed desktop output.
        // A per-monitor write must change it once, or it is not evidence that
        // the desktop repainted (a read-back alone can name the new file while
        // the screen still shows the old one). Require the target read-back to
        // stay on the target across two stable polls as well.
        // Per-monitor writes do not refresh the global TranscodedWallpaper
        // (measured on Windows 11 24H2: SetWallpaper changed the display and
        // GetWallpaper read-back while the transcode hash stayed identical),
        // so the shared-desktop hash rule cannot be used here. Evidence is the
        // target monitor's read-back naming the image on two polls spanning a
        // short settle window; a rejected write leaves the old path in place.
        private static bool VerifyMonitorApplied(IDesktopWallpaper dw, string monitorId,
            string imagePath)
        {
            System.Diagnostics.Stopwatch wait = System.Diagnostics.Stopwatch.StartNew();
            bool previousOk = false;
            long previousAt = 0;
            bool sawPath = false;
            while (true)
            {
                bool pathOk = SameFile(SafeGetWallpaper(dw, monitorId), imagePath);
                if (pathOk)
                {
                    sawPath = true;
                    if (previousOk && wait.ElapsedMilliseconds - previousAt >= 120) return true;
                    if (!previousOk)
                    {
                        previousOk = true;
                        previousAt = wait.ElapsedMilliseconds;
                    }
                }
                else
                {
                    previousOk = false;
                }
                if (wait.ElapsedMilliseconds >= ComVerifyWaitMs)
                {
                    Log.Write("applymonitor: path=" + sawPath);
                    return false;
                }
                Thread.Sleep(40);
            }
        }

        // Turn off Windows' "Automatically pick an accent color from my
        // background" (HKCU\Control Panel\Desktop\AutoColorization). With it
        // on, every new wallpaper makes the shell re-extract an accent color
        // and recolor the UI; measured on this machine 2026-12-29, both SPI
        // and COM writes stalled input for ~1-2 s and played the device chime,
        // while with it off raw COM switches were smooth and silent. The
        // installer writes the same value; a normal launch or an apply repairs
        // it if the user turned it back on. Diagnostics and test mode must
        // never touch the real registry.
        public static void EnsureAutoAccentDisabled()
        {
            if (Program.TestMode || Program.DiagnosticRun) return;
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", true))
                {
                    if (key == null) return;
                    object cur = key.GetValue("AutoColorization");
                    if (cur != null && string.Equals(cur.ToString(), "0", StringComparison.Ordinal)) return;
                    key.SetValue("AutoColorization", 0, RegistryValueKind.DWord);
                    Log.Write("ui: auto accent color disabled");
                }
            }
            catch { }
        }

        // Persist the style so it survives a reboot.
        //
        // Returns false when the write did not happen, so the caller can tell
        // "the style is stored" from "we silently failed to store it" (a policy
        // or a security product can lock Control Panel\Desktop). The key is
        // closed on the failure paths too - it used to leak the handle whenever
        // SetValue threw.
        private static bool PersistStyleRegistry(WallpaperStyle style)
        {
            RegistryKey key = null;
            try
            {
                key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", true);
                if (key == null) return false;
                int wallpaperStyle;
                int tile;
                switch (style)
                {
                    case WallpaperStyle.Fit: wallpaperStyle = 6; tile = 0; break;
                    case WallpaperStyle.Stretch: wallpaperStyle = 22; tile = 0; break;
                    case WallpaperStyle.Tile: wallpaperStyle = 0; tile = 1; break;
                    case WallpaperStyle.Center: wallpaperStyle = 0; tile = 0; break;
                    case WallpaperStyle.Span: wallpaperStyle = 22; tile = 0; break;
                    default: wallpaperStyle = 10; tile = 0; break; // Fill
                }
                key.SetValue("WallpaperStyle", wallpaperStyle.ToString(), RegistryValueKind.String);
                key.SetValue("TileWallpaper", tile.ToString(), RegistryValueKind.String);
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (key != null) { try { key.Close(); } catch { } }
            }
        }

        // Tell the shell that desktop settings changed.
        //
        // This is NOT the optional nudge it was treated as: IDesktopWallpaper's
        // SetWallpaper updates the stored wallpaper and returns S_OK, but the
        // desktop keeps painting the previous picture until something tells
        // Explorer to reload. Without it the log says "applied: <path>" and the
        // screen shows the old wallpaper - exactly the "the wallpaper does not
        // change" report.
        //
        // Sent on the caller's thread here (unlike the old background nudge)
        // because the change has to land before we read the wallpaper back to
        // check it. HWND_BROADCAST walks every top-level window in turn and
        // waits up to the timeout on EACH one, so the timeout multiplies:
        // measured 1.5-2.8 s per switch at 1000 ms. 200 ms is far longer than a
        // healthy window needs for this message, and a hung one is skipped
        // outright by SMTO_ABORTIFHUNG.
        private static void NotifySettingChange()
        {
            try
            {
                UIntPtr result;
                SendMessageTimeout(HWND_BROADCAST, WM_SETTINGCHANGE, UIntPtr.Zero,
                    "Desktop", SMTO_ABORTIFHUNG, 200, out result);
            }
            catch
            {
            }
        }

        private static void NotifyShell()
        {
            NotifySettingChange();
        }
    }
}
