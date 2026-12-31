using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace WallpaperChanger
{
    // Night dimming: a darkened, slightly warmer JPEG copy handed to Windows
    // while the night window is on. Everything the app records (history,
    // last_applied=, display_last=, previews) still points at the original;
    // only the file path passed to the wallpaper API is swapped.
    internal static class NightFilter
    {
        internal const int ParamVersion = 1;
        internal const int MaxFiles = 200;
        internal const long MaxBytes = 500L * 1024 * 1024;
        private const float DimR = 0.80f;
        private const float DimG = 0.74f;
        private const float DimB = 0.64f;
        private const float WarmShift = 0.02f;
        private const int JpegQuality = 90;

        internal static string Dir
        {
            get
            {
                string thumbs = TestHooks.ThumbCacheDir;
                if (!string.IsNullOrEmpty(thumbs))
                {
                    string parent = Path.GetDirectoryName(thumbs.TrimEnd('\\', '/'));
                    if (!string.IsNullOrEmpty(parent)) return Path.Combine(parent, "night");
                }
                return Path.Combine(
                    AppPaths.KnownFolder(Environment.SpecialFolder.LocalApplicationData),
                    "WallpaperChanger", "night");
            }
        }

        internal static bool ActiveNow()
        {
            if (!Config.ColorMode || !Config.ColorDim) return false;
            return ColorClock.IsNight(ColorClock.Now);
        }

        // The path handed to Windows for this wallpaper: the dimmed copy when
        // the filter applies, the original otherwise. Never throws.
        internal static string Prepare(string path, int targetLongSide)
        {
            if (string.IsNullOrEmpty(path)) return path;
            try
            {
                if (!ActiveNow()) return path;
                string derived = Ensure(path, targetLongSide);
                return string.IsNullOrEmpty(derived) ? path : derived;
            }
            catch
            {
                return path;
            }
        }

        private static void ScaleToCap(int w, int h, int cap, out int tw, out int th)
        {
            int longSide = Math.Max(w, h);
            if (cap < 64) cap = 64;
            if (longSide <= cap)
            {
                tw = w;
                th = h;
                return;
            }
            double k = (double)cap / longSide;
            tw = Math.Max(1, (int)Math.Round(w * k));
            th = Math.Max(1, (int)Math.Round(h * k));
        }

        private static string KeyFor(string path, long size, long ticks, int cap)
        {
            string seed = path.ToLowerInvariant() + "|" + size + "|" + ticks + "|"
                + ParamVersion + "|" + cap;
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(seed));
                StringBuilder sb = new StringBuilder(32);
                for (int i = 0; i < 16; i++) sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        private static string Ensure(string path, int targetLongSide)
        {
            FileInfo src;
            try { src = new FileInfo(path); } catch { return null; }
            if (!src.Exists) return null;
            int sw, sh;
            if (!ImageAspect.TryGetSize(path, out sw, out sh)) return null;
            if (!ThumbCache.SourceSizeAllowed(sw, sh)) return null;
            int tw, th;
            ScaleToCap(sw, sh, targetLongSide, out tw, out th);

            string outPath = Path.Combine(Dir, KeyFor(path, src.Length, src.LastWriteTimeUtc.Ticks, targetLongSide) + ".jpg");
            if (File.Exists(outPath))
            {
                try { File.SetLastWriteTimeUtc(outPath, DateTime.UtcNow); } catch { }
                return outPath;
            }

            Image decoded = null;
            try
            {
                try { decoded = System.Windows.Media.Imaging.WicNative.DecodeScaledBitmap(path, Math.Max(8, tw), Math.Max(8, th)); }
                catch { decoded = null; }
                if (decoded == null)
                {
                    try { decoded = new Bitmap(path); } catch { decoded = null; }
                }
                if (decoded == null) return null;
                if (decoded.Width < 2 || decoded.Height < 2) return null;

                Directory.CreateDirectory(Dir);
                string temp = outPath + ".tmp";
                using (Bitmap dst = new Bitmap(tw, th, PixelFormat.Format24bppRgb))
                {
                    using (Graphics g = Graphics.FromImage(dst))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        using (ImageAttributes ia = new ImageAttributes())
                        {
                            ia.SetColorMatrix(DimMatrix());
                            g.DrawImage(decoded, new RectangleF(0, 0, tw, th),
                                new RectangleF(0, 0, decoded.Width, decoded.Height),
                                GraphicsUnit.Pixel, ia);
                        }
                    }
                    dst.Save(temp, ImageFormat.Jpeg, JpegQuality);
                }
                try { File.Move(temp, outPath); }
                catch
                {
                    try { File.Copy(temp, outPath, true); } catch { }
                    try { File.Delete(temp); } catch { }
                }
                if (!File.Exists(outPath)) return null;
                Evict();
                return outPath;
            }
            finally
            {
                if (decoded != null) decoded.Dispose();
            }
        }

        // 5x5 GDI+ colour matrix: dim each channel, lift red a touch so the
        // dark copy reads warmer than the original.
        private static float[] DimMatrix()
        {
            float[] m = new float[25];
            m[0] = DimR;
            m[6] = DimG;
            m[12] = DimB;
            m[18] = 1f;
            m[20] = WarmShift;
            m[24] = 1f;
            return m;
        }

        // Oldest written files go first (a hit bumps the write time, so this
        // behaves as LRU keyed on last use).
        internal static void Evict()
        {
            try
            {
                DirectoryInfo di = new DirectoryInfo(Dir);
                if (!di.Exists) return;
                FileInfo[] files = di.GetFiles("*.jpg");
                long total = 0;
                foreach (FileInfo f in files) total += f.Length;
                if (files.Length <= MaxFiles && total <= MaxBytes) return;
                Array.Sort(files, delegate (FileInfo a, FileInfo b)
                {
                    return a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc);
                });
                int count = files.Length;
                for (int i = 0; i < files.Length && (count > MaxFiles || total > MaxBytes); i++)
                {
                    long len = files[i].Length;
                    try
                    {
                        files[i].Delete();
                        total -= len;
                        count--;
                    }
                    catch { }
                }
            }
            catch { }
        }
    }
}
