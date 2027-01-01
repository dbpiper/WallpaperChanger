using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Windows.Forms;

namespace WallpaperChanger
{
    // Entry point for WallpaperChanger.exe --test-mode. Runs before the normal
    // Config.Load / single-instance / MainForm startup and owns the sandbox,
    // token, ready file, HTTP server, hidden form session, watchdog and exit
    // code. Every path out goes through the finally cleanup, and the single
    // return after it lets a cleanup failure override the exit code with 5.
    internal static class TestHost
    {
        internal const string SandboxMarkerName = ".wc-test-sandbox";
        internal const string SandboxMarkerPrefix = "wc-test-v1:";
        internal const long MaxSeedBytes = 1024 * 1024;

        private sealed class HostAbort : Exception
        {
            public readonly int Code;
            public HostAbort(int code) { Code = code; }
        }

        internal static int Run(string[] args)
        {
            TestOptions opt;
            string parseError;
            if (!TestOptions.TryParse(args, out opt, out parseError))
            {
                // No sandbox exists yet: never log into the real data directory.
                return TestOptions.ExitUsage;
            }

            if (!CheckPreconditions(opt))
            {
                return TestOptions.ExitPrecondition;
            }

            int exitCode = TestOptions.ExitFatal;
            string sandboxRoot = opt.SandboxRoot ?? Path.GetTempPath();
            try { sandboxRoot = Path.GetFullPath(sandboxRoot); }
            catch { return TestOptions.ExitPrecondition; }

            int pid = Process.GetCurrentProcess().Id;
            string suffix = RandomHex(4);
            string sandboxName = "wc-test-" + pid + "-" + suffix;
            string sandboxDir = Path.Combine(sandboxRoot, sandboxName);
            string markerValue = SandboxMarkerPrefix + pid + ":" + suffix;
            string markerPath = Path.Combine(sandboxDir, SandboxMarkerName);

            bool sandboxCreated = false;
            bool readyCreated = false;
            string readyTemp = null;
            TestSession session = null;
            TestHttpServer server = null;
            ManualResetEventSlim stopWatchdog = new ManualResetEventSlim(false);
            Thread watchdog = null;

            try
            {
                if (File.Exists(sandboxDir) || Directory.Exists(sandboxDir))
                    throw new HostAbort(TestOptions.ExitPrecondition);
                Directory.CreateDirectory(sandboxDir);
                sandboxCreated = true;
                File.WriteAllText(markerPath, markerValue, new UTF8Encoding(false));

                Program.TestMode = true;
                Program.DiagnosticRun = true;
                AppPaths.DataDirOverride = sandboxDir;

                string iniPath = Path.Combine(sandboxDir, "WallpaperChanger.ini");
                if (opt.SeedIni != null)
                {
                    File.Copy(opt.SeedIni, iniPath, false);
                }
                else
                {
                    File.WriteAllText(iniPath, BaselineIni(), new UTF8Encoding(false));
                }
                if (opt.SeedScenes != null)
                {
                    File.Copy(opt.SeedScenes, Path.Combine(sandboxDir, "scenes.json"), false);
                }

                Config.Load();
                Loc.Init();

                // Validate the raw ini path keys too: Config.Load prunes a
                // disabled= entry that does not match any folder, but a seed
                // naming anything outside the allowed roots is rejected as a
                // whole (exit 3), not silently pruned.
                if (!ValidateSeedIniPaths(iniPath, sandboxDir, opt.FixturesDir)
                    || !ValidateConfiguredPaths(sandboxDir, opt.FixturesDir))
                {
                    try { Log.Write("test: seed rejected: path outside allowed roots"); } catch { }
                    throw new HostAbort(TestOptions.ExitPrecondition);
                }

                string token = RandomHex(32);

                // The thumbnail cache reads its root on first type use; point
                // it at the sandbox before anything can touch ThumbCache.
                TestHooks.ThumbCacheDir = Path.Combine(sandboxDir, "thumbs");
                // Never let a seeded cloud_source in a test touch the real
                // network; tests configure a fake feed with simulate.cloud.
                TestCloudCatalog.Reset();
                TestHooks.CloudAdapterOverride = TestCloudCatalog.Adapters;

                TestDryRun dryRun = new TestDryRun();
                TestHooks.ApplyOverride = dryRun.Apply;
                TestHooks.MonitorApplyOverride = dryRun.ApplyMonitor;
                // Tests must be deterministic on every machine: start with one
                // mock monitor and let an action grow the topology.
                TestHooks.MonitorOverride = DisplayTopology.Fake(1);
                session = BuildSession(opt, sandboxDir, token, dryRun);
                session.AttachForm();
                server = new TestHttpServer(session, opt.Port, token);
                try
                {
                    server.Start();
                }
                catch
                {
                    throw new HostAbort(TestOptions.ExitBindOrReady);
                }
                session.AttachServer(server);

                string readyJson = BuildReadyJson(opt, sandboxDir, server.Port, token);
                if (!WriteReadyAtomic(opt.ReadyFile, readyJson, out readyTemp))
                {
                    throw new HostAbort(TestOptions.ExitBindOrReady);
                }
                readyCreated = true;

                int maxRuntime = opt.MaxRuntimeMs;
                TestSession watchdogSession = session;
                TestHttpServer watchdogServer = server;
                string watchdogReady = opt.ReadyFile;
                watchdog = new Thread(delegate ()
                {
                    if (!stopWatchdog.Wait(maxRuntime))
                    {
                        try { Log.Write("test: max runtime reached"); } catch { }
                        watchdogSession.RequestShutdown(TestOptions.ExitTimeout);
                        // Fallback when the UI loop does not stop within the
                        // grace period: perform a best-effort cleanup and exit.
                        if (!watchdogSession.WaitRunLoopExit(2500))
                        {
                            try { Log.Write("test: watchdog forcing exit"); } catch { }
                            try { if (watchdogServer != null) watchdogServer.Stop(); } catch { }
                            try { ImageFeatures.Close(); } catch { }
                            try { DeleteSandbox(sandboxDir, markerValue); } catch { }
                            AppPaths.DataDirOverride = null;
                            try { if (File.Exists(watchdogReady)) File.Delete(watchdogReady); } catch { }
                            Environment.Exit(TestOptions.ExitTimeout);
                        }
                    }
                });
                watchdog.IsBackground = true;
                watchdog.Name = "wc-test-watchdog";
                watchdog.Start();

                try
                {
                    exitCode = session.RunLoop();
                }
                catch (Exception ex)
                {
                    try { Log.Write("test: session loop failed: " + ex.GetType().Name); } catch { }
                    exitCode = TestOptions.ExitFatal;
                }
            }
            catch (HostAbort abort)
            {
                exitCode = abort.Code;
            }
            catch (Exception ex)
            {
                try { Log.Write("test: fatal: " + ex.GetType().Name); } catch { }
                exitCode = TestOptions.ExitFatal;
            }
            finally
            {
                try { if (watchdog != null) stopWatchdog.Set(); } catch { }
                bool cleanupFailed = false;
                try { if (server != null) server.Stop(); } catch { cleanupFailed = true; }
                try { if (session != null) session.DisposeSession(); } catch { cleanupFailed = true; }
                TestHooks.Reset();
                Program.TestMode = false;
                Program.DiagnosticRun = false;
                if (sandboxCreated)
                {
                    ImageFeatures.Close();
                    if (!DeleteSandbox(sandboxDir, markerValue)) cleanupFailed = true;
                }
                AppPaths.DataDirOverride = null;
                if (readyCreated && opt.ReadyFile != null)
                {
                    if (!DeleteFileWithRetry(opt.ReadyFile)) cleanupFailed = true;
                }
                if (readyTemp != null)
                {
                    DeleteFileWithRetry(readyTemp);
                }
                if (cleanupFailed) exitCode = TestOptions.ExitFatal;
            }
            return exitCode;
        }

        private static bool ValidateSeedIniPaths(string iniPath, string sandboxDir, string fixturesDir)
        {
            try
            {
                foreach (string rawLine in File.ReadAllLines(iniPath, Encoding.UTF8))
                {
                    string line = rawLine.TrimEnd('\r');
                    string probe = line.Trim();
                    if (probe.Length == 0 || probe.StartsWith(";") || probe.StartsWith("#")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    bool pathKey = key.Equals("folder", StringComparison.OrdinalIgnoreCase)
                        || key.Equals("picked", StringComparison.OrdinalIgnoreCase)
                        || key.Equals("disabled", StringComparison.OrdinalIgnoreCase)
                        || key.Equals("last_applied", StringComparison.OrdinalIgnoreCase);
                    if (!pathKey) continue;
                    string val = line.Substring(eq + 1);
                    if (val.Length == 0) continue;
                    string full, code, message;
                    if (!TestPaths.Validate(val, sandboxDir, fixturesDir, out full, out code, out message))
                        return false;
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool ValidateConfiguredPaths(string sandboxDir, string fixturesDir)
        {
            if (!ValidatePathList(Config.Folders, sandboxDir, fixturesDir)) return false;
            if (!ValidatePathList(Config.DisabledFolders, sandboxDir, fixturesDir)) return false;
            if (!ValidatePathList(Config.ManualPicked, sandboxDir, fixturesDir)) return false;
            if (!string.IsNullOrEmpty(Config.LastApplied))
            {
                string full, code, message;
                if (!TestPaths.Validate(Config.LastApplied, sandboxDir, fixturesDir, out full, out code, out message))
                    return false;
            }
            if (!ValidatePathList(Config.MonitorLastApplied.Values, sandboxDir, fixturesDir))
                return false;
            return true;
        }

        private static bool ValidatePathList(IEnumerable<string> list, string sandboxDir, string fixturesDir)
        {
            if (list == null) return true;
            foreach (string raw in list)
            {
                if (string.IsNullOrEmpty(raw)) continue;
                string full, code, message;
                if (!TestPaths.Validate(raw, sandboxDir, fixturesDir, out full, out code, out message))
                    return false;
            }
            return true;
        }

        private static TestSession BuildSession(TestOptions opt, string sandboxDir, string token,
            TestDryRun dryRun)
        {
            return new TestSession(sandboxDir, opt.FixturesDir, dryRun);
        }

        private static bool SeedFileOk(string path)
        {
            if (path == null) return true;
            if (!File.Exists(path)) return false;
            if (TestPaths.HasReparsePoint(path)) return false;
            try
            {
                FileInfo fi = new FileInfo(path);
                if (fi.Length > MaxSeedBytes) return false;
                if ((fi.Attributes & FileAttributes.Directory) != 0) return false;
            }
            catch { return false; }
            return true;
        }

        private static bool CheckPreconditions(TestOptions opt)
        {
            if (string.IsNullOrEmpty(opt.ReadyFile)) return false;
            if (File.Exists(opt.ReadyFile) || Directory.Exists(opt.ReadyFile)) return false;
            string parent;
            try { parent = Path.GetDirectoryName(opt.ReadyFile); }
            catch { return false; }
            if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent)) return false;
            if (!DirectoryWritable(parent)) return false;

            string sandboxRoot = opt.SandboxRoot ?? Path.GetTempPath();
            if (!Directory.Exists(sandboxRoot)) return false;
            try { sandboxRoot = Path.GetFullPath(sandboxRoot); }
            catch { return false; }
            if (TestPaths.HasReparsePoint(sandboxRoot)) return false;

            if (!SeedFileOk(opt.SeedIni)) return false;
            if (!SeedFileOk(opt.SeedScenes)) return false;
            if (opt.FixturesDir != null)
            {
                if (!Directory.Exists(opt.FixturesDir)) return false;
                if (TestPaths.HasReparsePoint(opt.FixturesDir)) return false;
            }
            return true;
        }

        private static bool DirectoryWritable(string dir)
        {
            string probe = null;
            try
            {
                probe = Path.Combine(dir, ".wc-test-ready-probe-" + Process.GetCurrentProcess().Id
                    + "-" + RandomHex(4));
                using (FileStream fs = new FileStream(probe, FileMode.CreateNew, FileAccess.Write,
                    FileShare.None, 1, FileOptions.None))
                {
                }
                File.Delete(probe);
                return true;
            }
            catch
            {
                try { if (probe != null && File.Exists(probe)) File.Delete(probe); } catch { }
                return false;
            }
        }

        internal static string BaselineIni()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("language=zh\r\n");
            sb.Append("theme=light\r\n");
            sb.Append("interval_minutes=10\r\n");
            sb.Append("style=Fill\r\n");
            sb.Append("rotate_order=0\r\n");
            sb.Append("rotation_paused=0\r\n");
            sb.Append("auto_start=0\r\n");
            sb.Append("autostart_minimized=1\r\n");
            sb.Append("check_updates=0\r\n");
            sb.Append("recursive=1\r\n");
            sb.Append("sort=0\r\n");
            sb.Append("hotkey=-1\r\n");
            sb.Append("hotkey_prev=-1\r\n");
            return sb.ToString();
        }

        private static string RandomHex(int bytes)
        {
            byte[] b = RandomNumberGenerator.GetBytes(bytes);
            return Convert.ToHexString(b).ToLowerInvariant();
        }

        private static string BuildReadyJson(TestOptions opt, string sandboxDir, int port, string token)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                using (Utf8JsonWriter w = new Utf8JsonWriter(ms))
                {
                    w.WriteStartObject();
                    w.WriteNumber("protocol", TestOptions.Protocol);
                    w.WriteNumber("pid", Process.GetCurrentProcess().Id);
                    w.WriteNumber("port", port);
                    w.WriteString("token", token);
                    w.WriteString("dataDir", sandboxDir);
                    if (opt.FixturesDir != null) w.WriteString("fixturesDir", opt.FixturesDir);
                    else w.WriteNull("fixturesDir");
                    w.WriteString("version", Application.ProductVersion);
                    w.WriteString("startedAt", DateTime.UtcNow.ToString(
                        "yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture));
                    w.WriteEndObject();
                }
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        private static bool WriteReadyAtomic(string readyPath, string json, out string tempPath)
        {
            tempPath = null;
            try
            {
                string dir = Path.GetDirectoryName(readyPath);
                string tmp = Path.Combine(dir, ".wc-ready-" + Process.GetCurrentProcess().Id
                    + "-" + RandomHex(4) + ".tmp");
                tempPath = tmp;
                byte[] bytes = new UTF8Encoding(false).GetBytes(json);
                using (FileStream fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.Write(bytes, 0, bytes.Length);
                    fs.Flush(true);
                }
                File.Move(tmp, readyPath);
                tempPath = null;
                return true;
            }
            catch
            {
                return false;
            }
        }

        // Best-effort deletion with a short retry window: a just-written ready
        // file can be briefly held by AV/indexers, and treating that transient
        // lock as a fatal cleanup failure would turn a clean shutdown into 5.
        private static bool DeleteFileWithRetry(string path)
        {
            for (int attempt = 0; attempt < 25; attempt++)
            {
                try
                {
                    if (!File.Exists(path)) return true;
                    File.Delete(path);
                    if (!File.Exists(path)) return true;
                }
                catch { }
                Thread.Sleep(100);
            }
            try { return !File.Exists(path); } catch { return false; }
        }

        // Deletes the sandbox only after checking the ownership marker written
        // when the host created it. A mismatched or missing marker means this
        // directory is not ours to delete.
        private static bool DeleteSandbox(string dir, string expectedMarker)
        {
            bool validated = false;
            for (int attempt = 0; attempt < 10 && !validated; attempt++)
            {
                try
                {
                    string markerPath = Path.Combine(dir, SandboxMarkerName);
                    if (!File.Exists(markerPath))
                    {
                        if (!Directory.Exists(dir)) return true;
                        return false;
                    }
                    string content = File.ReadAllText(markerPath, Encoding.UTF8).Trim();
                    if (!string.Equals(content, expectedMarker, StringComparison.Ordinal)) return false;
                    string name = Path.GetFileName(dir);
                    if (!name.StartsWith("wc-test-", StringComparison.Ordinal)) return false;
                    validated = true;
                }
                catch
                {
                    // Transient sharing violation while reading the marker: retry.
                    if (!Directory.Exists(dir)) return true;
                    Thread.Sleep(50);
                }
            }
            if (!validated) return false;
            for (int attempt = 0; attempt < 25; attempt++)
            {
                try
                {
                    if (!Directory.Exists(dir)) return true;
                    Directory.Delete(dir, true);
                    return !Directory.Exists(dir);
                }
                catch
                {
                    Thread.Sleep(100);
                }
            }
            return !Directory.Exists(dir);
        }
    }
}
