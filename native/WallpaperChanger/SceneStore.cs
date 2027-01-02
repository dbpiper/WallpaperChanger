using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace WallpaperChanger
{
    // scenes.json lives next to WallpaperChanger.ini. Reading is tolerant:
    // malformed entries are skipped and logged, a corrupt file is left in
    // place (the runtime falls back to the default scene only). Writing is
    // atomic via a sibling temp file and File.Replace keeping one .bak.
    internal static class SceneStore
    {
        public static string FilePath
        {
            get { return Path.Combine(AppPaths.DataDir, "scenes.json"); }
        }

        public static SceneDoc Load(out bool corrupt, out bool missing)
        {
            corrupt = false;
            missing = false;
            string path = FilePath;
            if (!File.Exists(path))
            {
                missing = true;
                return null;
            }
            string text;
            try
            {
                text = File.ReadAllText(path, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                corrupt = true;
                Log.Write("scenes: read failed: " + ex.GetType().Name);
                return null;
            }
            return Parse(text, ref corrupt);
        }

        internal static SceneDoc Parse(string text, ref bool corrupt)
        {
            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(text);
            }
            catch
            {
                corrupt = true;
                Log.Write("scenes: scenes.json is not valid JSON; keeping the file and using the default scene");
                return null;
            }
            using (doc)
            {
                JsonElement root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    corrupt = true;
                    Log.Write("scenes: root is not an object");
                    return null;
                }
                SceneDoc result = new SceneDoc();
                JsonElement el;
                if (root.TryGetProperty("version", out el) && el.ValueKind == JsonValueKind.Number)
                {
                    int v;
                    if (el.TryGetInt32(out v) && v > 0) result.Version = v;
                }
                if (!root.TryGetProperty("defaultSnapshot", out el) || el.ValueKind != JsonValueKind.Object)
                {
                    corrupt = true;
                    Log.Write("scenes: defaultSnapshot missing or invalid");
                    return null;
                }
                SceneSnapshot def;
                if (!ParseSnapshot(el, out def))
                {
                    corrupt = true;
                    Log.Write("scenes: defaultSnapshot fields invalid");
                    return null;
                }
                SceneRules.NormalizeSnapshot(def);
                result.DefaultSnapshot = def;

                if (root.TryGetProperty("scenes", out el) && el.ValueKind == JsonValueKind.Array)
                {
                    HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    List<SceneDef> accepted = new List<SceneDef>();
                    foreach (JsonElement item in el.EnumerateArray())
                    {
                        SceneDef scene = ParseScene(item, result, accepted);
                        if (scene == null) continue;
                        if (!ids.Add(scene.Id)) continue;
                        accepted.Add(scene);
                    }
                    result.Scenes = accepted;
                }

                string active = SceneDoc.DefaultId;
                if (root.TryGetProperty("active", out el) && el.ValueKind == JsonValueKind.String)
                {
                    string a = el.GetString() ?? "";
                    if (string.Equals(a, SceneDoc.DefaultId, StringComparison.OrdinalIgnoreCase))
                    {
                        active = SceneDoc.DefaultId;
                    }
                    else
                    {
                        bool found = false;
                        foreach (SceneDef s in result.Scenes)
                            if (string.Equals(s.Id, a, StringComparison.OrdinalIgnoreCase)) { found = true; break; }
                        active = found ? a : SceneDoc.DefaultId;
                    }
                }
                result.Active = active;
                return result;
            }
        }

        private static SceneDef ParseScene(JsonElement item, SceneDoc doc, List<SceneDef> accepted)
        {
            if (item.ValueKind != JsonValueKind.Object) return null;
            JsonElement el;
            string id = "";
            if (item.TryGetProperty("id", out el) && el.ValueKind == JsonValueKind.String)
                id = (el.GetString() ?? "").Trim();
            if (id.Length == 0 || string.Equals(id, SceneDoc.DefaultId, StringComparison.OrdinalIgnoreCase))
            {
                Log.Write("scenes: skip scene with missing/reserved id");
                return null;
            }
            string name = "";
            if (item.TryGetProperty("name", out el) && el.ValueKind == JsonValueKind.String)
                name = (el.GetString() ?? "").Trim();
            string nameErr = SceneRules.ValidateName(name, id, doc);
            if (nameErr == null)
            {
                // Names must also be unique against the scenes already accepted
                // from this same file (doc.Scenes is not filled yet).
                foreach (SceneDef other in accepted)
                {
                    if (string.Equals((other.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase))
                    {
                        nameErr = Loc.F("scene.err.name.dup", name);
                        break;
                    }
                }
            }
            if (nameErr != null)
            {
                Log.Write("scenes: skip scene " + id + " invalid name");
                return null;
            }
            SceneSnapshot snap;
            if (!item.TryGetProperty("snapshot", out el) || el.ValueKind != JsonValueKind.Object
                || !ParseSnapshot(el, out snap))
            {
                Log.Write("scenes: skip scene " + id + " invalid snapshot");
                return null;
            }
            SceneRules.NormalizeSnapshot(snap);
            SceneTriggers trig = new SceneTriggers();
            if (item.TryGetProperty("triggers", out el))
            {
                if (el.ValueKind != JsonValueKind.Object || !ParseTriggers(el, trig))
                {
                    Log.Write("scenes: skip scene " + id + " invalid triggers");
                    return null;
                }
            }
            SceneRules.NormalizeAndDedupeTriggers(trig);
            if (trig.Conditions.Count > SceneRules.MaxConditions)
            {
                Log.Write("scenes: skip scene " + id + " too many conditions");
                return null;
            }
            for (int i = 0; i < trig.Conditions.Count; i++)
            {
                if (SceneRules.NormalizeAndValidateCondition(trig.Conditions[i]) != null)
                {
                    Log.Write("scenes: skip scene " + id + " invalid condition");
                    return null;
                }
            }
            if (trig.Conditions.Count > 0)
            {
                foreach (SceneBranch b in SceneRules.Dnf(trig))
                {
                    string kind;
                    SceneCondition ca, cb;
                    if (!SceneRules.BranchSatisfiable(b, out kind, out ca, out cb))
                    {
                        Log.Write("scenes: skip scene " + id + " self-contradictory triggers");
                        return null;
                    }
                }
            }
            SceneDef scene = new SceneDef { Id = id, Name = name, Snapshot = snap, Triggers = trig };
            // Conflicts with an earlier scene in file order: keep the first.
            if (trig.Conditions.Count > 0)
            {
                List<SceneBranch> mine = SceneRules.Dnf(trig);
                foreach (SceneDef other in accepted)
                {
                    if (other.Triggers == null || !other.Triggers.HasAny) continue;
                    List<SceneBranch> theirs = SceneRules.Dnf(other.Triggers);
                    bool clash = false;
                    foreach (SceneBranch a in mine)
                    {
                        foreach (SceneBranch b in theirs)
                        {
                            bool tc;
                            SceneCondition x, y;
                            if (SceneRules.BranchesCompatible(a, b, out tc, out x, out y)) { clash = true; break; }
                        }
                        if (clash) break;
                    }
                    if (clash)
                    {
                        // A duplicate scene deliberately copies its source's
                        // triggers, so identical trigger sets may coexist.
                        if (trig.SameAs(other.Triggers)) continue;
                        Log.Write("scenes: skip scene " + id + " conflicting with " + other.Id);
                        return null;
                    }
                }
            }
            return scene;
        }

        private static bool ParseSnapshot(JsonElement el, out SceneSnapshot snap)
        {
            snap = new SceneSnapshot();
            if (el.ValueKind != JsonValueKind.Object) return false;
            JsonElement p;

            if (el.TryGetProperty("sources", out p))
            {
                if (p.ValueKind != JsonValueKind.Array) return false;
                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (JsonElement item in p.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) return false;
                    JsonElement k, on;
                    if (!item.TryGetProperty("key", out k) || k.ValueKind != JsonValueKind.String) return false;
                    string key = (k.GetString() ?? "").Trim();
                    if (key.Length == 0) return false;
                    if (!item.TryGetProperty("on", out on) || (on.ValueKind != JsonValueKind.True && on.ValueKind != JsonValueKind.False))
                        return false;
                    if (!seen.Add(key)) continue;
                    snap.Sources.Add(new SceneSourceState { Key = key, On = on.GetBoolean() });
                }
            }

            if (el.TryGetProperty("style", out p))
            {
                if (p.ValueKind != JsonValueKind.String) return false;
                WallpaperStyle st;
                if (!Enum.TryParse<WallpaperStyle>(p.GetString(), true, out st)
                    || !Enum.IsDefined(typeof(WallpaperStyle), st)) return false;
                snap.Style = st;
            }
            if (el.TryGetProperty("intervalMinutes", out p))
            {
                int n;
                if (p.ValueKind != JsonValueKind.Number || !p.TryGetInt32(out n)) return false;
                snap.IntervalMinutes = SceneRules.IsPresetInterval(n) ? n : ConfigDefaults.IntervalMinutes;
            }
            if (el.TryGetProperty("rotateOrder", out p))
            {
                int n;
                if (p.ValueKind != JsonValueKind.Number || !p.TryGetInt32(out n) || n < 0 || n > 2) return false;
                snap.RotateOrder = n;
            }
            if (!ParseBoolField(el, "aspectAware", ref snap.AspectAware)) return false;
            if (!ParseBoolField(el, "colorMode", ref snap.ColorMode)) return false;
            if (!ParseBoolField(el, "colorSlide", ref snap.ColorSlide)) return false;
            if (!ParseBoolField(el, "colorRhythm", ref snap.ColorRhythm)) return false;
            if (!ParseBoolField(el, "colorDim", ref snap.ColorDim)) return false;

            if (el.TryGetProperty("displayMode", out p))
            {
                if (p.ValueKind == JsonValueKind.String)
                {
                    string s = (p.GetString() ?? "").Trim().ToLowerInvariant();
                    if (s == "shared") snap.DisplayMode = DisplayPolicy.Shared;
                    else if (s == "independent") snap.DisplayMode = DisplayPolicy.Independent;
                    else return false;
                }
                else if (p.ValueKind == JsonValueKind.Number)
                {
                    int n;
                    if (!p.TryGetInt32(out n) || (n != 0 && n != 1)) return false;
                    snap.DisplayMode = n;
                }
                else return false;
            }
            if (el.TryGetProperty("displayUpdate", out p))
            {
                if (p.ValueKind == JsonValueKind.String)
                {
                    string s = (p.GetString() ?? "").Trim().ToLowerInvariant();
                    if (s == "together") snap.DisplayUpdate = DisplayPolicy.Together;
                    else if (s == "sequential") snap.DisplayUpdate = DisplayPolicy.Sequential;
                    else return false;
                }
                else if (p.ValueKind == JsonValueKind.Number)
                {
                    int n;
                    if (!p.TryGetInt32(out n) || (n != 0 && n != 1)) return false;
                    snap.DisplayUpdate = n;
                }
                else return false;
            }
            if (el.TryGetProperty("displaySources", out p))
            {
                if (p.ValueKind != JsonValueKind.Array) return false;
                foreach (JsonElement item in p.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) return false;
                    JsonElement mid, srcs;
                    if (!item.TryGetProperty("monitorId", out mid) || mid.ValueKind != JsonValueKind.String) return false;
                    string monitorId = (mid.GetString() ?? "").Trim();
                    if (monitorId.Length == 0) return false;
                    if (!item.TryGetProperty("sources", out srcs) || srcs.ValueKind != JsonValueKind.Array) return false;
                    SceneMonitorBinding b = new SceneMonitorBinding { MonitorId = monitorId };
                    foreach (JsonElement t in srcs.EnumerateArray())
                    {
                        if (t.ValueKind != JsonValueKind.String) return false;
                        string tok = (t.GetString() ?? "").Trim();
                        if (tok.Length == 0) continue;
                        bool dup = false;
                        foreach (string k in b.Sources)
                            if (string.Equals(k, tok, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                        if (!dup) b.Sources.Add(tok);
                    }
                    if (b.Sources.Count > 0) snap.DisplaySources.Add(b);
                }
            }
            return true;
        }

        private static bool ParseBoolField(JsonElement el, string name, ref bool value)
        {
            JsonElement p;
            if (!el.TryGetProperty(name, out p)) return true;
            if (p.ValueKind == JsonValueKind.True) { value = true; return true; }
            if (p.ValueKind == JsonValueKind.False) { value = false; return true; }
            return false;
        }

        private static bool ParseTriggers(JsonElement el, SceneTriggers trig)
        {
            JsonElement p;
            if (el.TryGetProperty("combine", out p))
            {
                if (p.ValueKind != JsonValueKind.String) return false;
                trig.Combine = (p.GetString() ?? "").Trim().ToLowerInvariant();
            }
            if (el.TryGetProperty("conditions", out p))
            {
                if (p.ValueKind != JsonValueKind.Array) return false;
                foreach (JsonElement item in p.EnumerateArray())
                {
                    SceneCondition c;
                    if (!ParseCondition(item, out c)) return false;
                    trig.Conditions.Add(c);
                }
            }
            return true;
        }

        private static bool ParseCondition(JsonElement el, out SceneCondition c)
        {
            c = null;
            if (el.ValueKind != JsonValueKind.Object) return false;
            JsonElement p;
            if (!el.TryGetProperty("type", out p) || p.ValueKind != JsonValueKind.String) return false;
            string type = (p.GetString() ?? "").Trim().ToLowerInvariant();
            c = new SceneCondition { Type = type };
            if (type == "time")
            {
                if (!el.TryGetProperty("days", out p) || p.ValueKind != JsonValueKind.Array) return false;
                foreach (JsonElement d in p.EnumerateArray())
                {
                    if (d.ValueKind != JsonValueKind.String) return false;
                    string key = (d.GetString() ?? "").Trim().ToLowerInvariant();
                    if (SceneRules.DayIndex(key) < 0) return false;
                    c.Days.Add(key);
                }
                if (c.Days.Count == 0) return false;
                if (!el.TryGetProperty("start", out p) || p.ValueKind != JsonValueKind.String) return false;
                c.Start = (p.GetString() ?? "").Trim();
                if (!el.TryGetProperty("end", out p) || p.ValueKind != JsonValueKind.String) return false;
                c.End = (p.GetString() ?? "").Trim();
                int s, e;
                if (!SceneRules.TryParseHm(c.Start, out s) || !SceneRules.TryParseHm(c.End, out e) || s == e)
                    return false;
                return true;
            }
            if (type == "foreground")
            {
                if (!el.TryGetProperty("exe", out p) || p.ValueKind != JsonValueKind.String) return false;
                c.Exe = SceneRules.NormalizeExe(p.GetString() ?? "");
                return SceneRules.IsValidExe(c.Exe);
            }
            if (type == "power")
            {
                if (!el.TryGetProperty("state", out p) || p.ValueKind != JsonValueKind.String) return false;
                c.State = (p.GetString() ?? "").Trim().ToLowerInvariant();
                return SceneRules.IsValidPowerState(c.State);
            }
            return false;
        }

        public static bool Save(SceneDoc doc)
        {
            if (doc == null) return false;
            if (TestHooks.SceneStoreSaveFailures > 0)
            {
                TestHooks.SceneStoreSaveFailures = TestHooks.SceneStoreSaveFailures - 1;
                return false;
            }
            try
            {
                byte[] bytes;
                using (MemoryStream ms = new MemoryStream())
                {
                    using (Utf8JsonWriter w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
                    {
                        WriteDoc(w, doc);
                    }
                    bytes = ms.ToArray();
                }
                string final = FilePath;
                string temp = final + ".tmp";
                string backup = final + ".bak";
                File.WriteAllBytes(temp, bytes);
                if (File.Exists(final))
                {
                    try
                    {
                        File.Replace(temp, final, backup);
                        return true;
                    }
                    catch (PlatformNotSupportedException) { }
                    catch (IOException) { }
                }
                File.Copy(temp, final, true);
                try { File.Delete(temp); } catch { }
                return true;
            }
            catch (Exception ex)
            {
                Log.Write("scenes: save failed: " + ex.GetType().Name);
                return false;
            }
        }

        private static void WriteDoc(Utf8JsonWriter w, SceneDoc doc)
        {
            w.WriteStartObject();
            w.WriteNumber("version", 1);
            w.WriteString("active", string.IsNullOrEmpty(doc.Active) ? SceneDoc.DefaultId : doc.Active);
            w.WritePropertyName("defaultSnapshot");
            WriteSnapshot(w, doc.DefaultSnapshot ?? new SceneSnapshot());
            w.WriteStartArray("scenes");
            if (doc.Scenes != null)
            {
                foreach (SceneDef s in doc.Scenes)
                {
                    if (s == null || s.IsDefault) continue;
                    w.WriteStartObject();
                    w.WriteString("id", s.Id ?? "");
                    w.WriteString("name", s.Name ?? "");
                    w.WritePropertyName("snapshot");
                    WriteSnapshot(w, s.Snapshot ?? new SceneSnapshot());
                    w.WritePropertyName("triggers");
                    SceneTriggers t = s.Triggers ?? new SceneTriggers();
                    w.WriteStartObject();
                    w.WriteString("combine", string.Equals(t.Combine, "any", StringComparison.OrdinalIgnoreCase) ? "any" : "all");
                    w.WriteStartArray("conditions");
                    if (t.Conditions != null)
                    {
                        foreach (SceneCondition c in t.Conditions)
                        {
                            if (c == null) continue;
                            w.WriteStartObject();
                            w.WriteString("type", c.Type ?? "");
                            if (c.Type == "time")
                            {
                                w.WriteStartArray("days");
                                if (c.Days != null) foreach (string d in c.Days) w.WriteStringValue(d);
                                w.WriteEndArray();
                                w.WriteString("start", c.Start ?? "");
                                w.WriteString("end", c.End ?? "");
                            }
                            else if (c.Type == "foreground")
                            {
                                w.WriteString("exe", c.Exe ?? "");
                            }
                            else if (c.Type == "power")
                            {
                                w.WriteString("state", c.State ?? "");
                            }
                            w.WriteEndObject();
                        }
                    }
                    w.WriteEndArray();
                    w.WriteEndObject();
                    w.WriteEndObject();
                }
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }

        private static void WriteSnapshot(Utf8JsonWriter w, SceneSnapshot s)
        {
            w.WriteStartObject();
            w.WriteStartArray("sources");
            if (s.Sources != null)
            {
                foreach (SceneSourceState src in s.Sources)
                {
                    if (src == null || string.IsNullOrEmpty(src.Key)) continue;
                    w.WriteStartObject();
                    w.WriteString("key", src.Key);
                    w.WriteBoolean("on", src.On);
                    w.WriteEndObject();
                }
            }
            w.WriteEndArray();
            w.WriteString("style", s.Style.ToString());
            w.WriteNumber("intervalMinutes", s.IntervalMinutes);
            w.WriteNumber("rotateOrder", s.RotateOrder);
            w.WriteBoolean("aspectAware", s.AspectAware);
            w.WriteBoolean("colorMode", s.ColorMode);
            w.WriteBoolean("colorSlide", s.ColorSlide);
            w.WriteBoolean("colorRhythm", s.ColorRhythm);
            w.WriteBoolean("colorDim", s.ColorDim);
            w.WriteString("displayMode", s.DisplayMode == DisplayPolicy.Independent ? "independent" : "shared");
            w.WriteString("displayUpdate", s.DisplayUpdate == DisplayPolicy.Sequential ? "sequential" : "together");
            w.WriteStartArray("displaySources");
            if (s.DisplaySources != null)
            {
                foreach (SceneMonitorBinding b in s.DisplaySources)
                {
                    if (b == null || string.IsNullOrEmpty(b.MonitorId)) continue;
                    w.WriteStartObject();
                    w.WriteString("monitorId", b.MonitorId);
                    w.WriteStartArray("sources");
                    if (b.Sources != null) foreach (string t in b.Sources) if (!string.IsNullOrEmpty(t)) w.WriteStringValue(t);
                    w.WriteEndArray();
                    w.WriteEndObject();
                }
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
    }
}
