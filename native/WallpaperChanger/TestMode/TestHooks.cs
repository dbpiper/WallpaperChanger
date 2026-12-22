using System;

namespace WallpaperChanger
{
    // Static test-only seams. Everything is empty in production; only TestHost
    // installs them for an explicit --test-mode run and clears them on exit.
    internal static class TestHooks
    {
        public static volatile Func<string, WallpaperStyle, bool> ApplyOverride;
        public static volatile string ThumbCacheDir;

        internal static void Reset()
        {
            ApplyOverride = null;
            ThumbCacheDir = null;
        }
    }
}
