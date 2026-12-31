using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Media.Imaging;

namespace WallpaperChanger
{
    // Persistent on-disk thumbnail cache for the manual picker.
    //
    // The picker must NEVER decode full-resolution originals into memory for
    // every tile (a 4K JPEG needs ~32 MB; 196 of them exceed 6 GB). Instead,
    // this class generates small 16:9 thumbnails once and stores them as PNG
    // files under %LocalAppData%\WallpaperChanger\thumbs. The picker then
    // loads only those tiny PNGs, so opening, scrolling, resizing and
    // maximizing stay fast regardless of source image size.
    internal static class ThumbCache
    {
        private static readonly string CacheDir = !string.IsNullOrEmpty(TestHooks.ThumbCacheDir)
            ? TestHooks.ThumbCacheDir
            : Path.Combine(
                AppPaths.KnownFolder(Environment.SpecialFolder.LocalApplicationData),
                "WallpaperChanger", "thumbs");

        internal static string Dir { get { return CacheDir; } }

        private static readonly HashSet<string> Generating =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // The cache had no ceiling: every distinct (path, size, mtime) pair adds
        // a PNG and nothing ever removed one, so it grows for as long as the app
        // is used. Measured 5,509 files / 242 MB after 2.5 months, about 95 MB a
        // month - a few GB over a couple of years, for thumbnails of pictures the
        // user may no longer even have.
        private const long MaxCacheBytes = 400L * 1024 * 1024;
        private const string StampName = ".prune";

        // A thumbnail is a few hundred pixels wide, but both decode routes start
        // from the whole picture: GDI+ decoded at native size and then copied to
        // a second 32bpp bitmap. That made a crafted file - tens of KB that
        // declares 40000x40000, a "decompression bomb" - allocate gigabytes per
        // tile, and the picker queues every visible tile at once. Nothing in the
        // product needs a full-resolution copy, so cap the source: the size is
        // read from the header before any pixel is decoded, and anything above
        // the cap falls through to the WIC route, which downscales while it
        // decodes. 50 MP (~200 MB at 32bpp) covers any real wallpaper.
        internal const long MaxSourcePixels = 50L * 1000 * 1000;

        static ThumbCache()
        {
            try { Directory.CreateDirectory(CacheDir); } catch { }
            // Test mode only prepares its sandbox thumbs directory; pruning is
            // never run against a real cache.
            if (!Program.TestMode)
            {
                try { PruneIfDue(); } catch { }
            }
        }

        // Oldest-first eviction down to three quarters of the cap, so this does
        // not run again on the very next launch. Once a week is enough to keep
        // the directory bounded; the stamp file records the last run.
        private static void PruneIfDue()
        {
            string stamp = Path.Combine(CacheDir, StampName);
            try
            {
                if (File.Exists(stamp) &&
                    (DateTime.UtcNow - File.GetLastWriteTimeUtc(stamp)).TotalDays < 7) return;
            }
            catch { }

            try
            {
                DirectoryInfo di = new DirectoryInfo(CacheDir);
                FileInfo[] files = di.GetFiles("*.png");
                long total = 0;
                foreach (FileInfo f in files) total += f.Length;
                if (total > MaxCacheBytes)
                {
                    Array.Sort(files, delegate (FileInfo a, FileInfo b)
                    {
                        return a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc);
                    });
                    long target = (long)(MaxCacheBytes * 0.75);
                    foreach (FileInfo f in files)
                    {
                        if (total <= target) break;
                        try
                        {
                            long len = f.Length;
                            f.Delete();
                            total -= len;
                        }
                        catch { }
                    }
                }
            }
            catch { }

            try { File.WriteAllText(stamp, DateTime.UtcNow.ToString("o")); } catch { }
        }

        // Returns the cached thumbnail if it exists and has the expected size.
        // Existence probe for callers that only need to know whether a cached
        // tile is already on disk. ThumbCache.Get returns a freshly decoded
        // Bitmap that the caller owns; using it as a boolean leaked one
        // 264x148 bitmap per timeline entry on every history rebuild.
        public static bool Exists(string sourcePath, int w, int h)
        {
            try { return File.Exists(CachePath(sourcePath, w, h)); }
            catch { return false; }
        }

        public static Bitmap Get(string sourcePath, int w, int h)
        {
            string cp = CachePath(sourcePath, w, h);
            if (!File.Exists(cp)) return null;
            try
            {
                Bitmap bmp = new Bitmap(cp);
                if (bmp.Width == w && bmp.Height == h) return bmp;
                bmp.Dispose();
            }
            catch { }
            // The cache file is unreadable or the wrong size: drop it so the
            // next Generate() can rebuild instead of being skipped by the
            // File.Exists shortcut. Without this, one truncated PNG (killed
            // mid-write by an older build) poisoned that tile permanently.
            try { File.Delete(cp); } catch { }
            return null;
        }

        // Generates the thumbnail synchronously on the calling thread. The
        // caller is expected to run this on a background thread.
        //
        // "Synchronously" includes a tile another caller is already building:
        // the background filmstrip prewarm and the overview's foreground
        // preview ask for the same key at the same moment. Returning at once
        // in that case left the preview's Get() with no file yet, so it drew
        // "no wallpaper" and cached that miss for the rest of the rotation.
        // Only the owner decodes; everyone else waits for it to finish.
        public static void Generate(string sourcePath, int w, int h)
        {
            string cp = CachePath(sourcePath, w, h);
            lock (Generating)
            {
                if (Generating.Contains(cp))
                {
                    while (Generating.Contains(cp)) Monitor.Wait(Generating);
                    return;
                }
                if (File.Exists(cp)) return;
                Generating.Add(cp);
            }
            try
            {
                Action<string> gate = TestHooks.ThumbGenerateGate;
                if (gate != null) gate(cp);
                int hold = TestHooks.ThumbGenerateDelayMs;
                if (hold > 0) Thread.Sleep(hold);
                // Test mode generates in-process inside the sandbox cache; the
                // /thumb helper child process is production-only.
                if (Program.TestMode) GenerateCore(sourcePath, w, h, cp);
                else GenerateOutOfProcess(sourcePath, w, h);
            }
            finally
            {
                lock (Generating)
                {
                    Generating.Remove(cp);
                    Monitor.PulseAll(Generating);
                }
            }
        }

        // Thumbnails are decoded in a short-lived child process. WIC's codecs
        // are not free: a WebP thumbnail loads the Windows.Media / MFPlat /
        // AppXDeployment stack into the calling process for good (+4.5 MB WS
        // after a single WebP in the measured rotation), and one 33 MP JPEG
        // made WIC allocate ~190 MB transiently inside the tray process. The
        // child pays all of that and exits; the tray process only ever reads
        // the finished PNGs through GDI+.
        private static void GenerateOutOfProcess(string sourcePath, int w, int h)
        {
            try
            {
                ProcessStartInfo psi = SelfHost.Create("/thumb",
                    w.ToString(CultureInfo.InvariantCulture),
                    h.ToString(CultureInfo.InvariantCulture),
                    sourcePath);
                psi.RedirectStandardOutput = true;
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return;
                    if (!p.WaitForExit(30000))
                    {
                        try { p.Kill(); } catch { }
                        return;
                    }
                    string line = null;
                    try { line = p.StandardOutput.ReadToEnd(); } catch { }
                    AcceptFeatureLine(sourcePath, line);
                }
            }
            catch { }
        }

        private static void AcceptFeatureLine(string sourcePath, string output)
        {
            if (string.IsNullOrEmpty(output)) return;
            foreach (string raw in output.Split('\n'))
            {
                string line = raw.Trim();
                if (!line.StartsWith("WCFEATURE ", StringComparison.Ordinal)) continue;
                ImageFeature f;
                if (!ImageFeatures.TryDecode(line.Substring(10), out f)) continue;
                ImageFeatures.Record(sourcePath, f);
            }
        }

        // Entry point for "WallpaperChanger.exe /thumb <w> <h> <sourcePath>".
        // Dispatched from Program.Main before Config.Load / Loc.Init / the
        // mutex / visual styles, exactly like the /pickfolder helper.
        internal static int RunHelper(string[] args)
        {
            if (args == null || args.Length < 4) return 2;
            int w, h;
            if (!int.TryParse(args[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out w)
                || !int.TryParse(args[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out h))
                return 2;
            string source = args[3];
            string cp;
            try { cp = CachePath(source, w, h); }
            catch { return 2; }
            try
            {
                lock (Generating)
                {
                    if (Generating.Contains(cp) || File.Exists(cp)) return 0;
                    Generating.Add(cp);
                }
                try { GenerateCore(source, w, h, cp); }
                finally
                {
                    lock (Generating)
                    {
                        Generating.Remove(cp);
                        Monitor.PulseAll(Generating);
                    }
                }
                return File.Exists(cp) ? 0 : 1;
            }
            catch { return 1; }
        }

        private static void GenerateCore(string sourcePath, int w, int h, string cp)
        {
            Bitmap thumb = DecodeAndScale(sourcePath, w, h);
            if (thumb == null) return;
            try
            {
                PublishFeature(sourcePath, thumb);
                Directory.CreateDirectory(CacheDir);
                // Save to a side file and move it into place. Saving straight
                // to cp meant a process killed mid-write left a truncated
                // PNG that still *exists*, and File.Exists is what Get() and
                // this method treat as "done" - so that tile stayed blank
                // forever (Get fails to decode it, Generate refuses to
                // rebuild it) until the source file's mtime changed.
                string temp = cp + ".tmp";
                thumb.Save(temp, ImageFormat.Png);
                try
                {
                    File.Move(temp, cp);   // atomic on the same volume
                }
                catch
                {
                    try { File.Copy(temp, cp, true); } catch { }
                    try { File.Delete(temp); } catch { }
                }
            }
            catch { }
            finally { thumb.Dispose(); }
        }

        // Runs in the same pass as the thumbnail: the bitmap is already
        // decoded, so the colour numbers cost one pixel sweep, no extra decode.
        // In production this happens inside the /thumb child, which prints the
        // numbers on stdout for the tray process to record; test mode decodes
        // in-process and records directly.
        private static void PublishFeature(string sourcePath, Bitmap thumb)
        {
            try
            {
                ImageFeature f = ImageFeatures.Measure(thumb);
                int sw, sh;
                if (ImageAspect.TryGetSize(sourcePath, out sw, out sh))
                {
                    f.W = sw;
                    f.H = sh;
                }
                if (Program.TestMode) ImageFeatures.Record(sourcePath, f);
                else Console.WriteLine("WCFEATURE " + ImageFeatures.Encode(f));
            }
            catch { }
        }

        private static string CachePath(string sourcePath, int w, int h)
        {
            string key = Key(sourcePath, w, h);
            return Path.Combine(CacheDir, key + ".png");
        }

        private static string Key(string sourcePath, int w, int h)
        {
            long len = 0;
            long ticks = 0;
            try
            {
                FileInfo fi = new FileInfo(sourcePath);
                len = fi.Length;
                ticks = fi.LastWriteTimeUtc.Ticks;
            }
            catch { }
            string seed = sourcePath + "|" + len + "|" + ticks + "|" + w + "x" + h;
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(seed));
                StringBuilder sb = new StringBuilder(32);
                for (int i = 0; i < 16; i++) sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        private static Bitmap DecodeAndScale(string path, int w, int h)
        {
            if (w < 8 || h < 8) return null;
            // WIC first: DecodeWicScaled lets WIC downscale while decoding, so
            // a 4K wallpaper costs a few hundred KB instead of two full-size
            // 3840x2160 ARGB buffers (and the LOH churn that came with them).
            // Over 20 switches those transient buffers left the GC heap and
            // the working set well above the 50 MB budget even though every
            // Bitmap was disposed. GDI+ stays as the fallback for formats or
            // aspect ratios the scaled WIC route cannot crop correctly.
            try
            {
                Bitmap scaled = DecodeWicScaled(path, w * 2, h * 2);
                if (scaled != null)
                {
                    // WIC decodes at a reduced size that still covers the
                    // thumbnail box while preserving aspect, so CoverCrop can
                    // crop EVERY aspect ratio from this buffer. Restricting
                    // this route to ~16:9 made 4:3 / 2.33:1 pictures fall back
                    // to a full-resolution GDI+ decode (two 33-60 MB ARGB
                    // buffers per switch), which is what kept S5's working set
                    // above 50 MB after twenty switches.
                    // CoverCrop returns its own bitmap, so the decoded one is
                    // ours to dispose - only after the copy exists.
                    try { return CoverCrop(scaled, w, h); }
                    finally { scaled.Dispose(); }
                }
            }
            catch { }

            try
            {
                using (Image src = DecodeAny(path))
                {
                    if (src != null && src.Width >= 8 && src.Height >= 8)
                    {
                        return CoverCrop(src, w, h);
                    }
                }
            }
            catch { }
            return null;
        }

        private static Bitmap CoverCrop(Image src, int w, int h)
        {
            float scale = Math.Max((float)w / src.Width, (float)h / src.Height);
            float cropW = Math.Min(src.Width, w / scale);
            float cropH = Math.Min(src.Height, h / scale);
            float sx = (src.Width - cropW) / 2f;
            float sy = (src.Height - cropH) / 2f;
            Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.DrawImage(src, new RectangleF(0, 0, w, h),
                    new RectangleF(sx, sy, cropW, cropH), GraphicsUnit.Pixel);
            }
            return bmp;
        }

        // True when a source of this size may be decoded at full resolution.
        // Below 8x8 there is nothing worth a thumbnail (and CoverCrop divides by
        // it); above MaxSourcePixels the full-size decode is what has to be
        // avoided. Both callers of DecodeAny go through here first.
        internal static bool SourceSizeAllowed(int w, int h)
        {
            if (w < 8 || h < 8) return false;
            return (long)w * h <= MaxSourcePixels;
        }

        // Reads the frame size from the header, without decoding pixels: with
        // DelayCreation + None WIC parses the metadata only. Returns false when
        // no decoder knows the format - the caller must then not hand the file
        // to GDI+, because its size is unknown and GDI+ decodes at native size.
        internal static bool TryGetSourceSize(string path, out int w, out int h)
        {
            w = 0;
            h = 0;
            try
            {
                // Both wrappers own COM pointers. Without these usings the
                // decoder/frame pairs waited for the finalizer thread; under
                // steady wallpaper switching that left native WIC objects
                // alive for a long time (file handles + decoder state).
                using (BitmapDecoder dec = BitmapDecoder.Create(new Uri(path),
                    BitmapCreateOptions.DelayCreation, BitmapCacheOption.None))
                {
                    if (dec.Frames.Count == 0) return false;
                    using (BitmapFrame frame = dec.Frames[0])
                    {
                        w = frame.PixelWidth;
                        h = frame.PixelHeight;
                        return w > 0 && h > 0;
                    }
                }
            }
            catch { return false; }
        }

        private static Image DecodeAny(string path)
        {
            int pw, ph;
            if (!TryGetSourceSize(path, out pw, out ph)) return null;
            if (!SourceSizeAllowed(pw, ph)) return null;
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open,
                    FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (Image tmp = Image.FromStream(fs))
                {
                    // The header and the decoded frame could disagree (a
                    // truncated or hand-edited file); the decoded size is the
                    // one that was actually allocated, so check it too.
                    if (!SourceSizeAllowed(tmp.Width, tmp.Height)) return null;
                    return CopyToArgb(tmp);
                }
            }
            catch { return null; }
        }

        // 64-bit difference hash (9x8 luminance grid, horizontal neighbours).
        // Used to skip recolors / re-uploads of the same cloud artwork; 0 means
        // the image could not be decoded or has no luminance gradient.
        internal static ulong PerceptualHash(string path)
        {
            try
            {
                using (Bitmap small = DecodeWicScaled(path, 72, 64))
                {
                    if (small == null) return 0;
                    int w = small.Width, h = small.Height;
                    if (w < 9 || h < 8) return 0;
                    long[] lum = new long[72];
                    int[] cnt = new int[72];
                    BitmapData bd = small.LockBits(new Rectangle(0, 0, w, h),
                        ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                    try
                    {
                        int stride = Math.Abs(bd.Stride);
                        byte[] row = new byte[stride];
                        for (int y = 0; y < h; y++)
                        {
                            System.Runtime.InteropServices.Marshal.Copy(
                                new IntPtr(bd.Scan0.ToInt64() + (long)y * bd.Stride), row, 0, stride);
                            int gy = Math.Min(7, y * 8 / h);
                            for (int x = 0; x < w; x++)
                            {
                                int gx = Math.Min(8, x * 9 / w);
                                int i = (x * 4);
                                if (i + 2 >= stride) break;
                                long b = row[i], g = row[i + 1], r = row[i + 2];
                                int cell = gy * 9 + gx;
                                lum[cell] += (299 * r + 587 * g + 114 * b) / 1000;
                                cnt[cell]++;
                            }
                        }
                    }
                    finally { small.UnlockBits(bd); }
                    ulong hash = 0;
                    int bit = 0;
                    for (int gy = 0; gy < 8; gy++)
                    {
                        for (int gx = 0; gx < 8; gx++)
                        {
                            // Compare cell averages exactly (cross-multiply) so a
                            // flat colour never trips tiny rounding differences.
                            int a = gy * 9 + gx;
                            int bcell = a + 1;
                            if (cnt[a] > 0 && cnt[bcell] > 0
                                && lum[a] * cnt[bcell] > lum[bcell] * cnt[a])
                                hash |= 1UL << bit;
                            bit++;
                        }
                    }
                    return hash;
                }
            }
            catch { return 0; }
        }

        // ---- the WIC route, decoded at a reduced size ----------------------
        //
        // GDI+ cannot open every format in a wallpaper folder (WebP on older
        // builds, some very large PNGs), so those go through WIC. The catch was
        // that BitmapDecoder decoded them at FULL resolution and the copy then
        // scaled that down: a 14 MB 4K PNG took seconds, and the preview card
        // sat empty while its thumbnail was generated.
        //
        // BitmapImage with DecodePixelWidth lets WIC do the downscale while it
        // decodes, which is the whole point of the API.

        // True when the caller asked for a size that DecodeAnyAtScale can honour.
        // The scaled route needs the target's aspect to match the thumbnail's,
        // because a decode-time downscale cannot crop.
        private static Bitmap DecodeWicScaled(string path, int maxW, int maxH)
        {
            try
            {
                return System.Windows.Media.Imaging.WicNative.DecodeScaledBitmap(path,
                    Math.Max(8, maxW), Math.Max(8, maxH));
            }
            catch
            {
                return null;
            }
        }

        private static Bitmap CopyToArgb(Image img)
        {
            if (img == null) return null;
            // The allocation this method makes is the one a bomb aims at, so the
            // bound is enforced here and not only at the caller.
            if (!SourceSizeAllowed(img.Width, img.Height)) return null;
            Bitmap copy = new Bitmap(img.Width, img.Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(copy))
            {
                g.Clear(Color.Transparent);
                g.DrawImage(img, 0, 0, img.Width, img.Height);
            }
            return copy;
        }
    }
}
