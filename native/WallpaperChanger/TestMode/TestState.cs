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

                    w.WriteEndObject();
                }
                return Encoding.UTF8.GetString(ms.ToArray());
            }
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
