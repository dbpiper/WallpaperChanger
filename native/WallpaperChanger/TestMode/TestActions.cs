using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace WallpaperChanger
{
    internal sealed class TestError
    {
        public int HttpStatus;
        public string Code;
        public string Message;
        public string Field;
        public string ActiveActionId;
    }

    internal sealed class TestActionOutcome
    {
        public bool Ok;
        public TestError Error;
        public bool IsJob;
        public string JobTarget;
        public string ResultJson;
    }

    // Semantic action registry. Execute runs on the UI thread (TestSession
    // marshals it) and maps JSON args straight onto the real MainForm controls
    // or domain methods; no screen coordinates or mouse/keyboard messages.
    internal static class TestActions
    {
        public static TestActionOutcome Execute(MainForm form, TestDryRun dryRun, string name,
            JsonElement args, string dataDir, string fixturesDir)
        {
            try
            {
                switch (name)
                {
                    case "page.show":
                        return PageShow(form, args);
                    case "ui.click":
                        return UiClick(form, args);
                    case "ui.select":
                        return UiSelect(form, args);
                    case "ui.toggle":
                        return UiToggle(form, args);
                    case "rotation.togglePause":
                        return RotationTogglePause(form);
                    case "simulate.apply":
                        return SimulateApply(dryRun, args);
                    case "simulate.monitors":
                        return SimulateMonitors(form, args);
                    case "simulate.thumbnail":
                        return SimulateThumbnail(args);
                    case "sources.add":
                        return SourcesAdd(form, args, dataDir, fixturesDir);
                    case "sources.remove":
                        return SourcesRemove(form, args, dataDir, fixturesDir);
                    case "sources.setEnabled":
                        return SourcesSetEnabled(form, args, dataDir, fixturesDir);
                    case "sources.setAll":
                        return SourcesSetAll(form, args);
                    case "manual.set":
                        return ManualSet(form, args, dataDir, fixturesDir);
                    case "hotkey.set":
                        return HotkeySet(form, args);
                    default:
                        return Error(404, "unknown_action", "unknown action", null);
                }
            }
            catch (Exception ex)
            {
                try { Log.Write("test-action: " + name + " failed: " + ex.GetType().Name); } catch { }
                return Error(500, "internal_error", "internal error", null);
            }
        }

        private static TestActionOutcome PageShow(MainForm form, JsonElement args)
        {
            int page;
            TestError err;
            if (!TryInt(args, "page", out page, out err)) return Fail(err);
            if (page < 0 || page >= form.Test_PageCount)
                return Error(422, "invalid_argument", "page index out of range", "page");
            form.Test_ShowPage(page);
            return Success(Json(delegate (Utf8JsonWriter w)
            {
                w.WriteNumber("page", page);
            }));
        }

        private static TestActionOutcome UiClick(MainForm form, JsonElement args)
        {
            string target;
            TestError err;
            if (!TryString(args, "target", out target, out err)) return Fail(err);
            switch (target)
            {
                case "overview.next":
                case "overview.prev":
                {
                    MainForm.TestUiStatus st = form.Test_ValidateClick(target);
                    if (st != MainForm.TestUiStatus.Ok) return MapUi(st, null);
                    return new TestActionOutcome
                    {
                        Ok = true,
                        IsJob = true,
                        JobTarget = target,
                        ResultJson = Json(delegate (Utf8JsonWriter w)
                        {
                            w.WriteString("target", target);
                        })
                    };
                }
                case "sources.recount":
                case "sources.allOn":
                case "sources.allOff":
                    return MapUi(form.Test_Click(target), Json(delegate (Utf8JsonWriter w)
                    {
                        w.WriteString("target", target);
                    }));
                default:
                    // Dialog/explorer/update controls and unknown ids are never
                    // clickable through the test protocol.
                    return Error(422, "invalid_argument", "unknown control id", "target");
            }
        }

        private static TestActionOutcome SimulateApply(TestDryRun dryRun, JsonElement args)
        {
            string mode = "success";
            int delayMs = 0;
            JsonElement el;
            if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("mode", out el))
            {
                if (el.ValueKind != JsonValueKind.String)
                    return Error(422, "invalid_argument", "mode must be success or fail", "mode");
                mode = el.GetString();
                if (mode != "success" && mode != "fail")
                    return Error(422, "invalid_argument", "mode must be success or fail", "mode");
            }
            if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("delayMs", out el))
            {
                int v;
                if (el.ValueKind != JsonValueKind.Number || !el.TryGetInt32(out v) || v < 0 || v > 5000)
                    return Error(422, "invalid_argument", "delayMs must be 0..5000", "delayMs");
                delayMs = v;
            }
            string target = "";
            if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("target", out el)
                && el.ValueKind == JsonValueKind.String)
            {
                target = el.GetString() ?? "";
            }
            dryRun.SetBehavior(mode, delayMs, target);
            return Success(Json(delegate (Utf8JsonWriter w)
            {
                w.WriteString("mode", mode);
                w.WriteNumber("delayMs", delayMs);
            }));
        }

        private static TestActionOutcome SimulateMonitors(MainForm form, JsonElement args)
        {
            int count;
            TestError err;
            if (!TryInt(args, "count", out count, out err)) return Fail(err);
            if (count < 1 || count > 4)
                return Error(422, "invalid_argument", "count must be 1..4", "count");
            TestHooks.MonitorOverride = DisplayTopology.Fake(count);
            form.Test_RefreshTopology();
            return Success(Json(delegate (Utf8JsonWriter w)
            {
                w.WriteNumber("count", count);
            }));
        }

        // Test mode only: hold every thumbnail generation in this process for
        // delayMs before it writes its tile. The dry-run Apply already simulates
        // a slow wallpaper write; this does the same for the thumbnail child,
        // so tests can prove the UI thread does not wait for it.
        private static TestActionOutcome SimulateThumbnail(JsonElement args)
        {
            int delayMs = 0;
            JsonElement el;
            if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("delayMs", out el))
            {
                int v;
                if (el.ValueKind != JsonValueKind.Number || !el.TryGetInt32(out v) || v < 0 || v > 5000)
                    return Error(422, "invalid_argument", "delayMs must be 0..5000", "delayMs");
                delayMs = v;
            }
            TestHooks.ThumbGenerateDelayMs = delayMs;
            return Success(Json(delegate (Utf8JsonWriter w)
            {
                w.WriteNumber("delayMs", delayMs);
            }));
        }

        private static TestActionOutcome UiSelect(MainForm form, JsonElement args)
        {
            string target;
            TestError err;
            if (!TryString(args, "target", out target, out err)) return Fail(err);
            int index;
            if (!TryInt(args, "index", out index, out err)) return Fail(err);
            MainForm.TestUiStatus st = form.Test_Select(target, index);
            return MapUi(st, Json(delegate (Utf8JsonWriter w)
            {
                w.WriteString("target", target);
                w.WriteNumber("index", index);
            }));
        }

        private static TestActionOutcome UiToggle(MainForm form, JsonElement args)
        {
            string target;
            TestError err;
            if (!TryString(args, "target", out target, out err)) return Fail(err);
            if (target != "general.autoStart" && target != "general.startMinimized"
                && target != "general.updateCheck")
            {
                return Error(422, "invalid_argument", "unknown control id", "target");
            }
            MainForm.TestUiStatus st = form.Test_Toggle(target);
            return MapUi(st, Json(delegate (Utf8JsonWriter w)
            {
                w.WriteString("target", target);
            }));
        }

        private static TestActionOutcome RotationTogglePause(MainForm form)
        {
            bool paused = form.Test_TogglePauseValue();
            return Success(Json(delegate (Utf8JsonWriter w)
            {
                w.WriteBoolean("paused", paused);
            }));
        }

        // ---- domain actions -------------------------------------------------

        private static TestActionOutcome SourcesAdd(MainForm form, JsonElement args,
            string dataDir, string fixturesDir)
        {
            string raw;
            TestError err;
            if (!TryString(args, "path", out raw, out err)) return Fail(err);
            string full, code, message;
            if (!TestPaths.Validate(raw, dataDir, fixturesDir, out full, out code, out message))
                return Error(422, code, message, "path");
            if (!Directory.Exists(full))
                return Error(422, "invalid_argument", "path is not an existing directory", "path");
            if (!form.Test_AddSource(full))
                return Error(409, "duplicate_source", "source folder is already in the list", "path");
            return Success(Json(delegate (Utf8JsonWriter w)
            {
                w.WriteString("path", full);
            }));
        }

        private static TestActionOutcome SourcesRemove(MainForm form, JsonElement args,
            string dataDir, string fixturesDir)
        {
            string raw;
            TestError err;
            if (!TryString(args, "path", out raw, out err)) return Fail(err);
            string full, code, message;
            if (!TestPaths.Validate(raw, dataDir, fixturesDir, out full, out code, out message))
                return Error(422, code, message, "path");
            if (!form.Test_RemoveSource(full))
                return Error(422, "source_not_found", "source folder is not in the list", "path");
            return Success(Json(delegate (Utf8JsonWriter w)
            {
                w.WriteString("path", full);
            }));
        }

        private static TestActionOutcome SourcesSetEnabled(MainForm form, JsonElement args,
            string dataDir, string fixturesDir)
        {
            string raw;
            TestError err;
            if (!TryString(args, "path", out raw, out err)) return Fail(err);
            bool enabled;
            if (!TryBool(args, "enabled", out enabled, out err)) return Fail(err);
            string full, code, message;
            if (!TestPaths.Validate(raw, dataDir, fixturesDir, out full, out code, out message))
                return Error(422, code, message, "path");
            if (!form.Test_SetSourceEnabled(full, enabled))
                return Error(422, "source_not_found", "source folder is not in the list", "path");
            return Success(Json(delegate (Utf8JsonWriter w)
            {
                w.WriteString("path", full);
                w.WriteBoolean("enabled", enabled);
            }));
        }

        private static TestActionOutcome SourcesSetAll(MainForm form, JsonElement args)
        {
            bool enabled;
            TestError err;
            if (!TryBool(args, "enabled", out enabled, out err)) return Fail(err);
            form.Test_SetAllSources(enabled);
            return Success(Json(delegate (Utf8JsonWriter w)
            {
                w.WriteBoolean("enabled", enabled);
            }));
        }

        private static TestActionOutcome ManualSet(MainForm form, JsonElement args,
            string dataDir, string fixturesDir)
        {
            JsonElement pathsEl;
            if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty("paths", out pathsEl)
                || pathsEl.ValueKind != JsonValueKind.Array)
            {
                return Error(422, "invalid_argument", "paths must be an array of strings", "paths");
            }
            List<string> kept = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (JsonElement item in pathsEl.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String)
                    return Error(422, "invalid_argument", "paths must be an array of strings", "paths");
                string raw = item.GetString();
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string full, code, message;
                if (!TestPaths.Validate(raw, dataDir, fixturesDir, out full, out code, out message))
                    return Error(422, code, message, "paths");
                if (!File.Exists(full))
                    return Error(422, "invalid_argument", "image file does not exist", "paths");
                if (!ImageScanner.LooksLikeImage(full))
                    return Error(422, "invalid_argument", "file is not a supported image", "paths");
                if (seen.Add(full)) kept.Add(full);
            }
            if (!form.Test_SetManualPicked(kept))
                return Error(500, "save_failed", "failed to save configuration", null);
            return Success(Json(delegate (Utf8JsonWriter w)
            {
                w.WriteBoolean("enabled", kept.Count > 0);
                w.WriteNumber("count", kept.Count);
            }));
        }

        private static TestActionOutcome HotkeySet(MainForm form, JsonElement args)
        {
            int next, prev;
            TestError err;
            if (!TryInt(args, "next", out next, out err)) return Fail(err);
            if (next < -1 || next > 9)
                return Error(422, "invalid_argument", "next hotkey must be -1..9", "next");
            if (!TryInt(args, "prev", out prev, out err)) return Fail(err);
            if (prev < -1 || prev > 9)
                return Error(422, "invalid_argument", "prev hotkey must be -1..9", "prev");
            if (!form.Test_TryCommitHotkey(next, prev))
                return Error(422, "hotkey_rejected", "hotkey pair was rejected", null);
            return Success(Json(delegate (Utf8JsonWriter w)
            {
                w.WriteNumber("next", next);
                w.WriteNumber("prev", prev);
            }));
        }

        private static TestActionOutcome MapUi(MainForm.TestUiStatus st, string resultJson)
        {
            switch (st)
            {
                case MainForm.TestUiStatus.Ok:
                    return Success(resultJson);
                case MainForm.TestUiStatus.UnknownTarget:
                    return Error(422, "invalid_argument", "unknown control id", "target");
                case MainForm.TestUiStatus.NotOnPage:
                    return Error(409, "not_on_visible_page", "control is not on the visible page", null);
                case MainForm.TestUiStatus.Disabled:
                    return Error(409, "control_disabled", "control is disabled", null);
                case MainForm.TestUiStatus.InvalidIndex:
                    return Error(422, "invalid_argument", "index out of range", "index");
            }
            return Error(500, "internal_error", "internal error", null);
        }

        // ---- argument helpers ---------------------------------------------

        private static bool TryString(JsonElement args, string name, out string value, out TestError err)
        {
            value = null;
            err = null;
            JsonElement el;
            if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out el))
            {
                err = Err(422, "invalid_argument", "missing argument: " + name, name);
                return false;
            }
            if (el.ValueKind != JsonValueKind.String)
            {
                err = Err(422, "invalid_argument", "argument must be a string: " + name, name);
                return false;
            }
            value = el.GetString();
            return true;
        }

        private static bool TryInt(JsonElement args, string name, out int value, out TestError err)
        {
            value = 0;
            err = null;
            JsonElement el;
            if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out el))
            {
                err = Err(422, "invalid_argument", "missing argument: " + name, name);
                return false;
            }
            if (el.ValueKind != JsonValueKind.Number || !el.TryGetInt32(out value))
            {
                err = Err(422, "invalid_argument", "argument must be an integer: " + name, name);
                return false;
            }
            return true;
        }

        private static bool TryBool(JsonElement args, string name, out bool value, out TestError err)
        {
            value = false;
            err = null;
            JsonElement el;
            if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out el))
            {
                err = Err(422, "invalid_argument", "missing argument: " + name, name);
                return false;
            }
            if (el.ValueKind != JsonValueKind.True && el.ValueKind != JsonValueKind.False)
            {
                err = Err(422, "invalid_argument", "argument must be a boolean: " + name, name);
                return false;
            }
            value = el.GetBoolean();
            return true;
        }

        private static TestError Err(int status, string code, string message, string field)
        {
            return new TestError { HttpStatus = status, Code = code, Message = message, Field = field };
        }

        private static TestActionOutcome Error(int status, string code, string message, string field)
        {
            return new TestActionOutcome { Ok = false, Error = Err(status, code, message, field) };
        }

        private static TestActionOutcome Fail(TestError err)
        {
            return new TestActionOutcome { Ok = false, Error = err };
        }

        private static TestActionOutcome Success(string resultJson)
        {
            return new TestActionOutcome { Ok = true, ResultJson = resultJson ?? "{}" };
        }

        private static string Json(Action<Utf8JsonWriter> body)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                using (Utf8JsonWriter w = new Utf8JsonWriter(ms))
                {
                    w.WriteStartObject();
                    if (body != null) body(w);
                    w.WriteEndObject();
                }
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }
    }
}
