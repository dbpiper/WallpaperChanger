using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WallpaperChanger
{
    // Easing curves and the shared clock. The motion language follows the
    // Print Room: state changes settle quickly with natural deceleration, no
    // bounce and no elastic overshoot. The one authored moment is the "print
    // change" (preview + filmstrip sweep), everything else is quiet feedback.
    internal enum MotionEase
    {
        Linear,
        OutCubic,
        OutQuart,
        OutExpo,
        OutQuint,
        InOutCubic
    }

    // Implemented by controls that own one or more MotionValue channels. The
    // engine only holds hosts while they are actually animating, so an idle
    // window runs no animation timer at all.
    internal interface IMotionHost
    {
        bool StepMotion(double now);
    }

    internal static class Motion
    {
        private const uint SPI_GETCLIENTAREAANIMATION = 0x1042;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SystemParametersInfo(uint action, uint param,
            out int value, uint winIni);

        private static readonly Stopwatch clock = Stopwatch.StartNew();
        private static readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        private static readonly List<IMotionHost> active = new List<IMotionHost>();
        private static bool reduced;

        static Motion()
        {
            timer.Interval = 16;
            timer.Tick += delegate { Tick(); };
            RefreshPreference();
        }

        public static double Now { get { return clock.Elapsed.TotalSeconds; } }

        // True when Windows' "Show animations in Windows" setting is off (or
        // when WC_REDUCED_MOTION=1 forces the reduced path for verification).
        // In that mode every transition snaps to its end state: state, colour
        // and text feedback stay fully legible, spatial movement disappears.
        public static bool Reduced { get { return reduced; } }

        public static void RefreshPreference()
        {
            bool r = false;
            try
            {
                string env = Environment.GetEnvironmentVariable("WC_REDUCED_MOTION");
                if (env == "1") r = true;
                else if (env == "0") r = false;
                else
                {
                    int on = 1;
                    if (SystemParametersInfo(SPI_GETCLIENTAREAANIMATION, 0, out on, 0))
                        r = on == 0;
                }
            }
            catch
            {
            }
            reduced = r;
        }

        // Controls on a hidden page (or a form that has not been shown yet)
        // must not run entrance choreography: the first visible frame is
        // already the settled state.
        public static bool CanAnimate(Control c)
        {
            return !reduced && c != null && c.IsHandleCreated && c.Visible;
        }

        public static void Pump(IMotionHost host)
        {
            if (host == null || reduced) return;
            if (!active.Contains(host)) active.Add(host);
            if (!timer.Enabled) timer.Start();
        }

        public static void Forget(IMotionHost host)
        {
            if (host == null) return;
            active.Remove(host);
            if (active.Count == 0) timer.Stop();
        }

        private static void Tick()
        {
            double now = clock.Elapsed.TotalSeconds;
            bool any = false;
            for (int i = active.Count - 1; i >= 0; i--)
            {
                IMotionHost host = active[i];
                Control c = host as Control;
                if (c != null && (c.IsDisposed || c.Disposing))
                {
                    active.RemoveAt(i);
                    continue;
                }
                bool more;
                try { more = host.StepMotion(now); }
                catch { more = false; }
                if (!more) active.RemoveAt(i);
                else any = true;
            }
            if (!any) timer.Stop();
        }

        public static float Ease(MotionEase e, float t)
        {
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;
            switch (e)
            {
                case MotionEase.Linear:
                    return t;
                case MotionEase.OutQuart:
                {
                    float u = 1f - t;
                    return 1f - u * u * u * u;
                }
                case MotionEase.OutExpo:
                    return 1f - (float)Math.Pow(2.0, -10.0 * t);
                case MotionEase.OutQuint:
                {
                    float u = 1f - t;
                    float u2 = u * u;
                    return 1f - u2 * u2 * u;
                }
                case MotionEase.InOutCubic:
                    return t < 0.5f
                        ? 4f * t * t * t
                        : 1f - (float)Math.Pow(-2.0 * t + 2.0, 3.0) / 2f;
                default:
                {
                    float u = 1f - t;
                    return 1f - u * u * u;
                }
            }
        }
    }

    // One animated scalar. Changing its target retargets from the current
    // painted value, so a control interrupted mid-transition never jumps.
    internal sealed class MotionValue
    {
        private float value;
        private float target;
        private float from;
        private float duration;
        private double start;
        private MotionEase ease = MotionEase.OutCubic;
        private bool active;

        public MotionValue() { }
        public MotionValue(float initial) { value = target = initial; }

        public float Value { get { return value; } }
        public float Target { get { return target; } }
        public bool Active { get { return active; } }

        public void Snap(float v)
        {
            value = target = v;
            active = false;
        }

        // Returns true when the target changed (a caller may then Pump). With
        // reduced motion, or a zero duration, the value lands immediately.
        public bool To(float target, float ms, MotionEase ease = MotionEase.OutCubic, float delayMs = 0f)
        {
            if (active && Math.Abs(target - this.target) < 0.0001f) return false;
            if (!active && Math.Abs(target - value) < 0.0001f) return false;
            if (ms <= 0f || Motion.Reduced)
            {
                Snap(target);
                return true;
            }
            from = value;
            this.target = target;
            start = Motion.Now + Math.Max(0f, delayMs) / 1000.0;
            duration = Math.Max(0.001f, ms / 1000f);
            this.ease = ease;
            active = true;
            return true;
        }

        // Advances one tick. Returns true while the channel is animating
        // (including the final frame, so the host repaints the settled value).
        public bool Step(double now)
        {
            if (!active) return false;
            if (now < start) return true;
            float t = (float)((now - start) / duration);
            if (t >= 1f)
            {
                value = target;
                active = false;
                return true;
            }
            value = from + (target - from) * Motion.Ease(ease, t);
            return true;
        }
    }
}
