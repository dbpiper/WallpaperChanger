using System;

namespace WallpaperChanger
{
    // Static test-only seams. Everything is empty in production; only TestHost
    // installs them for an explicit --test-mode run and clears them on exit.
    // Headless diagnostics may also arm one for the duration of a single check.
    internal static class TestHooks
    {
        public static volatile Func<string, WallpaperStyle, bool> ApplyOverride;
        public static volatile Func<string, string, WallpaperStyle, bool> MonitorApplyOverride;
        public static volatile System.Collections.Generic.List<MonitorInfo> MonitorOverride;
        public static volatile string ThumbCacheDir;
        // Called by the thread that has claimed a thumbnail key, before it
        // decodes; lets /cfgtest hold one generation in flight on purpose.
        public static volatile Action<string> ThumbGenerateGate;
        // Test mode only: makes the tile owner take this long before writing
        // it, so a test can tell a non-blocking UI from one that waits on it.
        public static volatile int ThumbGenerateDelayMs;
        // Cloud seams used only by --test-mode. Production leaves both null,
        // so adapters talk to the three official HTTPS endpoints.
        public static volatile System.Collections.Generic.IEnumerable<ICloudAdapter> CloudAdapterOverride;
        public static long? CloudMaxCacheBytesOverride;
        public static long? CloudReserveBytesOverride;
        public static System.TimeSpan? CloudRetryDelayOverride;
        public static System.DateTime? CloudNowOverride;
        // Last official-site / API-key URL the user asked to open. Test mode
        // records it instead of launching the real browser.
        public static volatile string LastOpenedCloudUrl;
        // Scene trigger environment seams. null = read the real source;
        // empty string for exe/power = "nothing / unknown".
        public static DateTime? SceneNowOverride;
        public static volatile string SceneExeOverride;
        public static volatile string ScenePowerOverride;
        // Test mode only: the next N writes fail, to exercise rollback paths.
        public static volatile int ConfigSaveFailures;
        public static volatile int SceneStoreSaveFailures;

        internal static void Reset()
        {
            ApplyOverride = null;
            MonitorApplyOverride = null;
            MonitorOverride = null;
            ThumbCacheDir = null;
            ThumbGenerateGate = null;
            ThumbGenerateDelayMs = 0;
            CloudAdapterOverride = null;
            CloudMaxCacheBytesOverride = null;
            CloudReserveBytesOverride = null;
            CloudRetryDelayOverride = null;
            CloudNowOverride = null;
            LastOpenedCloudUrl = null;
            SceneNowOverride = null;
            SceneExeOverride = null;
            ScenePowerOverride = null;
            ConfigSaveFailures = 0;
            SceneStoreSaveFailures = 0;
            TestCloudCatalog.Reset();
        }
    }
}
