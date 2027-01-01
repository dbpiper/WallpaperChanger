using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace WallpaperChanger
{
    // Parsed --test-mode CLI options. Nothing here touches machine-wide state
    // or writes files: TryParse is a pure syntax/range check, the host checks
    // preconditions (existing ready file, sandbox root, seed, fixtures) before
    // creating anything.
    internal sealed class TestOptions
    {
        public const string ModeFlag = "--test-mode";
        public const string ReadyFileFlag = "--test-ready-file";
        public const string SandboxRootFlag = "--test-sandbox-root";
        public const string SeedIniFlag = "--test-seed-ini";
        public const string SeedScenesFlag = "--test-seed-scenes";
        public const string FixturesDirFlag = "--test-fixtures-dir";
        public const string PortFlag = "--test-port";
        public const string MaxRuntimeFlag = "--test-max-runtime-ms";

        public const int Protocol = 1;
        public const int DefaultMaxRuntimeMs = 120000;
        public const int MinMaxRuntimeMs = 1000;
        public const int MaxMaxRuntimeMs = 3600000;
        public const int MaxBodyBytes = 64 * 1024;
        public const int MaxRequestLineBytes = 8 * 1024;
        public const int MaxHeaderBytes = 16 * 1024;
        public const int MaxConcurrentConnections = 8;
        public const int IoTimeoutMs = 5000;

        public const int ExitOk = 0;
        public const int ExitUsage = 2;
        public const int ExitPrecondition = 3;
        public const int ExitBindOrReady = 4;
        public const int ExitFatal = 5;
        public const int ExitTimeout = 6;

        public string ReadyFile;
        public string SandboxRoot;      // null means system temp directory
        public string SeedIni;          // null means deterministic baseline ini
        public string SeedScenes;       // null means no seeded scenes.json
        public string FixturesDir;      // null means no fixture root
        public int Port = 0;
        public int MaxRuntimeMs = DefaultMaxRuntimeMs;

        public static bool TryParse(string[] args, out TestOptions options, out string error)
        {
            options = new TestOptions();
            error = null;
            if (args == null || args.Length == 0 || args[0] == null
                || !args[0].Equals(ModeFlag, StringComparison.OrdinalIgnoreCase))
            {
                error = "missing --test-mode";
                return false;
            }

            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            bool haveReady = false;
            for (int i = 1; i < args.Length; i++)
            {
                string a = args[i] ?? "";
                string flag = a.ToLowerInvariant();
                if (flag != ReadyFileFlag && flag != SandboxRootFlag && flag != SeedIniFlag
                    && flag != SeedScenesFlag && flag != FixturesDirFlag && flag != PortFlag
                    && flag != MaxRuntimeFlag)
                {
                    error = "unknown argument: " + a;
                    return false;
                }
                if (!seen.Add(flag))
                {
                    error = "duplicate argument: " + a;
                    return false;
                }
                if (i + 1 >= args.Length)
                {
                    error = "missing value for " + a;
                    return false;
                }
                string v = args[++i] ?? "";
                switch (flag)
                {
                    case ReadyFileFlag:
                        if (!TryAbsolute(v, out options.ReadyFile))
                        {
                            error = "ready file must be an absolute path";
                            return false;
                        }
                        haveReady = true;
                        break;
                    case SandboxRootFlag:
                        if (!TryAbsolute(v, out options.SandboxRoot))
                        {
                            error = "sandbox root must be an absolute path";
                            return false;
                        }
                        break;
                    case SeedIniFlag:
                        if (!TryAbsolute(v, out options.SeedIni))
                        {
                            error = "seed ini must be an absolute path";
                            return false;
                        }
                        break;
                    case SeedScenesFlag:
                        if (!TryAbsolute(v, out options.SeedScenes))
                        {
                            error = "seed scenes must be an absolute path";
                            return false;
                        }
                        break;
                    case FixturesDirFlag:
                        if (!TryAbsolute(v, out options.FixturesDir))
                        {
                            error = "fixtures dir must be an absolute path";
                            return false;
                        }
                        break;
                    case PortFlag:
                        int p;
                        if (!int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out p)
                            || p < 0 || p > 65535)
                        {
                            error = "port must be 0..65535";
                            return false;
                        }
                        options.Port = p;
                        break;
                    case MaxRuntimeFlag:
                        int ms;
                        if (!int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out ms)
                            || ms < MinMaxRuntimeMs || ms > MaxMaxRuntimeMs)
                        {
                            error = "max runtime out of range";
                            return false;
                        }
                        options.MaxRuntimeMs = ms;
                        break;
                }
            }
            if (!haveReady)
            {
                error = "missing --test-ready-file";
                return false;
            }
            return true;
        }

        private static bool TryAbsolute(string raw, out string full)
        {
            full = null;
            if (string.IsNullOrEmpty(raw)) return false;
            for (int i = 0; i < raw.Length; i++)
            {
                if (raw[i] < 32) return false;
            }
            try
            {
                if (!Path.IsPathFullyQualified(raw)) return false;
                full = Path.GetFullPath(raw);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    // Path safety shared by the seed check and the path-bearing actions.
    // A path is only usable when it resolves inside one of the explicit allowed
    // roots and none of its components is a reparse point, an alternate data
    // stream or a Windows-ambiguous trailing space/dot component.
    internal static class TestPaths
    {
        public delegate bool RootLookup(out string[] roots);

        public static bool TryNormalize(string raw, out string full, out string message)
        {
            full = null;
            message = null;
            if (string.IsNullOrWhiteSpace(raw))
            {
                message = "path is empty";
                return false;
            }
            for (int i = 0; i < raw.Length; i++)
            {
                if (raw[i] < 32)
                {
                    message = "path contains a control character";
                    return false;
                }
            }
            try
            {
                full = Path.GetFullPath(raw);
            }
            catch
            {
                message = "path is not valid";
                return false;
            }
            return true;
        }

        public static bool IsWithinRoot(string full, string root)
        {
            if (string.IsNullOrEmpty(full) || string.IsNullOrEmpty(root)) return false;
            string r;
            try { r = Path.GetFullPath(root).TrimEnd('\\', '/'); }
            catch { return false; }
            if (r.Length == 0) return false;
            if (full.Equals(r, StringComparison.OrdinalIgnoreCase)) return true;
            return full.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsInAnyRoot(string full, string sandboxDir, string fixturesDir)
        {
            if (IsWithinRoot(full, sandboxDir)) return true;
            if (!string.IsNullOrEmpty(fixturesDir) && IsWithinRoot(full, fixturesDir)) return true;
            return false;
        }

        // True when any existing component (from the drive/UNC root down to the
        // path itself) is a reparse point (junction or symlink). Missing tails
        // are not inspected; callers that need existence check it separately.
        public static bool HasReparsePoint(string full)
        {
            try
            {
                string root = Path.GetPathRoot(full) ?? "";
                if (root.Length > 0)
                {
                    try
                    {
                        FileAttributes ra = File.GetAttributes(root);
                        if ((ra & FileAttributes.ReparsePoint) != 0) return true;
                    }
                    catch { }
                }
                string rest = full.Substring(Math.Min(root.Length, full.Length));
                string[] parts = rest.Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
                string cur = root;
                for (int i = 0; i < parts.Length; i++)
                {
                    cur = Path.Combine(cur, parts[i]);
                    FileAttributes a;
                    try { a = File.GetAttributes(cur); }
                    catch { break; }
                    if ((a & FileAttributes.ReparsePoint) != 0) return true;
                }
                return false;
            }
            catch
            {
                return true;
            }
        }

        public static bool HasAlternateDataStream(string full)
        {
            try
            {
                string root = Path.GetPathRoot(full) ?? "";
                string rest = full.Substring(Math.Min(root.Length, full.Length));
                return rest.IndexOf(':') >= 0;
            }
            catch { return true; }
        }

        public static bool HasBadComponent(string full)
        {
            try
            {
                string root = Path.GetPathRoot(full) ?? "";
                string rest = full.Substring(Math.Min(root.Length, full.Length));
                foreach (string part in rest.Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (part.EndsWith(" ", StringComparison.Ordinal) || part.EndsWith(".", StringComparison.Ordinal))
                        return true;
                    for (int i = 0; i < part.Length; i++)
                    {
                        char c = part[i];
                        if (c == '<' || c == '>' || c == '"' || c == '|' || c == '?' || c == '*')
                            return true;
                    }
                }
                return false;
            }
            catch { return true; }
        }

        private static bool HasRawBadComponent(string raw)
        {
            foreach (string part in raw.Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                // "." and ".." are navigation components resolved by GetFullPath
                // and then checked by root containment; every other component
                // must not carry a trailing space/dot that Windows would strip
                // silently (which could alias a different path).
                if (part == "." || part == "..") continue;
                if (part.EndsWith(" ", StringComparison.Ordinal)
                    || part.EndsWith(".", StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        // Validates a path argument for an action. Existence is checked by the
        // caller because directories and files differ per action.
        public static bool Validate(string raw, string sandboxDir, string fixturesDir,
            out string full, out string errorCode, out string message)
        {
            full = null;
            errorCode = "invalid_argument";
            if (raw != null && HasRawBadComponent(raw))
            {
                errorCode = "path_not_allowed";
                message = "path has an ambiguous trailing space or dot component";
                return false;
            }
            if (!TryNormalize(raw, out full, out message))
            {
                return false;
            }
            if (!IsInAnyRoot(full, sandboxDir, fixturesDir))
            {
                errorCode = "path_not_allowed";
                message = "path is outside the allowed roots";
                return false;
            }
            if (HasAlternateDataStream(full) || HasBadComponent(full) || HasReparsePoint(full))
            {
                errorCode = "path_not_allowed";
                message = "path is not allowed";
                return false;
            }
            message = null;
            return true;
        }
    }
}
