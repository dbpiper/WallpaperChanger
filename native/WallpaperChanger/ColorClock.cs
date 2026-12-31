using System;

namespace WallpaperChanger
{
    // The one clock the colour-rhythm features read. Test mode pins it with a
    // fixed local time so day/evening/night behaviour never depends on when the
    // test suite happens to run.
    internal static class ColorClock
    {
        internal static DateTime? FixedNow;

        internal static DateTime Now
        {
            get { return FixedNow.HasValue ? FixedNow.Value : DateTime.Now; }
        }

        // Day 07:00-17:00, evening 17:00-21:00, night 21:00-07:00.
        internal static bool IsNight(DateTime t)
        {
            return t.Hour >= 21 || t.Hour < 7;
        }

        internal static bool IsEvening(DateTime t)
        {
            return t.Hour >= 17 && t.Hour < 21;
        }
    }
}
