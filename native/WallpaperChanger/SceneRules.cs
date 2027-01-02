using System;
using System.Collections.Generic;
using System.Globalization;

namespace WallpaperChanger
{
    // Time source for scene triggers. Deliberately separate from ColorClock
    // so test seams for colour rhythm do not leak into scene scheduling.
    internal static class SceneClock
    {
        public static DateTime Now { get { return DateTime.Now; } }
    }

    internal sealed class SceneSourceState
    {
        public string Key = "";
        public bool On;

        public SceneSourceState Clone()
        {
            return new SceneSourceState { Key = Key, On = On };
        }
    }

    internal sealed class SceneMonitorBinding
    {
        public string MonitorId = "";
        public List<string> Sources = new List<string>();

        public SceneMonitorBinding Clone()
        {
            SceneMonitorBinding b = new SceneMonitorBinding { MonitorId = MonitorId ?? "" };
            if (Sources != null) b.Sources.AddRange(Sources);
            return b;
        }
    }

    internal sealed class SceneSnapshot
    {
        public List<SceneSourceState> Sources = new List<SceneSourceState>();
        public WallpaperStyle Style = ConfigDefaults.Style;
        public int IntervalMinutes = ConfigDefaults.IntervalMinutes;
        public int RotateOrder = ConfigDefaults.RotateOrder;
        public bool AspectAware = ConfigDefaults.AspectAware;
        public bool ColorMode = ConfigDefaults.ColorMode;
        public bool ColorSlide = ConfigDefaults.ColorSlide;
        public bool ColorRhythm = ConfigDefaults.ColorRhythm;
        public bool ColorDim = ConfigDefaults.ColorDim;
        public int DisplayMode = ConfigDefaults.DisplayMode;
        public int DisplayUpdate = ConfigDefaults.DisplayUpdate;
        public List<SceneMonitorBinding> DisplaySources = new List<SceneMonitorBinding>();

        public SceneSnapshot Clone()
        {
            SceneSnapshot s = new SceneSnapshot();
            if (Sources != null)
                foreach (SceneSourceState src in Sources) if (src != null) s.Sources.Add(src.Clone());
            s.Style = Style;
            s.IntervalMinutes = IntervalMinutes;
            s.RotateOrder = RotateOrder;
            s.AspectAware = AspectAware;
            s.ColorMode = ColorMode;
            s.ColorSlide = ColorSlide;
            s.ColorRhythm = ColorRhythm;
            s.ColorDim = ColorDim;
            s.DisplayMode = DisplayMode;
            s.DisplayUpdate = DisplayUpdate;
            if (DisplaySources != null)
                foreach (SceneMonitorBinding b in DisplaySources) if (b != null) s.DisplaySources.Add(b.Clone());
            return s;
        }

        // Semantic comparison: source order and binding token order do not
        // matter, only which source is on and which monitor binds which tokens.
        public bool SameAs(SceneSnapshot o)
        {
            if (o == null) return false;
            if (Style != o.Style || IntervalMinutes != o.IntervalMinutes
                || RotateOrder != o.RotateOrder || AspectAware != o.AspectAware
                || ColorMode != o.ColorMode || ColorSlide != o.ColorSlide
                || ColorRhythm != o.ColorRhythm || ColorDim != o.ColorDim
                || DisplayMode != o.DisplayMode || DisplayUpdate != o.DisplayUpdate)
                return false;

            Dictionary<string, bool> a = SourceMap(Sources);
            Dictionary<string, bool> b = SourceMap(o.Sources);
            if (a.Count != b.Count) return false;
            foreach (KeyValuePair<string, bool> kv in a)
            {
                bool v;
                if (!b.TryGetValue(kv.Key, out v) || v != kv.Value) return false;
            }

            Dictionary<string, List<string>> ma = BindingMap(DisplaySources);
            Dictionary<string, List<string>> mb = BindingMap(o.DisplaySources);
            if (ma.Count != mb.Count) return false;
            foreach (KeyValuePair<string, List<string>> kv in ma)
            {
                List<string> other;
                if (!mb.TryGetValue(kv.Key, out other)) return false;
                if (!SameTokenSet(kv.Value, other)) return false;
            }
            return true;
        }

        private static Dictionary<string, bool> SourceMap(List<SceneSourceState> list)
        {
            Dictionary<string, bool> map = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            if (list != null)
            {
                foreach (SceneSourceState s in list)
                {
                    if (s == null || string.IsNullOrEmpty(s.Key)) continue;
                    map[s.Key.Trim()] = s.On;
                }
            }
            return map;
        }

        private static Dictionary<string, List<string>> BindingMap(List<SceneMonitorBinding> list)
        {
            Dictionary<string, List<string>> map =
                new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            if (list != null)
            {
                foreach (SceneMonitorBinding b in list)
                {
                    if (b == null || string.IsNullOrEmpty(b.MonitorId)) continue;
                    List<string> tokens = new List<string>();
                    if (b.Sources != null)
                    {
                        foreach (string t in b.Sources)
                        {
                            if (string.IsNullOrEmpty(t)) continue;
                            bool seen = false;
                            foreach (string k in tokens)
                                if (string.Equals(k, t, StringComparison.OrdinalIgnoreCase)) { seen = true; break; }
                            if (!seen) tokens.Add(t);
                        }
                    }
                    if (tokens.Count > 0) map[b.MonitorId] = tokens;
                }
            }
            return map;
        }

        private static bool SameTokenSet(List<string> a, List<string> b)
        {
            if (a.Count != b.Count) return false;
            foreach (string s in a)
            {
                bool found = false;
                foreach (string t in b)
                    if (string.Equals(s, t, StringComparison.OrdinalIgnoreCase)) { found = true; break; }
                if (!found) return false;
            }
            return true;
        }
    }

    internal sealed class SceneCondition
    {
        public string Type = "";           // time | foreground | power
        public List<string> Days = new List<string>();
        public string Start = "";          // HH:mm
        public string End = "";            // HH:mm
        public string Exe = "";            // lower-case file name, e.g. chrome.exe
        public string State = "";          // ac | battery

        public SceneCondition Clone()
        {
            SceneCondition c = new SceneCondition { Type = Type, Start = Start, End = End, Exe = Exe, State = State };
            if (Days != null) c.Days.AddRange(Days);
            return c;
        }

        public bool SameAs(SceneCondition o)
        {
            if (o == null) return false;
            if (!string.Equals(Type, o.Type, StringComparison.OrdinalIgnoreCase)) return false;
            if (string.Equals(Type, "time", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.Equals(Start, o.Start, StringComparison.Ordinal) ||
                    !string.Equals(End, o.End, StringComparison.Ordinal)) return false;
                return SameDaySet(Days, o.Days);
            }
            if (string.Equals(Type, "foreground", StringComparison.OrdinalIgnoreCase))
                return string.Equals(Exe, o.Exe, StringComparison.OrdinalIgnoreCase);
            if (string.Equals(Type, "power", StringComparison.OrdinalIgnoreCase))
                return string.Equals(State, o.State, StringComparison.OrdinalIgnoreCase);
            return false;
        }

        private static bool SameDaySet(List<string> a, List<string> b)
        {
            int ac = a == null ? 0 : a.Count;
            int bc = b == null ? 0 : b.Count;
            if (ac != bc) return false;
            if (a == null || b == null) return ac == bc;
            for (int i = 0; i < a.Count; i++)
            {
                bool found = false;
                for (int j = 0; j < b.Count; j++)
                    if (string.Equals(a[i], b[j], StringComparison.OrdinalIgnoreCase)) { found = true; break; }
                if (!found) return false;
            }
            return true;
        }
    }

    internal sealed class SceneTriggers
    {
        public string Combine = "all";     // all | any
        public List<SceneCondition> Conditions = new List<SceneCondition>();

        public bool HasAny { get { return Conditions != null && Conditions.Count > 0; } }

        public bool SameAs(SceneTriggers o)
        {
            if (o == null) return false;
            bool any = string.Equals(Combine, "any", StringComparison.OrdinalIgnoreCase);
            if (any != string.Equals(o.Combine, "any", StringComparison.OrdinalIgnoreCase)) return false;
            int ac = Conditions == null ? 0 : Conditions.Count;
            int bc = o.Conditions == null ? 0 : o.Conditions.Count;
            if (ac != bc) return false;
            if (Conditions == null) return true;
            bool[] used = new bool[bc];
            foreach (SceneCondition c in Conditions)
            {
                if (c == null) return false;
                bool found = false;
                for (int j = 0; j < bc; j++)
                {
                    if (used[j] || o.Conditions[j] == null) continue;
                    if (c.SameAs(o.Conditions[j])) { used[j] = true; found = true; break; }
                }
                if (!found) return false;
            }
            return true;
        }

        public SceneTriggers Clone()
        {
            SceneTriggers t = new SceneTriggers { Combine = Combine };
            if (Conditions != null)
                foreach (SceneCondition c in Conditions) if (c != null) t.Conditions.Add(c.Clone());
            return t;
        }
    }

    internal sealed class SceneDef
    {
        public string Id = "";
        public string Name = "";
        public SceneSnapshot Snapshot = new SceneSnapshot();
        public SceneTriggers Triggers = new SceneTriggers();

        public bool IsDefault { get { return string.Equals(Id, SceneDoc.DefaultId, StringComparison.OrdinalIgnoreCase); } }

        public SceneDef Clone()
        {
            return new SceneDef
            {
                Id = Id,
                Name = Name,
                Snapshot = Snapshot == null ? new SceneSnapshot() : Snapshot.Clone(),
                Triggers = Triggers == null ? new SceneTriggers() : Triggers.Clone()
            };
        }
    }

    internal sealed class SceneDoc
    {
        public const string DefaultId = "default";
        public int Version = 1;
        public string Active = DefaultId;
        public SceneSnapshot DefaultSnapshot = new SceneSnapshot();
        public List<SceneDef> Scenes = new List<SceneDef>();

        public SceneDef Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (string.Equals(id, DefaultId, StringComparison.OrdinalIgnoreCase)) return DefaultScene();
            foreach (SceneDef s in Scenes)
                if (s != null && string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase)) return s;
            return null;
        }

        public SceneDef DefaultScene()
        {
            return new SceneDef
            {
                Id = DefaultId,
                Name = SceneRules.DefaultSceneName(),
                Snapshot = DefaultSnapshot == null ? new SceneSnapshot() : DefaultSnapshot,
                Triggers = new SceneTriggers()
            };
        }

        public List<SceneDef> AllInOrder()
        {
            List<SceneDef> list = new List<SceneDef>();
            list.Add(DefaultScene());
            foreach (SceneDef s in Scenes) if (s != null) list.Add(s);
            return list;
        }
    }

    internal sealed class SceneConflict
    {
        public string SceneId = "";
        public string SceneName = "";
        public string Message = "";
    }

    internal sealed class SceneValidationResult
    {
        public List<string> Errors = new List<string>();
        public List<SceneConflict> Conflicts = new List<SceneConflict>();
        public bool NameError;
        public bool SourceError;
        public bool TriggerError;
        public int FirstErrorCondition = -1;
        public bool Ok { get { return Errors.Count == 0; } }
    }

    internal sealed class SceneBranch
    {
        public List<SceneCondition> Conditions = new List<SceneCondition>();
        public int SourceIndex = -1;   // condition index in a `any` scene, -1 for `all`
    }

    // Pure scene rules: snapshot capture/apply against Config, trigger
    // validation, DNF conversion and conflict detection, condition summaries.
    internal static class SceneRules
    {
        public static readonly string[] DayKeys = { "mon", "tue", "wed", "thu", "fri", "sat", "sun" };
        public static readonly int[] IntervalPresets = { 1, 5, 10, 30, 60, 360, 720, 1440 };
        public const int MaxNameLength = 40;
        public const int MaxConditions = 8;

        public static string DefaultSceneName()
        {
            return Loc.T("scene.default.name");
        }

        public static string DefaultSceneNameFor(string lang)
        {
            string prev = Loc.Language;
            Loc.SetLanguage(lang);
            string name = Loc.T("scene.default.name");
            Loc.SetLanguage(prev);
            return name;
        }

        // ---- snapshot capture / apply ------------------------------------

        public static SceneSnapshot CaptureSnapshot()
        {
            SceneSnapshot s = new SceneSnapshot();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string f in Config.Folders)
            {
                if (string.IsNullOrEmpty(f)) continue;
                string key = f.Trim();
                if (key.Length == 0 || !seen.Add(key)) continue;
                s.Sources.Add(new SceneSourceState { Key = f, On = Config.IsSourceEnabled(f) });
            }
            foreach (CloudSourceConfig cs in Config.CloudSources)
            {
                if (cs == null || string.IsNullOrEmpty(cs.Id)) continue;
                string token = Config.CloudBindingToken(cs.Id);
                if (!seen.Add(token)) continue;
                s.Sources.Add(new SceneSourceState { Key = token, On = cs.Enabled });
            }
            s.Style = Config.Style;
            s.IntervalMinutes = Config.IntervalMinutes;
            s.RotateOrder = Config.RotateOrder;
            s.AspectAware = Config.AspectAware;
            s.ColorMode = Config.ColorMode;
            s.ColorSlide = Config.ColorSlide;
            s.ColorRhythm = Config.ColorRhythm;
            s.ColorDim = Config.ColorDim;
            s.DisplayMode = Config.DisplayMode;
            s.DisplayUpdate = Config.DisplayUpdate;
            foreach (KeyValuePair<string, List<string>> kv in Config.MonitorSources)
            {
                if (string.IsNullOrEmpty(kv.Key) || kv.Value == null || kv.Value.Count == 0) continue;
                SceneMonitorBinding b = new SceneMonitorBinding { MonitorId = kv.Key };
                foreach (string t in kv.Value)
                {
                    if (string.IsNullOrEmpty(t)) continue;
                    bool dup = false;
                    foreach (string k in b.Sources)
                        if (string.Equals(k, t, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                    if (!dup) b.Sources.Add(t);
                }
                if (b.Sources.Count > 0) s.DisplaySources.Add(b);
            }
            NormalizeSnapshot(s);
            return s;
        }

        public static void NormalizeSnapshot(SceneSnapshot s)
        {
            if (s == null) return;
            if (s.Style == WallpaperStyle.Span)
            {
                s.DisplayMode = DisplayPolicy.Shared;
                s.DisplayUpdate = DisplayPolicy.Together;
            }
            int mode = s.DisplayMode, update = s.DisplayUpdate;
            DisplayPolicy.Normalize(ref mode, ref update);
            s.DisplayMode = mode;
            s.DisplayUpdate = update;
            s.IntervalMinutes = NearestPresetInterval(s.IntervalMinutes);
            if (s.RotateOrder < 0 || s.RotateOrder > 2) s.RotateOrder = ConfigDefaults.RotateOrder;
        }

        // Writes a snapshot into the live Config. Sources that no longer exist
        // are ignored; new sources keep their current state; manual picks,
        // source additions and every other preference are left alone.
        public static void ApplySnapshotToConfig(SceneSnapshot snap, Action<string, bool> setCloudEnabled)
        {
            if (snap == null) return;
            List<KeyValuePair<string, bool>> cloudChanges = new List<KeyValuePair<string, bool>>();
            if (snap.Sources != null)
            {
                foreach (SceneSourceState src in snap.Sources)
                {
                    if (src == null || string.IsNullOrEmpty(src.Key)) continue;
                    if (Config.IsCloudBindingToken(src.Key))
                    {
                        string id = Config.CloudBindingId(src.Key);
                        CloudSourceConfig cs = Config.FindCloudSource(id);
                        if (cs == null) continue;
                        if (cs.Enabled != src.On)
                        {
                            bool found = false;
                            for (int i = 0; i < cloudChanges.Count; i++)
                            {
                                if (!string.Equals(cloudChanges[i].Key, id, StringComparison.OrdinalIgnoreCase)) continue;
                                cloudChanges[i] = new KeyValuePair<string, bool>(id, src.On);
                                found = true;
                                break;
                            }
                            if (!found) cloudChanges.Add(new KeyValuePair<string, bool>(id, src.On));
                        }
                        continue;
                    }
                    string key = src.Key.Trim();
                    string canonical = null;
                    foreach (string f in Config.Folders)
                    {
                        if (f != null && string.Equals(f.Trim(), key, StringComparison.OrdinalIgnoreCase))
                        {
                            canonical = f;
                            break;
                        }
                    }
                    if (canonical == null) continue;
                    if (src.On)
                    {
                        for (int i = Config.DisabledFolders.Count - 1; i >= 0; i--)
                        {
                            string d = Config.DisabledFolders[i];
                            if (d != null && string.Equals(d.Trim(), key, StringComparison.OrdinalIgnoreCase))
                                Config.DisabledFolders.RemoveAt(i);
                        }
                    }
                    else if (Config.IsSourceEnabled(canonical))
                    {
                        Config.DisabledFolders.Add(canonical);
                    }
                }
            }
            Config.Style = snap.Style;
            Config.IntervalMinutes = snap.IntervalMinutes > 0
                ? NearestPresetInterval(snap.IntervalMinutes)
                : ConfigDefaults.IntervalMinutes;
            Config.RotateOrder = NormalizeOrder(snap.RotateOrder);
            Config.AspectAware = snap.AspectAware;
            Config.ColorMode = snap.ColorMode;
            Config.ColorSlide = snap.ColorSlide;
            Config.ColorRhythm = snap.ColorRhythm;
            Config.ColorDim = snap.ColorDim;

            Config.DisplayMode = snap.DisplayMode == DisplayPolicy.Independent
                ? DisplayPolicy.Independent : DisplayPolicy.Shared;
            Config.DisplayUpdate = snap.DisplayUpdate == DisplayPolicy.Sequential
                ? DisplayPolicy.Sequential : DisplayPolicy.Together;
            DisplayPolicy.Normalize(ref Config.DisplayMode, ref Config.DisplayUpdate);
            if (Config.Style == WallpaperStyle.Span)
            {
                Config.DisplayMode = DisplayPolicy.Shared;
                Config.DisplayUpdate = DisplayPolicy.Together;
            }

            Config.MonitorSources = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            if (snap.DisplaySources != null)
            {
                foreach (SceneMonitorBinding b in snap.DisplaySources)
                {
                    if (b == null || string.IsNullOrEmpty(b.MonitorId)) continue;
                    Config.SetMonitorSources(b.MonitorId, b.Sources);
                }
            }
            // Cloud enable changes notify subscribers immediately; run them
            // only after every snapshot field has landed so the UI never sees
            // a half-applied scene.
            for (int i = 0; i < cloudChanges.Count; i++)
            {
                string cid = cloudChanges[i].Key;
                bool on = cloudChanges[i].Value;
                if (setCloudEnabled != null)
                {
                    setCloudEnabled(cid, on);
                }
                else
                {
                    CloudSourceConfig cs = Config.FindCloudSource(cid);
                    if (cs != null) cs.Enabled = on;
                }
            }
        }

        private static int NormalizeOrder(int order)
        {
            return order < 0 || order > 2 ? ConfigDefaults.RotateOrder : order;
        }

        // A snapshot passes the "has at least one usable source" rule when it
        // enables a local folder or cloud subscription that still exists in
        // the current configuration. Folder existence on disk is runtime
        // concern, not a save-time blocker.
        public static bool SnapshotAvailable(SceneSnapshot s)
        {
            if (s == null || s.Sources == null) return false;
            foreach (SceneSourceState src in s.Sources)
            {
                if (src == null || !src.On || string.IsNullOrEmpty(src.Key)) continue;
                if (Config.IsCloudBindingToken(src.Key))
                {
                    if (Config.FindCloudSource(Config.CloudBindingId(src.Key)) != null) return true;
                    continue;
                }
                string key = src.Key.Trim();
                foreach (string f in Config.Folders)
                {
                    if (f != null && string.Equals(f.Trim(), key, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            return false;
        }

        public static int IntervalIndex(int minutes)
        {
            for (int i = 0; i < IntervalPresets.Length; i++)
                if (IntervalPresets[i] == minutes) return i;
            return -1;
        }

        public static bool IsPresetInterval(int minutes)
        {
            return IntervalIndex(minutes) >= 0;
        }

        public static int NearestPresetInterval(int minutes)
        {
            if (minutes <= 0) return ConfigDefaults.IntervalMinutes;
            if (IsPresetInterval(minutes)) return minutes;
            int best = ConfigDefaults.IntervalMinutes;
            int bestDiff = int.MaxValue;
            for (int i = 0; i < IntervalPresets.Length; i++)
            {
                int diff = Math.Abs(IntervalPresets[i] - minutes);
                if (diff < bestDiff) { bestDiff = diff; best = IntervalPresets[i]; }
            }
            return best;
        }

        // ---- names --------------------------------------------------------

        public static string ValidateName(string rawName, string selfId, SceneDoc doc)
        {
            string name = rawName == null ? "" : rawName.Trim();
            if (name.Length == 0) return Loc.T("scene.err.name.empty");
            if (name.Length > MaxNameLength) return Loc.F("scene.err.name.long", MaxNameLength);
            for (int i = 0; i < name.Length; i++)
            {
                if (char.IsControl(name[i])) return Loc.T("scene.err.name.chars");
            }
            foreach (string reserved in new string[] {
                DefaultSceneNameFor(Loc.Zh), DefaultSceneNameFor(Loc.En), DefaultSceneNameFor(Loc.Ja), "default" })
            {
                if (string.Equals(name, reserved, StringComparison.OrdinalIgnoreCase))
                    return Loc.T("scene.err.name.reserved");
            }
            if (doc != null && doc.Scenes != null)
            {
                foreach (SceneDef s in doc.Scenes)
                {
                    if (s == null) continue;
                    if (!string.IsNullOrEmpty(selfId)
                        && string.Equals(s.Id, selfId, StringComparison.OrdinalIgnoreCase)) continue;
                    if (string.Equals((s.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase))
                        return Loc.F("scene.err.name.dup", name);
                }
            }
            return null;
        }

        public static string NextDuplicateName(SceneDoc doc)
        {
            string baseName = Loc.T("scene.duplicate.base");
            if (ValidateName(baseName, null, doc) == null) return baseName;
            for (int i = 1; i < 10000; i++)
            {
                string cand = baseName + Loc.F("scene.duplicate.counter", i);
                if (ValidateName(cand, null, doc) == null) return cand;
            }
            return baseName;
        }

        public static string NewSceneId()
        {
            byte[] bytes = new byte[4];
            System.Security.Cryptography.RandomNumberGenerator.Fill(bytes);
            return "s-" + Convert.ToHexString(bytes).ToLowerInvariant();
        }

        // ---- condition validation / summaries ----------------------------

        public static int DayIndex(string key)
        {
            if (string.IsNullOrEmpty(key)) return -1;
            string k = key.Trim().ToLowerInvariant();
            for (int i = 0; i < DayKeys.Length; i++) if (DayKeys[i] == k) return i;
            return -1;
        }

        public static bool TryParseHm(string text, out int minutes)
        {
            minutes = 0;
            if (string.IsNullOrEmpty(text)) return false;
            string[] parts = text.Trim().Split(':');
            if (parts.Length != 2) return false;
            int h, m;
            if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out h)) return false;
            if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out m)) return false;
            if (h < 0 || h > 23 || m < 0 || m > 59) return false;
            minutes = h * 60 + m;
            return true;
        }

        public static string FormatHm(int minutes)
        {
            int m = ((minutes % 1440) + 1440) % 1440;
            return (m / 60).ToString("00", CultureInfo.InvariantCulture) + ":"
                + (m % 60).ToString("00", CultureInfo.InvariantCulture);
        }

        public static int MinuteOfWeek(DateTime now)
        {
            int dow = ((int)now.DayOfWeek + 6) % 7;   // Monday = 0 ... Sunday = 6
            return dow * 1440 + now.Hour * 60 + now.Minute;
        }

        public static string NormalizeExe(string raw)
        {
            string s = (raw ?? "").Trim().ToLowerInvariant();
            int cut = Math.Max(s.LastIndexOf('\\'), s.LastIndexOf('/'));
            if (cut >= 0) s = s.Substring(cut + 1);
            return s;
        }

        public static bool IsValidExe(string exe)
        {
            if (string.IsNullOrEmpty(exe) || exe.Length > 260) return false;
            if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || exe.Length <= 4) return false;
            for (int i = 0; i < exe.Length; i++)
            {
                char c = exe[i];
                if (char.IsControl(c) || c == '\\' || c == '/' || c == ':' || c == '*' || c == '?'
                    || c == '"' || c == '<' || c == '>' || c == '|') return false;
            }
            return true;
        }

        public static bool IsValidPowerState(string state)
        {
            return state == "ac" || state == "battery";
        }

        // Normalizes a condition in place (sort days, lower-case exe). Returns
        // null when valid, else a localized error message.
        public static string NormalizeAndValidateCondition(SceneCondition c)
        {
            if (c == null) return Loc.T("scene.err.cond.invalid");
            c.Type = (c.Type ?? "").Trim().ToLowerInvariant();
            if (c.Type == "time")
            {
                List<string> days = new List<string>();
                if (c.Days != null)
                {
                    foreach (string d in c.Days)
                    {
                        int idx = DayIndex(d);
                        if (idx < 0) return Loc.T("scene.err.cond.time.days");
                        if (!days.Contains(DayKeys[idx])) days.Add(DayKeys[idx]);
                    }
                }
                if (days.Count == 0) return Loc.T("scene.err.cond.time.days");
                days.Sort(delegate (string a, string b) { return DayIndex(a).CompareTo(DayIndex(b)); });
                c.Days = days;
                int s, e;
                if (!TryParseHm(c.Start, out s) || !TryParseHm(c.End, out e))
                    return Loc.T("scene.err.cond.time.format");
                c.Start = FormatHm(s);
                c.End = FormatHm(e);
                if (s == e) return Loc.T("scene.err.cond.time.same");
                c.Exe = "";
                c.State = "";
                return null;
            }
            if (c.Type == "foreground")
            {
                c.Exe = NormalizeExe(c.Exe);
                if (!IsValidExe(c.Exe)) return Loc.T("scene.err.cond.exe");
                return null;
            }
            if (c.Type == "power")
            {
                c.State = (c.State ?? "").Trim().ToLowerInvariant();
                if (!IsValidPowerState(c.State)) return Loc.T("scene.err.cond.power");
                return null;
            }
            return Loc.T("scene.err.cond.type");
        }

        public static void NormalizeAndDedupeTriggers(SceneTriggers t)
        {
            if (t == null) return;
            t.Combine = string.Equals(t.Combine, "any", StringComparison.OrdinalIgnoreCase) ? "any" : "all";
            List<SceneCondition> list = new List<SceneCondition>();
            if (t.Conditions != null)
            {
                foreach (SceneCondition c in t.Conditions)
                {
                    if (c == null) continue;
                    bool dup = false;
                    foreach (SceneCondition k in list) if (k.SameAs(c)) { dup = true; break; }
                    if (!dup) list.Add(c);
                }
            }
            t.Conditions = list;
        }

        public static bool[] TimeMinutes(SceneCondition c)
        {
            bool[] set = new bool[10080];
            int s, e;
            if (!TryParseHm(c.Start, out s) || !TryParseHm(c.End, out e) || s == e) return set;
            if (c.Days == null) return set;
            foreach (string d in c.Days)
            {
                int dow = DayIndex(d);
                if (dow < 0) continue;
                if (s < e)
                {
                    for (int m = s; m <= e; m++) set[dow * 1440 + m] = true;
                }
                else
                {
                    for (int m = s; m <= 1439; m++) set[dow * 1440 + m] = true;
                    int next = (dow + 1) % 7;
                    for (int m = 0; m <= e; m++) set[next * 1440 + m] = true;
                }
            }
            return set;
        }

        public static bool ConditionHolds(SceneCondition c, DateTime now, string foregroundExe, string powerState)
        {
            if (c == null) return false;
            if (c.Type == "time")
            {
                bool[] set = TimeMinutes(c);
                return set[MinuteOfWeek(now)];
            }
            if (c.Type == "foreground")
            {
                if (string.IsNullOrEmpty(foregroundExe)) return false;
                return string.Equals(c.Exe, foregroundExe, StringComparison.OrdinalIgnoreCase);
            }
            if (c.Type == "power")
            {
                if (string.IsNullOrEmpty(powerState)) return false;
                return string.Equals(c.State, powerState, StringComparison.OrdinalIgnoreCase);
            }
            return false;
        }

        public static bool SceneSatisfied(SceneTriggers t, DateTime now, string foregroundExe, string powerState)
        {
            if (t == null || t.Conditions == null || t.Conditions.Count == 0) return false;
            bool any = string.Equals(t.Combine, "any", StringComparison.OrdinalIgnoreCase);
            if (any)
            {
                foreach (SceneCondition c in t.Conditions)
                    if (ConditionHolds(c, now, foregroundExe, powerState)) return true;
                return false;
            }
            foreach (SceneCondition c in t.Conditions)
                if (!ConditionHolds(c, now, foregroundExe, powerState)) return false;
            return true;
        }

        // ---- DNF and satisfiability ---------------------------------------

        public static List<SceneBranch> Dnf(SceneTriggers t)
        {
            List<SceneBranch> branches = new List<SceneBranch>();
            if (t == null || t.Conditions == null || t.Conditions.Count == 0) return branches;
            if (string.Equals(t.Combine, "any", StringComparison.OrdinalIgnoreCase))
            {
                for (int i = 0; i < t.Conditions.Count; i++)
                {
                    SceneBranch b = new SceneBranch { SourceIndex = i };
                    if (t.Conditions[i] != null) b.Conditions.Add(t.Conditions[i]);
                    branches.Add(b);
                }
            }
            else
            {
                SceneBranch b = new SceneBranch();
                foreach (SceneCondition c in t.Conditions) if (c != null) b.Conditions.Add(c);
                branches.Add(b);
            }
            return branches;
        }

        private sealed class Unsat
        {
            public string Kind = "";       // time | foreground | power
            public SceneCondition A;
            public SceneCondition B;
        }

        private static Unsat FindUnsat(List<SceneCondition> conj)
        {
            List<SceneCondition> times = new List<SceneCondition>();
            SceneCondition exeFirst = null;
            SceneCondition powerFirst = null;
            if (conj != null)
            {
                foreach (SceneCondition c in conj)
                {
                    if (c == null) continue;
                    if (c.Type == "time")
                    {
                        times.Add(c);
                    }
                    else if (c.Type == "foreground")
                    {
                        if (exeFirst == null) exeFirst = c;
                        else if (!string.Equals(exeFirst.Exe, c.Exe, StringComparison.OrdinalIgnoreCase))
                            return new Unsat { Kind = "foreground", A = exeFirst, B = c };
                    }
                    else if (c.Type == "power")
                    {
                        if (powerFirst == null) powerFirst = c;
                        else if (!string.Equals(powerFirst.State, c.State, StringComparison.OrdinalIgnoreCase))
                            return new Unsat { Kind = "power", A = powerFirst, B = c };
                    }
                }
            }
            if (times.Count > 0)
            {
                bool[] acc = TimeMinutes(times[0]);
                for (int k = 1; k < times.Count; k++)
                {
                    bool[] next = TimeMinutes(times[k]);
                    for (int i = 0; i < acc.Length; i++) acc[i] = acc[i] && next[i];
                }
                bool any = false;
                for (int i = 0; i < acc.Length; i++) if (acc[i]) { any = true; break; }
                if (!any)
                {
                    // Report the tightest pair when possible; otherwise the
                    // whole group shares one representative pair.
                    for (int a = 0; a < times.Count; a++)
                    {
                        for (int b = a + 1; b < times.Count; b++)
                        {
                            if (!IntervalsOverlap(times[a], times[b]))
                                return new Unsat { Kind = "time", A = times[a], B = times[b] };
                        }
                    }
                    return new Unsat { Kind = "time", A = times[0], B = times[times.Count - 1] };
                }
            }
            return null;
        }

        private static bool[] IntersectTime(SceneCondition a, SceneCondition b)
        {
            bool[] ta = TimeMinutes(a);
            bool[] tb = TimeMinutes(b);
            bool[] r = new bool[10080];
            for (int i = 0; i < r.Length; i++) r[i] = ta[i] && tb[i];
            return r;
        }

        private static bool IntervalsOverlap(SceneCondition a, SceneCondition b)
        {
            bool[] r = IntersectTime(a, b);
            for (int i = 0; i < r.Length; i++) if (r[i]) return true;
            return false;
        }

        public static bool BranchSatisfiable(SceneBranch b, out string kind, out SceneCondition ca, out SceneCondition cb)
        {
            kind = "";
            ca = null;
            cb = null;
            if (b == null) return true;
            Unsat u = FindUnsat(b.Conditions);
            if (u == null) return true;
            kind = u.Kind;
            ca = u.A;
            cb = u.B;
            return false;
        }

        public static bool BranchesCompatible(SceneBranch a, SceneBranch b, out bool timeConflict,
            out SceneCondition timeA, out SceneCondition timeB)
        {
            timeConflict = false;
            timeA = null;
            timeB = null;
            List<SceneCondition> conj = new List<SceneCondition>();
            if (a != null && a.Conditions != null) conj.AddRange(a.Conditions);
            if (b != null && b.Conditions != null) conj.AddRange(b.Conditions);
            Unsat u = FindUnsat(conj);
            if (u != null) return false;

            if (a != null && b != null)
            {
                foreach (SceneCondition x in a.Conditions)
                {
                    if (x.Type != "time") continue;
                    foreach (SceneCondition y in b.Conditions)
                    {
                        if (y.Type != "time") continue;
                        bool[] inter = IntersectTime(x, y);
                        bool any = false;
                        for (int i = 0; i < inter.Length; i++) if (inter[i]) { any = true; break; }
                        if (any)
                        {
                            timeConflict = true;
                            timeA = x;
                            timeB = y;
                            return true;
                        }
                    }
                }
            }
            return true;
        }

        // ---- summaries ----------------------------------------------------

        public static string DayShort(string key)
        {
            int idx = DayIndex(key);
            return Loc.T("scene.day." + (idx < 0 ? "mon" : DayKeys[idx]));
        }

        public static string DescribeDays(List<string> days)
        {
            int mask = 0;
            if (days != null)
                foreach (string d in days) { int i = DayIndex(d); if (i >= 0) mask |= 1 << i; }
            if (mask == 0) return "";
            if (mask == 0x7F) return Loc.T("scene.day.every");
            if (mask == 0x1F) return Loc.T("scene.day.weekdays");
            if (mask == 0x60) return Loc.T("scene.day.weekend");
            List<string> parts = new List<string>();
            for (int i = 0; i < 7; i++) if ((mask & (1 << i)) != 0) parts.Add(DayShort(DayKeys[i]));
            string sep = Loc.Language == Loc.En ? ", " : "、";
            return string.Join(sep, parts.ToArray());
        }

        public static string DescribeCondition(SceneCondition c)
        {
            if (c == null) return "";
            if (c.Type == "time")
            {
                return Loc.F("scene.desc.time", DescribeDays(c.Days), c.Start, c.End);
            }
            if (c.Type == "foreground")
            {
                return Loc.F("scene.desc.foreground", c.Exe);
            }
            if (c.Type == "power")
            {
                return Loc.F("scene.desc.power",
                    Loc.T(c.State == "battery" ? "scene.power.battery" : "scene.power.ac"));
            }
            return "";
        }

        public static string DescribeTriggers(SceneTriggers t)
        {
            if (t == null || t.Conditions == null || t.Conditions.Count == 0)
                return Loc.T("scene.trigger.manual");
            List<string> parts = new List<string>();
            foreach (SceneCondition c in t.Conditions) parts.Add(DescribeCondition(c));
            if (parts.Count == 1) return Loc.F("scene.trigger.auto1", parts[0]);
            bool any = string.Equals(t.Combine, "any", StringComparison.OrdinalIgnoreCase);
            string joiner = any ? Loc.T("scene.combine.or.raw") : Loc.T("scene.combine.and.raw");
            string body = string.Join(joiner, parts.ToArray());
            return Loc.F("scene.trigger.autoN", body);
        }

        // First overlapping minute range between two time conditions, e.g.
        // "周一 06:00–07:00". Empty when they do not overlap.
        public static string OverlapText(SceneCondition a, SceneCondition b)
        {
            bool[] inter = IntersectTime(a, b);
            int first = -1;
            for (int i = 0; i < inter.Length; i++) if (inter[i]) { first = i; break; }
            if (first < 0) return "";
            int day = first / 1440;
            int startMin = first % 1440;
            int last = first;
            // Walk contiguous minutes forward (no wrap past end of week for a summary).
            int limit = Math.Min(inter.Length, first + 1440);
            for (int i = first + 1; i < limit && i < first + 1440; i++)
            {
                if (!inter[i] || (i / 1440) != day) break;
                last = i;
            }
            int endMin = last % 1440;   // inclusive endpoint: 09:00-18:00 ends at 18:00
            return Loc.F("scene.time.range", DayShort(DayKeys[day]), FormatHm(startMin), FormatHm(endMin));
        }

        // ---- validation ---------------------------------------------------

        public static SceneValidationResult Validate(SceneDef candidate, SceneDoc doc, string selfId, bool checkConflicts = true)
        {
            SceneValidationResult r = new SceneValidationResult();
            if (candidate == null)
            {
                r.Errors.Add(Loc.T("scene.err.cond.invalid"));
                return r;
            }
            // Name (default scene keeps its reserved name).
            if (!candidate.IsDefault)
            {
                string nameErr = ValidateName(candidate.Name, selfId, doc);
                if (nameErr != null)
                {
                    r.NameError = true;
                    r.Errors.Add(nameErr);
                }
            }
            candidate.Name = (candidate.Name ?? "").Trim();

            NormalizeSnapshot(candidate.Snapshot);
            if (!SnapshotAvailable(candidate.Snapshot))
            {
                r.SourceError = true;
                r.Errors.Add(Loc.T("scene.err.no.source"));
            }

            if (candidate.IsDefault)
            {
                if (candidate.Triggers == null) candidate.Triggers = new SceneTriggers();
                candidate.Triggers.Combine = "all";
                candidate.Triggers.Conditions = new List<SceneCondition>();
                return r;
            }

            if (candidate.Triggers == null) candidate.Triggers = new SceneTriggers();
            NormalizeAndDedupeTriggers(candidate.Triggers);
            SceneTriggers t = candidate.Triggers;
            if (t.Conditions.Count > MaxConditions)
            {
                r.TriggerError = true;
                r.Errors.Add(Loc.F("scene.err.cond.toomany", MaxConditions));
            }
            for (int i = 0; i < t.Conditions.Count; i++)
            {
                string err = NormalizeAndValidateCondition(t.Conditions[i]);
                if (err != null)
                {
                    r.TriggerError = true;
                    if (r.FirstErrorCondition < 0) r.FirstErrorCondition = i;
                    r.Errors.Add(err);
                }
            }
            if (r.TriggerError) return r;

            // Self contradiction
            if (t.Conditions.Count > 0)
            {
                List<SceneBranch> own = Dnf(t);
                foreach (SceneBranch b in own)
                {
                    string kind;
                    SceneCondition ca, cb;
                    if (!BranchSatisfiable(b, out kind, out ca, out cb))
                    {
                        r.TriggerError = true;
                        if (r.FirstErrorCondition < 0)
                        {
                            if (b.SourceIndex >= 0) r.FirstErrorCondition = b.SourceIndex;
                            else
                            {
                                int ci = IndexOfCondition(t.Conditions, cb);
                                if (ci < 0) ci = IndexOfCondition(t.Conditions, ca);
                                if (ci >= 0) r.FirstErrorCondition = ci;
                            }
                        }
                        r.Errors.Add(SelfContradictionText(kind, ca, cb));
                        break;
                    }
                }
            }
            if (r.TriggerError || t.Conditions.Count == 0) return r;

            // Conflicts against every other scene. Duplicating a scene skips
            // this cross-scene check: the copy deliberately shares triggers.
            List<SceneBranch> mine = Dnf(t);
            if (checkConflicts && doc != null && doc.Scenes != null)
            {
                foreach (SceneDef other in doc.Scenes)
                {
                    if (other == null) continue;
                    if (!string.IsNullOrEmpty(selfId)
                        && string.Equals(other.Id, selfId, StringComparison.OrdinalIgnoreCase)) continue;
                    if (other.Triggers == null || !other.Triggers.HasAny) continue;
                    List<SceneBranch> theirs = Dnf(other.Triggers);
                    SceneBranch conflictA = null, conflictB = null;
                    bool timeConflict = false;
                    SceneCondition ta = null, tb = null;
                    foreach (SceneBranch a in mine)
                    {
                        foreach (SceneBranch bb in theirs)
                        {
                            bool tc;
                            SceneCondition x, y;
                            if (BranchesCompatible(a, bb, out tc, out x, out y))
                            {
                                conflictA = a;
                                conflictB = bb;
                                timeConflict = tc;
                                ta = x;
                                tb = y;
                                break;
                            }
                        }
                        if (conflictA != null) break;
                    }
                    if (conflictA == null) continue;
                    r.TriggerError = true;
                    SceneConflict sc = new SceneConflict { SceneId = other.Id, SceneName = other.Name ?? "" };
                    sc.Message = ConflictText(other.Name ?? "", conflictA, conflictB, timeConflict, ta, tb);
                    r.Conflicts.Add(sc);
                    r.Errors.Add(sc.Message);
                }
            }
            return r;
        }

        private static int IndexOfCondition(List<SceneCondition> list, SceneCondition target)
        {
            if (list == null || target == null) return -1;
            for (int i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], target)) return i;
            }
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null && list[i].SameAs(target)) return i;
            }
            return -1;
        }

        private static string SelfContradictionText(string kind, SceneCondition a, SceneCondition b)
        {
            if (kind == "foreground")
                return Loc.F("scene.err.cond.self.exe", a.Exe, b.Exe);
            if (kind == "power")
                return Loc.F("scene.err.cond.self.power",
                    Loc.T(a.State == "battery" ? "scene.power.battery" : "scene.power.ac"),
                    Loc.T(b.State == "battery" ? "scene.power.battery" : "scene.power.ac"));
            return Loc.F("scene.err.cond.self.time", DescribeCondition(a), DescribeCondition(b));
        }

        private static string ConflictText(string otherName, SceneBranch a, SceneBranch b,
            bool timeConflict, SceneCondition ta, SceneCondition tb)
        {
            if (timeConflict && ta != null && tb != null)
            {
                string overlap = OverlapText(ta, tb);
                return Loc.F("scene.err.conflict.time", otherName,
                    DescribeCondition(ta), DescribeCondition(tb), overlap);
            }
            // Same foreground program on both sides
            SceneCondition exeA = null, exeB = null;
            SceneCondition powerA = null, powerB = null;
            if (a.Conditions != null)
                foreach (SceneCondition c in a.Conditions)
                {
                    if (c.Type == "foreground" && exeA == null) exeA = c;
                    if (c.Type == "power" && powerA == null) powerA = c;
                }
            if (b.Conditions != null)
                foreach (SceneCondition c in b.Conditions)
                {
                    if (c.Type == "foreground" && exeB == null) exeB = c;
                    if (c.Type == "power" && powerB == null) powerB = c;
                }
            if (exeA != null && exeB != null && string.Equals(exeA.Exe, exeB.Exe, StringComparison.OrdinalIgnoreCase))
                return Loc.F("scene.err.conflict.exe", otherName, exeA.Exe);
            if (powerA != null && powerB != null && string.Equals(powerA.State, powerB.State, StringComparison.OrdinalIgnoreCase))
                return Loc.F("scene.err.conflict.power", otherName,
                    Loc.T(powerA.State == "battery" ? "scene.power.battery" : "scene.power.ac"));
            string descA = a.SourceIndex >= 0 && a.Conditions.Count > 0
                ? Loc.F("scene.err.cond.quote", DescribeCondition(a.Conditions[0]))
                : Loc.F("scene.err.branch.quote", DescribeBranch(a));
            string descB = b.SourceIndex >= 0 && b.Conditions.Count > 0
                ? Loc.F("scene.err.cond.quote", DescribeCondition(b.Conditions[0]))
                : Loc.F("scene.err.branch.quote", DescribeBranch(b));
            if (a.SourceIndex >= 0 && a.Conditions.Count > 0)
                return Loc.F("scene.err.conflict.any", otherName, descA, descB);
            return Loc.F("scene.err.conflict.generic", otherName, descA, descB);
        }

        private static string DescribeBranch(SceneBranch b)
        {
            if (b == null || b.Conditions == null || b.Conditions.Count == 0) return "";
            List<string> parts = new List<string>();
            foreach (SceneCondition c in b.Conditions) parts.Add(DescribeCondition(c));
            return string.Join(Loc.T("scene.combine.and.raw"), parts.ToArray());
        }
    }
}
