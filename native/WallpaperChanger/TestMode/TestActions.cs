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
                    case "rotation.auto":
                        return new TestActionOutcome
                        {
                            Ok = true,
                            IsJob = true,
                            JobTarget = "rotation.auto",
                            ResultJson = Json(delegate (Utf8JsonWriter w)
                            {
                                w.WriteString("target", "rotation.auto");
                            })
                        };
                    case "features.warm":
                        return FeaturesWarm(args, dataDir, fixturesDir);
                    case "features.get":
                        return FeaturesGet(args, dataDir, fixturesDir);
                    case "time.set":
                        return TimeSet(args);
                    case "time.clear":
                        ColorClock.FixedNow = null;
                        return Success("{}");
                    case "night.evict":
                        NightFilter.Evict();
                        int remaining = 0;
                        try
                        {
                            if (Directory.Exists(NightFilter.Dir))
                                remaining = Directory.GetFiles(NightFilter.Dir, "*.jpg").Length;
                        }
                        catch { }
                        int left = remaining;
                        return Success(Json(delegate (Utf8JsonWriter w)
                        {
                            w.WriteNumber("remaining", left);
                        }));
                    case "simulate.apply":
                        return SimulateApply(dryRun, args);
                    case "simulate.monitors":
                        return SimulateMonitors(form, args);
                    case "display.setSources":
                        return DisplaySetSources(form, args);
                    case "simulate.thumbnail":
                        return SimulateThumbnail(args);
                    case "simulate.cloud":
                        return SimulateCloud(form, args, dataDir, fixturesDir);
                    case "cloud.subscribe":
                        return CloudSubscribe(form, args);
                    case "cloud.update":
                        return CloudUpdate(form, args);
                    case "cloud.unsubscribe":
                        return CloudUnsubscribe(form, args);
                    case "cloud.setEnabled":
                        return CloudSetEnabled(form, args);
                    case "cloud.clearCache":
                        return CloudClearCache(form);
                    case "cloud.uiOpen":
                        return CloudUiOpen(form, args);
                    case "cloud.uiSubmit":
                        return CloudUiSubmit(form);
                    case "cloud.uiCancel":
                        return CloudUiCancel(form);
                    case "cloud.uiToggleTag":
                        return CloudUiToggleTag(form, args);
                    case "cloud.uiToggleSource":
                        return CloudUiToggleSource(form, args);
                    case "cloud.uiOpenLink":
                        return CloudUiOpenLink(form, args);
                    case "cloud.uiToggleRow":
                        return CloudUiToggleRow(form, args);
                    case "cloud.pin":
                        return CloudPin(form, args, dataDir, fixturesDir);
                    case "cloud.hide":
                        return CloudHide(form, args, dataDir, fixturesDir);
                    case "cloud.restoreHidden":
                        return CloudRestoreHidden(form, args);
                    case "cloud.restoreAllHidden":
                        return CloudRestoreAllHidden(form);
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
                case "sources.subscribe":
                case "sources.clearCache":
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
            JsonElement sizesEl;
            if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("sizes", out sizesEl))
            {
                if (sizesEl.ValueKind != JsonValueKind.Array || sizesEl.GetArrayLength() != count)
                    return Error(422, "invalid_argument", "sizes must list one size per monitor", "sizes");
                List<MonitorInfo> sized = DisplayTopology.Fake(count);
                int x = 0;
                int i = 0;
                foreach (JsonElement item in sizesEl.EnumerateArray())
                {
                    int w, h;
                    if (item.ValueKind != JsonValueKind.Object
                        || !TryInt(item, "width", out w, out err) || !TryInt(item, "height", out h, out err))
                        return Error(422, "invalid_argument", "size needs width and height", "sizes");
                    if (w < 100 || w > 10000 || h < 100 || h > 10000)
                        return Error(422, "invalid_argument", "size out of range", "sizes");
                    sized[i].Bounds = new System.Drawing.Rectangle(x, 0, w, h);
                    x += w;
                    i++;
                }
                TestHooks.MonitorOverride = DisplayTopology.Clone(sized);
            }
            else
            {
                TestHooks.MonitorOverride = DisplayTopology.Fake(count);
            }
            form.Test_RefreshTopology();
            return Success(Json(delegate (Utf8JsonWriter w)
            {
                w.WriteNumber("count", count);
            }));
        }

        private static TestActionOutcome DisplaySetSources(MainForm form, JsonElement args)
        {
            string monitor;
            TestError err;
            if (!TryString(args, "monitor", out monitor, out err)) return Fail(err);
            bool known = false;
            foreach (MainForm.TestDisplayRow d in form.Test_DisplayRows())
            {
                if (string.Equals(d.Id, monitor, StringComparison.OrdinalIgnoreCase)) { known = true; break; }
            }
            if (!known) return Error(422, "invalid_argument", "unknown monitor", "monitor");
            List<string> paths = new List<string>();
            JsonElement el;
            if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("paths", out el))
            {
                if (el.ValueKind != JsonValueKind.Array)
                    return Error(422, "invalid_argument", "paths must be an array", "paths");
                List<string> enabled = Config.EnabledFolders();
                foreach (JsonElement item in el.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String)
                        return Error(422, "invalid_argument", "paths must be strings", "paths");
                    string p = item.GetString() ?? "";
                    if (Config.IsCloudBindingToken(p))
                    {
                        CloudSourceConfig cs = Config.FindCloudSource(Config.CloudBindingId(p));
                        if (cs == null || !cs.Enabled)
                            return Error(422, "unknown_source", "not an enabled wallpaper source", "paths");
                        paths.Add(Config.CloudBindingToken(cs.Id));
                        continue;
                    }
                    string match = null;
                    foreach (string f in enabled)
                    {
                        if (f != null && string.Equals(f.Trim(), p.Trim(), StringComparison.OrdinalIgnoreCase))
                        {
                            match = f;
                            break;
                        }
                    }
                    if (match == null)
                        return Error(422, "unknown_source", "not an enabled wallpaper source", "paths");
                    paths.Add(match);
                }
            }
            if (!form.Test_SetDisplaySources(monitor, paths))
                return Error(500, "internal_error", "internal error", null);
            return Success(Json(delegate (Utf8JsonWriter w)
            {
                w.WriteString("monitor", monitor);
                w.WriteNumber("count", paths.Count);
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

        private static TestActionOutcome SimulateCloud(MainForm form, JsonElement args,
            string dataDir, string fixturesDir)
        {
            if (args.ValueKind != JsonValueKind.Object)
                return Error(422, "invalid_argument", "args must be an object", null);
            JsonElement el;
            int retryMs = -1;
            if (args.TryGetProperty("retryDelayMs", out el))
            {
                int v;
                if (el.ValueKind != JsonValueKind.Number || !el.TryGetInt32(out v) || v < -1 || v > 60000)
                    return Error(422, "invalid_argument", "retryDelayMs must be -1..60000", "retryDelayMs");
                retryMs = v;
            }
            int maxCache = -1;
            if (args.TryGetProperty("maxCacheBytes", out el))
            {
                int v;
                if (el.ValueKind != JsonValueKind.Number || !el.TryGetInt32(out v) || v < -1 || v == 0)
                    return Error(422, "invalid_argument", "maxCacheBytes must be positive or -1", "maxCacheBytes");
                maxCache = v;
            }
            int reserveBytes = -1;
            if (args.TryGetProperty("reserveBytes", out el))
            {
                int v;
                if (el.ValueKind != JsonValueKind.Number || !el.TryGetInt32(out v) || v < -1 || v == 0)
                    return Error(422, "invalid_argument", "reserveBytes must be positive or -1", "reserveBytes");
                reserveBytes = v;
            }
            string kindRaw;
            TestError err;
            if (!TryString(args, "kind", out kindRaw, out err)) return Fail(err);
            CloudKind kind;
            if (!CloudSourceConfig.TryParseKind(kindRaw, out kind))
                return Error(422, "invalid_argument", "unknown cloud kind", "kind");
            string failure = "";
            if (args.TryGetProperty("failure", out el))
            {
                if (el.ValueKind != JsonValueKind.String)
                    return Error(422, "invalid_argument", "failure must be a string", "failure");
                failure = el.GetString() ?? "";
                switch (failure)
                {
                    case "":
                    case "empty":
                    case "offline":
                    case "unauthorized":
                    case "rate_limited":
                    case "server":
                    case "bad_json":
                        break;
                    default:
                        return Error(422, "invalid_argument", "unknown cloud failure mode", "failure");
                }
            }
            List<CloudCandidate> items = new List<CloudCandidate>();
            if (args.TryGetProperty("items", out el))
            {
                if (el.ValueKind != JsonValueKind.Array)
                    return Error(422, "invalid_argument", "items must be an array", "items");
                int idx = 0;
                foreach (JsonElement item in el.EnumerateArray())
                {
                    string fld = "items[" + idx + "]";
                    idx++;
                    if (item.ValueKind != JsonValueKind.Object)
                        return Error(422, "invalid_argument", "item must be an object", fld);
                    string id = OptionalString(item, "id", "");
                    if (id.Length == 0)
                        return Error(422, "invalid_argument", "item id is required", fld);
                    string rawPath = OptionalString(item, "path", "");
                    string full, code, message;
                    if (!TestPaths.Validate(rawPath, dataDir, fixturesDir, out full, out code, out message))
                        return Error(422, code, message, fld);
                    if (!File.Exists(full))
                        return Error(422, "invalid_argument", "fixture image does not exist", fld);
                    CloudCandidate c = new CloudCandidate();
                    c.Kind = kind;
                    c.WorkId = id;
                    c.Title = OptionalString(item, "title", id);
                    c.Author = OptionalString(item, "author", "Test Author");
                    c.LicenseName = OptionalString(item, "licenseName", "CC0");
                    c.LicenseUrl = OptionalString(item, "licenseUrl", "https://example.invalid/license");
                    c.PageUrl = OptionalString(item, "pageUrl", "https://example.invalid/page/" + id);
                    c.ImageUrl = "https://example.invalid/image/" + id + ".jpg";
                    c.Width = OptionalInt(item, "width", 1920);
                    c.Height = OptionalInt(item, "height", 1080);
                    if (!CloudRules.IsLandscapeQualified(c.Width, c.Height))
                        return Error(422, "invalid_argument", "fixture dimensions must be landscape >=1920x1080", fld);
                    c.DownloadWidth = c.Width;
                    c.DownloadHeight = c.Height;
                    string published = OptionalString(item, "published", "2026-01-01T00:00:00Z");
                    c.PublishedUtc = CloudRules.ParseDateOrUtc(published);
                    c.MinimalQualified = OptionalBool(item, "minimalQualified", true);
                    long? fs = null;
                    JsonElement num;
                    if (item.TryGetProperty("fileSize", out num) && num.ValueKind == JsonValueKind.Number)
                    {
                        long lv;
                        if (num.TryGetInt64(out lv)) fs = lv;
                    }
                    c.FileSizeBytes = fs;
                    c.TestLocalPath = full;
                    c.TestDownloadError = OptionalString(item, "downloadError", "");
                    if (item.TryGetProperty("declaredSize", out num) && num.ValueKind == JsonValueKind.Number)
                    {
                        long dv;
                        if (num.TryGetInt64(out dv)) c.TestDeclaredSize = dv;
                    }
                    c.TestSkipDeclaredCheck = OptionalBool(item, "skipDeclaredCheck", false);
                    items.Add(c);
                }
            }
            if (retryMs >= 0) TestHooks.CloudRetryDelayOverride = TimeSpan.FromMilliseconds(retryMs);
            else if (retryMs == -1 && args.TryGetProperty("retryDelayMs", out el)) TestHooks.CloudRetryDelayOverride = null;
            if (maxCache > 0) TestHooks.CloudMaxCacheBytesOverride = maxCache;
            else if (maxCache == -1 && args.TryGetProperty("maxCacheBytes", out el)) TestHooks.CloudMaxCacheBytesOverride = null;
            if (reserveBytes > 0) TestHooks.CloudReserveBytesOverride = reserveBytes;
            else if (reserveBytes == -1 && args.TryGetProperty("reserveBytes", out el)) TestHooks.CloudReserveBytesOverride = null;
            TestCloudCatalog.SetFeed(kind, failure, items);
            if (form.Test_Cloud != null) form.Test_Cloud.Wake();
            return Success(Json(delegate (Utf8JsonWriter w)
            {
                w.WriteString("kind", kindRaw);
                w.WriteNumber("items", items.Count);
                w.WriteString("failure", failure);
            }));
        }

        private static string OptionalString(JsonElement obj, string name, string fallback)
        {
            JsonElement el;
            if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out el)
                && el.ValueKind == JsonValueKind.String) return el.GetString() ?? fallback;
            return fallback;
        }

        private static int OptionalInt(JsonElement obj, string name, int fallback)
        {
            JsonElement el;
            int v;
            if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out el)
                && el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out v)) return v;
            return fallback;
        }

        private static bool OptionalBool(JsonElement obj, string name, bool fallback)
        {
            JsonElement el;
            if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out el)
                && (el.ValueKind == JsonValueKind.True || el.ValueKind == JsonValueKind.False))
                return el.GetBoolean();
            return fallback;
        }

        private static TestActionOutcome CloudSubscribe(MainForm form, JsonElement args)
        {
            string kindRaw;
            TestError err;
            if (!TryString(args, "kind", out kindRaw, out err)) return Fail(err);
            CloudKind kind;
            if (!CloudSourceConfig.TryParseKind(kindRaw, out kind))
                return Error(422, "invalid_argument", "unknown cloud kind", "kind");
            string query = OptionalString(args, "query", "");
            string categories = OptionalString(args, "categories", "100");
            string key = OptionalString(args, "key", "");
            if (kind == CloudKind.Wallhaven && categories != CloudSourceConfig.NormalizeCategories(categories))
                return Error(422, "invalid_argument", "categories must be three 0/1 bits", "categories");
            bool unreadable;
            CloudSourceConfig cs = form.Test_CloudSubscribe(kind, query, categories, key, out unreadable);
            return Success(Json(delegate (Utf8JsonWriter w)
            {
                w.WriteString("id", cs.Id);
                w.WriteString("kind", cs.KindKey);
                w.WriteString("query", cs.Query);
                w.WriteString("categories", cs.Categories);
                w.WriteBoolean("enabled", cs.Enabled);
                w.WriteBoolean("keyUnreadable", unreadable);
            }));
        }

        private static TestActionOutcome CloudUpdate(MainForm form, JsonElement args)
        {
            string id;
            TestError err;
            if (!TryString(args, "id", out id, out err)) return Fail(err);
            CloudSourceConfig old = Config.FindCloudSource(id);
            if (old == null) return Error(422, "source_not_found", "cloud source not found", "id");
            string query = args.TryGetProperty("query", out JsonElement qel) ? OptionalString(args, "query", "") : old.Query;
            string categories = args.TryGetProperty("categories", out JsonElement cel)
                ? OptionalString(args, "categories", "100") : old.Categories;
            string key = OptionalString(args, "key", "");
            if (old.Kind == CloudKind.Wallhaven && categories != CloudSourceConfig.NormalizeCategories(categories))
                return Error(422, "invalid_argument", "categories must be three 0/1 bits", "categories");
            if (!form.Test_CloudUpdate(id, query, categories, key))
                return Error(422, "source_not_found", "cloud source not found", "id");
            return Success(Json(delegate (Utf8JsonWriter w)
            {
                w.WriteString("id", id);
                w.WriteString("query", query.Trim());
                w.WriteString("categories", CloudSourceConfig.NormalizeCategories(categories));
            }));
        }

        private static TestActionOutcome CloudUnsubscribe(MainForm form, JsonElement args)
        {
            string id;
            TestError err;
            if (!TryString(args, "id", out id, out err)) return Fail(err);
            if (!form.Test_CloudUnsubscribe(id))
                return Error(422, "source_not_found", "cloud source not found", "id");
            return Success(Json(delegate (Utf8JsonWriter w) { w.WriteString("id", id); }));
        }

        private static TestActionOutcome CloudSetEnabled(MainForm form, JsonElement args)
        {
            string id;
            TestError err;
            if (!TryString(args, "id", out id, out err)) return Fail(err);
            bool enabled;
            if (!TryBool(args, "enabled", out enabled, out err)) return Fail(err);
            if (!form.Test_CloudSetEnabled(id, enabled))
                return Error(422, "source_not_found", "cloud source not found", "id");
            return Success(Json(delegate (Utf8JsonWriter w)
            {
                w.WriteString("id", id);
                w.WriteBoolean("enabled", enabled);
            }));
        }

        private static TestActionOutcome CloudClearCache(MainForm form)
        {
            long freed = form.Test_CloudClearCache();
            return Success(Json(delegate (Utf8JsonWriter w) { w.WriteNumber("freedBytes", freed); }));
        }

        private static string KindKey(CloudKind k)
        {
            return k == CloudKind.Commons ? "commons" : "wallhaven";
        }

        private static TestActionOutcome CloudUiOpen(MainForm form, JsonElement args)
        {
            string id = OptionalString(args, "id", "");
            CloudSourceForm f = form.Test_OpenCloudForm(id.Length == 0 ? null : id);
            if (f == null) return Error(422, "source_not_found", "cloud source not found", "id");
            return Success(Json(delegate (Utf8JsonWriter w)
            {
                w.WriteBoolean("open", true);
                w.WriteString("selectedTags", f.Test_SelectedTags());
                w.WriteStartArray("sources");
                foreach (CloudKind k in new CloudKind[] { CloudKind.Commons, CloudKind.Wallhaven })
                {
                    w.WriteStartObject();
                    w.WriteString("kind", KindKey(k));
                    w.WriteBoolean("checked", f.Test_SourceChecked(k));
                    w.WriteEndObject();
                }
                w.WriteEndArray();
            }));
        }

        private static TestActionOutcome CloudUiSubmit(MainForm form)
        {
            CloudSourceForm f = form.Test_CloudForm;
            if (f == null) return Error(422, "no_form", "no cloud form is open", null);
            f.Test_Submit();
            bool submitted = f.Submitted;
            string err = "";
            if (!submitted)
            {
                string[] fields = { "tags", "sources" };
                foreach (string fld in fields)
                {
                    string e = f.Test_Error(fld);
                    if (!string.IsNullOrEmpty(e)) { err = e; break; }
                }
                return Success(Json(delegate (Utf8JsonWriter w)
                {
                    w.WriteBoolean("submitted", false);
                    w.WriteString("error", err);
                }));
            }
            string tags = f.ResultTags;
            bool wantCommons = f.ResultKind(CloudKind.Commons);
            bool wantWall = f.ResultKind(CloudKind.Wallhaven);
            bool applied = form.Test_ApplyTestCloudForm();
            return Success(Json(delegate (Utf8JsonWriter w)
            {
                w.WriteBoolean("submitted", true);
                w.WriteBoolean("applied", applied);
                w.WriteString("tags", tags);
                w.WriteStartArray("kinds");
                if (wantCommons) w.WriteStringValue("commons");
                if (wantWall) w.WriteStringValue("wallhaven");
                w.WriteEndArray();
            }));
        }

        private static TestActionOutcome CloudUiCancel(MainForm form)
        {
            CloudSourceForm f = form.Test_CloudForm;
            if (f != null) f.Test_Cancel();
            form.Test_ClearCloudForm();
            return Success("{\"cancelled\":true}");
        }

        private static TestActionOutcome CloudUiToggleTag(MainForm form, JsonElement args)
        {
            CloudSourceForm f = form.Test_CloudForm;
            if (f == null) return Error(422, "no_form", "no cloud form is open", null);
            int count = CloudSourceForm.TagTokens.Length;
            int index = -1;
            if (args.TryGetProperty("token", out JsonElement tel) && tel.ValueKind == JsonValueKind.String)
            {
                string token = tel.GetString() ?? "";
                for (int i = 0; i < count; i++)
                    if (string.Equals(CloudSourceForm.TagTokens[i], token, StringComparison.OrdinalIgnoreCase)) index = i;
                if (index < 0) return Error(422, "invalid_argument", "unknown tag token", "token");
            }
            else
            {
                TestError err;
                if (!TryInt(args, "index", out index, out err)) return Fail(err);
                if (index < 0 || index >= count)
                    return Error(422, "invalid_argument", "index out of range", "index");
            }
            f.Test_ToggleTag(index);
            return Success(Json(delegate (Utf8JsonWriter w)
            {
                w.WriteBoolean("selected", f.Test_TagChips[index].Selected);
                w.WriteString("selectedTags", f.Test_SelectedTags());
            }));
        }

        private static TestActionOutcome CloudUiToggleSource(MainForm form, JsonElement args)
        {
            CloudSourceForm f = form.Test_CloudForm;
            if (f == null) return Error(422, "no_form", "no cloud form is open", null);
            string kindRaw;
            TestError err;
            if (!TryString(args, "kind", out kindRaw, out err)) return Fail(err);
            CloudKind kind;
            if (!CloudSourceConfig.TryParseKind(kindRaw, out kind))
                return Error(422, "invalid_argument", "unknown cloud kind", "kind");
            f.Test_ToggleSource(kind);
            return Success(Json(delegate (Utf8JsonWriter w)
            {
                w.WriteString("kind", KindKey(kind));
                w.WriteBoolean("checked", f.Test_SourceChecked(kind));
            }));
        }

        private static TestActionOutcome CloudUiOpenLink(MainForm form, JsonElement args)
        {
            CloudSourceForm f = form.Test_CloudForm;
            if (f == null) return Error(422, "no_form", "no cloud form is open", null);
            string target;
            TestError err;
            if (!TryString(args, "target", out target, out err)) return Fail(err);
            string url = f.Test_OpenLink(target);
            if (url == null) return Error(422, "invalid_argument", "link is not available in the current page", "target");
            return Success(Json(delegate (Utf8JsonWriter w)
            {
                w.WriteString("target", target);
                w.WriteString("url", url);
            }));
        }

        private static TestActionOutcome CloudUiToggleRow(MainForm form, JsonElement args)
        {
            string id;
            TestError err;
            if (!TryString(args, "id", out id, out err)) return Fail(err);
            if (!form.Test_CloudUiToggle(id))
                return Error(422, "source_not_found", "cloud source row not found", "id");
            CloudSourceConfig cs = Config.FindCloudSource(id);
            return Success(Json(delegate (Utf8JsonWriter w)
            {
                w.WriteString("id", id);
                w.WriteBoolean("enabled", cs != null && cs.Enabled);
            }));
        }

        private static TestActionOutcome CloudPin(MainForm form, JsonElement args,
            string dataDir, string fixturesDir)
        {
            string raw;
            TestError err;
            if (!TryString(args, "path", out raw, out err)) return Fail(err);
            string full, code, message;
            if (!TestPaths.Validate(raw, dataDir, fixturesDir, out full, out code, out message))
                return Error(422, code, message, "path");
            if (form.Test_Cloud == null || !form.Test_Cloud.Cache.Pin(full, CloudRules.PinMinutes))
                return Error(422, "invalid_argument", "path is not a cloud cache entry", "path");
            return Success(Json(delegate (Utf8JsonWriter w)
            {
                w.WriteString("path", full);
                w.WriteBoolean("pinned", true);
            }));
        }

        private static TestActionOutcome CloudHide(MainForm form, JsonElement args,
            string dataDir, string fixturesDir)
        {
            string raw;
            TestError err;
            if (!TryString(args, "path", out raw, out err)) return Fail(err);
            string full, code, message;
            if (!TestPaths.Validate(raw, dataDir, fixturesDir, out full, out code, out message))
                return Error(422, code, message, "path");
            HiddenRecord rec = form.Test_HideWallpaper(full);
            if (rec == null) return Error(422, "invalid_argument", "path is not a hidden-able file", "path");
            return Success(Json(delegate (Utf8JsonWriter w)
            {
                w.WriteString("path", full);
                w.WriteString("hash", rec.Hash ?? "");
                w.WriteString("kind", rec.Kind ?? "");
                w.WriteString("workId", rec.WorkId ?? "");
            }));
        }

        private static TestActionOutcome CloudRestoreHidden(MainForm form, JsonElement args)
        {
            int index;
            TestError err;
            if (!TryInt(args, "index", out index, out err)) return Fail(err);
            if (!form.Test_RestoreHidden(index))
                return Error(422, "invalid_argument", "hidden index out of range", "index");
            return Success(Json(delegate (Utf8JsonWriter w) { w.WriteNumber("index", index); }));
        }

        private static TestActionOutcome CloudRestoreAllHidden(MainForm form)
        {
            form.Test_RestoreAllHidden();
            return Success("{}");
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
                && target != "general.updateCheck" && target != "general.aspectAware"
                && target != "general.colorMode" && target != "general.colorSlide"
                && target != "general.colorRhythm" && target != "general.colorDim")
            {
                return Error(422, "invalid_argument", "unknown control id", "target");
            }
            MainForm.TestUiStatus st = form.Test_Toggle(target);
            return MapUi(st, Json(delegate (Utf8JsonWriter w)
            {
                w.WriteString("target", target);
            }));
        }

        private static TestActionOutcome TimeSet(JsonElement args)
        {
            int hour, minute = 0;
            TestError err;
            if (!TryInt(args, "hour", out hour, out err)) return Fail(err);
            if (hour < 0 || hour > 23) return Error(422, "invalid_argument", "hour out of range", "hour");
            JsonElement el;
            if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("minute", out el))
            {
                if (!TryInt(args, "minute", out minute, out err)) return Fail(err);
                if (minute < 0 || minute > 59) return Error(422, "invalid_argument", "minute out of range", "minute");
            }
            ColorClock.FixedNow = DateTime.Today.AddHours(hour).AddMinutes(minute);
            int h = hour, m = minute;
            return Success(Json(delegate (Utf8JsonWriter w)
            {
                w.WriteNumber("hour", h);
                w.WriteNumber("minute", m);
            }));
        }

        private static TestActionOutcome FeaturesWarm(JsonElement args, string dataDir, string fixturesDir)
        {
            JsonElement el;
            if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty("paths", out el)
                || el.ValueKind != JsonValueKind.Array)
            {
                return Error(422, "invalid_argument", "paths must be an array", "paths");
            }
            int warmed = 0;
            foreach (JsonElement item in el.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String)
                    return Error(422, "invalid_argument", "paths must be strings", "paths");
                string raw = item.GetString() ?? "";
                string full, code, message;
                if (!TestPaths.Validate(raw, dataDir, fixturesDir, out full, out code, out message))
                    return Error(422, code, message, "paths");
                if (!File.Exists(full))
                    return Error(422, "invalid_argument", "path is not a file", "paths");
                ThumbCache.Generate(full, 264, 148);
                ImageFeature f;
                if (ImageFeatures.TryGet(full, out f)) warmed++;
            }
            ImageFeatures.Flush();
            return Success(Json(delegate (Utf8JsonWriter w)
            {
                w.WriteNumber("warmed", warmed);
            }));
        }

        private static TestActionOutcome FeaturesGet(JsonElement args, string dataDir, string fixturesDir)
        {
            string raw;
            TestError err;
            if (!TryString(args, "path", out raw, out err)) return Fail(err);
            string full, code, message;
            if (!TestPaths.Validate(raw, dataDir, fixturesDir, out full, out code, out message))
                return Error(422, code, message, "path");
            ImageFeature f;
            bool found = ImageFeatures.TryGet(full, out f);
            return Success(Json(delegate (Utf8JsonWriter w)
            {
                w.WriteBoolean("found", found);
                if (!found) return;
                w.WriteNumber("w", f.W);
                w.WriteNumber("h", f.H);
                w.WriteNumber("bright", Math.Round(f.Bright, 3));
                w.WriteNumber("warm", Math.Round(f.Warm, 3));
                w.WriteNumber("sat", Math.Round(f.Sat, 3));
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
