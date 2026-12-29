using System;
using System.Globalization;
using System.IO;
using System.Threading;

namespace WallpaperChanger
{
    // Test-only replacement for WallpaperEngine.Apply. Never calls SPI, COM or
    // the registry: it records attempts and simulates success/failure/delay.
    internal sealed class TestDryRun
    {
        internal sealed class LastApply
        {
            public string MonitorId;
            public string Path;
            public string Style;
            public bool Ok;
            public string At;
        }

        private readonly object gate = new object();
        private string mode = "success";
        private int delayMs;
        private string failTarget = "";
        private int attempts;
        private LastApply last;
        private readonly System.Collections.Generic.List<LastApply> calls =
            new System.Collections.Generic.List<LastApply>();

        public void SetBehavior(string newMode, int newDelayMs)
        {
            SetBehavior(newMode, newDelayMs, "");
        }

        public void SetBehavior(string newMode, int newDelayMs, string target)
        {
            lock (gate)
            {
                mode = newMode;
                delayMs = newDelayMs;
                failTarget = target ?? "";
            }
        }

        public bool Apply(string imagePath, WallpaperStyle style)
        {
            return ApplyInternal("", imagePath, style, true);
        }

        public bool ApplyMonitor(string monitorId, string imagePath, WallpaperStyle style)
        {
            return ApplyInternal(monitorId ?? "", imagePath, style, false);
        }

        private bool ApplyInternal(string monitorId, string imagePath, WallpaperStyle style,
            bool sharedCall)
        {
            string m, fail;
            int d;
            lock (gate)
            {
                m = mode;
                d = delayMs;
                fail = failTarget;
            }
            if (d > 0)
            {
                try { Thread.Sleep(d); } catch { }
            }
            bool failed = m == "fail"
                && (sharedCall || string.IsNullOrEmpty(fail) || monitorId == fail);
            bool ok = !failed && !string.IsNullOrEmpty(imagePath) && File.Exists(imagePath);
            lock (gate)
            {
                attempts++;
                last = new LastApply
                {
                    MonitorId = monitorId,
                    Path = imagePath ?? "",
                    Style = style.ToString(),
                    Ok = ok,
                    At = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture)
                };
                calls.Add(new LastApply
                {
                    MonitorId = last.MonitorId,
                    Path = last.Path,
                    Style = last.Style,
                    Ok = last.Ok,
                    At = last.At
                });
                if (calls.Count > 64) calls.RemoveAt(0);
            }
            return ok;
        }

        internal sealed class SnapshotData
        {
            public string Mode;
            public int DelayMs;
            public int Attempts;
            public LastApply Last;
            public System.Collections.Generic.List<LastApply> Calls;
        }

        public SnapshotData Snapshot()
        {
            lock (gate)
            {
                LastApply copy = null;
                if (last != null)
                {
                    copy = new LastApply
                    {
                        MonitorId = last.MonitorId,
                        Path = last.Path,
                        Style = last.Style,
                        Ok = last.Ok,
                        At = last.At
                    };
                }
                System.Collections.Generic.List<LastApply> callCopy =
                    new System.Collections.Generic.List<LastApply>();
                foreach (LastApply c in calls)
                {
                    callCopy.Add(new LastApply
                    {
                        MonitorId = c.MonitorId,
                        Path = c.Path,
                        Style = c.Style,
                        Ok = c.Ok,
                        At = c.At
                    });
                }
                return new SnapshotData
                {
                    Mode = mode,
                    DelayMs = delayMs,
                    Attempts = attempts,
                    Last = copy,
                    Calls = callCopy
                };
            }
        }

        public int Attempts
        {
            get { lock (gate) return attempts; }
        }
    }
}
