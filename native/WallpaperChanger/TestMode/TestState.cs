using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;

namespace WallpaperChanger
{
    internal sealed class StateSnapshot
    {
        public string Json;
        public long Revision;
    }

    // Builds the deterministic /v1/state JSON and derives the revision from a
    // fingerprint of everything except the revision itself. All calls happen
    // on the UI thread through TestSession.InvokeUi.
    internal sealed class TestState
    {
        private long lastRevision;
        private string lastFingerprint;

        internal StateSnapshot Build(MainForm form, TestDryRun dryRun, string dataDir)
        {
            TestDryRun.SnapshotData apply = dryRun.Snapshot();
            string probe = BuildJson(form, dataDir, apply, 0);
            string fp = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(probe)));
            if (lastFingerprint == null)
            {
                lastFingerprint = fp;
                lastRevision = 1;
            }
            else if (!string.Equals(fp, lastFingerprint, StringComparison.Ordinal))
            {
                lastFingerprint = fp;
                lastRevision++;
            }
            string json = BuildJson(form, dataDir, apply, lastRevision);
            return new StateSnapshot { Json = json, Revision = lastRevision };
        }

        private static string BuildJson(MainForm form, string dataDir,
            TestDryRun.SnapshotData apply, long revision)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                using (Utf8JsonWriter w = new Utf8JsonWriter(ms))
                {
                    w.WriteStartObject();
                    w.WriteBoolean("ok", true);
                    w.WriteNumber("protocol", TestOptions.Protocol);
                    w.WriteNumber("revision", revision);
                    w.WriteNumber("pid", System.Diagnostics.Process.GetCurrentProcess().Id);
                    w.WriteString("version", Application.ProductVersion);
                    w.WriteString("mode", "test");
                    w.WriteString("dataDir", dataDir);

                    w.WriteStartObject("capabilities");
                    w.WriteBoolean("tray", false);
                    w.WriteBoolean("globalHotkeys", false);
                    w.WriteBoolean("updateNetwork", false);
                    w.WriteBoolean("nativeDialogs", false);
                    w.WriteEndObject();

                    w.WriteStartObject("ui");
                    w.WriteBoolean("visible", form.Visible);
                    w.WriteNumber("page", form.Test_CurrentPage);
                    w.WriteStartArray("pageTitles");
                    for (int i = 0; i < form.Test_PageCount; i++) w.WriteStringValue(form.Test_PageTitle(i));
                    w.WriteEndArray();
                    w.WriteStartObject("labels");
                    w.WriteString("manualBadge", form.Test_ManualBadgeText);
                    w.WriteString("pauseMenu", form.Test_PauseMenuText);
                    w.WriteBoolean("colorSlideVisible", form.Test_ColorSlideCardVisible);
                    w.WriteBoolean("colorRhythmVisible", form.Test_RhythmCardVisible);
                    w.WriteBoolean("colorDimVisible", form.Test_DimCardVisible);
                    w.WriteEndObject();
                    w.WriteStartObject("status");
                    w.WriteString("main", form.Test_StatusMain);
                    w.WriteString("sub", form.Test_StatusSub);
                    w.WriteString("notice", form.Test_StatusNotice);
                    w.WriteBoolean("isError", form.Test_StatusNoticeIsError);
                    w.WriteEndObject();
                    w.WriteStartObject("preview");
                    w.WriteBoolean("hasImage", form.Test_PreviewHasImage);
                    w.WriteString("caption", form.Test_PreviewCaption);
                    w.WriteEndObject();
                    w.WriteEndObject();

                    w.WriteStartObject("config");
                    WriteStringArray(w, "folders", Config.Folders);
                    WriteStringArray(w, "disabledFolders", Config.DisabledFolders);
                    WriteStringArray(w, "manualPicked", Config.ManualPicked);
                    w.WriteString("style", Config.Style.ToString());
                    w.WriteNumber("intervalMinutes", Config.IntervalMinutes);
                    w.WriteNumber("rotateOrder", Config.RotateOrder);
                    w.WriteBoolean("rotationPaused", Config.RotationPaused);
                    w.WriteBoolean("autoStart", Config.AutoStart);
                    w.WriteBoolean("autoStartMinimized", Config.AutoStartMinimized);
                    w.WriteBoolean("checkUpdates", Config.CheckUpdates);
                    w.WriteBoolean("aspectAware", Config.AspectAware);
                    w.WriteBoolean("colorMode", Config.ColorMode);
                    w.WriteBoolean("colorSlide", Config.ColorSlide);
                    w.WriteBoolean("colorRhythm", Config.ColorRhythm);
                    w.WriteBoolean("colorDim", Config.ColorDim);
                    w.WriteString("language", Loc.Language);
                    w.WriteString("theme", Theme.ToConfig(Config.ThemeMode));
                    w.WriteNumber("sortPicker", Config.PickerSort);
                    w.WriteNumber("hotkey", Config.Hotkey);
                    w.WriteNumber("hotkeyPrev", Config.HotkeyPrev);
                    w.WriteBoolean("recursive", Config.Recursive);
                    w.WriteString("lastApplied", Config.LastApplied ?? "");
                    w.WriteNumber("displayMode", Config.DisplayMode);
                    w.WriteNumber("displayUpdate", Config.DisplayUpdate);
                    w.WriteString("displayNext", Config.DisplayNext ?? "");
                    w.WriteStartObject("monitorLastApplied");
                    foreach (KeyValuePair<string, string> kv in Config.MonitorLastApplied)
                    {
                        w.WriteString(kv.Key, kv.Value ?? "");
                    }
                    w.WriteEndObject();
                    w.WriteEndObject();

                    w.WriteStartObject("displays");
                    List<MainForm.TestDisplayRow> displayRows = form.Test_DisplayRows();
                    w.WriteNumber("count", displayRows.Count);
                    w.WriteBoolean("available", displayRows.Count >= 2);
                    w.WriteBoolean("navEnabled", form.Test_DisplayNavEnabled);
                    w.WriteNumber("cards", form.Test_DisplayCardCount);
                    w.WriteNumber("historyTracks", form.Test_HistoryTrackCount);
                    w.WriteStartArray("items");
                    foreach (MainForm.TestDisplayRow d in displayRows)
                    {
                        w.WriteStartObject();
                        w.WriteString("id", d.Id);
                        w.WriteBoolean("primary", d.Primary);
                        w.WriteNumber("width", d.Width);
                        w.WriteNumber("height", d.Height);
                        if (d.Current == null) w.WriteNull("current");
                        else w.WriteString("current", d.Current);
                        w.WriteString("lastApplied", d.LastApplied ?? "");
                        WriteStringArray(w, "history", d.History);
                        WriteStringArray(w, "forward", d.Forward);
                        WriteStringArray(w, "sources", d.Sources);
                        w.WriteString("bindText", d.BindText ?? "");
                        w.WriteBoolean("bindEnabled", d.BindEnabled);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WriteEndObject();

                    w.WriteStartObject("rotation");
                    bool timerOn = form.Test_Rotating;
                    w.WriteBoolean("timerEnabled", timerOn);
                    w.WriteBoolean("railRotating", form.Test_RailRotating);
                    w.WriteBoolean("busy", form.Test_Busy);
                    if (timerOn && form.Test_NextSwitchAt != DateTime.MinValue)
                    {
                        w.WriteString("nextSwitchAt", new DateTimeOffset(form.Test_NextSwitchAt)
                            .ToString("o", System.Globalization.CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        w.WriteNull("nextSwitchAt");
                    }
                    w.WriteEndObject();

                    w.WriteStartArray("sources");
                    List<MainForm.TestSourceRow> rows = form.Test_SourceRows();
                    for (int i = 0; i < rows.Count; i++)
                    {
                        w.WriteStartObject();
                        w.WriteString("path", rows[i].Path);
                        w.WriteBoolean("enabled", rows[i].Enabled);
                        w.WriteNumber("count", rows[i].Count);
                        w.WriteBoolean("pending", rows[i].Pending);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();

                    w.WriteStartObject("manual");
                    w.WriteBoolean("enabled", Config.ManualPicked.Count > 0);
                    w.WriteNumber("count", Config.ManualPicked.Count);
                    w.WriteEndObject();

                    w.WriteStartObject("history");
                    List<string> history = form.Test_HistoryEntries;
                    if (history.Count > 0) w.WriteString("current", history[history.Count - 1]);
                    else w.WriteNull("current");
                    WriteStringArray(w, "entries", history);
                    WriteStringArray(w, "forward", form.Test_ForwardEntries);
                    w.WriteEndObject();

                    w.WriteStartObject("apply");
                    w.WriteString("mode", "dry-run");
                    w.WriteStartObject("behavior");
                    w.WriteString("mode", apply.Mode);
                    w.WriteNumber("delayMs", apply.DelayMs);
                    w.WriteEndObject();
                    w.WriteNumber("attempts", apply.Attempts);
                    if (apply.Last != null)
                    {
                        w.WriteStartObject("last");
                        if (!string.IsNullOrEmpty(apply.Last.MonitorId))
                            w.WriteString("monitor", apply.Last.MonitorId);
                        w.WriteString("path", apply.Last.Path);
                        w.WriteString("style", apply.Last.Style);
                        w.WriteBoolean("ok", apply.Last.Ok);
                        w.WriteString("at", apply.Last.At);
                        w.WriteEndObject();
                    }
                    else
                    {
                        w.WriteNull("last");
                    }
                    w.WriteStartArray("calls");
                    if (apply.Calls != null)
                    {
                        foreach (TestDryRun.LastApply c in apply.Calls)
                        {
                            w.WriteStartObject();
                            if (!string.IsNullOrEmpty(c.MonitorId)) w.WriteString("monitor", c.MonitorId);
                            w.WriteString("path", c.Path);
                            w.WriteBoolean("ok", c.Ok);
                            w.WriteEndObject();
                        }
                    }
                    w.WriteEndArray();
                    w.WriteEndObject();

                    WriteCloud(w, form);
                    WriteScenes(w, form);

                    w.WriteEndObject();
                }
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        private static void WriteCloud(Utf8JsonWriter w, MainForm form)
        {
            CloudService cloud = form.Test_Cloud;
            w.WriteStartObject("cloud");
            if (cloud == null)
            {
                w.WriteEndObject();
                return;
            }
            w.WriteStartArray("sources");
            if (cloud.HasAnyCloudSources)
            {
                foreach (CloudSourceConfig cs in cloud.Sources())
                {
                    CloudRuntimeInfo info = cloud.InfoFor(cs.Id);
                    w.WriteStartObject();
                    w.WriteString("id", cs.Id);
                    w.WriteString("kind", cs.KindKey);
                    w.WriteString("query", cs.Query);
                    w.WriteString("categories", cs.Categories);
                    w.WriteString("tags", cs.Tags);
                    w.WriteBoolean("enabled", cs.Enabled);
                    w.WriteString("status", StatusKey(info.Status));
                    w.WriteNumber("freshCount", info.FreshCount);
                    w.WriteNumber("readyCount", info.ReadyCount);
                    w.WriteNumber("failureCount", info.FailureCount);
                    w.WriteString("lastError", info.LastError ?? "");
                    if (info.NextRetryUtc.HasValue)
                        w.WriteString("nextRetryAt", info.NextRetryUtc.Value.ToString("o",
                            System.Globalization.CultureInfo.InvariantCulture));
                    else
                        w.WriteNull("nextRetryAt");
                    w.WriteEndObject();
                }
            }
            w.WriteEndArray();

            CloudCacheStats st = cloud.Cache.Stats();
            w.WriteStartObject("cache");
            w.WriteNumber("usedBytes", st.UsedBytes);
            w.WriteNumber("reservedBytes", st.ReservedBytes);
            w.WriteNumber("maxBytes", st.MaxBytes);
            w.WriteNumber("freshCount", st.FreshCount);
            w.WriteNumber("consumedCount", st.ConsumedCount);
            w.WriteNumber("entryCount", st.EntryCount);
            w.WriteEndObject();

            w.WriteStartArray("entries");
            foreach (CloudCacheEntry e in cloud.Cache.Snapshot())
            {
                w.WriteStartObject();
                w.WriteString("sourceId", e.SourceId);
                w.WriteString("kind", e.SourceKind);
                w.WriteString("workId", e.WorkId);
                w.WriteString("title", e.Title);
                w.WriteString("author", e.Author);
                w.WriteString("licenseName", e.LicenseName);
                w.WriteString("licenseUrl", e.LicenseUrl);
                w.WriteString("pageUrl", e.PageUrl);
                w.WriteNumber("width", e.Width);
                w.WriteNumber("height", e.Height);
                w.WriteNumber("bytes", e.Bytes);
                w.WriteString("sha256", e.Sha256);
                w.WriteString("relPath", e.RelPath);
                w.WriteString("path", e.FullPath(cloud.Cache.Root));
                w.WriteString("state", e.State == CloudCacheState.Consumed ? "consumed" : "fresh");
                w.WriteBoolean("retired", e.Retired);
                w.WriteBoolean("pinned", e.IsPinned(CloudClock.UtcNow.Ticks));
                JsonNumber(w, "publishedTicks", e.PublishedTicks);
                JsonNumber(w, "downloadedTicks", e.DownloadedTicks);
                JsonNumber(w, "lastUsedTicks", e.LastUsedTicks);
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteStartArray("hidden");
            foreach (HiddenRecord r in cloud.Hidden.Snapshot())
            {
                w.WriteStartObject();
                w.WriteString("hash", r.Hash);
                w.WriteString("kind", r.Kind);
                w.WriteString("workId", r.WorkId);
                w.WriteString("displayName", r.DisplayName);
                w.WriteString("sourceName", r.SourceName);
                w.WriteString("localPath", r.LocalPath);
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteStartObject("ui");
            w.WriteString("subscribeText", form.Test_CloudSubscribeText);
            w.WriteString("lastOpenedUrl", TestHooks.LastOpenedCloudUrl ?? "");
            w.WriteBoolean("cacheCardVisible", form.Test_CloudCacheCardVisible);
            w.WriteString("cacheUsedText", form.Test_CloudCacheUsedText);
            w.WriteString("cacheReadyText", form.Test_CloudCacheReadyText);
            w.WriteBoolean("clearEnabled", form.Test_CloudClearEnabled);
            w.WriteNumber("cacheProgress", form.Test_CloudCacheProgress);
            w.WriteStartArray("rows");
            foreach (CloudRow row in form.Test_CloudUiRows)
            {
                w.WriteStartObject();
                w.WriteString("id", row.Id);
                w.WriteString("name", row.Name);
                w.WriteString("status", row.Status);
                w.WriteString("count", row.CountText);
                w.WriteBoolean("enabled", row.Enabled);
                w.WriteBoolean("warn", row.Warn);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            CloudSourceForm cf = form.Test_CloudForm;
            w.WriteBoolean("formOpen", cf != null);
            if (cf != null)
            {
                w.WriteStartObject("form");
                w.WriteString("submitText", cf.Test_SubmitText);
                w.WriteString("selectedTags", cf.Test_SelectedTags());
                w.WriteStartArray("tags");
                CloudChip[] chips = cf.Test_TagChips;
                if (chips != null)
                {
                    for (int i = 0; i < chips.Length; i++)
                    {
                        w.WriteStartObject();
                        w.WriteString("token", CloudSourceForm.TagTokens[i]);
                        w.WriteString("label", chips[i].Text);
                        w.WriteBoolean("selected", chips[i].Selected);
                        w.WriteEndObject();
                    }
                }
                w.WriteEndArray();
                w.WriteStartArray("sources");
                CloudPickRow[] rows = cf.Test_SourceRows;
                if (rows != null)
                {
                    for (int i = 0; i < rows.Length; i++)
                    {
                        CloudKind k = (CloudKind)i;
                        w.WriteStartObject();
                        w.WriteString("kind", k == CloudKind.Wallhaven ? "wallhaven" : "commons");
                        w.WriteString("label", rows[i].Text);
                        w.WriteBoolean("checked", rows[i].Checked);
                        w.WriteEndObject();
                    }
                }
                w.WriteEndArray();
                w.WriteStartObject("errors");
                w.WriteString("tags", cf.Test_Error("tags"));
                w.WriteString("sources", cf.Test_Error("sources"));
                w.WriteEndObject();
                w.WriteEndObject();
            }
            w.WriteEndObject();
            w.WriteEndObject();
        }

        private static void WriteScenes(Utf8JsonWriter w, MainForm form)
        {
            SceneDoc doc = form.Test_SceneDoc;
            w.WriteStartObject("scenes");
            if (doc == null)
            {
                w.WriteEndObject();
                return;
            }
            w.WriteString("activeSceneId", form.Test_ActiveSceneId ?? "");
            w.WriteString("lastSatisfied", form.Test_SceneLastSatisfied ?? "");
            w.WriteBoolean("manualHold", form.Test_SceneManualHold);
            w.WriteString("autoBase", form.Test_SceneAutoBase ?? "");
            w.WriteBoolean("timerEnabled", form.Test_SceneTimerEnabled);
            w.WriteStartObject("env");
            WriteOverride(w, "now", TestHooks.SceneNowOverride.HasValue
                ? TestHooks.SceneNowOverride.Value.ToString("yyyy-MM-ddTHH:mm:ss",
                    System.Globalization.CultureInfo.InvariantCulture)
                : null);
            WriteOverride(w, "exe", TestHooks.SceneExeOverride);
            WriteOverride(w, "power", TestHooks.ScenePowerOverride);
            w.WriteEndObject();

            SceneSnapshot live = form.Test_CaptureSnapshot();
            w.WriteStartArray("list");
            foreach (SceneDef s in doc.AllInOrder())
            {
                bool current = string.Equals(s.Id, form.Test_ActiveSceneId, StringComparison.OrdinalIgnoreCase);
                bool drift = current && !s.IsDefault && !s.Snapshot.SameAs(live);
                List<string> warnings = form.SceneWarnings(s);
                w.WriteStartObject();
                w.WriteString("id", s.Id);
                w.WriteString("name", form.SceneDisplayName(s));
                w.WriteBoolean("isDefault", s.IsDefault);
                w.WriteBoolean("current", current);
                w.WriteBoolean("drift", drift);
                w.WriteBoolean("warn", warnings.Count > 0);
                w.WriteBoolean("canDelete", !s.IsDefault);
                w.WriteBoolean("menuActivateEnabled", form.Test_SceneRowMenuActivateEnabled(s.Id));
                w.WriteString("menuActivateTooltip", form.Test_SceneRowMenuActivateTooltip(s.Id));
                w.WriteBoolean("menuDeleteEnabled", form.Test_SceneRowMenuDeleteEnabled(s.Id));
                w.WriteString("menuDeleteTooltip", form.Test_SceneRowMenuDeleteTooltip(s.Id));
                w.WriteString("triggerSummary", SceneRules.DescribeTriggers(s.Triggers));
                w.WriteStartArray("badges");
                if (s.IsDefault) w.WriteStringValue(Loc.T("scene.badge.default"));
                if (current) w.WriteStringValue(Loc.T("scene.badge.current"));
                if (drift) w.WriteStringValue(Loc.T("scene.badge.drift"));
                if (warnings.Count > 0) w.WriteStringValue(Loc.T("scene.badge.warn"));
                w.WriteEndArray();
                WriteStringArray(w, "warnings", warnings);
                w.WriteStartArray("details");
                foreach (SceneDetailLine l in form.Test_SceneDetails(s))
                {
                    w.WriteStartObject();
                    w.WriteString("label", l.Label ?? "");
                    w.WriteString("text", l.Text ?? "");
                    w.WriteBoolean("warn", l.Warn);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteStartObject("snapshot");
                WriteSnapshot(w, s.Snapshot);
                w.WriteEndObject();
                w.WriteStartObject("triggers");
                WriteTriggers(w, s.Triggers);
                w.WriteEndObject();
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteStartArray("tray");
            foreach (ToolStripMenuItem mi in form.Test_TraySceneItems)
            {
                w.WriteStartObject();
                w.WriteString("text", mi.Text ?? "");
                w.WriteBoolean("checked", mi.Checked);
                w.WriteString("toolTip", mi.ToolTipText ?? "");
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteNumber("traySeparatorIndex", form.Test_TraySceneSeparatorIndex);

            SceneForm sf = form.Test_SceneForm;
            if (sf == null)
            {
                w.WriteNull("form");
            }
            else
            {
                w.WriteStartObject("form");
                w.WriteBoolean("isDefault", sf.Test_IsDefault);
                w.WriteBoolean("isNew", sf.Test_IsNew);
                w.WriteString("name", sf.Test_DraftName);
                w.WriteString("combine", sf.Test_Combine);
                w.WriteBoolean("submitted", sf.Submitted);
                w.WriteString("resultName", sf.ResultName ?? "");
                w.WriteString("resultId", sf.ResultId ?? "");
                w.WriteString("errorText", sf.Test_ErrorText ?? "");
                w.WriteStartObject("snapshot");
                WriteSnapshot(w, sf.Test_Draft);
                w.WriteEndObject();
                w.WriteStartArray("conditions");
                foreach (SceneCondition c in sf.Test_Conditions)
                {
                    w.WriteStartObject();
                    WriteCondition(w, c);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteStartArray("bindOptions");
                foreach (MonitorInfo m in form.SceneMonitors)
                {
                    w.WriteStartObject();
                    w.WriteString("monitorId", m.Id ?? "");
                    WriteStringArray(w, "tokens", sf.Test_BindOptions(m.Id ?? ""));
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndObject();
        }

        private static void WriteOverride(Utf8JsonWriter w, string name, string value)
        {
            if (value == null) w.WriteNull(name);
            else w.WriteString(name, value);
        }

        internal static void WriteSnapshot(Utf8JsonWriter w, SceneSnapshot snap)
        {
            if (snap == null) return;
            w.WriteString("style", snap.Style.ToString());
            w.WriteNumber("intervalMinutes", snap.IntervalMinutes);
            w.WriteNumber("rotateOrder", snap.RotateOrder);
            w.WriteBoolean("aspectAware", snap.AspectAware);
            w.WriteBoolean("colorMode", snap.ColorMode);
            w.WriteBoolean("colorSlide", snap.ColorSlide);
            w.WriteBoolean("colorRhythm", snap.ColorRhythm);
            w.WriteBoolean("colorDim", snap.ColorDim);
            w.WriteNumber("displayMode", snap.DisplayMode);
            w.WriteNumber("displayUpdate", snap.DisplayUpdate);
            w.WriteStartArray("sources");
            if (snap.Sources != null)
            {
                foreach (SceneSourceState s in snap.Sources)
                {
                    if (s == null) continue;
                    w.WriteStartObject();
                    w.WriteString("key", s.Key ?? "");
                    w.WriteBoolean("on", s.On);
                    w.WriteEndObject();
                }
            }
            w.WriteEndArray();
            w.WriteStartArray("displaySources");
            if (snap.DisplaySources != null)
            {
                foreach (SceneMonitorBinding b in snap.DisplaySources)
                {
                    if (b == null) continue;
                    w.WriteStartObject();
                    w.WriteString("monitorId", b.MonitorId ?? "");
                    WriteStringArray(w, "sources", b.Sources);
                    w.WriteEndObject();
                }
            }
            w.WriteEndArray();
        }

        internal static void WriteTriggers(Utf8JsonWriter w, SceneTriggers t)
        {
            w.WriteString("combine", t != null ? (t.Combine ?? "all") : "all");
            w.WriteStartArray("conditions");
            if (t != null && t.Conditions != null)
            {
                foreach (SceneCondition c in t.Conditions)
                {
                    if (c == null) continue;
                    w.WriteStartObject();
                    WriteCondition(w, c);
                    w.WriteEndObject();
                }
            }
            w.WriteEndArray();
        }

        internal static void WriteCondition(Utf8JsonWriter w, SceneCondition c)
        {
            w.WriteString("type", c.Type ?? "");
            WriteStringArray(w, "days", c.Days);
            w.WriteString("start", c.Start ?? "");
            w.WriteString("end", c.End ?? "");
            w.WriteString("exe", c.Exe ?? "");
            w.WriteString("state", c.State ?? "");
        }

        private static void JsonNumber(Utf8JsonWriter w, string name, long value)
        {
            // Keep 64-bit timestamps as exact decimal strings when they exceed
            // JavaScript's safe integer range; existing fields use numbers.
            w.WriteNumber(name, value);
        }

        private static string StatusKey(CloudSourceStatus s)
        {
            switch (s)
            {
                case CloudSourceStatus.Disabled: return "disabled";
                case CloudSourceStatus.Fetching: return "fetching";
                case CloudSourceStatus.Ready: return "ready";
                case CloudSourceStatus.Retry: return "retry";
                case CloudSourceStatus.RateLimited: return "rate_limited";
                case CloudSourceStatus.InvalidKey: return "invalid_key";
                case CloudSourceStatus.Empty: return "empty";
                case CloudSourceStatus.CacheFull: return "cache_full";
            }
            return "retry";
        }

        private static void WriteStringArray(Utf8JsonWriter w, string name, IEnumerable<string> items)
        {
            w.WriteStartArray(name);
            if (items != null)
            {
                foreach (string s in items)
                {
                    if (s == null) w.WriteNullValue();
                    else w.WriteStringValue(s);
                }
            }
            w.WriteEndArray();
        }
    }
}
