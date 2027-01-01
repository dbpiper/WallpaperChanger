using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace WallpaperChanger
{
    // Decide where per-user data (config, log) lives.
    // - Portable run (exe next to writable folder): keep next to the exe.
    // - Installed under Program Files (not writable): fall back to
    //   %LocalAppData%\WallpaperChanger so settings actually persist.
    public static class AppPaths
    {
        private static string dataDir;

        // Resolve the handful of known folders the app needs without calling
        // Environment.GetFolderPath. On Windows that API goes through
        // SHGetKnownFolderPath (shell32 + windows.storage + the shell proxy
        // stubs): measured ~1.5 MB of working set that stays mapped for the
        // whole tray session. The environment/registry sources below are what
        // the shell itself expands those folders from, and keep the tray
        // process free of the shell stack.
        public static string KnownFolder(Environment.SpecialFolder kind)
        {
            try
            {
                switch (kind)
                {
                    case Environment.SpecialFolder.LocalApplicationData:
                        return EnvOr("LOCALAPPDATA",
                            Path.Combine(EnvOr("USERPROFILE", ""), "AppData", "Local"));
                    case Environment.SpecialFolder.ApplicationData:
                        return EnvOr("APPDATA",
                            Path.Combine(EnvOr("USERPROFILE", ""), "AppData", "Roaming"));
                    case Environment.SpecialFolder.Startup:
                        string reg = ReadUserShellFolder("Startup");
                        if (!string.IsNullOrEmpty(reg)) return reg;
                        return Path.Combine(KnownFolder(Environment.SpecialFolder.ApplicationData),
                            "Microsoft", "Windows", "Start Menu", "Programs", "Startup");
                    case Environment.SpecialFolder.ProgramFiles:
                        return EnvOr("ProgramFiles", @"C:\Program Files");
                    case Environment.SpecialFolder.ProgramFilesX86:
                        return EnvOr("ProgramFiles(x86)", @"C:\Program Files (x86)");
                    case Environment.SpecialFolder.Windows:
                        return EnvOr("SystemRoot", EnvOr("windir",
                            Environment.GetEnvironmentVariable("SystemDrive") ?? "C:") + @"\Windows");
                }
            }
            catch { }
            return "";
        }

        private static string EnvOr(string name, string fallback)
        {
            string v = Environment.GetEnvironmentVariable(name);
            return string.IsNullOrEmpty(v) ? fallback : v;
        }

        private static string ReadUserShellFolder(string valueName)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders"))
                {
                    string s = k == null ? null : k.GetValue(valueName) as string;
                    if (string.IsNullOrEmpty(s)) return null;
                    return Environment.ExpandEnvironmentVariables(s);
                }
            }
            catch { return null; }
        }

        public static string DataDir
        {
            get
            {
                if (dataDir == null) Init();
                return dataDir;
            }
        }

        // Test hook: point the config and log at a throwaway directory. The
        // persistence test has to write, close and re-read the ini the way a
        // restart does, and doing that against the real file would clobber the
        // user's settings. Nothing in the product sets this.
        internal static string DataDirOverride
        {
            set
            {
                if (value == null) dataDir = null;
                else dataDir = value;
            }
        }

        private static void Init()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            // A protected install location never hosts the config, even when
            // this process happens to be elevated and could write there. The
            // installer's "start the app" step and the in-app updater both
            // launch the exe with an admin token, so a plain writability
            // probe says yes, the app then reads an empty ini next to the exe,
            // and the user's real settings in %LocalAppData% look lost. Same
            // rule for both tokens = one config no matter how it was started.
            if (!InProtectedRoot(dir))
            {
                try
                {
                    string probe = Path.Combine(dir, ".wc_write_test");
                    using (FileStream fs = new FileStream(probe, FileMode.Create, FileAccess.Write,
                        FileShare.None, 1, FileOptions.DeleteOnClose))
                    {
                    }
                    dataDir = dir;
                    return;
                }
                catch
                {
                    // exe dir not writable
                }
            }

            string alt = Path.Combine(AppPaths.KnownFolder(Environment.SpecialFolder.LocalApplicationData),
                "WallpaperChanger");
            try
            {
                Directory.CreateDirectory(alt);
                dataDir = alt;
            }
            catch
            {
                dataDir = dir;
            }
        }

        // True when the directory is (or sits under) Program Files,
        // Program Files (x86) or the Windows folder. internal so /pickertest
        // can pin the boundaries down (a sibling folder like "Program
        // FilesExtra" must stay portable).
        internal static bool InProtectedRoot(string dir)
        {
            string full;
            try { full = Path.GetFullPath(dir).TrimEnd('\\'); }
            catch { return false; }

            Environment.SpecialFolder[] roots = new Environment.SpecialFolder[]
            {
                Environment.SpecialFolder.ProgramFiles,
                Environment.SpecialFolder.ProgramFilesX86,
                Environment.SpecialFolder.Windows
            };
            foreach (Environment.SpecialFolder kind in roots)
            {
                string root = AppPaths.KnownFolder(kind);
                if (string.IsNullOrEmpty(root)) continue;
                try { root = Path.GetFullPath(root).TrimEnd('\\'); }
                catch { continue; }
                if (full.Equals(root, StringComparison.OrdinalIgnoreCase)) return true;
                if (full.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }

    // Single source of option defaults: field initialisers, load fallbacks and
    // the Reset features all read these values, so they cannot drift apart.
    public static class ConfigDefaults
    {
        public const int IntervalMinutes = 10;
        public const WallpaperStyle Style = WallpaperStyle.Fill;
        public const int RotateOrder = 0;
        public const bool AutoStart = false;
        public const bool AutoStartMinimized = true;
        public const bool Recursive = true;
        public const bool CheckUpdates = true;
        public const bool AspectAware = false;
        public const bool ColorMode = false;
        public const bool ColorSlide = false;
        public const bool ColorRhythm = true;
        public const bool ColorDim = true;
        public const int Hotkey = -1;
        public const int HotkeyPrev = 8;
        public const AppTheme ThemeMode = AppTheme.Light;
        public const int PickerSort = 0;
        public const int DisplayMode = 0;
        public const int DisplayUpdate = 0;

        // Empty means "not chosen yet": Loc.Init() detects the OS language.
        // The effective default is that detected language.
        public static string DefaultLanguage
        {
            get { return Loc.DefaultLanguage(); }
        }
    }

    // Plain key=value config file (self-contained, UTF-8).
    // "folder=" may appear multiple times to add several picture folders.
    public static class Config
    {
        public static List<string> Folders = new List<string>();
        public static int IntervalMinutes = ConfigDefaults.IntervalMinutes;   // 1,5,10,30,60,360,720,1440

        // Largest interval the rotation timer can actually be given: it stores
        // IntervalMinutes * 60000 in an int, and Timer.Interval rejects a
        // negative value by throwing. Everything that reads the interval from
        // outside (the ini today, anything else tomorrow) clamps to this.
        public const int MaxIntervalMinutes = int.MaxValue / 60000;   // 35791

        public static WallpaperStyle Style = ConfigDefaults.Style;
        // Rotation order: 0 random (shuffled, no repeats), 1 newest modified
        // first, 2 oldest modified first. Stored as rotate_order=; configs
        // written before that key existed only carry random= and are mapped
        // on load. RandomOrder is derived from it so the two cannot drift.
        public static int RotateOrder = ConfigDefaults.RotateOrder;

        // User-initiated pause of automatic rotation. Stored as
        // rotation_paused=; pressing pause/resume writes it straight away (like
        // language and theme), because a tray quit or a restart never presses
        // the footer save button. A missing key reads as off, which keeps
        // configs written before this option existed rotating as before.
        public static bool RotationPaused = false;

        public static bool RandomOrder
        {
            get { return RotateOrder == 0; }
        }
        public static bool AutoStart = ConfigDefaults.AutoStart;

        // When the Startup shortcut launches the app, hide straight into the
        // tray instead of showing the window. Only meaningful while AutoStart
        // is on (the General page greys it out otherwise); the preference is
        // still kept while it is greyed so turning AutoStart back on restores
        // it. Stored as autostart_minimized=; a missing key reads as on, which
        // keeps configs written before this option existed behaving as before.
        public static bool AutoStartMinimized = ConfigDefaults.AutoStartMinimized;
        public static bool Recursive = ConfigDefaults.Recursive;

        // Background update check at startup. On by default: it only reads the
        // static update manifest, never installs anything without the user
        // choosing "Install update" in the popup or on the General page. Stored
        // as check_updates=; a missing key reads as on.
        public static bool CheckUpdates = ConfigDefaults.CheckUpdates;

        // Prefer wallpapers whose shape matches the screen's orientation.
        // Stored as aspect_aware=; only 1/true turns it on, a missing key
        // reads as off.
        public static bool AspectAware = ConfigDefaults.AspectAware;

        // Colour rhythm master switch (color_mode=) and its first sub-item,
        // colour slide (color_slide=). The master is off by default; rhythm
        // and dim default on, slide defaults off.
        public static bool ColorMode = ConfigDefaults.ColorMode;
        public static bool ColorSlide = ConfigDefaults.ColorSlide;
        public static bool ColorRhythm = ConfigDefaults.ColorRhythm;
        public static bool ColorDim = ConfigDefaults.ColorDim;

        // Version the user chose "Skip this version" for. Stored as
        // skip_version=. Only that exact version suppresses the popup; a
        // newer manifest prompts again. Missing or malformed reads as empty.
        public static string SkipVersion = "";
        public static int Hotkey = ConfigDefaults.Hotkey;            // -1 none, 0-9 = Ctrl+digit (next wallpaper)
        public static int HotkeyPrev = ConfigDefaults.HotkeyPrev;         // -1 none, 0-9 = Ctrl+digit (previous wallpaper)

        // UI language: "zh" / "en" / "ja". Empty string means "not chosen
        // yet" - the app then detects from the OS UI language on first run.
        public static string Language = "";

        // Colour scheme: light is the plain system look, dark repaints every
        // window from the palette in Theme.cs.
        public static AppTheme ThemeMode = ConfigDefaults.ThemeMode;

        // Last window size, in 96-DPI logical units (0 = never resized, use
        // the designed size). Storing logical units means the window comes
        // back the same apparent size when it is reopened on a monitor with
        // a different scaling factor.
        public static int WindowWidth = 0;
        public static int WindowHeight = 0;

        // Sort order of the manual picker's grid, as the index of its own
        // SortMode enum: 0 file name A-Z (the historical order), 1 Z-A,
        // 2 modified newest first, 3 oldest first, 4 largest first,
        // 5 smallest first. Out-of-range values fall back to 0 on load, so a
        // hand-edited ini cannot break the picker.
        public static int PickerSort = ConfigDefaults.PickerSort;

        // Manual wallpaper picker: the checked file set alone decides the mode.
        // When ManualPicked is non-empty, every forward switch (manual next,
        // auto timer) draws from scanned images that are also in ManualPicked;
        // the random/order mode keeps working on that smaller pool unchanged.
        // No master switch: checking at least one wallpaper turns the feature
        // on, unchecking all of them turns it off.
        public static List<string> ManualPicked = new List<string>();

        // The wallpaper the last successful apply put on screen, so the next
        // session resumes the time-ordered walk after it instead of starting
        // over at the top of the pool. Runtime state, not a setting: it is
        // written the moment a wallpaper lands (MainForm.RememberApplied),
        // never from the footer save button. Empty = nothing applied yet,
        // which is also how a config written before this key existed reads.
        public static string LastApplied = "";

        // Multi-monitor policy. display_mode: 0 shared, 1 independent;
        // display_update: 0 together, 1 sequential. The only valid sequential
        // state is independent, so Load() normalises contradictions to 0.
        public static int DisplayMode = ConfigDefaults.DisplayMode;
        public static int DisplayUpdate = ConfigDefaults.DisplayUpdate;

        // Per-monitor resume cursor keyed by the shell monitor device path.
        // Only successful writes update it. Values are stored encoded so a
        // path's trailing spaces, '=' and non-ASCII characters round-trip.
        public static Dictionary<string, string> MonitorLastApplied =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Monitor id the next sequential step targets, so a restart resumes
        // the A -> B -> C cycle instead of starting over on the primary.
        public static string DisplayNext = "";

        // Per-monitor wallpaper-source bindings, independent mode only. One
        // display_sources=<pct(monitorId)>|<pct(source)> line per binding, the
        // same repeatable shape as display_last=. A source is either a folder
        // path or "cloud:<subscription id>" for an enabled cloud source. A
        // monitor with no entry follows the global pool (every enabled source),
        // so an upgraded config keeps behaving exactly as before.
        public const string CloudBindingPrefix = "cloud:";

        public static Dictionary<string, List<string>> MonitorSources =
            new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        public static bool IsCloudBindingToken(string token)
        {
            return !string.IsNullOrEmpty(token)
                && token.StartsWith(CloudBindingPrefix, StringComparison.OrdinalIgnoreCase);
        }

        public static string CloudBindingToken(string sourceId)
        {
            return CloudBindingPrefix + (sourceId ?? "");
        }

        public static string CloudBindingId(string token)
        {
            if (!IsCloudBindingToken(token)) return "";
            return token.Substring(CloudBindingPrefix.Length).Trim();
        }

        public static List<string> GetMonitorSources(string monitorId)
        {
            List<string> list;
            if (!string.IsNullOrEmpty(monitorId)
                && MonitorSources.TryGetValue(monitorId, out list) && list != null)
            {
                return new List<string>(list);
            }
            return new List<string>();
        }

        // An empty selection clears the monitor's lines entirely: "no binding"
        // and "bound to nothing" are the same state (follow the global pool).
        public static void SetMonitorSources(string monitorId, List<string> folders)
        {
            if (string.IsNullOrEmpty(monitorId)) return;
            List<string> keep = new List<string>();
            if (folders != null)
            {
                foreach (string f in folders)
                {
                    if (string.IsNullOrEmpty(f)) continue;
                    bool seen = false;
                    foreach (string k in keep)
                    {
                        if (string.Equals(k, f, StringComparison.OrdinalIgnoreCase)) { seen = true; break; }
                    }
                    if (!seen) keep.Add(f);
                }
            }
            if (keep.Count == 0) MonitorSources.Remove(monitorId);
            else MonitorSources[monitorId] = keep;
        }

        // Optional cloud wallpaper subscriptions. Each entry is one
        // cloud_source= line (percent-encoded fields); old builds ignore the
        // unknown key and keep their local folders untouched.
        internal static List<CloudSourceConfig> CloudSources = new List<CloudSourceConfig>();

        // Wallhaven API key encrypted with Windows DPAPI for the current user.
        // Empty means no key; plaintext is never written to this config.
        internal static string WallhavenKeyCipher = "";

        internal static CloudSourceConfig FindCloudSource(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (CloudSourceConfig s in CloudSources)
            {
                if (s != null && string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase)) return s;
            }
            return null;
        }

        public static string GetMonitorLastApplied(string monitorId)
        {
            string v;
            if (!string.IsNullOrEmpty(monitorId)
                && MonitorLastApplied.TryGetValue(monitorId, out v)) return v ?? "";
            return "";
        }

        public static void SetMonitorLastApplied(string monitorId, string path)
        {
            if (string.IsNullOrEmpty(monitorId) || string.IsNullOrEmpty(path)) return;
            MonitorLastApplied[monitorId] = path;
        }

        // Wallpaper sources the user temporarily turned off in the source
        // manager. A disabled source is skipped by every scan, so its images
        // never enter rotation, but it keeps its slot in Folders and its
        // checked wallpapers stay in ManualPicked -- re-enabling restores
        // everything with one click.
        public static List<string> DisabledFolders = new List<string>();

        private static string ConfigPath
        {
            get
            {
                return Path.Combine(AppPaths.DataDir, "WallpaperChanger.ini");
            }
        }

        // A source is enabled unless its path is listed in DisabledFolders.
        // Comparison is case-insensitive on trimmed paths; a null entry is
        // treated as disabled so it can never sneak into a scan.
        public static bool IsSourceEnabled(string folder)
        {
            if (string.IsNullOrEmpty(folder)) return false;
            string f = folder.Trim();
            foreach (string d in DisabledFolders)
            {
                if (d != null && string.Equals(d.Trim(), f, StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }

        // Sources that participate in rotation right now: every configured
        // folder minus the disabled ones. Scanners call this instead of
        // reading Folders directly.
        public static List<string> EnabledFolders()
        {
            List<string> r = new List<string>();
            foreach (string f in Folders)
            {
                if (IsSourceEnabled(f)) r.Add(f);
            }
            return r;
        }

        // Drop 'disabled' entries that no longer match a configured folder,
        // so a manually edited ini cannot leave dangling state behind.
        private static void PruneDisabled()
        {
            if (DisabledFolders.Count == 0) return;
            List<string> keep = new List<string>();
            foreach (string d in DisabledFolders)
            {
                if (d == null) continue;
                foreach (string f in Folders)
                {
                    if (f != null && string.Equals(d.Trim(), f.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        keep.Add(d);
                        break;
                    }
                }
            }
            DisabledFolders = keep;
        }

        public static void Load()
        {
            DisplayMode = DisplayPolicy.Shared;
            DisplayUpdate = DisplayPolicy.Together;
            MonitorLastApplied.Clear();
            DisplayNext = "";
            MonitorSources = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            CloudSources = new List<CloudSourceConfig>();
            WallhavenKeyCipher = "";
            try
            {
                if (!File.Exists(ConfigPath)) return;
                Dictionary<string, string> single = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                List<string> folderList = new List<string>();
                List<string> pickedList = new List<string>();
                List<string> disabledList = new List<string>();
                List<string> displayLastList = new List<string>();
                List<string> displaySourceList = new List<string>();
                List<string> cloudSourceList = new List<string>();
                foreach (string rawLine in File.ReadAllLines(ConfigPath, Encoding.UTF8))
                {
                    // TrimEnd('\r') only: the whole-line Trim() below used to eat
                    // a trailing space that is part of a path value. Blank and
                    // comment detection is done on the trimmed form.
                    string line = rawLine.TrimEnd('\r');
                    string probe = line.Trim();
                    if (probe.Length == 0 || probe.StartsWith(";") || probe.StartsWith("#")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    // Path values keep their trailing spaces. Windows allows a
                    // directory name to end in one ("mkdir 'a '" is legal), and
                    // trimming it on load turned a valid source into a path that
                    // does not exist, so the source silently disappeared from the
                    // list. Only the right-hand whitespace is at risk; the leading
                    // one cannot be part of a path written after "key=".
                    bool isPathKey = string.Equals(key, "folder", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(key, "picked", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(key, "disabled", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(key, "last_applied", StringComparison.OrdinalIgnoreCase);
                    string val = isPathKey
                        ? line.Substring(eq + 1)
                        : line.Substring(eq + 1).Trim();
                    if (string.Equals(key, "folder", StringComparison.OrdinalIgnoreCase))
                    {
                        if (val.Length > 0) folderList.Add(val);
                    }
                    else if (string.Equals(key, "picked", StringComparison.OrdinalIgnoreCase))
                    {
                        if (val.Length > 0) pickedList.Add(val);
                    }
                    else if (string.Equals(key, "disabled", StringComparison.OrdinalIgnoreCase))
                    {
                        if (val.Length > 0) disabledList.Add(val);
                    }
                    else if (string.Equals(key, "display_last", StringComparison.OrdinalIgnoreCase))
                    {
                        if (val.Length > 0) displayLastList.Add(val);
                    }
                    else if (string.Equals(key, "display_sources", StringComparison.OrdinalIgnoreCase))
                    {
                        if (val.Length > 0) displaySourceList.Add(val);
                    }
                    else if (string.Equals(key, "cloud_source", StringComparison.OrdinalIgnoreCase))
                    {
                        if (val.Length > 0) cloudSourceList.Add(val);
                    }
                    else
                    {
                        single[key] = val;
                    }
                }

                if (folderList.Count > 0) Folders = folderList;
                ManualPicked = pickedList;
                DisabledFolders = disabledList;
                HashSet<string> cloudIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string encoded in cloudSourceList)
                {
                    CloudSourceConfig cs;
                    if (CloudSourceConfig.TryDecode(encoded, out cs) && cloudIds.Add(cs.Id))
                        CloudSources.Add(cs);
                }
                string cloudV;
                if (single.TryGetValue("cloud_wallhaven_key", out cloudV) && cloudV.Length > 0)
                {
                    try { WallhavenKeyCipher = Convert.FromBase64String(cloudV).Length > 0 ? cloudV : ""; }
                    catch { WallhavenKeyCipher = ""; }
                }
                PruneDisabled();
                string v;
                if (single.TryGetValue("interval_minutes", out v))
                {
                    int n;
                    // Upper bound matters: the timer does IntervalMinutes * 60000
                    // in an int, so anything above 35791 minutes overflows to a
                    // negative value and Timer.Interval throws in the
                    // constructor - the app died on launch with no window and no
                    // explanation. The ceiling below IS that threshold:
                    // 2147483647 / 60000 = 35791. A year (525600) was written
                    // here once and still overflowed, i.e. the comment described
                    // the crash the line next to it caused.
                    if (int.TryParse(v, out n) && n > 0) IntervalMinutes = Math.Min(n, MaxIntervalMinutes);
                }
                if (single.TryGetValue("style", out v))
                {
                    WallpaperStyle s;
                    if (Enum.TryParse<WallpaperStyle>(v, true, out s)) Style = s;
                }
                if (single.TryGetValue("rotate_order", out v))
                {
                    int n;
                    if (int.TryParse(v, out n) && n >= 0 && n <= 2) RotateOrder = n;
                    else RotateOrder = ConfigDefaults.RotateOrder;
                }
                else if (single.TryGetValue("random", out v))
                {
                    // Legacy key. random=0 used to mean "walk by file name",
                    // which no longer exists; newest-first is the closest
                    // surviving order, and it is what an old in-order config
                    // gets after this upgrade.
                    RotateOrder = (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase)) ? 0 : 1;
                }
                // Only an explicit on spelling pauses rotation; a missing key or
                // junk falls back to the compiled default (rotating).
                if (single.TryGetValue("rotation_paused", out v))
                    RotationPaused = (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase));
                else
                    RotationPaused = false;

                // Where the last session stopped switching. A missing or blank
                // value means "no record", and the walk starts at the front.
                // Trailing spaces are part of the path, so no Trim() here - only a
                // blank value means "no record".
                if (single.TryGetValue("last_applied", out v))
                    LastApplied = v.Length > 0 ? v.TrimEnd('\r') : "";
                int displayMode = DisplayMode;
                int displayUpdate = DisplayUpdate;
                if (single.TryGetValue("display_mode", out v) && int.TryParse(v, out displayMode))
                {
                }
                else
                {
                    displayMode = ConfigDefaults.DisplayMode;
                }
                if (single.TryGetValue("display_update", out v) && int.TryParse(v, out displayUpdate))
                {
                }
                else
                {
                    displayUpdate = ConfigDefaults.DisplayUpdate;
                }
                DisplayPolicy.Normalize(ref displayMode, ref displayUpdate);
                DisplayMode = displayMode;
                DisplayUpdate = displayUpdate;
                if (single.TryGetValue("display_next", out v) && v.Length > 0)
                {
                    try { DisplayNext = Uri.UnescapeDataString(v); }
                    catch { DisplayNext = ""; }
                }
                if (DisplayMode != DisplayPolicy.Independent
                    || DisplayUpdate != DisplayPolicy.Sequential)
                {
                    DisplayNext = "";
                }
                foreach (string entry in displayLastList)
                {
                    int bar = entry.IndexOf('|');
                    if (bar <= 0 || bar >= entry.Length - 1) continue;
                    string id, path;
                    try
                    {
                        id = Uri.UnescapeDataString(entry.Substring(0, bar));
                        path = Uri.UnescapeDataString(entry.Substring(bar + 1));
                    }
                    catch
                    {
                        continue;
                    }
                    if (id.Length > 0 && path.Length > 0) SetMonitorLastApplied(id, path);
                }
                foreach (string entry in displaySourceList)
                {
                    int bar = entry.IndexOf('|');
                    if (bar <= 0 || bar >= entry.Length - 1) continue;
                    string id, folder;
                    try
                    {
                        id = Uri.UnescapeDataString(entry.Substring(0, bar));
                        folder = Uri.UnescapeDataString(entry.Substring(bar + 1));
                    }
                    catch
                    {
                        continue;
                    }
                    if (id.Length == 0 || folder.Length == 0) continue;
                    List<string> bound = GetMonitorSources(id);
                    bound.Add(folder);
                    MonitorSources[id] = bound;
                }
                if (single.TryGetValue("auto_start", out v)) AutoStart = (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase));
                // Explicitly off only for a recognised "off" spelling. A missing key
                // restores the compiled default (on), and junk falls back to it
                // too instead of silently flipping the option.
                if (single.TryGetValue("autostart_minimized", out v))
                    AutoStartMinimized = !(v == "0" || v.Equals("false", StringComparison.OrdinalIgnoreCase));
                else
                    AutoStartMinimized = ConfigDefaults.AutoStartMinimized;
                if (single.TryGetValue("check_updates", out v)) CheckUpdates = (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase));
                if (single.TryGetValue("aspect_aware", out v)) AspectAware = (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase));
                if (single.TryGetValue("color_mode", out v)) ColorMode = (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase));
                else ColorMode = ConfigDefaults.ColorMode;
                if (single.TryGetValue("color_slide", out v))
                    ColorSlide = !(v == "0" || v.Equals("false", StringComparison.OrdinalIgnoreCase));
                else
                    ColorSlide = ConfigDefaults.ColorSlide;
                if (single.TryGetValue("color_rhythm", out v))
                    ColorRhythm = !(v == "0" || v.Equals("false", StringComparison.OrdinalIgnoreCase));
                else
                    ColorRhythm = ConfigDefaults.ColorRhythm;
                if (single.TryGetValue("color_dim", out v))
                    ColorDim = !(v == "0" || v.Equals("false", StringComparison.OrdinalIgnoreCase));
                else
                    ColorDim = ConfigDefaults.ColorDim;
                if (single.TryGetValue("skip_version", out v))
                {
                    string sv = v.Trim();
                    bool valid = sv.Length > 0 && sv.Length <= 64;
                    for (int i = 0; valid && i < sv.Length; i++)
                    {
                        char c = sv[i];
                        if (!(char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '+')) valid = false;
                    }
                    SkipVersion = valid ? sv : "";
                }
                else
                {
                    SkipVersion = "";
                }
                if (single.TryGetValue("recursive", out v)) Recursive = (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase));
                if (single.TryGetValue("sort", out v))
                {
                    int n;
                    if (int.TryParse(v, out n) && n >= 0 && n <= 5) PickerSort = n;
                    else PickerSort = ConfigDefaults.PickerSort;
                }
                if (single.TryGetValue("language", out v))
                {
                    v = v.Trim().ToLowerInvariant();
                    if (v == "zh" || v == "en" || v == "ja") Language = v;
                }
                if (single.TryGetValue("theme", out v))
                {
                    ThemeMode = Theme.FromConfig(v.Trim());
                }
                if (single.TryGetValue("manual_enabled", out v))
                {
                    // Legacy: older configs used a master switch. It is ignored
                    // now that the checked set alone drives the mode.
                }
                if (single.TryGetValue("hotkey", out v))
                {
                    int n;
                    if (int.TryParse(v, out n) && n >= -1 && n <= 9) Hotkey = n;
                }
                if (single.TryGetValue("hotkey_prev", out v))
                {
                    int n;
                    if (int.TryParse(v, out n) && n >= -1 && n <= 9) HotkeyPrev = n;
                }
                if (single.TryGetValue("window_size", out v))
                {
                    // "<w>x<h>" in 96-DPI logical units. Anything malformed,
                    // absurd or below the floor is dropped so a hand-edited
                    // config can never produce an unusable window.
                    int sep = v.IndexOf('x');
                    int w, h;
                    if (sep > 0 &&
                        int.TryParse(v.Substring(0, sep).Trim(), out w) &&
                        int.TryParse(v.Substring(sep + 1).Trim(), out h) &&
                        w >= 400 && w <= 10000 && h >= 300 && h <= 10000)
                    {
                        WindowWidth = w;
                        WindowHeight = h;
                    }
                }
            }
            catch
            {
                // keep defaults on any parse problem
            }
        }

        // Returns false when the file could not be written. Callers that show a
        // "saved" message must check it: the old version swallowed every
        // failure, so a read-only data directory or a full disk produced a
        // confident "已保存" and settings that were simply gone next launch.
        //
        // The write itself is atomic: a sibling .tmp is written and then
        // swapped in with File.Replace, keeping one .bak. File.WriteAllText on
        // the real file truncates it to zero bytes first, so a failure halfway
        // through destroyed the previous settings instead of leaving them.
        public static bool Save()
        {
            if (TestHooks.ConfigSaveFailures > 0)
            {
                TestHooks.ConfigSaveFailures = TestHooks.ConfigSaveFailures - 1;
                return false;
            }
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("; WallpaperChanger configuration");
                sb.AppendLine("; Multiple 'folder=' lines = multiple source folders");
                sb.AppendLine("; Multiple 'picked=' lines = files checked in the manual picker");
                foreach (string folder in Folders)
                {
                    sb.AppendLine("folder=" + folder);
                }
                sb.AppendLine("; 'disabled=' lines name sources turned off in the source manager");
                foreach (string off in DisabledFolders)
                {
                    sb.AppendLine("disabled=" + off);
                }
                foreach (string picked in ManualPicked)
                {
                    sb.AppendLine("picked=" + picked);
                }
                foreach (CloudSourceConfig cs in CloudSources)
                {
                    if (cs == null) continue;
                    sb.AppendLine("cloud_source=" + cs.Encode());
                }
                if (!string.IsNullOrEmpty(WallhavenKeyCipher))
                {
                    sb.AppendLine("cloud_wallhaven_key=" + WallhavenKeyCipher);
                }
                sb.AppendLine("language=" + (Language.Length > 0 ? Language : "zh"));
                sb.AppendLine("theme=" + Theme.ToConfig(ThemeMode));
                sb.AppendLine("interval_minutes=" + IntervalMinutes);
                sb.AppendLine("style=" + Style);
                // random= is still written for builds that only know that key
                // (a downgrade then reads "not random" instead of "random");
                // rotate_order= is what this build reads back.
                sb.AppendLine("random=" + (RandomOrder ? "1" : "0"));
                sb.AppendLine("rotate_order=" + RotateOrder);
                // Whether the user paused rotation; a restart must stay paused.
                sb.AppendLine("rotation_paused=" + (RotationPaused ? "1" : "0"));
                // Where rotation stopped, so the next session resumes there.
                if (LastApplied.Length > 0) sb.AppendLine("last_applied=" + LastApplied);
                sb.AppendLine("display_mode=" + (DisplayMode == DisplayPolicy.Independent
                    ? DisplayPolicy.Independent : DisplayPolicy.Shared));
                sb.AppendLine("display_update=" + (DisplayMode == DisplayPolicy.Independent
                    && DisplayUpdate == DisplayPolicy.Sequential
                    ? DisplayPolicy.Sequential : DisplayPolicy.Together));
                if (DisplayMode == DisplayPolicy.Independent
                    && DisplayUpdate == DisplayPolicy.Sequential
                    && !string.IsNullOrEmpty(DisplayNext))
                {
                    sb.AppendLine("display_next=" + Uri.EscapeDataString(DisplayNext));
                }
                if (MonitorLastApplied.Count > 0)
                {
                    List<string> ids = new List<string>(MonitorLastApplied.Keys);
                    ids.Sort(StringComparer.OrdinalIgnoreCase);
                    foreach (string id in ids)
                    {
                        string path = MonitorLastApplied[id];
                        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(path)) continue;
                        sb.AppendLine("display_last=" + Uri.EscapeDataString(id) + "|"
                            + Uri.EscapeDataString(path));
                    }
                }
                if (MonitorSources.Count > 0)
                {
                    List<string> ids = new List<string>(MonitorSources.Keys);
                    ids.Sort(StringComparer.OrdinalIgnoreCase);
                    foreach (string id in ids)
                    {
                        List<string> bound = MonitorSources[id];
                        if (string.IsNullOrEmpty(id) || bound == null) continue;
                        foreach (string f in bound)
                        {
                            if (string.IsNullOrEmpty(f)) continue;
                            sb.AppendLine("display_sources=" + Uri.EscapeDataString(id) + "|"
                                + Uri.EscapeDataString(f));
                        }
                    }
                }
                sb.AppendLine("auto_start=" + (AutoStart ? "1" : "0"));
                sb.AppendLine("autostart_minimized=" + (AutoStartMinimized ? "1" : "0"));
                sb.AppendLine("check_updates=" + (CheckUpdates ? "1" : "0"));
                sb.AppendLine("aspect_aware=" + (AspectAware ? "1" : "0"));
                sb.AppendLine("color_mode=" + (ColorMode ? "1" : "0"));
                sb.AppendLine("color_slide=" + (ColorSlide ? "1" : "0"));
                sb.AppendLine("color_rhythm=" + (ColorRhythm ? "1" : "0"));
                sb.AppendLine("color_dim=" + (ColorDim ? "1" : "0"));
                if (SkipVersion.Length > 0) sb.AppendLine("skip_version=" + SkipVersion);
                sb.AppendLine("recursive=" + (Recursive ? "1" : "0"));
                sb.AppendLine("sort=" + PickerSort);
                sb.AppendLine("hotkey=" + Hotkey);
                sb.AppendLine("hotkey_prev=" + HotkeyPrev);
                if (WindowWidth > 0 && WindowHeight > 0)
                {
                    sb.AppendLine("window_size=" + WindowWidth + "x" + WindowHeight);
                }
                return WriteAtomic(sb.ToString());
            }
            catch
            {
                return false;
            }
        }

        // Copy the freshly saved ini to the user's Downloads folder so the
        // reset confirmation can offer "export a backup first" without any
        // file dialog. Returns false and an empty path when anything fails.
        public static bool ExportBackup(out string path)
        {
            path = "";
            try
            {
                if (!Save()) return false;
                string src = ConfigPath;
                if (!File.Exists(src)) return false;
                string profile = Environment.GetEnvironmentVariable("USERPROFILE");
                string dir = "";
                if (!string.IsNullOrEmpty(profile))
                {
                    string downloads = Path.Combine(profile, "Downloads");
                    dir = Directory.Exists(downloads) ? downloads : profile;
                }
                if (string.IsNullOrEmpty(dir)) dir = AppPaths.DataDir;
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string name = "WallpaperChanger-backup-"
                    + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".ini";
                string dest = Path.Combine(dir, name);
                File.Copy(src, dest, true);
                path = dest;
                return true;
            }
            catch
            {
                path = "";
                return false;
            }
        }

        private static bool WriteAtomic(string text)
        {
            string final = ConfigPath;
            string temp = final + ".tmp";
            string backup = final + ".bak";
            try
            {
                File.WriteAllText(temp, text, new UTF8Encoding(false));
                if (File.Exists(final))
                {
                    // File.Replace is atomic and keeps the previous contents in
                    // backup. Not supported on every volume (e.g. some network
                    // shares), so fall back to a plain move below.
                    try
                    {
                        File.Replace(temp, final, backup);
                        return true;
                    }
                    catch (PlatformNotSupportedException)
                    {
                    }
                    catch (IOException)
                    {
                    }
                }
                File.Copy(temp, final, true);
                try { File.Delete(temp); } catch { }
                return true;
            }
            catch
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
                return false;
            }
        }
    }

    // Display names live in Loc.StyleNames() so they follow the UI language.
    public enum WallpaperStyle
    {
        Fill,
        Fit,
        Stretch,
        Tile,
        Center,
        Span
    }
}
