using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace WallpaperChanger
{
    internal struct ImageFeature
    {
        public int W;
        public int H;
        public double Bright;
        public double Warm;
        public double Sat;
    }

    // Per-image feature cache: pixel size from the header plus the colour
    // numbers measured off the already-decoded thumbnail. One JSON file next to
    // the thumbs directory, keyed by the lower-case full path, invalidated by
    // file size or mtime. Version is stored in the file: bumping it discards
    // everything a previous algorithm wrote.
    internal static class ImageFeatures
    {
        internal const int Version = 1;

        private sealed class Entry
        {
            public long Size;
            public long Ticks;
            public ImageFeature Feature;
        }

        private static readonly object Sync = new object();
        private static readonly Dictionary<string, Entry> Items =
            new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        private static bool loaded;
        private static bool dirty;
        private static bool closed;
        private static Timer flushTimer;

        private static string FilePath
        {
            get
            {
                string dir = ThumbCache.Dir;
                string parent = Path.GetDirectoryName(dir.TrimEnd('\\', '/'));
                if (string.IsNullOrEmpty(parent)) parent = dir;
                return Path.Combine(parent, "features.json");
            }
        }

        internal static string Encode(ImageFeature f)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0} {1} {2:R} {3:R} {4:R}",
                f.W, f.H, f.Bright, f.Warm, f.Sat);
        }

        internal static bool TryDecode(string text, out ImageFeature f)
        {
            f = new ImageFeature();
            if (string.IsNullOrEmpty(text)) return false;
            string[] parts = text.Trim().Split(' ');
            if (parts.Length != 5) return false;
            int w, h;
            double b, u, a;
            if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out w)) return false;
            if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out h)) return false;
            if (!double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out b)) return false;
            if (!double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out u)) return false;
            if (!double.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out a)) return false;
            f.W = w;
            f.H = h;
            f.Bright = b;
            f.Warm = u;
            f.Sat = a;
            return true;
        }

        // Average brightness (0-100, Rec.709 luma), warm/cool (R-B, -100..100)
        // and saturation (0-100) over the decoded bitmap.
        internal static ImageFeature Measure(Bitmap bmp)
        {
            ImageFeature f = new ImageFeature();
            if (bmp == null) return f;
            int w = bmp.Width, h = bmp.Height;
            f.W = w;
            f.H = h;
            if (w <= 0 || h <= 0) return f;
            double sumL = 0, sumR = 0, sumB = 0, sumS = 0;
            long n = 0;
            BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h),
                ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = data.Stride;
                int absStride = Math.Abs(stride);
                byte[] row = new byte[absStride];
                for (int y = 0; y < h; y++)
                {
                    IntPtr src = stride > 0
                        ? IntPtr.Add(data.Scan0, y * stride)
                        : IntPtr.Add(data.Scan0, (h - 1 - y) * absStride);
                    Marshal.Copy(src, row, 0, absStride);
                    for (int x = 0; x < w; x++)
                    {
                        int o = x * 4;
                        int b = row[o], g = row[o + 1], r = row[o + 2];
                        sumL += 0.2126 * r + 0.7152 * g + 0.0722 * b;
                        sumR += r;
                        sumB += b;
                        int mx = Math.Max(r, Math.Max(g, b));
                        int mn = Math.Min(r, Math.Min(g, b));
                        if (mx > 0) sumS += (mx - mn) * 100.0 / mx;
                        n++;
                    }
                }
            }
            finally
            {
                bmp.UnlockBits(data);
            }
            if (n == 0) return f;
            f.Bright = sumL / n / 255.0 * 100.0;
            f.Warm = (sumR - sumB) / n / 255.0 * 100.0;
            f.Sat = sumS / n;
            return f;
        }

        private static void EnsureLoaded()
        {
            if (loaded) return;
            loaded = true;
            try
            {
                string path = FilePath;
                if (!File.Exists(path)) return;
                using (FileStream fs = File.OpenRead(path))
                using (JsonDocument doc = JsonDocument.Parse(fs))
                {
                    JsonElement root = doc.RootElement;
                    JsonElement ver;
                    if (!root.TryGetProperty("version", out ver) || ver.ValueKind != JsonValueKind.Number
                        || ver.GetInt32() != Version) return;
                    JsonElement items;
                    if (!root.TryGetProperty("items", out items) || items.ValueKind != JsonValueKind.Object) return;
                    foreach (JsonProperty prop in items.EnumerateObject())
                    {
                        if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                        Entry e = new Entry();
                        if (!TryNumber(prop.Value, "s", out e.Size)) continue;
                        if (!TryNumber(prop.Value, "t", out e.Ticks)) continue;
                        ImageFeature f = new ImageFeature();
                        double w, h, b, u, a;
                        if (!TryDouble(prop.Value, "w", out w)) continue;
                        if (!TryDouble(prop.Value, "h", out h)) continue;
                        if (!TryDouble(prop.Value, "bright", out b)) continue;
                        if (!TryDouble(prop.Value, "warm", out u)) continue;
                        if (!TryDouble(prop.Value, "sat", out a)) continue;
                        f.W = (int)w;
                        f.H = (int)h;
                        f.Bright = b;
                        f.Warm = u;
                        f.Sat = a;
                        e.Feature = f;
                        Items[prop.Name] = e;
                    }
                }
            }
            catch
            {
                Items.Clear();
            }
        }

        private static bool TryNumber(JsonElement obj, string name, out long value)
        {
            value = 0;
            JsonElement el;
            if (!obj.TryGetProperty(name, out el) || el.ValueKind != JsonValueKind.Number) return false;
            return el.TryGetInt64(out value);
        }

        private static bool TryDouble(JsonElement obj, string name, out double value)
        {
            value = 0;
            JsonElement el;
            if (!obj.TryGetProperty(name, out el) || el.ValueKind != JsonValueKind.Number) return false;
            return el.TryGetDouble(out value);
        }

        private static bool Stat(string path, out string key, out long size, out long ticks)
        {
            key = "";
            size = 0;
            ticks = 0;
            if (string.IsNullOrEmpty(path)) return false;
            try
            {
                key = Path.GetFullPath(path);
                FileInfo fi = new FileInfo(key);
                if (!fi.Exists) return false;
                size = fi.Length;
                ticks = fi.LastWriteTimeUtc.Ticks;
                return true;
            }
            catch
            {
                return false;
            }
        }

        internal static bool TryGet(string path, out ImageFeature f)
        {
            f = new ImageFeature();
            string key;
            long size, ticks;
            if (!Stat(path, out key, out size, out ticks)) return false;
            lock (Sync)
            {
                EnsureLoaded();
                Entry e;
                if (!Items.TryGetValue(key, out e)) return false;
                if (e.Size != size || e.Ticks != ticks) return false;
                f = e.Feature;
                return true;
            }
        }

        internal static void Record(string path, ImageFeature f)
        {
            string key;
            long size, ticks;
            if (!Stat(path, out key, out size, out ticks)) return;
            lock (Sync)
            {
                EnsureLoaded();
                Entry e = new Entry();
                e.Size = size;
                e.Ticks = ticks;
                e.Feature = f;
                Items[key] = e;
                dirty = true;
                if (flushTimer == null)
                {
                    flushTimer = new Timer(delegate { Flush(); }, null, 4000, 4000);
                    try { AppDomain.CurrentDomain.ProcessExit += delegate { Flush(); }; }
                    catch { }
                }
            }
        }

        // Stops the batched writer for good. The test host calls this before it
        // removes its sandbox: the process-exit flush otherwise ran afterwards
        // and recreated features.json under a directory that had just been
        // deleted.
        internal static void Close()
        {
            lock (Sync)
            {
                closed = true;
                dirty = false;
                try
                {
                    if (flushTimer != null)
                    {
                        flushTimer.Dispose();
                        flushTimer = null;
                    }
                }
                catch { }
            }
        }

        internal static void Flush()
        {
            lock (Sync)
            {
                if (closed || !dirty) return;
                EnsureLoaded();
                dirty = false;
                string text;
                try
                {
                    using (MemoryStream ms = new MemoryStream())
                    {
                        using (Utf8JsonWriter w = new Utf8JsonWriter(ms))
                        {
                            w.WriteStartObject();
                            w.WriteNumber("version", Version);
                            w.WriteStartObject("items");
                            foreach (KeyValuePair<string, Entry> kv in Items)
                            {
                                Entry e = kv.Value;
                                w.WriteStartObject(kv.Key.ToLowerInvariant());
                                w.WriteNumber("s", e.Size);
                                w.WriteNumber("t", e.Ticks);
                                w.WriteNumber("w", e.Feature.W);
                                w.WriteNumber("h", e.Feature.H);
                                w.WriteNumber("bright", Math.Round(e.Feature.Bright, 3));
                                w.WriteNumber("warm", Math.Round(e.Feature.Warm, 3));
                                w.WriteNumber("sat", Math.Round(e.Feature.Sat, 3));
                                w.WriteEndObject();
                            }
                            w.WriteEndObject();
                            w.WriteEndObject();
                        }
                        text = Encoding.UTF8.GetString(ms.ToArray());
                    }
                }
                catch
                {
                    dirty = true;
                    return;
                }
                try
                {
                    string path = FilePath;
                    string dir = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    string temp = path + ".tmp";
                    File.WriteAllText(temp, text, new UTF8Encoding(false));
                    try { File.Move(temp, path); }
                    catch
                    {
                        try { File.Copy(temp, path, true); } catch { }
                        try { File.Delete(temp); } catch { }
                    }
                }
                catch
                {
                    dirty = true;
                }
            }
        }

        internal static int Count
        {
            get
            {
                lock (Sync)
                {
                    EnsureLoaded();
                    return Items.Count;
                }
            }
        }
    }
}
