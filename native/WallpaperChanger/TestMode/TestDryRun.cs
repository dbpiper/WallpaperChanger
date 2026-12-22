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
            public string Path;
            public string Style;
            public bool Ok;
            public string At;
        }

        private readonly object gate = new object();
        private string mode = "success";
        private int delayMs;
        private int attempts;
        private LastApply last;

        public void SetBehavior(string newMode, int newDelayMs)
        {
            lock (gate)
            {
                mode = newMode;
                delayMs = newDelayMs;
            }
        }

        public bool Apply(string imagePath, WallpaperStyle style)
        {
            string m;
            int d;
            lock (gate)
            {
                m = mode;
                d = delayMs;
            }
            if (d > 0)
            {
                try { Thread.Sleep(d); } catch { }
            }
            bool ok = m != "fail" && !string.IsNullOrEmpty(imagePath) && File.Exists(imagePath);
            lock (gate)
            {
                attempts++;
                last = new LastApply
                {
                    Path = imagePath ?? "",
                    Style = style.ToString(),
                    Ok = ok,
                    At = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture)
                };
            }
            return ok;
        }

        internal sealed class SnapshotData
        {
            public string Mode;
            public int DelayMs;
            public int Attempts;
            public LastApply Last;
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
                        Path = last.Path,
                        Style = last.Style,
                        Ok = last.Ok,
                        At = last.At
                    };
                }
                return new SnapshotData
                {
                    Mode = mode,
                    DelayMs = delayMs,
                    Attempts = attempts,
                    Last = copy
                };
            }
        }

        public int Attempts
        {
            get { lock (gate) return attempts; }
        }
    }
}
