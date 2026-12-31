using System;
using System.Collections.Generic;
using System.IO;

namespace WallpaperChanger
{
    // Header-only pixel size lookup for the aspect-aware picker. The result is
    // cached per path and invalidated by file size or mtime, so a scan does not
    // reopen every file on every switch. Version is part of the entry: bumping
    // it discards everything a previous algorithm cached.
    internal static class ImageAspect
    {
        private const int CacheVersion = 1;

        private sealed class Entry
        {
            public int Version;
            public long Size;
            public long Ticks;
            public int Width;
            public int Height;
        }

        private static readonly object Sync = new object();
        private static readonly Dictionary<string, Entry> Cache =
            new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

        internal static bool TryGetSize(string path, out int width, out int height)
        {
            width = 0;
            height = 0;
            if (string.IsNullOrEmpty(path)) return false;

            string key;
            long size, ticks;
            try
            {
                key = Path.GetFullPath(path);
                FileInfo fi = new FileInfo(key);
                if (!fi.Exists) return false;
                size = fi.Length;
                ticks = fi.LastWriteTimeUtc.Ticks;
            }
            catch
            {
                return false;
            }

            lock (Sync)
            {
                Entry e;
                if (Cache.TryGetValue(key, out e) && e.Version == CacheVersion
                    && e.Size == size && e.Ticks == ticks)
                {
                    width = e.Width;
                    height = e.Height;
                    return true;
                }
            }

            int w, h;
            if (!ThumbCache.TryGetSourceSize(key, out w, out h)) return false;

            lock (Sync)
            {
                Cache[key] = new Entry
                {
                    Version = CacheVersion,
                    Size = size,
                    Ticks = ticks,
                    Width = w,
                    Height = h
                };
            }
            width = w;
            height = h;
            return true;
        }
    }
}
