using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WallpaperChanger
{
    // Shared GDI+ helpers for the self-painted controls.
    //
    // Every metric here is a *design* value at 96 DPI; S() scales it to the
    // control's current DPI so 125% / 150% monitors stay pixel-correct.
    internal static class Gfx
    {
        public static float Scale(Control c)
        {
            int dpi = (c == null || c.DeviceDpi <= 0) ? 96 : c.DeviceDpi;
            return dpi / 96f;
        }

        public static int S(Control c, float v)
        {
            return (int)Math.Round(v * Scale(c));
        }

        public static Rectangle SR(Control c, int x, int y, int w, int h)
        {
            return new Rectangle(S(c, x), S(c, y), S(c, w), S(c, h));
        }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            if (r.Width <= 0 || r.Height <= 0) return p;
            float d = Math.Min(rad * 2f, Math.Min(r.Width, r.Height));
            if (d <= 0.5f)
            {
                p.AddRectangle(r);
                return p;
            }
            p.AddArc(r.X, r.Y, d, d, 180f, 90f);
            p.AddArc(r.Right - d, r.Y, d, d, 270f, 90f);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0f, 90f);
            p.AddArc(r.X, r.Bottom - d, d, d, 90f, 90f);
            p.CloseFigure();
            return p;
        }

        public static void FillRound(Graphics g, RectangleF r, float rad, Color c)
        {
            if (c.A == 0) return;
            using (GraphicsPath p = Round(r, rad))
            using (SolidBrush b = new SolidBrush(c))
            {
                g.FillPath(b, p);
            }
        }

        // Inset by half the pen width so a 1px border lands on whole pixels
        // instead of straddling two and looking blurred.
        public static void StrokeRound(Graphics g, RectangleF r, float rad, Color c, float w)
        {
            if (w <= 0f || c.A == 0) return;
            RectangleF rr = new RectangleF(r.X + w / 2f, r.Y + w / 2f,
                Math.Max(0f, r.Width - w), Math.Max(0f, r.Height - w));
            using (GraphicsPath p = Round(rr, Math.Max(0f, rad - w / 2f)))
            using (Pen pen = new Pen(c, w))
            {
                pen.Alignment = PenAlignment.Center;
                g.DrawPath(pen, p);
            }
        }

        public static void Line(Graphics g, float x1, float y1, float x2, float y2, Color c, float w)
        {
            using (Pen p = new Pen(c, w))
            {
                g.DrawLine(p, x1, y1, x2, y2);
            }
        }

        // TextRenderer (GDI) rather than DrawString: it applies system font
        // linking, so Latin glyphs from Segoe UI Variable and CJK glyphs
        // from Microsoft YaHei render in one string.
        public static void Text(Graphics g, string s, Font f, Color c, Rectangle r,
            TextFormatFlags flags)
        {
            if (string.IsNullOrEmpty(s)) return;
            // EndEllipsis alone does not put a "…" on a run with no break
            // opportunity (long file names, paths): GDI's glyph run comes back
            // sliced mid-character instead, which reads as a rendering bug. Fit
            // measures and cuts with a real ellipsis, so every caller that asks
            // for ellipsis gets the behaviour it asked for.
            if ((flags & TextFormatFlags.EndEllipsis) != 0 &&
                (flags & TextFormatFlags.WordBreak) == 0)
            {
                bool truncated;
                string fitted = Fit(s, f, r.Width, out truncated);
                if (truncated)
                {
                    // Already cut to size: draw it plainly so the following clip
                    // never has anything to slice, and turn ellipsis off so GDI
                    // does not add a second "…" on top of the measured one.
                    flags &= ~TextFormatFlags.EndEllipsis;
                    s = fitted;
                }
            }
            TextRenderer.DrawText(g, s, f, r, c, flags);
        }

        public const TextFormatFlags LeftMid =
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.NoPrefix;

        public const TextFormatFlags LeftTop =
            TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPrefix |
            TextFormatFlags.WordBreak;

        public const TextFormatFlags CenterMid =
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;

        public const TextFormatFlags RightMid =
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.NoPrefix;

        public static TextFormatFlags Ellipsis(TextFormatFlags f)
        {
            return f | TextFormatFlags.EndEllipsis;
        }

        // Truncate to fit, with a real ellipsis. TextRenderer's EndEllipsis
        // clips GDI's glyph-run output: a run with no break opportunity - a
        // long file name, a path - comes back sliced mid-glyph with no "…",
        // which is exactly what the switch-history rows showed. Measuring and
        // cutting here makes every caller behave the same.
        public static string Fit(string s, Font f, int width, out bool truncated)
        {
            truncated = false;
            if (string.IsNullOrEmpty(s) || width <= 0) return s ?? "";
            if (TextRenderer.MeasureText(s, f).Width <= width) return s;
            truncated = true;
            const string dots = "…";
            int dotsW = TextRenderer.MeasureText(dots, f).Width;
            int lo = 0, hi = s.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (TextRenderer.MeasureText(s.Substring(0, mid), f).Width + dotsW <= width) lo = mid;
                else hi = mid - 1;
            }
            return lo <= 0 ? dots : s.Substring(0, lo) + dots;
        }

        // Honest focus ring: a rounded outline just outside the control. Only
        // asked for when the keyboard is what moved the focus - see InputMode.
        public static void FocusRing(Graphics g, RectangleF r, float rad, Control c)
        {
            using (Pen p = new Pen(Theme.FocusRing, 2f))
            {
                p.Alignment = PenAlignment.Center;
                using (GraphicsPath path = Round(new RectangleF(
                    r.X - 1.5f, r.Y - 1.5f, r.Width + 3f, r.Height + 3f), rad + 1.5f))
                {
                    g.DrawPath(p, path);
                }
            }
        }

        // ---- motion helpers -------------------------------------------------

        public static float Clamp01(float v)
        {
            return v < 0f ? 0f : (v > 1f ? 1f : v);
        }

        public static Color Mix(Color a, Color b, float t)
        {
            if (t <= 0f) return a;
            if (t >= 1f) return b;
            return Color.FromArgb(
                (int)Math.Round(a.A + (b.A - a.A) * t),
                (int)Math.Round(a.R + (b.R - a.R) * t),
                (int)Math.Round(a.G + (b.G - a.G) * t),
                (int)Math.Round(a.B + (b.B - a.B) * t));
        }

        // Keep the hue, scale the alpha: used to fade a token in/out without
        // losing its RGB (Color.Transparent would darken a midway mix).
        public static Color Fade(Color c, float alpha)
        {
            float k = alpha < 0f ? 0f : (alpha > 1f ? 1f : alpha);
            return Color.FromArgb((int)Math.Round(c.A * k), c.R, c.G, c.B);
        }

        public static RectangleF LerpRect(RectangleF a, RectangleF b, float t)
        {
            float k = Clamp01(t);
            return new RectangleF(
                a.X + (b.X - a.X) * k,
                a.Y + (b.Y - a.Y) * k,
                a.Width + (b.Width - a.Width) * k,
                a.Height + (b.Height - a.Height) * k);
        }

        // The print-change sweep: new content is revealed from the right for
        // a forward step (dir >= 0) and from the left for a backward step.
        public static RectangleF RevealRect(RectangleF bounds, float t, int dir)
        {
            float p = Clamp01(t);
            if (dir < 0) return new RectangleF(bounds.X, bounds.Y, bounds.Width * p, bounds.Height);
            return new RectangleF(bounds.Right - bounds.Width * p, bounds.Y, bounds.Width * p, bounds.Height);
        }

        public static float SweepEdge(RectangleF bounds, float t, int dir)
        {
            float p = Clamp01(t);
            return dir < 0 ? bounds.X + bounds.Width * p : bounds.Right - bounds.Width * p;
        }

        // Leading safelight edge of the print change: a thin accent line with
        // a small stepped halo, drawn inside the caller's clip. wave is 0..1
        // (sin(pi * progress)) so the line fades in as the sweep starts and
        // dissolves as the new print seats.
        public static void SweepLine(Graphics g, RectangleF bounds, float edgeX, float wave, float px)
        {
            if (wave <= 0.002f) return;
            Color c = Theme.AccentText;
            px = Math.Max(1f, px);
            for (int k = 3; k >= 1; k--)
            {
                float half = px * (1.2f + k * 2.1f);
                int alpha = (int)Math.Round(255 * (0.06f * wave) / k);
                if (alpha <= 0) continue;
                using (SolidBrush b = new SolidBrush(Color.FromArgb(alpha, c)))
                {
                    g.FillRectangle(b, edgeX - half, bounds.Y, half * 2f, bounds.Height);
                }
            }
            using (SolidBrush line = new SolidBrush(Fade(c, 0.92f * wave)))
            {
                g.FillRectangle(line, edgeX - px / 2f, bounds.Y, px, bounds.Height);
            }
        }
    }

    // The prototype styles :focus-visible, which is the keyboard-only case: a
    // ring around the button the mouse just clicked reads as a defect, and it
    // showed up on every clickable control in the window. WinForms has no such
    // notion, so the last input device is tracked at thread level and the
    // owner-drawn controls ask before painting their ring.
    internal static class InputMode
    {
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_LBUTTONDBLCLK = 0x0203;
        private const int WM_RBUTTONDOWN = 0x0204;
        private const int WM_MBUTTONDOWN = 0x0207;
        private const int WM_XBUTTONDOWN = 0x020B;

        private static bool keyboard;
        private static bool installed;

        // A freshly opened window shows no ring until a key is pressed, which
        // is also what the OS does for its own controls.
        public static bool Keyboard { get { return keyboard; } }

        public static void Note(int msg)
        {
            switch (msg)
            {
                case WM_KEYDOWN:
                case WM_SYSKEYDOWN:
                    keyboard = true;
                    break;
                case WM_LBUTTONDOWN:
                case WM_LBUTTONDBLCLK:
                case WM_RBUTTONDOWN:
                case WM_MBUTTONDOWN:
                case WM_XBUTTONDOWN:
                    keyboard = false;
                    break;
            }
        }

        public static void Install()
        {
            if (installed) return;
            installed = true;
            Application.AddMessageFilter(new Filter());
        }

        private sealed class Filter : IMessageFilter
        {
            public bool PreFilterMessage(ref Message m)
            {
                Note(m.Msg);
                return false;
            }
        }
    }

    internal enum IconKind
    {
        Grid, Folder, Rotate, Gear, Help, Plus, ArrowLeft, ArrowRight,
        Check, Close, Minimize, Maximize, Restore, Search, FolderOpen, Trash, Pause, Play,
        ChevronDown, Monitor, Cloud, Edit, External, Layers
    }

    // All icons are drawn as vector strokes so they stay crisp at any DPI
    // and pick up the theme colour. Box is the icon's square bounds.
    internal static class IconPainter
    {
        public static void Draw(Graphics g, IconKind kind, RectangleF box, Color c, float stroke,
            float rotation = 0f)
        {
            GraphicsState st = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = Math.Min(box.Width, box.Height);
            float ox = box.X + (box.Width - s) / 2f;
            float oy = box.Y + (box.Height - s) / 2f;
            float u = s / 24f;                 // design grid is 24x24
            if (rotation != 0f)
            {
                float cx = box.X + box.Width / 2f;
                float cy = box.Y + box.Height / 2f;
                g.TranslateTransform(cx, cy);
                g.RotateTransform(rotation);
                g.TranslateTransform(-cx, -cy);
            }
            using (Pen p = new Pen(c, stroke))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                p.LineJoin = LineJoin.Round;
                switch (kind)
                {
                    case IconKind.Grid:
                        DrawRect(g, p, ox + 3 * u, oy + 3 * u, 7.5f * u, 7.5f * u, 1.6f * u);
                        DrawRect(g, p, ox + 13.5f * u, oy + 3 * u, 7.5f * u, 7.5f * u, 1.6f * u);
                        DrawRect(g, p, ox + 3 * u, oy + 13.5f * u, 7.5f * u, 7.5f * u, 1.6f * u);
                        DrawRect(g, p, ox + 13.5f * u, oy + 13.5f * u, 7.5f * u, 7.5f * u, 1.6f * u);
                        break;
                    case IconKind.Monitor:
                        DrawRect(g, p, ox + 3 * u, oy + 4 * u, 18 * u, 12 * u, 1.6f * u);
                        g.DrawLine(p, ox + 9 * u, oy + 20 * u, ox + 15 * u, oy + 20 * u);
                        g.DrawLine(p, ox + 12 * u, oy + 16 * u, ox + 12 * u, oy + 20 * u);
                        break;
                    case IconKind.Folder:
                        g.DrawLines(p, new PointF[] {
                            new PointF(ox + 3 * u, oy + 19 * u),
                            new PointF(ox + 3 * u, oy + 6 * u),
                            new PointF(ox + 10 * u, oy + 6 * u),
                            new PointF(ox + 12 * u, oy + 9 * u),
                            new PointF(ox + 21 * u, oy + 9 * u),
                            new PointF(ox + 21 * u, oy + 19 * u),
                            new PointF(ox + 3 * u, oy + 19 * u) });
                        break;
                    case IconKind.FolderOpen:
                        g.DrawLines(p, new PointF[] {
                            new PointF(ox + 3 * u, oy + 19 * u),
                            new PointF(ox + 3 * u, oy + 6 * u),
                            new PointF(ox + 10 * u, oy + 6 * u),
                            new PointF(ox + 12 * u, oy + 9 * u),
                            new PointF(ox + 19 * u, oy + 9 * u),
                            new PointF(ox + 19 * u, oy + 12 * u) });
                        g.DrawLines(p, new PointF[] {
                            new PointF(ox + 6 * u, oy + 19 * u),
                            new PointF(ox + 21 * u, oy + 19 * u),
                            new PointF(ox + 23 * u, oy + 11 * u),
                            new PointF(ox + 9 * u, oy + 11 * u),
                            new PointF(ox + 6 * u, oy + 19 * u) });
                        break;
                    case IconKind.Rotate:
                        g.DrawArc(p, ox + 4 * u, oy + 4 * u, 16 * u, 16 * u, 70f, 250f);
                        g.DrawLines(p, new PointF[] {
                            new PointF(ox + 19.5f * u, oy + 3 * u),
                            new PointF(ox + 20.5f * u, oy + 8.5f * u),
                            new PointF(ox + 15 * u, oy + 8 * u) });
                        break;
                    case IconKind.Gear:
                        g.DrawEllipse(p, ox + 9 * u, oy + 9 * u, 6 * u, 6 * u);
                        for (int i = 0; i < 8; i++)
                        {
                            double a = i * Math.PI / 4.0;
                            float cx = ox + 12 * u, cy = oy + 12 * u;
                            float dx = (float)Math.Cos(a), dy = (float)Math.Sin(a);
                            g.DrawLine(p, cx + dx * 8f * u, cy + dy * 8f * u,
                                cx + dx * 10.6f * u, cy + dy * 10.6f * u);
                        }
                        g.DrawArc(p, ox + 4 * u, oy + 4 * u, 16 * u, 16 * u, 0f, 360f);
                        break;
                    case IconKind.Help:
                        g.DrawEllipse(p, ox + 3 * u, oy + 3 * u, 18 * u, 18 * u);
                        g.DrawArc(p, ox + 9 * u, oy + 6.5f * u, 6.5f * u, 6.5f * u, 180f, -230f);
                        g.DrawLine(p, ox + 12f * u, oy + 13f * u, ox + 12f * u, oy + 15.5f * u);
                        g.DrawLine(p, ox + 12f * u, oy + 18f * u, ox + 12f * u, 18.01f * u);
                        break;
                    case IconKind.Plus:
                        g.DrawLine(p, ox + 12 * u, oy + 5 * u, ox + 12 * u, oy + 19 * u);
                        g.DrawLine(p, ox + 5 * u, oy + 12 * u, ox + 19 * u, oy + 12 * u);
                        break;
                    case IconKind.ArrowLeft:
                        g.DrawLine(p, ox + 19 * u, oy + 12 * u, ox + 6 * u, oy + 12 * u);
                        g.DrawLines(p, new PointF[] {
                            new PointF(ox + 11.5f * u, oy + 6 * u),
                            new PointF(ox + 5.5f * u, oy + 12 * u),
                            new PointF(ox + 11.5f * u, oy + 18 * u) });
                        break;
                    case IconKind.ArrowRight:
                        g.DrawLine(p, ox + 5 * u, oy + 12 * u, ox + 18 * u, oy + 12 * u);
                        g.DrawLines(p, new PointF[] {
                            new PointF(ox + 12.5f * u, oy + 6 * u),
                            new PointF(ox + 18.5f * u, oy + 12 * u),
                            new PointF(ox + 12.5f * u, oy + 18 * u) });
                        break;
                    case IconKind.ChevronDown:
                        g.DrawLines(p, new PointF[] {
                            new PointF(ox + 7 * u, oy + 10 * u),
                            new PointF(ox + 12 * u, oy + 15 * u),
                            new PointF(ox + 17 * u, oy + 10 * u) });
                        break;
                    case IconKind.Check:
                        g.DrawLines(p, new PointF[] {
                            new PointF(ox + 5 * u, oy + 12.5f * u),
                            new PointF(ox + 10 * u, oy + 17.5f * u),
                            new PointF(ox + 19 * u, oy + 6.5f * u) });
                        break;
                    case IconKind.Close:
                        g.DrawLine(p, ox + 6 * u, oy + 6 * u, ox + 18 * u, oy + 18 * u);
                        g.DrawLine(p, ox + 18 * u, oy + 6 * u, ox + 6 * u, oy + 18 * u);
                        break;
                    case IconKind.Minimize:
                        g.DrawLine(p, ox + 6 * u, oy + 12 * u, ox + 18 * u, oy + 12 * u);
                        break;
                    case IconKind.Maximize:
                        DrawRect(g, p, ox + 6 * u, oy + 6 * u, 12 * u, 12 * u, 1.6f * u);
                        break;
                    case IconKind.Restore:
                        DrawRect(g, p, ox + 5 * u, oy + 8 * u, 11 * u, 11 * u, 1.6f * u);
                        g.DrawLines(p, new PointF[] {
                            new PointF(ox + 8 * u, oy + 8 * u),
                            new PointF(ox + 8 * u, oy + 5 * u),
                            new PointF(ox + 19 * u, oy + 5 * u),
                            new PointF(ox + 19 * u, oy + 16 * u),
                            new PointF(ox + 16 * u, oy + 16 * u) });
                        break;
                    case IconKind.Search:
                        g.DrawEllipse(p, ox + 4 * u, oy + 4 * u, 11 * u, 11 * u);
                        g.DrawLine(p, ox + 14.5f * u, oy + 14.5f * u, ox + 20 * u, oy + 20 * u);
                        break;
                    case IconKind.Trash:
                        g.DrawLine(p, ox + 4 * u, oy + 7 * u, ox + 20 * u, oy + 7 * u);
                        g.DrawLines(p, new PointF[] {
                            new PointF(ox + 6.5f * u, oy + 7 * u),
                            new PointF(ox + 7.5f * u, oy + 20 * u),
                            new PointF(ox + 16.5f * u, oy + 20 * u),
                            new PointF(ox + 17.5f * u, oy + 7 * u) });
                        g.DrawLine(p, ox + 10 * u, oy + 4 * u, ox + 14 * u, oy + 4 * u);
                        break;
                    case IconKind.Pause:
                        g.DrawLine(p, ox + 9.5f * u, oy + 6 * u, ox + 9.5f * u, oy + 18 * u);
                        g.DrawLine(p, ox + 14.5f * u, oy + 6 * u, ox + 14.5f * u, oy + 18 * u);
                        break;
                    case IconKind.Play:
                        using (SolidBrush b = new SolidBrush(c))
                        {
                            g.FillPolygon(b, new PointF[] {
                                new PointF(ox + 8 * u, oy + 5 * u),
                                new PointF(ox + 19 * u, oy + 12 * u),
                                new PointF(ox + 8 * u, oy + 19 * u) });
                        }
                        break;
                    case IconKind.Cloud:
                        using (GraphicsPath cloud = new GraphicsPath())
                        {
                            cloud.AddArc(ox + 2.5f * u, oy + 11 * u, 7 * u, 7 * u, 90f, 180f);
                            cloud.AddArc(ox + 4.5f * u, oy + 5.5f * u, 9.5f * u, 9.5f * u, 180f, 170f);
                            cloud.AddArc(ox + 13.5f * u, oy + 10.5f * u, 7.5f * u, 7.5f * u, 255f, 190f);
                            cloud.AddLine(ox + 17f * u, oy + 17.6f * u, ox + 6f * u, oy + 18f * u);
                            using (Pen cp = new Pen(c, stroke))
                            {
                                cp.StartCap = LineCap.Round;
                                cp.EndCap = LineCap.Round;
                                cp.LineJoin = LineJoin.Round;
                                g.DrawPath(cp, cloud);
                            }
                        }
                        break;
                    case IconKind.Edit:
                        g.DrawLines(p, new PointF[] {
                            new PointF(ox + 5 * u, oy + 19 * u),
                            new PointF(ox + 6 * u, oy + 14.5f * u),
                            new PointF(ox + 15.5f * u, oy + 5 * u),
                            new PointF(ox + 19 * u, oy + 8.5f * u),
                            new PointF(ox + 9.5f * u, oy + 18 * u),
                            new PointF(ox + 5 * u, oy + 19 * u) });
                        g.DrawLine(p, ox + 13.5f * u, oy + 7 * u, ox + 17 * u, oy + 10.5f * u);
                        break;
                    case IconKind.External:
                        g.DrawLines(p, new PointF[] {
                            new PointF(ox + 11 * u, oy + 5 * u),
                            new PointF(ox + 5 * u, oy + 5 * u),
                            new PointF(ox + 5 * u, oy + 19 * u),
                            new PointF(ox + 19 * u, oy + 19 * u),
                            new PointF(ox + 19 * u, oy + 13 * u) });
                        g.DrawLine(p, ox + 10.5f * u, oy + 13.5f * u, ox + 19 * u, oy + 5 * u);
                        g.DrawLines(p, new PointF[] {
                            new PointF(ox + 13.5f * u, oy + 5 * u),
                            new PointF(ox + 19 * u, oy + 5 * u),
                            new PointF(ox + 19 * u, oy + 10.5f * u) });
                        break;
                    case IconKind.Layers:
                        g.DrawLines(p, new PointF[] {
                            new PointF(ox + 12 * u, oy + 4 * u),
                            new PointF(ox + 20 * u, oy + 8 * u),
                            new PointF(ox + 12 * u, oy + 12 * u),
                            new PointF(ox + 4 * u, oy + 8 * u),
                            new PointF(ox + 12 * u, oy + 4 * u) });
                        g.DrawLines(p, new PointF[] {
                            new PointF(ox + 4 * u, oy + 12 * u),
                            new PointF(ox + 12 * u, oy + 16 * u),
                            new PointF(ox + 20 * u, oy + 12 * u) });
                        g.DrawLines(p, new PointF[] {
                            new PointF(ox + 4 * u, oy + 16 * u),
                            new PointF(ox + 12 * u, oy + 20 * u),
                            new PointF(ox + 20 * u, oy + 16 * u) });
                        break;
                }
            }
            g.Restore(st);
        }

        private static void DrawRect(Graphics g, Pen p, float x, float y, float w, float h, float r)
        {
            using (GraphicsPath path = Gfx.Round(new RectangleF(x, y, w, h), r))
            {
                g.DrawPath(p, path);
            }
        }
    }

    // ---- card surface ---------------------------------------------------

    internal class CardPanel : Panel, IThemed
    {
        private string title = "";
        private string note = "";
        private int pad = Theme.CardPad;

        public string Title
        {
            get { return title; }
            set
            {
                string next = value ?? "";
                if (next == title) return;
                title = next;
                Invalidate();
                HeaderTextChanged();
            }
        }

        public string Note
        {
            get { return note; }
            set
            {
                string next = value ?? "";
                if (next == note) return;
                note = next;
                Invalidate();
                HeaderTextChanged();
            }
        }

        public int Pad { get { return pad; } set { pad = value; Invalidate(); } }

        // Row differs from its defaults: paint the 3px accent bar on the left
        // of the row (Settings reset affordance).
        private bool rowModified;
        public bool RowModified
        {
            get { return rowModified; }
            set { if (rowModified == value) return; rowModified = value; Invalidate(); }
        }

        // Title and note wrap, so changing their text changes HeaderPx, which
        // moves Body - i.e. the coordinates every placed child is built from.
        // Repainting alone left those children where the PREVIOUS text put them:
        // switching the UI language (or the source summary going from one line
        // to two) drew the note's second line straight over the row underneath,
        // and the card kept its old height, clipping its own last button. The
        // text has to ask for a relayout, not just a repaint.
        //
        // Guarded against re-entry: Relayout runs ApplyPlacements, which can
        // resize children, which can bubble back into a header text set.
        private void HeaderTextChanged()
        {
            if (!IsHandleCreated || headerRelayouting) return;
            headerRelayouting = true;
            try { Relayout(); }
            catch { }
            finally { headerRelayouting = false; }
        }

        private bool headerRelayouting;

        // .card pads 18px all round, but the overview strip is its own rule:
        // ".strip{ padding:13px 16px }" - 5px less vertically, 2px less
        // horizontally. One number for both would put the strip's text on a
        // different baseline from the card it sits in.
        public int PadX
        {
            get { return padX >= 0 ? padX : pad; }
            set { padX = value; Invalidate(); }
        }

        private int padX = -1;

        public bool HasHeader { get { return title.Length > 0; } }

        public int PadPx { get { return Gfx.S(this, pad); } }
        public int PadXPx { get { return Gfx.S(this, PadX); } }

        // Height of the card's title line ("h3" at 13.5px semibold on a 20px
        // line box). Header controls centre on this, not on a slice of it.
        public const int TitleH = 20;

        // Extra offset so a header control's centre lands on the caption's ink
        // centre rather than on the top of its line box. Measured on a live
        // window: title ink 356..374 for a card top at 347, so its centre is
        // 18px below the card's inner top, and a 36px control has to start at
        // 356 to match. 18 - (36 - 20)/2 = 10.
        public const int TitleNudge = 10;

        // Header height in device pixels (0 when the card has no header).
        public int HeaderPx
        {
            get
            {
                if (!HasHeader) return 0;
                int h = Gfx.S(this, 22);
                if (note.Length > 0) h += NotePx;
                return h + Gfx.S(this, 8);
            }
        }

        // The note wraps, up to two lines, the way "card-note" does in the
        // design. Measuring it here keeps HeaderPx and the painted text in
        // agreement - a hard-coded one-line height truncated the longer
        // notes with an ellipsis in the middle of a sentence.
        private int NotePx
        {
            get
            {
                int availW = Width - PadXPx * 2 - Gfx.S(this, HeaderReservedWidth);
                if (note.Length == 0 || availW <= 0) return 0;
                int lineH = Gfx.S(this, 18);
                Font f = Theme.UiFont(Theme.FsCardNote, FontStyle.Regular, DeviceDpi);
                Size s = TextRenderer.MeasureText(note, f, new Size(availW, 0),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                int lines = (int)Math.Ceiling(s.Height / (double)lineH);
                if (lines < 1) lines = 1;
                return Math.Min(lines, 2) * lineH;
            }
        }

        // Area left for child controls once the header and padding are out.
        public Rectangle Body
        {
            get
            {
                int p = PadPx;
                int px = PadXPx;
                int top = p + HeaderPx;
                return new Rectangle(px, top, Math.Max(0, Width - px * 2),
                    Math.Max(0, Height - top - p));
            }
        }

        public CardPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Surface;
        }

        internal override UiaInfo UiaDescribe()
        {
            if (string.IsNullOrEmpty(title)) return base.UiaDescribe(); // unnamed layout card: expose its children directly
            UiaInfo i = new UiaInfo(UiaControlType.Group);
            i.Name = UiaName(title);
            i.HelpText = string.IsNullOrEmpty(note) ? (AccessibleDescription ?? "") : note;
            i.Enabled = Enabled;
            return i;
        }

        // Place a child inside the card body using design coordinates that
        // are relative to Body. Placements are remembered and re-applied on
        // every resize, so callers can add children before the card has been
        // sized.
        public T AddChild<T>(T c, int x, int y, int w, int h) where T : Control
        {
            placements.Add(new Placement(c, x, y, w, h));
            Controls.Add(c);
            ApplyPlacements();
            return c;
        }

        // A fixed-size control pinned to the right edge of the card body, for
        // rows that read as "text on the left, control on the right". A plain
        // placement is absolute: it stretches when its right edge lands on the
        // design body width, which squeezes a fixed-width control into an
        // unreadable sliver once the window is narrower than the design. The
        // pinned control keeps its width and slides left instead.
        public T AddRightChild<T>(T c, int y, int w, int h) where T : Control
        {
            Placement p = new Placement(c, 0, y, w, h);
            p.Right = true;
            placements.Add(p);
            Controls.Add(c);
            ApplyPlacements();
            return c;
        }

        // Controls pinned to the top-right of the card header. More than one
        // is allowed and they are laid out right to left in the order they
        // were added, so the first one added ends up rightmost - the source
        // card puts "enable all / disable all / recount" up there as one row.
        public T AddHeaderControl<T>(T c, int w, int h) where T : Control
        {
            headerPlacements.Add(new Placement(c, 0, 0, w, h));
            headerAction = c;
            Controls.Add(c);
            ApplyPlacements();
            return c;
        }

        // Dynamic rows (the per-display history tracks) come and go with
        // topology; forgetting their placements keeps ContentHeight truthful.
        public void RemoveChild(Control c)
        {
            if (c == null) return;
            placements.RemoveAll(delegate (Placement p) { return ReferenceEquals(p.C, c); });
            headerPlacements.RemoveAll(delegate (Placement p) { return ReferenceEquals(p.C, c); });
            if (ReferenceEquals(headerAction, c)) headerAction = null;
            Controls.Remove(c);
            ApplyPlacements();
        }

        private struct Placement
        {
            public Control C;
            public int X, Y, W, H;
            public bool Right;
            public Placement(Control c, int x, int y, int w, int h)
            {
                C = c; X = x; Y = y; W = w; H = h; Right = false;
            }
        }

        private readonly List<Placement> placements = new List<Placement>();
        private readonly List<Placement> headerPlacements = new List<Placement>();
        private Control headerAction;

        public Control HeaderAction
        {
            get { return headerAction; }
            set { headerAction = value; ApplyPlacements(); }
        }

        // Design-pixel width the header controls occupy on the right. The note
        // under the title is measured against the space that is left, so a long
        // note wraps instead of running under the buttons. 0 = no reservation.
        //
        // A property rather than a field: this value feeds NotePx, so changing
        // it changes whether the note wraps and therefore how tall the header
        // is. Assigning it as a bare field was silent - the card kept painting
        // against the old wrapping.
        public int HeaderReservedWidth
        {
            get { return headerReservedWidth; }
            set
            {
                if (value == headerReservedWidth) return;
                headerReservedWidth = value;
                Invalidate();
                HeaderTextChanged();
            }
        }

        private int headerReservedWidth;

        public void ApplyPlacements()
        {
            Rectangle b = Body;
            // A placement whose right edge lands on the design body width is
            // meant to run to the card's edge, so it stretches with the card.
            // Without this the content stayed 684 wide on a wider window and
            // left a growing gap on the right.
            int designW = DesignBodyWidth;
            int gap = Gfx.S(this, 12);

            // A right-pinned control keeps its own width and slides left as
            // the card narrows. Text placements sharing its row have to stop
            // short of it, or the two overlap once the body is narrower than
            // the design's 684.
            Placement pin = default(Placement);
            bool hasPin = false;
            foreach (Placement p in placements)
            {
                if (!p.Right || p.C == null) continue;
                if (!hasPin || p.X + p.W < pin.X + pin.W) { pin = p; hasPin = true; }
            }
            int pinX = hasPin ? b.Right - Gfx.S(this, pin.W) : int.MaxValue;
            int pinTop = hasPin ? b.Y + Gfx.S(this, pin.Y) : 0;
            int pinBottom = hasPin ? pinTop + Gfx.S(this, pin.H) : 0;

            foreach (Placement p in placements)
            {
                if (p.C == null) continue;
                int w = Gfx.S(this, p.W);
                int x = b.X + Gfx.S(this, p.X);

                if (p.Right)
                {
                    x = b.Right - w;
                }
                else
                {
                    // A placement fills the row when it was DESIGNED full width,
                    // i.e. its own width already spans the body (X=0, W=684 for a
                    // rule/list/status line). The test used to be
                    // "p.X + p.W >= designW", which is also true for a control
                    // that merely ENDS at the right edge: the overview's
                    // 「下一张壁纸」 is X=507 W=141, so X+W == 648 == the widest
                    // placement, and it was stretched across the whole card while
                    // its 「上一张」 partner kept 141. At the 980 design width the
                    // card body is exactly 648 too, so the stretch was invisible;
                    // any wider window (or any DPI where the body grows) showed it.
                    if (designW > 0 && p.W >= designW)
                        w = Math.Max(0, b.Width - Gfx.S(this, p.X));

                    // Only the row the pinned control sits on is clipped: a
                    // full-width rule above it stays full width.
                    int top = b.Y + Gfx.S(this, p.Y);
                    int bottom = top + Gfx.S(this, p.H);
                    bool sameRow = hasPin && top < pinBottom && pinTop < bottom;
                    if (sameRow && x + w > pinX - gap) w = Math.Max(0, pinX - gap - x);

                    // Nothing may spill outside the card. The design lays some
                    // children out against a 684px body, so on a narrower card
                    // they would otherwise be painted past the rounded edge.
                    w = Math.Min(w, Math.Max(0, b.Right - x));
                }

                // A segmented control whose items wrap needs its extra rows to
                // be visible; the design only ever gives it one row's height.
                int h = Gfx.S(this, p.H);
                SegmentedControl seg = p.C as SegmentedControl;
                if (seg != null) h = Math.Max(h, seg.MeasureHeight(w));
                // A source list is one row taller every time a folder is added,
                // and one row shorter every time one is removed. Its own answer
                // beats the height it was placed with: the placement reserves
                // 120px, so a single source used to leave ~86px of empty
                // surface under the row.
                SourceList list = p.C as SourceList;
                if (list != null) h = Math.Max(Gfx.S(this, 1), Gfx.S(this, list.PreferredHeight));
                SceneList scenes = p.C as SceneList;
                if (scenes != null) h = Math.Max(Gfx.S(this, 1), Gfx.S(this, scenes.PreferredHeight));
                // Same for the switch history: it shows one row per timeline
                // entry, and a card laid out for rows it does not have is a
                // blank band at the bottom.
                HistoryList hist = p.C as HistoryList;
                if (hist != null) h = Math.Max(Gfx.S(this, 1), Gfx.S(this, hist.PreferredHeight));

                p.C.SetBounds(x, b.Y + Gfx.S(this, p.Y), w, h);
            }
            if (headerPlacements.Count > 0)
            {
                int p = PadPx;
                // Right to left, so the first added control sits rightmost.
                int right = Width - p;
                int headerGap = Gfx.S(this, 12);
                for (int i = 0; i < headerPlacements.Count; i++)
                {
                    Placement hp = headerPlacements[i];
                    if (hp.C == null) continue;
                    int w = Gfx.S(this, hp.W);
                    int h = Gfx.S(this, hp.H);
                    // Put the control's centre on the caption's centre. Measured
                    // on a live window: the title's 18px line box starts at the
                    // body top, so its ink centres on PadTop + TitleH/2.
                    // Centring on part of the line box left the control level
                    // with the TOP of its own caption ("应该下来一点儿").
                    int y = Math.Max(0, p + (Gfx.S(this, TitleH) - h) / 2 + Gfx.S(this, TitleNudge));
                    right -= w;
                    hp.C.SetBounds(Math.Max(p, right), y, w, h);
                    right -= headerGap;
                }
            }

            // Placements give every child a fixed box. A few rows in the design
            // are not fixed: ".strip" separates its items with equal flexible
            // spacers, so their positions depend on the card's current width.
            // Those owners lay their children out from here.
            if (LaidOut != null) LaidOut(this, EventArgs.Empty);
        }

        public event EventHandler LaidOut;

        // Height this card needs for nothing to be cut off. It is the design
        // height in the normal case, and grows when a wrapped segmented
        // control needs a second row that the design did not budget for.
        public int ContentHeight
        {
            get
            {
                int bottom = Body.Top;
                foreach (Placement p in placements)
                {
                    if (p.C == null || !p.C.Visible) continue;
                    bottom = Math.Max(bottom, p.C.Bottom + PadPx);
                }
                return bottom;
            }
        }

        // The body width the caller designed against - the widest X+W any
        // placement uses. Recorded on first layout, when the design values
        // are the only ones available.
        private int DesignBodyWidth
        {
            get
            {
                int max = 0;
                foreach (Placement p in placements)
                {
                    if (p.X + p.W > max) max = p.X + p.W;
                }
                return max;
            }
        }

        public void ApplyTheme()
        {
            BackColor = Theme.Surface;
            ForeColor = Theme.Fore;
            Invalidate();
        }

        // For a child that changed its own size after a layout pass - a list
        // that gained a row, say. Re-runs the placements and asks the page to
        // grow the card, because the height this card needs is only knowable
        // once the children know theirs.
        public void Relayout()
        {
            ApplyPlacements();
            Control p = Parent;
            while (p != null)
            {
                PageStack ps = p as PageStack;
                if (ps != null) { ps.RelayoutNow(); break; }
                p = p.Parent;
            }
            Invalidate(true);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            ApplyPlacements();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int p = PadPx;
            float rad = Gfx.S(this, Theme.RadCard);

            g.Clear(Parent != null ? Parent.BackColor : Theme.FormBack);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            Gfx.FillRound(g, r, rad, Theme.Surface);
            Gfx.StrokeRound(g, r, rad, Theme.Border, 1f);

            if (rowModified)
            {
                float bw = Math.Max(2f, Gfx.S(this, 3));
                float bx = Gfx.S(this, 6);
                float by = p + 2f;
                float bh = Math.Max(4f, Height - p * 2f - 4f);
                Gfx.FillRound(g, new RectangleF(bx, by, bw, bh), bw / 2f, Theme.Accent);
            }

            if (HasHeader)
            {
                int y = p;
                // Header controls live on the first line, so title and note
                // stop before them instead of running underneath.
                int textW = Math.Max(0, Width - p * 2 - Gfx.S(this, HeaderReservedWidth));
                Gfx.Text(g, title, Theme.UiFont(Theme.FsCardTitle, Theme.WeightSemiBold, DeviceDpi),
                    Theme.Fore,
                    new Rectangle(p, y, textW, Gfx.S(this, 22)),
                    Gfx.Ellipsis(Gfx.LeftMid));
                y += Gfx.S(this, 22);
                if (note.Length > 0)
                {
                    Gfx.Text(g, note, Theme.UiFont(this, Theme.FsCardNote), Theme.ForeMuted,
                        new Rectangle(p, y, textW, NotePx), Gfx.LeftTop);
                }
            }
            base.OnPaint(e);
        }
    }

    // ---- buttons --------------------------------------------------------

    internal enum BtnKind { Primary, Secondary, Ghost, DangerGhost }

    internal class FlatButton : Button, IThemed, IMotionHost
    {
        private bool hover;
        private bool down;
        private BtnKind kind = BtnKind.Secondary;
        private IconKind? icon;
        private bool compact;
        private bool iconTrailing;
        private bool alignLeft;
        private readonly MotionValue hoverT = new MotionValue(0f);
        private readonly MotionValue pressT = new MotionValue(0f);

        // Busy turns a Rotate icon into a quiet loading spinner (update check,
        // source recount). Only icons that already mean "refresh" spin.
        private bool busy;
        private bool spinning;
        private float spinDeg;
        private float settleT = 1f;
        private float settleFrom;
        private double lastSpinNow;

        public bool Busy
        {
            get { return busy; }
            set { SetBusy(value); }
        }

        private void SetBusy(bool value)
        {
            if (busy == value) return;
            busy = value;
            if (busy)
            {
                settleT = 1f;
                spinDeg = 0f;
                spinning = !Motion.Reduced;
                if (spinning)
                {
                    lastSpinNow = Motion.Now;
                    Motion.Pump(this);
                }
            }
            else
            {
                spinning = false;
                lastSpinNow = Motion.Now;
                if (Motion.Reduced || spinDeg == 0f)
                {
                    spinDeg = 0f;
                    settleT = 1f;
                }
                else
                {
                    settleFrom = spinDeg > 180f ? spinDeg - 360f : spinDeg;
                    settleT = 0f;
                    Motion.Pump(this);
                }
            }
            Invalidate();
        }

        public bool StepMotion(double now)
        {
            bool live = false;
            live |= hoverT.Step(now);
            live |= pressT.Step(now);
            if (spinning)
            {
                double dt = now - lastSpinNow;
                lastSpinNow = now;
                if (dt < 0) dt = 0; else if (dt > 0.08) dt = 0.016;
                spinDeg += (float)(dt * 300.0);
                if (spinDeg >= 360f) spinDeg -= 360f;
                live = true;
            }
            else if (settleT < 1f)
            {
                double dt = now - lastSpinNow;
                lastSpinNow = now;
                if (dt < 0) dt = 0; else if (dt > 0.08) dt = 0.016;
                settleT = Math.Min(1f, settleT + (float)(dt / 0.20));
                float e = Motion.Ease(MotionEase.OutCubic, settleT);
                spinDeg = settleFrom * (1f - e);
                if (settleT >= 1f) spinDeg = 0f;
                live = true;
            }
            if (!spinning && settleT >= 1f && !hoverT.Active && !pressT.Active) spinDeg = 0f;
            if (live) Invalidate();
            return live;
        }

        public BtnKind Kind
        {
            get { return kind; }
            set { kind = value; Invalidate(); }
        }

        public IconKind? Icon
        {
            get { return icon; }
            set { icon = value; Invalidate(); }
        }

        public bool Compact
        {
            get { return compact; }
            set { compact = value; Invalidate(); }
        }

        // Draw the glyph after the label instead of before it.
        public bool IconTrailing
        {
            get { return iconTrailing; }
            set { iconTrailing = value; Invalidate(); }
        }

        // Left-aligned label instead of centred, for buttons used as a list
        // (the help window's section tabs).
        public bool AlignLeft
        {
            get { return alignLeft; }
            set { alignLeft = value; Invalidate(); }
        }

        public FlatButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            BackColor = Theme.FormBack;
            ForeColor = Theme.Fore;
            TabStop = true;
        }

        public void ApplyTheme()
        {
            BackColor = Theme.FormBack;
            ForeColor = Theme.Fore;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hover = true;
            base.OnMouseEnter(e);
            if (hoverT.To(1f, 140f, MotionEase.OutCubic)) Motion.Pump(this);
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hover = false;
            down = false;
            base.OnMouseLeave(e);
            hoverT.To(0f, 140f, MotionEase.OutCubic);
            pressT.To(0f, 120f, MotionEase.OutCubic);
            Motion.Pump(this);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            down = true;
            base.OnMouseDown(e);
            if (pressT.To(1f, 70f, MotionEase.OutCubic)) Motion.Pump(this);
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            down = false;
            base.OnMouseUp(e);
            if (pressT.To(0f, 130f, MotionEase.OutCubic)) Motion.Pump(this);
            Invalidate();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Invalidate();
        }

        // Keep the base class from painting anything: we own the surface.
        protected override void OnPaintBackground(PaintEventArgs pevent) { }

        private void Palette(out Color back, out Color fore, out Color border)
        {
            float hv = hoverT.Value;
            float pv = pressT.Value;
            switch (kind)
            {
                case BtnKind.Primary:
                    // Hover brightens the safelight fill, pressing deepens it.
                    back = Gfx.Mix(Gfx.Mix(Theme.Solid, Theme.SolidHover, hv), Theme.SolidActive, pv);
                    fore = Theme.AccentFore;
                    border = back;
                    break;
                case BtnKind.Ghost:
                    // .btn-ghost is muted until hovered, then fg on a hover fill.
                    back = Gfx.Fade(Theme.Hover, hv);
                    fore = Gfx.Mix(Theme.ForeMuted, Theme.Fore, hv);
                    border = Color.Transparent;
                    break;
                case BtnKind.DangerGhost:
                    back = Gfx.Fade(Theme.WarnSoft, hv);
                    fore = Gfx.Mix(Theme.ForeMuted, Theme.Warn, hv);
                    border = Color.Transparent;
                    break;
                default:
                    // .btn-secondary is transparent over the card it sits on.
                    back = Gfx.Fade(Theme.Hover, hv);
                    fore = Theme.Fore;
                    border = Gfx.Mix(Theme.Border, Theme.ForeMuted, hv);
                    break;
            }
            if (!Enabled)
            {
                if (kind == BtnKind.Primary) { back = Theme.DisabledBorder; fore = Theme.DisabledText; }
                else { fore = Theme.DisabledText; border = Theme.DisabledBorder; }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.FormBack);

            Color back, fore, border;
            Palette(out back, out fore, out border);

            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            float rad = Gfx.S(this, compact ? Theme.RadBtnSm : Theme.RadBtn);
            if (back.A > 0) Gfx.FillRound(g, r, rad, back);
            if (border.A > 0 && kind != BtnKind.Primary) Gfx.StrokeRound(g, r, rad, border, 1f);

            Font f = Theme.UiFont(this, compact ? Theme.FsSub : Theme.FsBodySm);
            int iconW = icon.HasValue ? Gfx.S(this, 16) : 0;
            int gap = icon.HasValue ? Gfx.S(this, 6) : 0;
            Size textSize = TextRenderer.MeasureText(Text, f);
            int total = iconW + gap + textSize.Width;
            int x = alignLeft ? Gfx.S(this, 14) : (Width - total) / 2;
            int textW = alignLeft
                ? Math.Max(0, Width - x - Gfx.S(this, 10))
                : Math.Max(0, textSize.Width + 4);
            // Hover nudges only the arrow glyph toward the action; the label
            // and the hit target stay still.
            float nudge = Gfx.S(this, 2f) * hoverT.Value;
            float spin = (icon.HasValue && icon.Value == IconKind.Rotate) ? spinDeg : 0f;
            if (icon.HasValue && iconTrailing)
            {
                // "下一张壁纸 →": label first, arrow after it.
                Gfx.Text(g, Text, f, fore,
                    new Rectangle(x, 0, textW, Height),
                    alignLeft ? Gfx.Ellipsis(Gfx.LeftMid) : Gfx.LeftMid);
                x += gap + textSize.Width;
                RectangleF ib = new RectangleF(x + nudge, (Height - Gfx.S(this, 16)) / 2f,
                    Gfx.S(this, 16), Gfx.S(this, 16));
                IconPainter.Draw(g, icon.Value, ib, fore, Gfx.Scale(this) * 1.6f, spin);
                if (InputMode.Keyboard && Focused && Enabled) Gfx.FocusRing(g, r, rad, this);
                return;
            }
            if (icon.HasValue)
            {
                RectangleF ib = new RectangleF(x - nudge, (Height - Gfx.S(this, 16)) / 2f,
                    Gfx.S(this, 16), Gfx.S(this, 16));
                IconPainter.Draw(g, icon.Value, ib, fore, Gfx.Scale(this) * 1.6f, spin);
                x += iconW + gap;
                textW = alignLeft ? Math.Max(0, Width - x - Gfx.S(this, 10)) : textW;
            }
            Gfx.Text(g, Text, f, fore,
                new Rectangle(x, 0, alignLeft ? textW : Math.Max(0, Width - x), Height),
                alignLeft ? Gfx.Ellipsis(Gfx.LeftMid) : Gfx.LeftMid);

            if (InputMode.Keyboard && Focused && Enabled) Gfx.FocusRing(g, r, rad, this);
        }
    }

    // ---- segmented control ----------------------------------------------

    // Items wrap onto extra rows when the control is too narrow for one.
    internal class SegmentedControl : Control, IThemed, IMotionHost
    {
        private string[] items = new string[0];
        private int selected;
        private int hotIndex = -1;
        private int rows = 1;
        private readonly MotionValue selPos = new MotionValue(0f);
        private readonly MotionValue hotT = new MotionValue(0f);
        private readonly System.Collections.Generic.List<Rectangle> itemRects =
            new System.Collections.Generic.List<Rectangle>();
        private readonly System.Collections.Generic.List<UiaOption> uiaOptions =
            new System.Collections.Generic.List<UiaOption>();

        public event EventHandler SelectedIndexChanged;

        private sealed class UiaOption : UiaVirtualElement
        {
            private readonly SegmentedControl ctl;
            private readonly int index;
            internal UiaOption(SegmentedControl ctl, int index) : base(ctl) { this.ctl = ctl; this.index = index; }
            internal override UiaInfo UiaDescribe()
            {
                if (index < 0 || index >= ctl.items.Length) return null;
                UiaInfo i = new UiaInfo(UiaControlType.RadioButton);
                i.Name = ctl.items[index];
                i.Patterns = UiaPatterns.SelectionItem;
                i.Selected = ctl.selected == index;
                i.Enabled = ctl.Enabled;
                i.KeyboardFocusable = ctl.Enabled && ctl.Visible;
                return i;
            }
            internal override Rectangle UiaBounds()
            {
                if (index >= 0 && index < ctl.itemRects.Count) return ctl.RectangleToScreen(ctl.itemRects[index]);
                return ctl.RectangleToScreen(ctl.ClientRectangle);
            }
            internal override bool UiaSelect()
            {
                if (!ctl.Enabled || index < 0 || index >= ctl.items.Length) return false;
                if (ctl.CanFocus) ctl.Focus();
                if (ctl.SelectedIndex != index) ctl.SelectedIndex = index;
                return true;
            }
            internal override void UiaFocus() { if (ctl.CanFocus) ctl.Focus(); }
            internal override bool UiaHasFocus() { return ctl.selected == index && UiaProvider.IsFocused(ctl); }
        }

        internal override UiaInfo UiaDescribe()
        {
            UiaInfo i = new UiaInfo(UiaControlType.Group);
            i.Name = UiaName("");
            i.HelpText = AccessibleDescription ?? "";
            i.Patterns = UiaPatterns.Selection;
            i.Enabled = Enabled;
            i.IsSelectionRequired = items.Length > 0;
            return i;
        }

        internal override IList<IUiaElement> UiaVirtualChildren()
        {
            while (uiaOptions.Count < items.Length) uiaOptions.Add(new UiaOption(this, uiaOptions.Count));
            List<IUiaElement> list = new List<IUiaElement>(items.Length);
            for (int k = 0; k < items.Length; k++) list.Add(uiaOptions[k]);
            return list;
        }

        internal override IList<IUiaElement> UiaSelectedElements()
        {
            List<IUiaElement> one = new List<IUiaElement>();
            if (selected >= 0 && selected < items.Length)
            {
                while (uiaOptions.Count < items.Length) uiaOptions.Add(new UiaOption(this, uiaOptions.Count));
                one.Add(uiaOptions[selected]);
            }
            return one;
        }

        public string[] Items
        {
            get { return items; }
            set
            {
                items = value ?? new string[0];
                uiaOptions.Clear();
                LayoutItems();
                selPos.Snap(Math.Max(0, Math.Min(selected, Math.Max(0, items.Length - 1))));
                Invalidate();
            }
        }

        public int SelectedIndex
        {
            get { return selected; }
            set
            {
                int v = items.Length == 0 ? 0 : Math.Max(0, Math.Min(items.Length - 1, value));
                if (v == selected) return;
                selected = v;
                // The selected block slides to its new segment instead of
                // teleporting; retargeting mid-slide continues from where the
                // thumb currently is.
                if (Motion.CanAnimate(this))
                {
                    selPos.To(v, 230f, MotionEase.OutCubic);
                    Motion.Pump(this);
                }
                else selPos.Snap(v);
                Invalidate();
                EventHandler h = SelectedIndexChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        public SegmentedControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Height = Theme.SegItemH + 8;
        }

        public bool StepMotion(double now)
        {
            bool live = false;
            live |= selPos.Step(now);
            live |= hotT.Step(now);
            if (live) Invalidate();
            return live;
        }

        public void ApplyTheme()
        {
            Invalidate();
        }

        // Height needed for the current items at the current width.
        public int MeasureHeight(int width)
        {
            LayoutItems(width);
            return rows * Gfx.S(this, Theme.SegItemH) + (rows - 1) * Gfx.S(this, 2) + Gfx.S(this, 6);
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            LayoutItems();
        }

        private void LayoutItems() { LayoutItems(Width); }

        private void LayoutItems(int width)
        {
            itemRects.Clear();
            int inner = Gfx.S(this, 3);
            int gap = Gfx.S(this, 2);
            int itemH = Gfx.S(this, Theme.SegItemH);
            int avail = Math.Max(0, width - inner * 2);
            if (items.Length == 0 || avail <= 0) { rows = Math.Max(1, rows); return; }

            Size[] sizes = new Size[items.Length];
            Font f = Theme.UiFont(this, Theme.FsSub);
            int total = 0;
            int maxW = 0;
            for (int i = 0; i < items.Length; i++)
            {
                Size s = TextRenderer.MeasureText(items[i], f);
                sizes[i] = new Size(s.Width + Gfx.S(this, 22), itemH);
                total += sizes[i].Width;
                maxW = Math.Max(maxW, sizes[i].Width);
            }
            total += gap * (items.Length - 1);

            if (total <= avail)
            {
                // One row: every segment gets the same width. Sizing each to
                // its own text made "浅色" visibly narrower than "深色"
                // (two CJK glyphs against two), which reads as two unrelated
                // buttons rather than one two-way switch.
                rows = 1;
                int n = items.Length;
                int each = (avail - gap * (n - 1)) / n;
                int spare = (avail - gap * (n - 1)) - each * n;
                int x = inner;
                int y = inner;
                for (int i = 0; i < n; i++)
                {
                    int w = each + (i < spare ? 1 : 0);
                    itemRects.Add(new Rectangle(x, y, w, itemH));
                    x += w + gap;
                }
                return;
            }

            // Wrap into rows, then stretch each row's items to fill the width
            // so the container reads as a tidy grid.
            System.Collections.Generic.List<System.Collections.Generic.List<int>> lines =
                new System.Collections.Generic.List<System.Collections.Generic.List<int>>();
            System.Collections.Generic.List<int> cur = new System.Collections.Generic.List<int>();
            int used = 0;
            for (int i = 0; i < items.Length; i++)
            {
                int need = sizes[i].Width + (cur.Count > 0 ? gap : 0);
                if (cur.Count > 0 && used + need > avail)
                {
                    lines.Add(cur);
                    cur = new System.Collections.Generic.List<int>();
                    used = 0;
                    need = sizes[i].Width;
                }
                cur.Add(i);
                used += need;
            }
            if (cur.Count > 0) lines.Add(cur);
            rows = Math.Max(1, lines.Count);

            int y2 = inner;
            foreach (System.Collections.Generic.List<int> ln in lines)
            {
                int count = ln.Count;
                int baseW = 0;
                foreach (int idx in ln) baseW += sizes[idx].Width;
                int extra = avail - baseW - gap * (count - 1);
                int add = count > 0 ? extra / count : 0;
                int rem = count > 0 ? extra % count : 0;
                int x2 = inner;
                for (int k = 0; k < count; k++)
                {
                    int w = sizes[ln[k]].Width + add + (k < rem ? 1 : 0);
                    itemRects.Add(new Rectangle(x2, y2, w, itemH));
                    x2 += w + gap;
                }
                y2 += itemH + gap;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx = Hit(e.Location);
            if (idx == hotIndex) return;
            hotIndex = idx;
            hotT.Snap(0f);
            if (idx >= 0 && Motion.CanAnimate(this))
            {
                hotT.To(1f, 120f, MotionEase.OutCubic);
                Motion.Pump(this);
            }
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hotIndex = -1;
            hotT.Snap(0f);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int idx = Hit(e.Location);
            if (idx >= 0)
            {
                Focus();
                SelectedIndex = idx;
            }
        }

        private int Hit(Point p)
        {
            for (int i = 0; i < itemRects.Count; i++)
            {
                if (itemRects[i].Contains(p)) return i;
            }
            return -1;
        }

        protected override bool IsInputKey(Keys keyData)
        {
            if (keyData == Keys.Left || keyData == Keys.Right) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Left && selected > 0) SelectedIndex = selected - 1;
            else if (e.KeyCode == Keys.Right && selected < items.Length - 1) SelectedIndex = selected + 1;
            else return;
            e.Handled = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.FormBack);

            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            float rad = Gfx.S(this, Theme.RadSeg);
            Gfx.FillRound(g, r, rad, Theme.Subtle);
            Gfx.StrokeRound(g, r, rad, Theme.Border, 1f);

            Font f = Theme.UiFont(this, Theme.FsSub);
            Font fBold = Theme.UiFont(Theme.FsSub, Theme.WeightSemiBold, DeviceDpi);
            float itemRad = Gfx.S(this, Theme.RadSegItem);

            int n = Math.Min(itemRects.Count, items.Length);
            float pos = n > 0 ? Math.Max(0f, Math.Min(n - 1, selPos.Value)) : 0f;
            if (n > 0)
            {
                int a = (int)Math.Floor(pos);
                if (a < 0) a = 0;
                if (a > n - 1) a = n - 1;
                int b = Math.Min(n - 1, a + 1);
                RectangleF sa = itemRects[a];
                RectangleF sb = itemRects[b];
                RectangleF thumb = Gfx.LerpRect(sa, sb, pos - a);
                Gfx.FillRound(g, thumb, itemRad, Theme.SegOn);
                Gfx.StrokeRound(g, thumb, itemRad, Theme.Border, 1f);
            }

            for (int i = 0; i < n; i++)
            {
                Rectangle rc = itemRects[i];
                float selW = 1f - Math.Min(1f, Math.Abs(i - pos));
                float hv = i == hotIndex ? hotT.Value : 0f;
                // No hover fill: the design only lifts the label colour
                // (.seg button:hover{color:var(--fg)}); the track stays clear
                // so the active block remains the single focal point.
                // The idle label uses MutedStrong, not ForeMuted: the track
                // is --subtle, where ForeMuted only reaches 4.27:1 (light) /
                // 4.47:1 (dark). MutedStrong clears 7.43:1 / 6.42:1.
                Color ink = !Enabled ? Theme.DisabledText
                    : Gfx.Mix(Theme.MutedStrong, Theme.Fore, Math.Max(selW, hv));
                Gfx.Text(g, items[i], selW >= 0.5f ? fBold : f, ink, rc, Gfx.Ellipsis(Gfx.CenterMid));
            }

            if (InputMode.Keyboard && Focused && Enabled) Gfx.FocusRing(g, r, rad, this);
        }
    }

    // ---- dropdown -------------------------------------------------------

    // A design-system dropdown. The native ComboBox was the wrong shape for
    // this UI twice over: it paints classic Win32 chrome (square 3D border,
    // system font, white box) that no amount of theming reached, and its
    // drop-down list is a separate OS-drawn window. This control draws the
    // closed field with the same border/radius/type scale as every other
    // control, and opens a self-painted borderless list instead.
    internal class KitDropdown : Control, IThemed, IMotionHost
    {
        // The list is its own top-level window so the cards' clipping (and the
        // page's own scroll offset) cannot cut it off.
        private sealed class ListForm : Form, IMotionHost
        {
            private readonly KitDropdown owner;
            private int hot = -1;
            private int openDir = 1;
            private readonly MotionValue hotT = new MotionValue(0f);
            // Starts veiled so even a synchronous first paint during Show()
            // cannot flash the finished list before PlayOpen runs.
            private readonly MotionValue openT = new MotionValue(0f);
            // UI Automation expands without stealing foreground focus; the
            // popup then stays up until Collapse, Select or an explicit close.
            internal bool PassiveOpen;
            // When the list came up. A deactivate that arrives in the first
            // moments is the one Windows sends while the window is still being
            // activated - honouring it closed the list before anyone could see
            // it (the "it only opens once" class of report, and a real flicker
            // for a person clicking the field).
            private int openedAt;

            public ListForm(KitDropdown owner)
            {
                this.owner = owner;
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                StartPosition = FormStartPosition.Manual;
                KeyPreview = true;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                         ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            }

            public int RowHeight { get { return Gfx.S(owner, Theme.MenuItemH); } }
            public int ListPad { get { return Gfx.S(owner, 5); } }

            public int PreferredHeight
            {
                get { return owner.itemList.Count * RowHeight + ListPad * 2; }
            }

            public int PreferredWidth(int minWidth)
            {
                Font f = Theme.UiFont(owner, Theme.FsDropDown);
                int w = minWidth;
                foreach (string s in owner.itemList)
                {
                    w = Math.Max(w, TextRenderer.MeasureText(s, f).Width + Gfx.S(owner, 34));
                }
                return w;
            }

            public void Highlight(int index)
            {
                int v = owner.itemList.Count == 0 ? -1
                    : Math.Max(0, Math.Min(owner.itemList.Count - 1, index));
                if (v == hot) return;
                hot = v;
                hotT.Snap(0f);
                if (v >= 0)
                {
                    hotT.To(1f, 120f, MotionEase.OutCubic);
                    Motion.Pump(this);
                }
                Invalidate();
            }

            // direction: +1 list opens below the field (content settles down
            // out of the field), -1 opens above it (settles up).
            public void PlayOpen(int direction)
            {
                openDir = direction < 0 ? -1 : 1;
                openT.Snap(0f);
                openT.To(1f, 160f, MotionEase.OutCubic);
                Motion.Pump(this);
                Invalidate();
            }

            public bool StepMotion(double now)
            {
                bool live = false;
                live |= hotT.Step(now);
                live |= openT.Step(now);
                if (live) Invalidate();
                return live;
            }

            // Stamped by the owner right after Show(), so OnDeactivate can tell
            // the activation flicker from a deliberate click elsewhere.
            public void MarkOpened()
            {
                openedAt = Environment.TickCount;
            }

            protected override void OnDeactivate(EventArgs e)
            {
                base.OnDeactivate(e);
                if (PassiveOpen) return;
                if (Environment.TickCount - openedAt < 250) return;
                CloseList();
            }

            protected override bool ProcessDialogKey(Keys keyData)
            {
                // Esc closes, Enter commits, arrows move - the three things a
                // drop-down list is expected to answer.
                if (keyData == Keys.Escape) { CloseList(); return true; }
                if (keyData == Keys.Enter) { Commit(); return true; }
                if (keyData == Keys.Down) { Highlight(hot + 1); return true; }
                if (keyData == Keys.Up) { Highlight(hot - 1); return true; }
                return base.ProcessDialogKey(keyData);
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                Highlight(IndexAt(e.Y));
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                int i = IndexAt(e.Y);
                if (i < 0) return;
                hot = i;
                Commit();
            }

            private void Commit()
            {
                int i = hot;
                CloseList();
                if (i >= 0) owner.SetSelectedFromList(i);
            }

            // Every path that hides the list goes through here. Without it the
            // owner's `open` field kept pointing at an already-closed form, so
            // the next click ran Toggle() -> "it is open, close it" on a dead
            // window and the list could never be opened a second time.
            public void CloseList()
            {
                owner.ForgetList(this);
                Close();
            }

            private int IndexAt(int y)
            {
                int i = (y - ListPad) / Math.Max(1, RowHeight);
                if (i < 0 || i >= owner.itemList.Count) return -1;
                return i;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Theme.Surface);
                RectangleF all = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
                float t = Gfx.Clamp01(openT.Value);
                int dy = (int)Math.Round(-(1f - t) * openDir * Gfx.S(this, 6));
                float hotAlpha = iHotAlpha();

                Font f = Theme.UiFont(this, Theme.FsDropDown);
                int h = RowHeight;
                for (int i = 0; i < owner.itemList.Count; i++)
                {
                    Rectangle rc = new Rectangle(ListPad, ListPad + i * h + dy,
                        Math.Max(0, Width - ListPad * 2), h);
                    bool sel = i == owner.SelectedIndex;
                    if (i == hot && hotAlpha > 0.001f)
                    {
                        Gfx.FillRound(g, rc, Gfx.S(this, Theme.RadSegItem),
                            Gfx.Fade(Theme.Hover, hotAlpha));
                    }
                    // The chosen row keeps the strong ink; a hovered row only
                    // swaps the plane (handoff 2.2).
                    Color ink = sel ? Theme.Fore
                        : Gfx.Mix(Theme.MutedStrong, Theme.Fore, i == hot ? hotAlpha : 0f);
                    Gfx.Text(g, owner.itemList[i], f, ink,
                        new Rectangle(rc.X + Gfx.S(this, 9), rc.Y,
                            Math.Max(0, rc.Width - Gfx.S(this, 30)), rc.Height),
                        Gfx.Ellipsis(Gfx.LeftMid));
                    if (sel)
                    {
                        float cs = Gfx.S(this, 14);
                        IconPainter.Draw(g, IconKind.Check,
                            new RectangleF(rc.Right - cs - Gfx.S(this, 9),
                                rc.Y + (rc.Height - cs) / 2f, cs, cs),
                            Theme.AccentText, Math.Max(1f, Gfx.Scale(this) * 1.8f));
                    }
                }
                Gfx.StrokeRound(g, all, Gfx.S(this, Theme.RadMenu), Theme.Border, 1f);
                if (t < 0.999f)
                {
                    int a = (int)Math.Round(255 * (1f - t));
                    using (SolidBrush veil = new SolidBrush(Color.FromArgb(a, Theme.Surface)))
                    {
                        g.FillRectangle(veil, ClientRectangle);
                    }
                }
            }

            private float iHotAlpha()
            {
                return hotT.Value;
            }
        }

        private readonly List<string> itemList = new List<string>();
        private int selected = -1;
        private bool hover;
        private ListForm open;
        private readonly MotionValue hoverT = new MotionValue(0f);
        private readonly MotionValue openT = new MotionValue(0f);
        private readonly List<UiaOption> uiaOptions = new List<UiaOption>();

        public event EventHandler SelectedIndexChanged;

        private sealed class UiaOption : UiaVirtualElement
        {
            private readonly KitDropdown box;
            private readonly int index;
            internal UiaOption(KitDropdown box, int index) : base(box) { this.box = box; this.index = index; }
            internal override UiaInfo UiaDescribe()
            {
                if (index < 0 || index >= box.itemList.Count) return null;
                UiaInfo i = new UiaInfo(UiaControlType.ListItem);
                i.Name = box.itemList[index];
                i.Patterns = UiaPatterns.SelectionItem;
                i.Selected = box.selected == index;
                i.Enabled = box.Enabled;
                i.Offscreen = box.open == null || !box.open.Visible;
                i.Floating = true;
                return i;
            }
            internal override Rectangle UiaBounds()
            {
                ListForm f = box.open;
                if (f != null && f.IsHandleCreated)
                {
                    int rowH = f.RowHeight;
                    int pad = f.ListPad;
                    return f.RectangleToScreen(new Rectangle(pad, pad + index * rowH, Math.Max(0, f.Width - pad * 2), rowH));
                }
                return box.RectangleToScreen(box.ClientRectangle);
            }
            internal override bool UiaSelect() { return box.SelectOptionForUia(index); }
            internal override void UiaFocus() { box.UiaFocusAction(); }
            internal override bool UiaHasFocus() { return box.open == null && box.selected == index && UiaProvider.IsFocused(box); }
        }

        internal override UiaInfo UiaDescribe()
        {
            UiaInfo i = new UiaInfo(UiaControlType.ComboBox);
            string cur = selected >= 0 && selected < itemList.Count ? itemList[selected] : "";
            i.Name = UiaName(cur);
            i.HelpText = AccessibleDescription ?? "";
            i.Value = cur;
            i.IsReadOnly = true;
            i.Patterns = UiaPatterns.ExpandCollapse | UiaPatterns.Selection | UiaPatterns.Value;
            i.Enabled = Enabled;
            i.ExpandCollapseState = IsOpen ? 1 : 0;
            i.KeyboardFocusable = Enabled && Visible && TabStop;
            return i;
        }

        internal override IList<IUiaElement> UiaVirtualChildren()
        {
            while (uiaOptions.Count < itemList.Count) uiaOptions.Add(new UiaOption(this, uiaOptions.Count));
            List<IUiaElement> list = new List<IUiaElement>(itemList.Count);
            for (int k = 0; k < itemList.Count; k++) list.Add(uiaOptions[k]);
            return list;
        }

        internal override IList<IUiaElement> UiaSelectedElements()
        {
            List<IUiaElement> one = new List<IUiaElement>();
            if (selected >= 0 && selected < itemList.Count)
            {
                while (uiaOptions.Count < itemList.Count) uiaOptions.Add(new UiaOption(this, uiaOptions.Count));
                one.Add(uiaOptions[selected]);
            }
            return one;
        }

        internal override bool UiaExpandAction()
        {
            if (!Enabled) return false;
            if (!CanFocus) return false;
            Focus();
            if (open == null) Open(true);
            return IsOpen;
        }

        internal override bool UiaCollapseAction()
        {
            if (!Enabled) return false;
            if (open != null) open.CloseList();
            return !IsOpen;
        }

        internal override void UiaFocusAction() { if (CanFocus) Focus(); }

        internal bool SelectOptionForUia(int index)
        {
            if (!Enabled || index < 0 || index >= itemList.Count) return false;
            if (open != null) open.CloseList();
            if (CanFocus) Focus();
            if (selected != index) SelectedIndex = index;
            return true;
        }

        public bool StepMotion(double now)
        {
            bool live = false;
            live |= hoverT.Step(now);
            live |= openT.Step(now);
            if (live) Invalidate();
            return live;
        }

        public KitDropdown()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Height = Theme.InputH;
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        public string[] Items
        {
            get { return itemList.ToArray(); }
            set
            {
                itemList.Clear();
                if (value != null) itemList.AddRange(value);
                Invalidate();
            }
        }

        public int SelectedIndex
        {
            get { return selected; }
            set
            {
                int v = itemList.Count == 0 ? -1 : Math.Max(0, Math.Min(itemList.Count - 1, value));
                if (v == selected) return;
                selected = v;
                Invalidate();
                EventHandler h = SelectedIndexChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        // True while the list is showing. The popup closes itself when it
        // loses focus, so "did the click open it" cannot be answered by
        // looking for the window after the fact.
        public bool IsOpen
        {
            get { return open != null; }
        }

        // Set by the popup's list click. Kept apart from the property so the
        // popup does not raise a second change notification for itself.
        private void SetSelectedFromList(int index)
        {
            SelectedIndex = index;
            Focus();
        }

        public void ApplyTheme()
        {
            if (open != null) open.Invalidate();
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hover = true;
            base.OnMouseEnter(e);
            if (hoverT.To(1f, 140f, MotionEase.OutCubic)) Motion.Pump(this);
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hover = false;
            base.OnMouseLeave(e);
            if (hoverT.To(0f, 140f, MotionEase.OutCubic)) Motion.Pump(this);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!Enabled) return;
            Focus();
            Toggle();
        }

        protected override bool IsInputKey(Keys keyData)
        {
            if (keyData == Keys.Down || keyData == Keys.Up || keyData == Keys.Space) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!Enabled) return;
            if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Space)
            {
                if (open == null) Open();
                else { open.Highlight(selected + 1); open.Invalidate(); }
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Up)
            {
                if (open == null) Open();
                else { open.Highlight(selected - 1); open.Invalidate(); }
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Enter && open != null)
            {
                // CloseList(), not Close(): it is the only path that also calls
                // ForgetList, and the field pointing at a destroyed form is what
                // makes the next click see "already open" and merely toggle the
                // dead reference - the list then never opens again until the
                // window is recreated. Every other exit (Esc, mouse, deactivate,
                // handle destroyed) already goes through CloseList.
                open.CloseList();
                e.Handled = true;
            }
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Invalidate();
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        private void Toggle()
        {
            if (open != null) { open.CloseList(); return; }
            Open();
        }

        // Called by the popup as it closes, so the "is the list up" flag can
        // never outlive the window it refers to.
        private void ForgetList(ListForm f)
        {
            if (ReferenceEquals(open, f)) open = null;
            if (openT.To(0f, 150f, MotionEase.OutCubic)) Motion.Pump(this);
            Invalidate();
        }

        private void Open(bool passive = false)
        {
            if (itemList.Count == 0) return;
            HoverTip.HideAll();
            ListForm f = new ListForm(this);
            f.UiaPassive = passive;
            f.PassiveOpen = passive;
            f.Highlight(selected);
            int w = Math.Max(Width, f.PreferredWidth(Width));
            int h = f.PreferredHeight;
            Point topLeft = PointToScreen(Point.Empty);
            Point at = PointToScreen(new Point(0, Height + Gfx.S(this, 4)));
            // Flip above the field when the list would fall off the screen.
            Rectangle wa = Screen.FromControl(this).WorkingArea;
            bool above = false;
            if (at.Y + h > wa.Bottom)
            {
                at.Y = topLeft.Y - h - Gfx.S(this, 4);
                above = true;
            }
            if (at.X + w > wa.Right) at.X = wa.Right - w;
            f.SetBounds(at.X, at.Y, w, h);
            // A drop-down opened from a topmost host (diagnostic windows) must
            // stay above it; a plain popup renders behind and looks unopened.
            Form hostForm = FindForm();
            if (hostForm != null && hostForm.TopMost) f.TopMost = true;
            open = f;
            f.Show();
            f.MarkOpened();
            f.PlayOpen(above ? -1 : 1);
            if (!passive) f.Activate();
            if (openT.To(1f, 170f, MotionEase.OutCubic)) Motion.Pump(this);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Surface);

            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            float hv = (hover && Enabled) ? Gfx.Clamp01(hoverT.Value) : 0f;
            float ov = Gfx.Clamp01(openT.Value);
            // A field reads as a field at rest: a slightly recessed input
            // plane on the card, Hover on hover, Subtle while the list is up.
            Color fill = Gfx.Mix(Theme.InputBack, Theme.Hover, hv);
            fill = Gfx.Mix(fill, Theme.Subtle, ov);
            Gfx.FillRound(g, r, Gfx.S(this, Theme.RadInput), fill);
            Gfx.StrokeRound(g, r, Gfx.S(this, Theme.RadInput),
                Gfx.Mix(Theme.Border, Theme.ForeMuted, hv), 1f);

            Color ink = Enabled ? Theme.Fore : Theme.DisabledText;
            int pad = Gfx.S(this, 10);
            int iconS = Gfx.S(this, 15);
            int textW = Math.Max(0, Width - pad * 2 - iconS - Gfx.S(this, 8));
            // FsCardNote (12) rather than FsSub (12.5): the design's own
            // drop-down-sized text. A native combo drew this at the system
            // font, which read a size too large next to the captions.
            Gfx.Text(g, selected >= 0 && selected < itemList.Count ? itemList[selected] : "",
                Theme.UiFont(this, Theme.FsDropDown), ink,
                new Rectangle(pad, 0, textW, Height), Gfx.Ellipsis(Gfx.LeftMid));
            IconPainter.Draw(g, IconKind.ChevronDown,
                new RectangleF(Width - pad - iconS, (Height - iconS) / 2f, iconS, iconS),
                Enabled ? Gfx.Mix(Theme.ForeMuted, Theme.AccentText, ov * 0.35f) : Theme.DisabledText,
                Math.Max(1f, Gfx.Scale(this) * 1.5f), 180f * ov);

            if (InputMode.Keyboard && Focused && Enabled)
            {
                Gfx.FocusRing(g, r, Gfx.S(this, Theme.RadInput), this);
            }
        }

        // The list window outlives this control only if the form is torn down
        // mid-open; closing it here leaves no orphan top-level window behind.
        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (open != null) { open.CloseList(); open = null; }
            base.OnHandleDestroyed(e);
        }
    }

    // ---- toggle switch --------------------------------------------------

    // ---- on/off switch ---------------------------------------------------

    // The switch is drawn in two places (the standalone control and inside a
    // source row), so the rendering lives here once. Anything else and the two
    // drift apart the first time a colour changes.
    internal static class SwitchDraw
    {
        // knob: 0 = off, 1 = on (animated by the caller); hover: 0..1.
        public static void Draw(Graphics g, Control c, RectangleF box, float knob,
            float hover, bool enabled, bool focused)
        {
            float k = Gfx.Clamp01(knob);
            float h = Gfx.Clamp01(hover);
            Color offTrack = Gfx.Mix(Theme.Border, Theme.SwitchHover, h);
            Color onTrack = Gfx.Mix(Theme.Solid, Theme.SolidHover, h);
            Gfx.FillRound(g, box, box.Height / 2f,
                enabled ? Gfx.Mix(offTrack, onTrack, k) : Theme.DisabledBorder);

            int size = Gfx.S(c, Theme.SwitchKnob);
            float offX = box.X + Gfx.S(c, 3);
            float onX = box.Right - size - Gfx.S(c, 3);
            float kx = offX + (onX - offX) * k;
            float ky = box.Y + (box.Height - size) / 2f;
            using (SolidBrush shadow = new SolidBrush(Color.FromArgb(38, 0, 0, 0)))
            {
                g.FillEllipse(shadow, kx, ky + 1f, size, size);
            }
            // On a lit track the knob takes the ink colour the button label
            // uses (white on the light theme's deep rust, dark ink on the dark
            // theme's amber); off, it stays paper white on the grey track.
            Color knobInk = !enabled
                ? Color.FromArgb(200, 255, 255, 255)
                : Gfx.Mix(Color.White, Theme.AccentFore, k);
            using (SolidBrush b = new SolidBrush(knobInk))
            {
                g.FillEllipse(b, kx, ky, size, size);
            }
            if (InputMode.Keyboard && focused && enabled) Gfx.FocusRing(g, box, box.Height / 2f, c);
        }
    }

    internal class ToggleSwitch : Control, IThemed, IMotionHost
    {
        private bool isOn;
        private bool hover;
        private readonly MotionValue knobT = new MotionValue(0f);
        private readonly MotionValue hoverT = new MotionValue(0f);

        public event EventHandler CheckedChanged;

        public bool Checked
        {
            get { return isOn; }
            set
            {
                if (isOn == value) return;
                isOn = value;
                AnimateKnob(true);
                Invalidate();
                EventHandler h = CheckedChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        private void AnimateKnob(bool animate)
        {
            float target = isOn ? 1f : 0f;
            if (animate && Motion.CanAnimate(this))
            {
                if (knobT.To(target, 190f, MotionEase.OutCubic)) Motion.Pump(this);
            }
            else knobT.Snap(target);
        }

        public ToggleSwitch()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Size = new Size(Theme.SwitchW, Theme.SwitchH);
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        public void ApplyTheme() { Invalidate(); }

        internal override UiaInfo UiaDescribe()
        {
            UiaInfo i = new UiaInfo(UiaControlType.CheckBox);
            i.Name = UiaName(Text);
            i.HelpText = AccessibleDescription ?? "";
            i.Patterns = UiaPatterns.Toggle;
            i.Enabled = Enabled;
            i.ToggleState = isOn ? 1 : 0;
            i.KeyboardFocusable = Enabled && Visible && TabStop;
            return i;
        }

        internal override bool UiaToggleAction()
        {
            if (!Enabled) return false;
            if (CanFocus) Focus();
            Checked = !Checked;
            return true;
        }

        internal override void UiaFocusAction() { if (CanFocus) Focus(); }

        public bool StepMotion(double now)
        {
            bool live = false;
            live |= knobT.Step(now);
            live |= hoverT.Step(now);
            if (live) Invalidate();
            return live;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            if (!Enabled) return;
            hover = true;
            if (hoverT.To(1f, 140f, MotionEase.OutCubic)) Motion.Pump(this);
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hover = false;
            base.OnMouseLeave(e);
            if (hoverT.To(0f, 140f, MotionEase.OutCubic)) Motion.Pump(this);
            Invalidate();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            if (!Enabled)
            {
                hover = false;
                hoverT.Snap(0f);
            }
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!Enabled) return;
            Focus();
            Checked = !Checked;
        }

        protected override bool IsInputKey(Keys keyData)
        {
            if (keyData == Keys.Space) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space && Enabled)
            {
                Checked = !Checked;
                e.Handled = true;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Surface);

            SwitchDraw.Draw(g, this, new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f),
                knobT.Value, hoverT.Value, Enabled, Focused);
        }
    }

    // ---- thin progress bar ----------------------------------------------

    // Self-painted progress for the update card. Value is per-mille (0..1000),
    // not a percentage: the download callback fires on the worker thread and a
    // whole percent would visibly jump between repaints on a fast mirror.
    internal class ProgressBar : Control, IThemed, IMotionHost
    {
        private int value;
        private readonly MotionValue shown = new MotionValue(0f);

        public int Value
        {
            get { return value; }
            set
            {
                int v = Math.Max(0, Math.Min(1000, value));
                if (v == this.value) return;
                this.value = v;
                float target = v / 1000f;
                if (Motion.CanAnimate(this))
                {
                    // The download callback arrives in 150 ms slices; easing
                    // the fill over that gap keeps the bar moving continuously
                    // instead of hopping between whole-percent steps.
                    if (shown.To(target, 210f, MotionEase.OutCubic)) Motion.Pump(this);
                }
                else shown.Snap(target);
                Invalidate();
            }
        }

        internal override UiaInfo UiaDescribe()
        {
            UiaInfo i = new UiaInfo(UiaControlType.ProgressBar);
            i.Name = UiaName("");
            i.HelpText = AccessibleDescription ?? "";
            i.Patterns = UiaPatterns.RangeValue;
            i.Enabled = Enabled;
            i.IsReadOnly = true;
            i.RangeValue = value;
            i.RangeMinimum = 0;
            i.RangeMaximum = 1000;
            i.RangeSmallChange = 1;
            i.RangeLargeChange = 100;
            return i;
        }

        public bool StepMotion(double now)
        {
            bool live = shown.Step(now);
            if (live) Invalidate();
            return live;
        }

        public ProgressBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            // 6 design pixels. Set on handle creation rather than here: DeviceDpi
            // is not reliable before the control has a handle, and using the raw
            // 6 left the bar visibly thinner than everything around it at 150%.
            Height = 6;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int want = Gfx.S(this, 6);
            if (Height != want) Height = want;
        }

        public void ApplyTheme()
        {
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs pevent)
        {
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Surface);

            float rad = Math.Min(Height / 2f, Gfx.S(this, 3));
            Gfx.FillRound(g, new RectangleF(0, 0, Width, Height), rad, Theme.Border);
            float frac = Gfx.Clamp01(shown.Value);
            if (frac <= 0f) return;
            float w = Width * frac;
            if (w < Height) w = Math.Min(Height, Width);
            if (w > Width) w = Width;
            Gfx.FillRound(g, new RectangleF(0, 0, w, Height), rad, Theme.Accent);
        }
    }

    // ---- left nav rail --------------------------------------------------

    internal class NavRail : Control, IThemed, IMotionHost
    {
        // The bottom card is the rotation switch: state on the first line
        // (dot + "Rotating" / "Paused"), the action it performs on the second
        // ("Click to pause" / "Click to resume"). Clicking anywhere on the card
        // toggles rotation, so the state and the control that changes it are
        // one object, and the overview's two big buttons stay the page's only
        // primary actions.
        public const int CardH = 56;
        public const int ButtonY = 10;
        public const int ButtonH = 38;

        private string[] items = new string[0];
        private IconKind[] icons = new IconKind[0];
        private bool[] itemEnabled = new bool[0];
        private int selected;
        private string disabledHint = "";
        private int hotIndex = -1;
        private int hintIndex = -1;
        private HoverTip hoverTip;
        private bool hotCard;
        private bool cardDown;
        private Rectangle cardRect;
        private readonly System.Collections.Generic.List<Rectangle> itemRects =
            new System.Collections.Generic.List<Rectangle>();

        private bool rotating = true;
        private string pauseText = "";
        private BtnKind buttonKind = BtnKind.Secondary;
        // The selected fill glides between rail items instead of hopping.
        private readonly MotionValue selPos = new MotionValue(0f);
        private readonly MotionValue itemHotT = new MotionValue(0f);
        private readonly MotionValue cardHoverT = new MotionValue(0f);
        private readonly MotionValue cardPressT = new MotionValue(0f);
        private readonly MotionValue rotT = new MotionValue(1f);

        public event EventHandler SelectedIndexChanged;
        public event EventHandler PauseClicked;

        // Kept in step by the host for diagnostics and future captions.
        public string DotCaption = "";
        public string Countdown = "";
        public string CountdownCaption = "";
        // The rail has two kinds of accessible children; their stable names
        // come from Loc so a live language switch renames them with the UI.
        public string PauseAccessibleName = "";
        private UiaNavItem[] uiaNavItems = new UiaNavItem[0];
        private UiaPauseCard uiaPauseCard;

        private sealed class UiaNavItem : UiaVirtualElement
        {
            private readonly NavRail rail;
            private readonly int index;
            internal UiaNavItem(NavRail rail, int index) : base(rail) { this.rail = rail; this.index = index; }
            internal override UiaInfo UiaDescribe()
            {
                if (index < 0 || index >= rail.items.Length) return null;
                UiaInfo i = new UiaInfo(UiaControlType.TabItem);
                i.Name = rail.items[index];
                i.HelpText = rail.IsItemEnabled(index) ? "" : rail.disabledHint;
                i.Patterns = UiaPatterns.SelectionItem;
                i.Selected = rail.selected == index;
                i.Enabled = rail.Enabled && rail.IsItemEnabled(index);
                i.KeyboardFocusable = rail.Enabled && rail.IsItemEnabled(index) && rail.Visible;
                return i;
            }
            internal override Rectangle UiaBounds()
            {
                if (index >= 0 && index < rail.itemRects.Count) return rail.RectangleToScreen(rail.itemRects[index]);
                return rail.RectangleToScreen(rail.ClientRectangle);
            }
            internal override bool UiaSelect()
            {
                if (!rail.Enabled || !rail.IsItemEnabled(index)
                    || index < 0 || index >= rail.items.Length) return false;
                if (rail.CanFocus) rail.Focus();
                if (rail.SelectedIndex != index) rail.SelectedIndex = index;
                return true;
            }
            internal override void UiaFocus() { if (rail.CanFocus) rail.Focus(); }
            internal override bool UiaHasFocus() { return rail.selected == index && UiaProvider.IsFocused(rail); }
        }

        private sealed class UiaPauseCard : UiaVirtualElement
        {
            private readonly NavRail rail;
            internal UiaPauseCard(NavRail rail) : base(rail) { this.rail = rail; }
            internal override UiaInfo UiaDescribe()
            {
                UiaInfo i = new UiaInfo(UiaControlType.CheckBox);
                string help = rail.dotCaptionText();
                i.Name = string.IsNullOrEmpty(rail.PauseAccessibleName) ? rail.PauseText : rail.PauseAccessibleName;
                i.HelpText = help;
                i.Patterns = UiaPatterns.Toggle;
                i.Enabled = rail.Enabled;
                i.ToggleState = rail.rotating ? 1 : 0;
                i.KeyboardFocusable = rail.Enabled && rail.Visible;
                return i;
            }
            internal override Rectangle UiaBounds() { return rail.RectangleToScreen(rail.cardRect); }
            internal override bool UiaToggle()
            {
                if (!rail.Enabled) return false;
                if (rail.CanFocus) rail.Focus();
                rail.RaisePauseClicked();
                return true;
            }
            internal override void UiaFocus() { if (rail.CanFocus) rail.Focus(); }
            internal override bool UiaHasFocus() { return UiaProvider.IsFocused(rail); }
        }

        private string dotCaptionText()
        {
            string state = string.IsNullOrEmpty(pauseText) ? (rotating ? Loc.T("rail.rotating") : Loc.T("rail.paused")) : pauseText;
            string hint = string.IsNullOrEmpty(CountdownCaption) ? (rotating ? Loc.T("rail.click.pause") : Loc.T("rail.click.resume")) : CountdownCaption;
            return state + " · " + hint;
        }

        private void RaisePauseClicked()
        {
            EventHandler h = PauseClicked;
            if (h != null) h(this, EventArgs.Empty);
        }

        internal override UiaInfo UiaDescribe()
        {
            UiaInfo i = new UiaInfo(UiaControlType.Group);
            i.Name = UiaName("");
            i.HelpText = AccessibleDescription ?? "";
            i.Patterns = UiaPatterns.Selection;
            i.Enabled = Enabled;
            i.IsSelectionRequired = items.Length > 0;
            return i;
        }

        internal override IList<IUiaElement> UiaVirtualChildren()
        {
            if (uiaNavItems.Length < items.Length)
            {
                UiaNavItem[] grown = new UiaNavItem[items.Length];
                Array.Copy(uiaNavItems, grown, uiaNavItems.Length);
                uiaNavItems = grown;
            }
            List<IUiaElement> list = new List<IUiaElement>(items.Length + 1);
            for (int k = 0; k < items.Length; k++)
            {
                if (uiaNavItems[k] == null) uiaNavItems[k] = new UiaNavItem(this, k);
                list.Add(uiaNavItems[k]);
            }
            if (uiaPauseCard == null) uiaPauseCard = new UiaPauseCard(this);
            list.Add(uiaPauseCard);
            return list;
        }

        internal override IList<IUiaElement> UiaSelectedElements()
        {
            List<IUiaElement> one = new List<IUiaElement>();
            if (selected >= 0 && selected < items.Length)
            {
                if (uiaNavItems.Length < items.Length)
                {
                    UiaNavItem[] grown = new UiaNavItem[items.Length];
                    Array.Copy(uiaNavItems, grown, uiaNavItems.Length);
                    uiaNavItems = grown;
                }
                if (uiaNavItems[selected] == null) uiaNavItems[selected] = new UiaNavItem(this, selected);
                one.Add(uiaNavItems[selected]);
            }
            return one;
        }

        public NavRail()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Width = Theme.RailW;
            Height = 400;
        }

        public bool Rotating
        {
            get { return rotating; }
            set
            {
                if (rotating == value) return;
                rotating = value;
                float target = rotating ? 1f : 0f;
                if (Motion.CanAnimate(this))
                {
                    if (rotT.To(target, 240f, MotionEase.OutCubic)) Motion.Pump(this);
                }
                else rotT.Snap(target);
                Invalidate();
            }
        }

        public string PauseText
        {
            get { return pauseText; }
            set { pauseText = value ?? ""; Invalidate(); }
        }

        public bool StepMotion(double now)
        {
            bool live = false;
            live |= selPos.Step(now);
            live |= itemHotT.Step(now);
            live |= cardHoverT.Step(now);
            live |= cardPressT.Step(now);
            live |= rotT.Step(now);
            if (live) Invalidate();
            return live;
        }

        public BtnKind ButtonKind
        {
            get { return buttonKind; }
            set { buttonKind = value; }
        }

        public string[] Items
        {
            get { return items; }
            set
            {
                items = value ?? new string[0];
                if (itemEnabled.Length != items.Length)
                {
                    bool[] next = new bool[items.Length];
                    for (int i = 0; i < next.Length; i++)
                        next[i] = i < itemEnabled.Length ? itemEnabled[i] : true;
                    itemEnabled = next;
                }
                LayoutChildren();
                selPos.Snap(Math.Max(0, Math.Min(selected, Math.Max(0, items.Length - 1))));
                Invalidate();
            }
        }

        public void SetItemEnabled(int index, bool enabled)
        {
            if (index < 0 || index >= items.Length) return;
            if (itemEnabled.Length != items.Length)
            {
                bool[] grown = new bool[items.Length];
                for (int i = 0; i < grown.Length; i++) grown[i] = true;
                itemEnabled = grown;
            }
            if (itemEnabled[index] == enabled) return;
            itemEnabled[index] = enabled;
            if (!enabled && hotIndex == index) HideHoverHint();
            Invalidate();
        }

        public bool IsItemEnabled(int index)
        {
            if (index < 0 || index >= items.Length) return false;
            return index >= itemEnabled.Length || itemEnabled[index];
        }

        public string DisabledHint
        {
            get { return disabledHint ?? ""; }
            set { disabledHint = value ?? ""; }
        }

        private void ShowHoverHint(int index)
        {
            if (index < 0 || index >= itemRects.Count || string.IsNullOrEmpty(disabledHint)) return;
            if (hoverTip == null) hoverTip = new HoverTip();
            Rectangle r = RectangleToScreen(itemRects[index]);
            hoverTip.ShowHint(disabledHint, r, this);
        }

        private void HideHoverHint()
        {
            hintIndex = -1;
            if (hoverTip != null) hoverTip.HideHint();
        }

        public IconKind[] Icons
        {
            get { return icons; }
            set { icons = value ?? new IconKind[0]; Invalidate(); }
        }

        public int SelectedIndex
        {
            get { return selected; }
            set
            {
                int v = items.Length == 0 ? 0 : Math.Max(0, Math.Min(items.Length - 1, value));
                if (v == selected) return;
                selected = v;
                if (Motion.CanAnimate(this))
                {
                    if (selPos.To(v, 260f, MotionEase.OutCubic)) Motion.Pump(this);
                }
                else selPos.Snap(v);
                Invalidate();
                EventHandler h = SelectedIndexChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        public void ApplyTheme()
        {
            BackColor = Theme.FormBack;
            ForeColor = Theme.Fore;
            Invalidate();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            LayoutChildren();
        }

        public void LayoutChildren()
        {
            int top = Gfx.S(this, 16);
            int itemH = Gfx.S(this, Theme.RailItemH);
            int gap = Gfx.S(this, 3);
            int side = Gfx.S(this, 12);
            itemRects.Clear();
            for (int i = 0; i < items.Length; i++)
            {
                itemRects.Add(new Rectangle(side, top + i * (itemH + gap),
                    Math.Max(0, Width - side * 2), itemH));
            }

            int cardH = Gfx.S(this, CardH);
            cardRect = new Rectangle(side, Math.Max(0, Height - Gfx.S(this, 12) - cardH),
                Math.Max(0, Width - side * 2), cardH);
        }

        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            LayoutChildren();
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx = Hit(e.Location);
            bool card = cardRect.Contains(e.Location);
            if (idx != hotIndex || card != hotCard)
            {
                bool indexChanged = idx != hotIndex;
                hotIndex = idx;
                hotCard = card;
                bool usable = idx >= 0 && IsItemEnabled(idx);
                Cursor = (usable || card) ? Cursors.Hand : Cursors.Default;
                if (idx >= 0 && !IsItemEnabled(idx))
                {
                    if (hintIndex != idx) ShowHoverHint(idx);
                    hintIndex = idx;
                }
                else
                {
                    HideHoverHint();
                }
                if (indexChanged)
                {
                    itemHotT.Snap(0f);
                    if (usable && Motion.CanAnimate(this))
                    {
                        itemHotT.To(1f, 140f, MotionEase.OutCubic);
                        Motion.Pump(this);
                    }
                }
                if (cardHoverT.To(card ? 1f : 0f, 140f, MotionEase.OutCubic)) Motion.Pump(this);
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hotIndex = -1;
            hotCard = false;
            cardDown = false;
            HideHoverHint();
            Cursor = Cursors.Default;
            itemHotT.Snap(0f);
            cardHoverT.To(0f, 140f, MotionEase.OutCubic);
            cardPressT.To(0f, 120f, MotionEase.OutCubic);
            Motion.Pump(this);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (cardRect.Contains(e.Location))
            {
                cardDown = true;
                if (cardPressT.To(1f, 70f, MotionEase.OutCubic)) Motion.Pump(this);
                Invalidate();
                return;
            }
            int idx = Hit(e.Location);
            if (idx >= 0 && IsItemEnabled(idx)) SelectedIndex = idx;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!cardDown) return;
            cardDown = false;
            cardPressT.To(0f, 130f, MotionEase.OutCubic);
            Motion.Pump(this);
            Invalidate();
            if (cardRect.Contains(e.Location))
            {
                RaisePauseClicked();
            }
        }

        private int Hit(Point p)
        {
            for (int i = 0; i < itemRects.Count; i++)
            {
                if (itemRects[i].Contains(p)) return i;
            }
            return -1;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.FormBack);

            Font f = Theme.UiFont(this, Theme.FsBody);
            Font fBold = Theme.UiFont(Theme.FsBody, Theme.WeightSemiBold, DeviceDpi);
            float rad = Gfx.S(this, Theme.RadRailItem);

            int count = itemRects.Count;
            float spos = count > 0 ? Math.Max(0f, Math.Min(count - 1f, selPos.Value)) : 0f;
            if (count > 0)
            {
                int a = (int)Math.Floor(spos);
                if (a < 0) a = 0;
                if (a > count - 1) a = count - 1;
                int b = Math.Min(count - 1, a + 1);
                RectangleF sa = itemRects[a];
                RectangleF sb = itemRects[b];
                RectangleF slide = Gfx.LerpRect(sa, sb, spos - a);
                Gfx.FillRound(g, slide, rad, Theme.AccentSoft);
            }

            for (int i = 0; i < itemRects.Count; i++)
            {
                Rectangle rc = itemRects[i];
                float sw = 1f - Math.Min(1f, Math.Abs(i - spos));
                bool itemOn = IsItemEnabled(i);
                float hv = (i == hotIndex && itemOn) ? Gfx.Clamp01(itemHotT.Value) : 0f;
                if (sw <= 0.01f && hv > 0.001f)
                    Gfx.FillRound(g, rc, rad, Gfx.Fade(Theme.Hover, hv));

                Color ink = !itemOn ? Theme.DisabledText
                    : Gfx.Mix(Theme.ForeMuted, Theme.Fore, Math.Max(sw, hv));
                Color iconInk = !itemOn ? Theme.DisabledText : Gfx.Mix(ink, Theme.AccentText, sw);
                int iconS = Gfx.S(this, 17);
                if (i < icons.Length)
                {
                    IconPainter.Draw(g, icons[i],
                        new RectangleF(rc.X + Gfx.S(this, 12), rc.Y + (rc.Height - iconS) / 2f, iconS, iconS),
                        iconInk, Math.Max(1f, Gfx.Scale(this) * 1.5f));
                }
                Gfx.Text(g, i < items.Length ? items[i] : "", i == selected ? fBold : f, ink,
                    new Rectangle(rc.X + Gfx.S(this, 12) + iconS + Gfx.S(this, 10), rc.Y,
                        Math.Max(0, rc.Width - iconS - Gfx.S(this, 34)), rc.Height),
                    Gfx.Ellipsis(Gfx.LeftMid));
            }

            // Rotation card at the foot of the rail: state, action hint and the
            // glyph of the action a click performs.
            float cRad = Gfx.S(this, Theme.RadRailCard);
            RectangleF cr = new RectangleF(cardRect.X + 0.5f, cardRect.Y + 0.5f,
                Math.Max(0, cardRect.Width - 1f), Math.Max(0, cardRect.Height - 1f));
            // Live rotation reads green, paused reads red. The safelight accent
            // stays on actions and selection; state is its own semantic pair.
            float rv = Gfx.Clamp01(rotT.Value);
            Color stateColor = Gfx.Mix(Theme.Warn, Theme.Ok, rv);
            float heat = Math.Max(Gfx.Clamp01(cardHoverT.Value), Gfx.Clamp01(cardPressT.Value));
            Gfx.FillRound(g, cr, cRad, Gfx.Mix(Theme.Surface, Theme.Hover, heat));
            Gfx.FillRound(g, cr, cRad, Gfx.Fade(stateColor, 22f / 255f));
            Gfx.StrokeRound(g, cr, cRad, stateColor, 1f);

            int px = cardRect.X + Gfx.S(this, 13);
            int dot = Gfx.S(this, 8);
            int line1Y = cardRect.Y + Gfx.S(this, 9);
            using (SolidBrush b = new SolidBrush(stateColor))
            {
                g.FillEllipse(b, px, line1Y + (Gfx.S(this, 20) - dot) / 2f, dot, dot);
            }
            string state = DotCaption.Length > 0 ? DotCaption : pauseText;
            int iconW = Gfx.S(this, 14);
            int iconX = cardRect.Right - Gfx.S(this, 13) - iconW;
            Font fs = Theme.UiFont(Theme.FsBodySm, Theme.WeightSemiBold, DeviceDpi);
            Gfx.Text(g, state, fs, stateColor,
                new Rectangle(px + dot + Gfx.S(this, 8), line1Y,
                    Math.Max(0, iconX - Gfx.S(this, 8) - (px + dot + Gfx.S(this, 8))), Gfx.S(this, 20)),
                Gfx.Ellipsis(Gfx.LeftMid));
            RectangleF iconRect = new RectangleF(iconX, line1Y + (Gfx.S(this, 20) - iconW) / 2f, iconW, iconW);
            float strokeW = Math.Max(1f, Gfx.Scale(this) * 1.5f);
            if (rv > 0.02f) IconPainter.Draw(g, IconKind.Pause, iconRect, Gfx.Fade(stateColor, rv), strokeW);
            if (rv < 0.98f) IconPainter.Draw(g, IconKind.Play, iconRect, Gfx.Fade(stateColor, 1f - rv), strokeW);

            if (CountdownCaption.Length > 0)
            {
                Gfx.Text(g, CountdownCaption, Theme.UiFont(this, Theme.FsCap), Theme.ForeMuted,
                    new Rectangle(px, cardRect.Y + Gfx.S(this, 29),
                        Math.Max(0, cardRect.Width - Gfx.S(this, 24)), Gfx.S(this, 18)),
                    Gfx.Ellipsis(Gfx.LeftMid));
            }

            // separator on the right edge
            Gfx.Line(g, Width - 0.5f, 0, Width - 0.5f, Height, Theme.Border, 1f);
        }
    }

    // Borderless, non-activating hover hint. The Shim ToolTip stores captions
    // but has no popup, so this is painted by us. Anchored to the rectangle the
    // caller passes (a row, card or control), never to the pointer: it sits
    // below that rect with an 8px gap, flips above when there is no room and
    // clamps into the working area. It only appears after the pointer has
    // rested for the system hover time; moving beyond the drag threshold
    // restarts the wait. Long text wraps at an explicit 360px column. One
    // tooltip exists per window at a time; mouse down, wheel, key presses,
    // page switches, modal dialogs and host moves/deactivation hide it at once,
    // and a watchdog guarantees the fade-out can never leave it on screen.
    internal class HoverTip : Form, IMotionHost
    {
        private const int FadeInMs = 160;
        private const int FadeOutMs = 140;
        private const int WrapDesignW = 360;
        private const int LongChars = 48;
        private const int PadXDesign = 8;
        private const int PadYDesign = 4;
        private const int RadiusDesign = 8;
        private const int GapDesign = 8;
        private const int ShadowDesign = 5;
        private const uint SPI_GETMOUSEHOVERTIME = 0x0066;
        private const int SM_CXDRAG = 68;
        private const int SM_CYDRAG = 69;

        [DllImport("user32.dll")]
        private static extern bool SystemParametersInfo(uint action, uint param, out int value, uint winIni);
        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);

        private static readonly List<HoverTip> live = new List<HoverTip>();
        private static HoverTip active;

        private string text = "";
        private string lastText = "";
        private Rectangle lastAnchor;
        private bool hasAnchor;
        private bool fadingOut;
        private bool pending;
        private Point stablePos;
        private int stableSince;
        private int fadeStarted;
        private System.Windows.Forms.Timer watch;
        private Form attachedForm;
        private readonly MotionValue alpha = new MotionValue(0f);

        public HoverTip()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            UiaPassive = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            live.Add(this);
        }

        // Layered so the alpha fade is a window attribute, and click-through so
        // the hint itself never steals the hover it belongs to.
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Win32.WS_EX_LAYERED | Win32.WS_EX_TRANSPARENT
                    | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOOLWINDOW;
                return cp;
            }
        }

        internal override UiaInfo UiaDescribe()
        {
            UiaInfo i = new UiaInfo(UiaControlType.ToolTip);
            i.Name = text ?? "";
            return i;
        }

        // Every transient hint goes away immediately on user input or when a
        // menu / modal dialog opens.
        internal static void HideAll()
        {
            if (live.Count == 0) return;
            HoverTip[] snap = live.ToArray();
            for (int i = 0; i < snap.Length; i++)
            {
                try { snap[i].ForceHide(); } catch { }
            }
        }

        public void ShowHint(string value, Rectangle anchor, Control dpiFrom)
        {
            text = value ?? "";
            if (text.Length == 0) { HideHint(); return; }
            if (dpiFrom != null && dpiFrom.DeviceDpi > 0) SetDeviceDpi(dpiFrom.DeviceDpi);
            AttachForm(dpiFrom != null ? dpiFrom.FindForm() : null);
            bool same = hasAnchor && anchor == lastAnchor && text == lastText;
            lastAnchor = anchor;
            lastText = text;
            if (Visible && !fadingOut && same && alpha.Value >= 0.999f) return;
            HideOthers();

            if (Visible || Program.DiagnosticRun)
            {
                pending = false;
                Present();
                return;
            }
            // Rest until the system hover time before showing; the tick below
            // restarts the wait whenever the pointer moves beyond drag tolerance.
            Win32.POINT p;
            stablePos = Win32.GetCursorPos(out p) ? new Point(p.X, p.Y) : Point.Empty;
            stableSince = Environment.TickCount;
            pending = true;
            EnsureWatch();
        }

        public void HideHint()
        {
            pending = false;
            if (!Visible)
            {
                StopWatchIfIdle();
                return;
            }
            if (fadingOut) return;
            if (Motion.Reduced)
            {
                ForceHide();
                return;
            }
            fadingOut = true;
            fadeStarted = Environment.TickCount;
            if (alpha.To(0f, FadeOutMs, MotionEase.Linear)) Motion.Pump(this);
            else ForceHide();
            EnsureWatch();
        }

        private static int HoverDelayMs()
        {
            int t = 400;
            try { if (!SystemParametersInfo(SPI_GETMOUSEHOVERTIME, 0, out t, 0)) t = 400; }
            catch { t = 400; }
            if (t < 100) t = 100;
            if (t > 2000) t = 2000;
            return t;
        }

        private static int DragThreshold()
        {
            int a = 4;
            try
            {
                int x = GetSystemMetrics(SM_CXDRAG);
                int y = GetSystemMetrics(SM_CYDRAG);
                a = Math.Max(x, y);
            }
            catch { }
            return a < 3 ? 3 : a;
        }

        private void EnsureWatch()
        {
            if (watch == null)
            {
                watch = new System.Windows.Forms.Timer();
                watch.Interval = 30;
                watch.Tick += delegate { OnWatchTick(); };
            }
            if (!watch.Enabled) watch.Start();
        }

        private void StopWatchIfIdle()
        {
            if (watch != null && !pending && !fadingOut && watch.Enabled) watch.Stop();
        }

        private void OnWatchTick()
        {
            if (pending)
            {
                Win32.POINT p;
                Point cur = Win32.GetCursorPos(out p) ? new Point(p.X, p.Y) : stablePos;
                int thr = DragThreshold();
                if (Math.Abs(cur.X - stablePos.X) > thr || Math.Abs(cur.Y - stablePos.Y) > thr)
                {
                    stablePos = cur;
                    stableSince = Environment.TickCount;
                }
                else if (unchecked(Environment.TickCount - stableSince) >= HoverDelayMs())
                {
                    Form f = attachedForm;
                    if (f != null && (f.IsDisposed || !f.Visible || !f.Enabled
                        || f.WindowState == FormWindowState.Minimized))
                    {
                        ForceHide();
                        return;
                    }
                    pending = false;
                    Present();
                }
            }
            if (fadingOut && unchecked(Environment.TickCount - fadeStarted) > FadeOutMs + 250)
            {
                ForceHide();
            }
            StopWatchIfIdle();
        }

        private void Present()
        {
            if (text.Length == 0) return;
            if (active != null && !ReferenceEquals(active, this)) active.ForceHide();
            active = this;
            Font f = Theme.UiFont(this, Theme.FsCardNote);
            int maxW = Gfx.S(this, WrapDesignW);
            Size one = TextRenderer.MeasureText(text, f, new Size(10000, 0),
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            bool longText = text.Length > LongChars || one.Width > maxW;
            Size measured = longText
                ? TextRenderer.MeasureText(text, f, new Size(maxW, 0),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix)
                : one;
            int padX = Gfx.S(this, PadXDesign), padY = Gfx.S(this, PadYDesign);
            int cardW = Math.Max(1, measured.Width) + padX * 2;
            int cardH = Math.Max(1, measured.Height) + padY * 2;
            int shadow = Gfx.S(this, ShadowDesign);
            int drop = Math.Max(1, shadow / 2);
            int gap = Gfx.S(this, GapDesign);
            Rectangle wa = Screen.FromRectangle(lastAnchor).WorkingArea;
            int cardX = lastAnchor.Left + (lastAnchor.Width - cardW) / 2;
            if (cardX + cardW > wa.Right) cardX = wa.Right - cardW;
            if (cardX < wa.Left) cardX = wa.Left;
            int cardY = lastAnchor.Bottom + gap;
            if (cardY + cardH > wa.Bottom) cardY = lastAnchor.Top - gap - cardH;
            if (cardY + cardH > wa.Bottom) cardY = wa.Bottom - cardH;
            if (cardY < wa.Top) cardY = wa.Top;
            Bounds = new Rectangle(cardX - shadow, cardY - shadow,
                cardW + shadow * 2, cardH + shadow * 2 + drop);
            hasAnchor = true;
            fadingOut = false;
            if (!Visible)
            {
                alpha.Snap(0f);
                IntPtr created = Handle;
                if (created != IntPtr.Zero) ApplyAlpha();
                Show();
            }
            if (Motion.Reduced) alpha.Snap(1f);
            else if (alpha.To(1f, FadeInMs, MotionEase.OutCubic)) Motion.Pump(this);
            ApplyAlpha();
            Invalidate();
        }

        private void ForceHide()
        {
            pending = false;
            fadingOut = false;
            hasAnchor = false;
            if (watch != null && watch.Enabled) watch.Stop();
            if (alpha.Active) alpha.Snap(0f);
            Motion.Forget(this);
            if (IsHandleCreated) ApplyAlpha();
            if (Visible) Hide();
            DetachForm();
            if (ReferenceEquals(active, this)) active = null;
        }

        private void HideOthers()
        {
            if (live.Count == 0) return;
            HoverTip[] snap = live.ToArray();
            for (int i = 0; i < snap.Length; i++)
            {
                if (ReferenceEquals(snap[i], this)) continue;
                try { snap[i].ForceHide(); } catch { }
            }
        }

        private void AttachForm(Form f)
        {
            if (ReferenceEquals(attachedForm, f)) return;
            DetachForm();
            attachedForm = f;
            if (f == null) return;
            f.Deactivate += HostStateChanged;
            f.VisibleChanged += HostStateChanged;
            f.LocationChanged += HostStateChanged;
            f.Resize += HostStateChanged;
            f.FormClosing += HostClosing;
        }

        private void DetachForm()
        {
            Form f = attachedForm;
            if (f == null) return;
            attachedForm = null;
            f.Deactivate -= HostStateChanged;
            f.VisibleChanged -= HostStateChanged;
            f.LocationChanged -= HostStateChanged;
            f.Resize -= HostStateChanged;
            f.FormClosing -= HostClosing;
        }

        private void HostStateChanged(object sender, EventArgs e) { ForceHide(); }
        private void HostClosing(object sender, FormClosingEventArgs e) { ForceHide(); }

        private void ApplyAlpha()
        {
            if (!IsHandleCreated) return;
            byte a = (byte)Math.Round(Math.Max(0f, Math.Min(1f, alpha.Value)) * 255f);
            Win32.SetLayeredWindowAttributes(Handle, 0, a, Win32.LWA_ALPHA);
        }

        public bool StepMotion(double now)
        {
            bool live = alpha.Step(now);
            ApplyAlpha();
            if (!live)
            {
                if (fadingOut) ForceHide();
                return false;
            }
            if (fadingOut && !alpha.Active)
            {
                ForceHide();
                return false;
            }
            if (!fadingOut && !alpha.Active && alpha.Value >= 0.999f) return false;
            return true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.FormBack);
            int m = Gfx.S(this, ShadowDesign);
            int drop = Math.Max(1, m / 2);
            RectangleF card = new RectangleF(m, m, Math.Max(1, Width - 2 * m),
                Math.Max(1, Height - 2 * m - drop));
            float rad = Gfx.S(this, RadiusDesign);
            // Light elevation shadow in the form's own wall colour, then the
            // overlay card: 8px corner radius, menu surface, hairline border.
            Gfx.FillRound(g, new RectangleF(m - 2, m + drop, card.Width + 4, card.Height + drop),
                rad + 2, Gfx.Mix(Theme.FormBack, Color.Black, 0.06f));
            Gfx.FillRound(g, new RectangleF(m - 1, m + 1, card.Width + 2, card.Height + drop - 1),
                rad + 1, Gfx.Mix(Theme.FormBack, Color.Black, 0.14f));
            Gfx.FillRound(g, card, rad, Theme.MenuBack);
            Gfx.StrokeRound(g, card, rad, Theme.Border, 1f);
            int padX = Gfx.S(this, PadXDesign), padY = Gfx.S(this, PadYDesign);
            Gfx.Text(g, text, Theme.UiFont(this, Theme.FsCardNote), Theme.MenuFore,
                new Rectangle((int)card.X + padX, (int)card.Y + padY,
                    Math.Max(1, (int)card.Width - padX * 2),
                    Math.Max(1, (int)card.Height - padY * 2)),
                Gfx.LeftTop);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                live.Remove(this);
                if (ReferenceEquals(active, this)) active = null;
                DetachForm();
                if (watch != null)
                {
                    try { watch.Stop(); watch.Dispose(); } catch { }
                    watch = null;
                }
            }
            base.Dispose(disposing);
        }
    }

    // ---- setting row reset affordance -----------------------------------

    // Small circular-arrow button for a setting row. It stays transparent
    // until the row is hovered or the button focused, keeps its Tab stop and
    // UIA entry at all times, explains itself with a hover tip and offers the
    // reset menu on right click / Shift+F10.
    internal sealed class ResetButton : Control, IThemed, IMotionHost
    {
        private bool shown;
        private bool hover;
        private bool down;
        private readonly MotionValue hoverT = new MotionValue(0f);
        private HoverTip tip;

        public string TipText = "";
        public string DefaultWords = "";
        public string RowTitle = "";
        public event EventHandler ResetRequested;

        public ResetButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = true;
            Cursor = Cursors.Hand;
        }

        public bool Hovered { get { return hover; } }

        public void ApplyTheme() { Invalidate(); }

        // Unmodified rows carry no reset button at all: hiding the control takes
        // it out of the Tab order and the UIA tree as well as off the paint.
        public void SetAvailable(bool value)
        {
            if (Visible == value) return;
            Visible = value;
            if (!value)
            {
                shown = false;
                hover = false;
                down = false;
                HideTip();
            }
            Invalidate();
        }

        public void SetShown(bool value)
        {
            if (shown == value) return;
            shown = value;
            if (!shown && !hover && !Focused)
            {
                down = false;
                HideTip();
            }
            Invalidate();
        }

        internal override UiaInfo UiaDescribe()
        {
            UiaInfo i = new UiaInfo(UiaControlType.Button);
            i.Name = string.IsNullOrEmpty(TipText) ? (AccessibleName ?? "") : TipText;
            i.HelpText = AccessibleDescription ?? "";
            i.Patterns = UiaPatterns.Invoke;
            i.Enabled = Enabled;
            i.KeyboardFocusable = Enabled && Visible && TabStop;
            return i;
        }

        internal override bool UiaInvokeAction()
        {
            if (!Enabled) return false;
            if (CanFocus) Focus();
            RaiseReset();
            return true;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            hover = true;
            if (hoverT.To(1f, 140f, MotionEase.OutCubic)) Motion.Pump(this);
            ShowTip();
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hover = false;
            down = false;
            HideTip();
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!Enabled) return;
            Focus();
            if (e.Button == MouseButtons.Right)
            {
                ShowMenu(true);
                return;
            }
            if (e.Button == MouseButtons.Left)
            {
                down = true;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!down) return;
            down = false;
            Invalidate();
            if (Enabled && ClientRectangle.Contains(e.Location)) RaiseReset();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!Enabled) return;
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
            {
                RaiseReset();
                e.Handled = true;
            }
            else if (e.Shift && e.KeyCode == Keys.F10)
            {
                ShowMenu(false);
                e.Handled = true;
            }
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            down = false;
            Invalidate();
        }

        private void RaiseReset()
        {
            EventHandler h = ResetRequested;
            if (h != null) h(this, EventArgs.Empty);
        }

        private void ShowTip()
        {
            if (string.IsNullOrEmpty(TipText)) return;
            if (tip == null) tip = new HoverTip();
            tip.ShowHint(TipText, RectangleToScreen(ClientRectangle), this);
        }

        private void HideTip()
        {
            if (tip != null) tip.HideHint();
        }

        private void ShowMenu(bool atPointer)
        {
            if (string.IsNullOrEmpty(DefaultWords)) return;
            HoverTip.HideAll();
            string item = Loc.F("gen.reset.menu", DefaultWords);
            Point at;
            if (atPointer)
            {
                Win32.POINT p;
                at = Win32.GetCursorPos(out p) ? new Point(p.X, p.Y) : RectangleToScreen(ClientRectangle).Location;
            }
            else
            {
                Rectangle r = RectangleToScreen(ClientRectangle);
                at = new Point(r.Left, r.Bottom + Gfx.S(this, 4));
            }
            ResetMenuForm menu = new ResetMenuForm(item, delegate { RaiseReset(); });
            menu.ShowMenu(at, this);
        }

        public bool StepMotion(double now)
        {
            bool live = hoverT.Step(now);
            if (live) Invalidate();
            return live;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && tip != null)
            {
                try { tip.Dispose(); } catch { }
                tip = null;
            }
            base.Dispose(disposing);
        }

        protected override void OnPaintBackground(PaintEventArgs pevent) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Surface);
            if (!Visible) return;
            bool visible = shown || hover || down || Focused;
            if (!visible) return;
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            float rad = Gfx.S(this, Theme.RadBtnSm);
            if (down || hover)
                Gfx.FillRound(g, r, rad, down ? Theme.Subtle : Theme.Hover);
            Color ink = hover || Focused ? Theme.Accent : Theme.MutedStrong;
            int icon = Gfx.S(this, 15);
            IconPainter.Draw(g, IconKind.Rotate,
                new RectangleF((Width - icon) / 2f, (Height - icon) / 2f, icon, icon),
                ink, 1.8f);
            if (InputMode.Keyboard && Focused) Gfx.FocusRing(g, r, rad, this);
        }
    }

    // One-item self-painted popup for the reset row menu: it writes the
    // default value right in the item ("Reset to default: On") so the user
    // knows what clicking returns to before committing.
    internal sealed class ResetMenuForm : Form, IThemed
    {
        private readonly string item;
        private readonly Action chosen;
        private bool hover;
        private int openedAt;

        public ResetMenuForm(string itemText, Action onChosen)
        {
            item = itemText ?? "";
            chosen = onChosen;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            AutoScaleMode = AutoScaleMode.None;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        public void ShowMenu(Point at, Control dpiFrom)
        {
            Form host = dpiFrom != null ? dpiFrom.FindForm() : null;
            if (host != null && host.TopMost) TopMost = true;
            int dpi = dpiFrom != null && dpiFrom.DeviceDpi > 0 ? dpiFrom.DeviceDpi : 96;
            SetDeviceDpi(dpi);
            Font f = Theme.UiFont(this, Theme.FsSub);
            Size m = TextRenderer.MeasureText(item, f, new Size(10000, 0),
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            int padX = Gfx.S(this, 12), h = Gfx.S(this, 34);
            int w = m.Width + padX * 2;
            Rectangle wa = Screen.FromPoint(at).WorkingArea;
            int x = at.X, y = at.Y;
            if (x + w > wa.Right) x = wa.Right - w;
            if (x < wa.Left) x = wa.Left;
            if (y + h > wa.Bottom) y = at.Y - h;
            if (y < wa.Top) y = wa.Top;
            Bounds = new Rectangle(x, y, w, h);
            Show();
            Activate();
            openedAt = Environment.TickCount;
        }

        public void ApplyTheme() { Invalidate(); }

        internal override UiaInfo UiaDescribe()
        {
            UiaInfo i = new UiaInfo(UiaControlType.MenuItem);
            i.Name = item;
            i.Patterns = UiaPatterns.Invoke;
            i.Enabled = Enabled;
            return i;
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (unchecked(Environment.TickCount - openedAt) < 200) return;
            Close();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool now = ClientRectangle.Contains(e.Location);
            if (now != hover) { hover = now; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && ClientRectangle.Contains(e.Location)) Choose();
            else Close();
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            Keys code = keyData & Keys.KeyCode;
            if (code == Keys.Escape) { Close(); return true; }
            if (code == Keys.Enter || code == Keys.Space) { Choose(); return true; }
            return base.ProcessDialogKey(keyData);
        }

        private void Choose()
        {
            Action c = chosen;
            Close();
            if (c != null) c();
        }

        protected override void OnPaintBackground(PaintEventArgs pevent) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.FormBack);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            float rad = Gfx.S(this, Theme.RadInput);
            Gfx.FillRound(g, r, rad, Theme.MenuBack);
            Gfx.StrokeRound(g, r, rad, Theme.Border, 1f);
            if (hover)
                Gfx.FillRound(g, new RectangleF(3f, 3f, Width - 6f, Height - 6f),
                    Gfx.S(this, Theme.RadInput), Theme.MenuHover);
            Gfx.Text(g, item, Theme.UiFont(this, Theme.FsSub), Theme.MenuFore,
                new Rectangle(Gfx.S(this, 12), 0, Math.Max(0, Width - Gfx.S(this, 24)), Height),
                Gfx.LeftMid);
        }
    }

    // ---- bottom status bar ----------------------------------------------

    internal class StatusBar : Control, IThemed, IMotionHost
    {
        private readonly FlatButton saveBtn;
        private string mainText = "";
        private string subText = "";
        private string autoSavedText = "";
        private string dirtyText = "";
        private string notice = "";
        private string noticeShown = "";
        private bool noticeError;
        private bool dirty;
        private bool healthy = true;
        // 1 = notice in place, 0 = gone. noticeShown keeps the outgoing text
        // while it slides away so clearing the logical notice is never a cut.
        private readonly MotionValue noticeVis = new MotionValue(0f);
        // 0 = paused/warn, 1 = rotating/ok; one-shot envelope for the dot.
        private readonly MotionValue healthyT = new MotionValue(1f);
        private readonly MotionValue pulseT = new MotionValue(1f);

        public event EventHandler SaveClicked;

        internal override UiaInfo UiaDescribe()
        {
            UiaInfo i = new UiaInfo(UiaControlType.StatusBar);
            i.Name = UiaName(mainText);
            string detail = subText ?? "";
            string note = !string.IsNullOrEmpty(notice) ? notice : (dirty ? dirtyText : autoSavedText);
            if (!string.IsNullOrEmpty(note))
            {
                if (detail.Length > 0) detail += " · ";
                detail += note;
            }
            i.HelpText = detail;
            i.Enabled = Enabled;
            return i;
        }

        public bool StepMotion(double now)
        {
            bool live = false;
            live |= noticeVis.Step(now);
            live |= healthyT.Step(now);
            live |= pulseT.Step(now);
            bool cleared = false;
            if (!noticeVis.Active && notice.Length == 0 && noticeShown.Length > 0)
            {
                noticeShown = "";
                cleared = true;
            }
            if (live || cleared) Invalidate();
            return live;
        }

        public StatusBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Height = Theme.StatusBarH;

            saveBtn = new FlatButton();
            saveBtn.Kind = BtnKind.Primary;
            saveBtn.Compact = true;
            saveBtn.Height = Theme.BtnSmallH;
            // Settings save themselves now; the button only surfaces when a
            // write failed and the user needs a retry.
            saveBtn.Visible = false;
            saveBtn.Click += delegate { EventHandler h = SaveClicked; if (h != null) h(this, EventArgs.Empty); };
            Controls.Add(saveBtn);
        }

        public string MainText
        {
            get { return mainText; }
            set { mainText = value ?? ""; Invalidate(); }
        }

        public string SubText
        {
            get { return subText; }
            set { subText = value ?? ""; Invalidate(); }
        }

        // Shown at the right when everything is written to disk. It replaces
        // the old always-visible Save button and tells the user that changing
        // a control is itself the commit.
        public string AutoSavedText
        {
            get { return autoSavedText; }
            set { autoSavedText = value ?? ""; LayoutChildren(); Invalidate(); }
        }

        public string Notice
        {
            get { return notice; }
            set
            {
                string next = value ?? "";
                if (next == notice) return;
                notice = next;
                bool animate = Motion.CanAnimate(this);
                if (next.Length > 0)
                {
                    noticeShown = next;
                    if (animate)
                    {
                        if (noticeVis.To(1f, 220f, MotionEase.OutCubic)) Motion.Pump(this);
                    }
                    else noticeVis.Snap(1f);
                }
                else
                {
                    if (animate && noticeShown.Length > 0 && noticeVis.Value > 0.01f)
                    {
                        if (noticeVis.To(0f, 130f, MotionEase.OutCubic)) Motion.Pump(this);
                    }
                    else
                    {
                        noticeShown = "";
                        noticeVis.Snap(0f);
                    }
                }
                Invalidate();
            }
        }

        public bool NoticeIsError
        {
            get { return noticeError; }
            set { noticeError = value; Invalidate(); }
        }

        public string DirtyText
        {
            get { return dirtyText; }
            set { dirtyText = value ?? ""; LayoutChildren(); Invalidate(); }
        }

        public string SaveText
        {
            get { return saveBtn.Text; }
            set { saveBtn.Text = value ?? ""; LayoutChildren(); Invalidate(); }
        }

        public bool Healthy
        {
            get { return healthy; }
            set
            {
                if (healthy == value) return;
                healthy = value;
                float target = healthy ? 1f : 0f;
                if (Motion.CanAnimate(this))
                {
                    healthyT.To(target, 240f, MotionEase.InOutCubic);
                    pulseT.Snap(0f);
                    pulseT.To(1f, 420f, MotionEase.Linear);
                    Motion.Pump(this);
                }
                else
                {
                    healthyT.Snap(target);
                    pulseT.Snap(1f);
                }
                Invalidate();
            }
        }

        public bool Dirty
        {
            get { return dirty; }
            set
            {
                if (dirty == value) return;
                dirty = value;
                saveBtn.Visible = dirty;
                saveBtn.Kind = BtnKind.Primary;
                LayoutChildren();
                Invalidate();
            }
        }

        public void ApplyTheme()
        {
            BackColor = Theme.FormBack;
            ForeColor = Theme.Fore;
            Invalidate();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            LayoutChildren();
        }

        public void LayoutChildren()
        {
            if (saveBtn == null) return;
            int padRight = Gfx.S(this, 18);
            int bw = TextRenderer.MeasureText(saveBtn.Text,
                Theme.UiFont(this, Theme.FsSub)).Width + Gfx.S(this, 30);
            bw = Math.Max(bw, Gfx.S(this, 96));
            int bh = Gfx.S(this, Theme.BtnSmallH);
            saveBtn.SetBounds(Width - padRight - bw, (Height - bh) / 2, bw, bh);
        }

        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            LayoutChildren();
            Invalidate();
        }

        private int ChipWidth()
        {
            if (!dirty || dirtyText.Length == 0) return 0;
            Font f = Theme.UiFont(this, Theme.FsCap);
            return TextRenderer.MeasureText(dirtyText, f).Width + Gfx.S(this, 22);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.FormBack);
            Gfx.Line(g, 0, 0.5f, Width, 0.5f, Theme.Border, 1f);

            int padLeft = Gfx.S(this, 18);
            int padRight = Gfx.S(this, 18);
            int cy = Height / 2;
            Font fm = Theme.UiFont(Theme.FsSub, Theme.WeightSemiBold, DeviceDpi);
            Font fs = Theme.UiFont(this, Theme.FsCap);
            Font fn = Theme.UiFont(this, Theme.FsCap);
            Font fc = Theme.UiFont(this, Theme.FsCap);

            // ---- right-hand rail: save button (only when dirty) + autosave
            int rightStop = Width - padRight;
            int chipW = ChipWidth();
            if (dirty)
            {
                rightStop = Math.Min(rightStop, saveBtn.Left - Gfx.S(this, 12));
                if (chipW > 0) rightStop -= chipW + Gfx.S(this, 12);
            }
            else if (autoSavedText.Length > 0)
            {
                int aw = TextRenderer.MeasureText(autoSavedText, fs).Width;
                Gfx.Text(g, autoSavedText, fs, Theme.ForeMuted,
                    new Rectangle(Width - padRight - aw - 2, 0, aw + 2, Height),
                    Gfx.RightMid);
                rightStop = Width - padRight - aw - Gfx.S(this, 14);
            }

            // ---- transient notice, right-aligned before whatever is on the right
            float nt = Gfx.Clamp01(noticeVis.Value);
            bool hasNotice = noticeShown.Length > 0 && nt > 0.001f;
            int need = hasNotice ? TextRenderer.MeasureText(noticeShown, fn).Width + Gfx.S(this, 18) : 0;
            if (hasNotice)
            {
                int avail = rightStop - padLeft - Gfx.S(this, 120);
                int show = Math.Min(need, Math.Max(0, avail));
                if (show >= Gfx.S(this, 48))
                {
                    // Reserve the settled box so the status line does not jump
                    // while the notice slides in/out inside the right-hand gap.
                    int finalX = rightStop - show;
                    int slide = (int)Math.Round((1f - nt) * Gfx.S(this, 8));
                    int nd0 = Gfx.S(this, 6);
                    float ds = nd0 * (0.45f + 0.55f * nt);
                    Color ink = noticeError ? Theme.Warn : Theme.Ok;
                    using (SolidBrush b = new SolidBrush(Gfx.Fade(ink, Math.Min(1f, nt * 1.25f))))
                    {
                        g.FillEllipse(b, finalX + slide + (nd0 - ds) / 2f, cy - ds / 2f, ds, ds);
                    }
                    // GDI text has no alpha channel; the notice acknowledges
                    // itself with the dot growing and the pair sliding a few
                    // pixels out of the gap, then settling fully opaque.
                    Gfx.Text(g, noticeShown, fn, ink,
                        new Rectangle(finalX + slide + nd0 + Gfx.S(this, 7), 0,
                            Math.Max(0, show - nd0 - Gfx.S(this, 7)), Height),
                        Gfx.Ellipsis(Gfx.LeftMid));
                    rightStop = finalX - Gfx.S(this, 12);
                }
            }

            // ---- left-hand status: dot + main line + pool caption
            int dot = Gfx.S(this, 8);
            float hv = Gfx.Clamp01(healthyT.Value);
            float env = pulseT.Value < 0.999f
                ? (float)Math.Sin(Math.PI * Gfx.Clamp01(pulseT.Value))
                : 0f;
            float dsz = dot * (1f + 0.45f * env);
            using (SolidBrush b = new SolidBrush(Gfx.Mix(Theme.Warn, Theme.Ok, hv)))
            {
                g.FillEllipse(b, padLeft - (dsz - dot) * 0.5f, cy - dsz * 0.5f, dsz, dsz);
            }
            int x = padLeft + dot + Gfx.S(this, 9);
            int leftMax = Math.Max(x, rightStop);
            Size ms = TextRenderer.MeasureText(mainText, fm);
            int mainW = Math.Min(ms.Width, Math.Max(0, leftMax - x));
            if (mainW > 0)
            {
                Gfx.Text(g, mainText, fm, Theme.Fore,
                    new Rectangle(x, 0, mainW + 2, Height), Gfx.Ellipsis(Gfx.LeftMid));
            }
            x += mainW + Gfx.S(this, 12);
            if (subText.Length > 0 && x < leftMax - Gfx.S(this, 30))
            {
                // a quiet middle dot separates the timed status from the pool
                Size ds = TextRenderer.MeasureText("\u00B7", fs);
                Gfx.Text(g, "\u00B7", fs, Theme.ForeMuted,
                    new Rectangle(x, 0, ds.Width + 2, Height), Gfx.LeftMid);
                x += ds.Width + Gfx.S(this, 8);
                int sw = Math.Max(0, leftMax - x);
                Gfx.Text(g, subText, fs, Theme.ForeMuted,
                    new Rectangle(x, 0, sw, Height), Gfx.Ellipsis(Gfx.LeftMid));
            }

            // ---- dirty chip sits immediately left of the Save button
            if (dirty && chipW > 0)
            {
                int cx = saveBtn.Left - Gfx.S(this, 12) - chipW + Gfx.S(this, 4);
                int cd = Gfx.S(this, 6);
                int cyy = cy - Gfx.S(this, 12);
                using (SolidBrush b = new SolidBrush(Theme.AccentText))
                {
                    g.FillEllipse(b, cx, cyy + (Gfx.S(this, 24) - cd) / 2f, cd, cd);
                }
                Gfx.Text(g, dirtyText, fc, Theme.ForeMuted,
                    new Rectangle(cx + cd + Gfx.S(this, 7), cyy,
                        Math.Max(0, chipW - cd - Gfx.S(this, 7)), Gfx.S(this, 24)),
                    Gfx.Ellipsis(Gfx.LeftMid));
            }
        }
    }

    // ---- title bar ------------------------------------------------------

    internal sealed class WindowBtn : Control, IThemed, IMotionHost
    {
        // A property rather than a field: Control is marshal-by-reference, so
        // touching a field from outside the class is what CS1690 warns about.
        public IconKind Kind
        {
            get { return kind; }
            set { kind = value; Invalidate(); }
        }

        public bool IsClose;

        private IconKind kind;
        private bool hover;
        private readonly MotionValue hoverT = new MotionValue(0f);

        public WindowBtn(IconKind kind, bool isClose)
        {
            this.kind = kind;
            IsClose = isClose;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Size = new Size(Theme.WinBtnSize, Theme.WinBtnSize);
            TabStop = false;
            Cursor = Cursors.Default;
        }

        public void ApplyTheme() { Invalidate(); }

        internal override UiaInfo UiaDescribe()
        {
            string key = kind == IconKind.Close ? "win.close"
                : kind == IconKind.Minimize ? "win.min"
                : kind == IconKind.Restore ? "win.restore" : "win.max";
            UiaInfo i = new UiaInfo(UiaControlType.Button);
            i.Name = UiaName(Loc.T(key));
            i.Patterns = UiaPatterns.Invoke;
            i.Enabled = Enabled;
            return i;
        }

        internal override bool UiaInvokeAction()
        {
            if (!Enabled) return false;
            OnClick(EventArgs.Empty); // same event path as the mouse-up click
            return true;
        }

        public bool StepMotion(double now)
        {
            bool live = hoverT.Step(now);
            if (live) Invalidate();
            return live;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hover = true;
            base.OnMouseEnter(e);
            if (hoverT.To(1f, 120f, MotionEase.OutCubic)) Motion.Pump(this);
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hover = false;
            base.OnMouseLeave(e);
            if (hoverT.To(0f, 140f, MotionEase.OutCubic)) Motion.Pump(this);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.FormBack);
            float hv = Gfx.Clamp01(hoverT.Value);
            if (hv > 0.001f)
            {
                Color back = IsClose ? Theme.CloseHover : Theme.Hover;
                using (SolidBrush b = new SolidBrush(Gfx.Fade(back, hv)))
                {
                    g.FillRectangle(b, ClientRectangle);
                }
            }
            Color ink = Gfx.Mix(Theme.ForeMuted, IsClose ? Color.White : Theme.Fore, hv);
            float size = Gfx.S(this, 15);
            RectangleF box = new RectangleF((Width - size) / 2f, (Height - size) / 2f, size, size);
            IconPainter.Draw(g, Kind, box, ink, Math.Max(1f, Gfx.Scale(this) * 1.3f));
        }
    }

    // Borderless focus windows have no system title bar and therefore no way
    // to move them with the mouse. Every focus window attaches its header
    // area here: the drag is delegated to the system with
    // WM_NCLBUTTONDOWN/HTCAPTION (same path as TitleBar), so the dialog can be
    // moved while the owner stays locked and dimmed by the modal scrim.
    internal static class FocusWindowDrag
    {
        private const int WM_NCLBUTTONDOWN = 0x00A1;
        private const int HTCAPTION = 2;

        public static void Attach(Form form, params Control[] areas)
        {
            if (form == null || areas == null) return;
            for (int i = 0; i < areas.Length; i++)
            {
                Control c = areas[i];
                if (c == null) continue;
                c.MouseDown += delegate (object sender, MouseEventArgs e)
                {
                    if (e.Button != MouseButtons.Left) return;
                    BeginDrag(form);
                };
            }
        }

        public static void BeginDrag(Form form)
        {
            if (form == null || !form.IsHandleCreated) return;
            Win32.ReleaseCapture();
            Win32.SendMessageW(form.Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
        }
    }

    // 46px custom title bar. Dragging is delegated to the system with
    // WM_NCLBUTTONDOWN/HTCAPTION, which keeps Aero snap, double-click
    // maximise and the window menu working for free.
    internal sealed class TitleBar : Control, IThemed
    {
        private const int WM_NCLBUTTONDOWN = 0x00A1;
        private const int HTCAPTION = 2;

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        private readonly WindowBtn minBtn;
        private readonly WindowBtn maxBtn;
        private readonly WindowBtn closeBtn;
        private readonly FlatButton helpBtn;
        private string title = "";
        private string version = "";
        private Image appIcon;

        public event EventHandler HelpClicked;

        public TitleBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Height = Theme.TitleBarH;

            closeBtn = new WindowBtn(IconKind.Close, true);
            maxBtn = new WindowBtn(IconKind.Maximize, false);
            minBtn = new WindowBtn(IconKind.Minimize, false);
            // There is no help button: the app has no help window any more
            // ("顶部的帮助按钮去掉。程序没有帮助了"). The event stays so a host
            // that wants to bring it back does not have to change this class.
            helpBtn = new FlatButton();
            helpBtn.Kind = BtnKind.Ghost;
            helpBtn.Compact = true;
            helpBtn.Height = Theme.BtnSmallH;
            helpBtn.Visible = false;
            helpBtn.Click += delegate { EventHandler h = HelpClicked; if (h != null) h(this, EventArgs.Empty); };

            Controls.Add(minBtn);
            Controls.Add(maxBtn);
            Controls.Add(closeBtn);

            minBtn.Click += delegate { Form f = FindForm(); if (f != null) f.WindowState = FormWindowState.Minimized; };
            maxBtn.Click += delegate { ToggleMaximize(); };
            closeBtn.Click += delegate { Form f = FindForm(); if (f != null) f.Close(); };
        }

        public string TitleText
        {
            get { return title; }
            set { title = value ?? ""; Invalidate(); }
        }

        public string VersionText
        {
            get { return version; }
            set { version = value ?? ""; Invalidate(); }
        }

        public string HelpText
        {
            get { return helpBtn.Text; }
            set { helpBtn.Text = value ?? ""; LayoutChildren(); Invalidate(); }
        }

        // The main window never maximises (fixed-width design), so it asks
        // for the middle button to be gone rather than merely disabled.
        private bool hasMaxButton = true;
        public bool HasMaxButton
        {
            get { return hasMaxButton; }
            set { hasMaxButton = value; if (!value && maxBtn != null) maxBtn.Visible = false; LayoutChildren(); Invalidate(); }
        }

        public Image AppIcon
        {
            get { return appIcon; }
            set { appIcon = value; Invalidate(); }
        }

        public void ApplyTheme()
        {
            BackColor = Theme.FormBack;
            ForeColor = Theme.Fore;
            Invalidate();
        }

        internal override UiaInfo UiaDescribe()
        {
            UiaInfo i = new UiaInfo(UiaControlType.TitleBar);
            string fullTitle = title + (string.IsNullOrEmpty(version) ? "" : " " + version);
            i.Name = UiaName(fullTitle);
            i.Enabled = Enabled;
            return i;
        }

        private void ToggleMaximize()
        {
            Form f = FindForm();
            if (f == null) return;
            bool maximizable = f.MaximizeBox;
            if (!maximizable) return;
            f.WindowState = f.WindowState == FormWindowState.Maximized
                ? FormWindowState.Normal : FormWindowState.Maximized;
        }

        // Reflect the real window state on the middle button.
        public void SyncWindowState(FormWindowState state)
        {
            maxBtn.Kind = state == FormWindowState.Maximized
                ? IconKind.Restore : IconKind.Maximize;
            maxBtn.Invalidate();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            LayoutChildren();
        }

        private void LayoutChildren()
        {
            // OnSizeChanged can fire while the constructor is still setting
            // the initial Height, before the buttons exist.
            if (closeBtn == null || maxBtn == null || minBtn == null || helpBtn == null) return;
            int bs = Gfx.S(this, Theme.WinBtnSize);
            int h = Gfx.S(this, Theme.WinBtnSize);
            closeBtn.SetBounds(Width - bs, 0, bs, h);
            if (hasMaxButton)
            {
                maxBtn.Visible = true;
                maxBtn.SetBounds(Width - bs * 2, 0, bs, h);
                minBtn.SetBounds(Width - bs * 3, 0, bs, h);
            }
            else
            {
                maxBtn.Visible = false;
                minBtn.SetBounds(Width - bs * 2, 0, bs, h);
            }

            // The help button is gone; the window buttons now run to the left
            // edge of the caption area with nothing between them and the title.
            if (helpBtn.Visible)
            {
                Font f = Theme.UiFont(this, Theme.FsSub);
                int tw = string.IsNullOrEmpty(helpBtn.Text) ? 0
                    : TextRenderer.MeasureText(helpBtn.Text, f).Width + Gfx.S(this, 20);
                int rightEdge = hasMaxButton ? bs * 3 : bs * 2;
                helpBtn.SetBounds(Math.Max(0, Width - rightEdge - Gfx.S(this, 10) - tw),
                    (Height - Gfx.S(this, Theme.BtnSmallH)) / 2, tw, Gfx.S(this, Theme.BtnSmallH));
            }
        }

        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            LayoutChildren();
            Invalidate();
        }

        // Dragging is handed to the system's caption loop, which is what buys
        // Aero snap, the window menu and the double-click gesture.
        //
        // The message has to go to the TOP-LEVEL window. Posting it back to
        // this child control lands in this control's own WndProc, which posted
        // it in the first place: each hop sends another copy, the stack fills
        // up, and StackOverflowException kills the process before anything can
        // catch or log it. That is the whole "the window closes when I try to
        // drag it" defect.
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Form frame = FindForm();
            if (frame == null) return;
            // Second click of a double click: the caption loop would otherwise
            // drag again instead of toggling, so the native
            // double-click-to-maximise gesture has to be handled here.
            if (e.Clicks > 1)
            {
                ToggleMaximize();
                return;
            }
            ReleaseCapture();
            SendMessage(frame.Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.FormBack);

            int x = Gfx.S(this, 14);
            int iconSize = Gfx.S(this, 19);
            if (appIcon != null)
            {
                g.DrawImage(appIcon, new Rectangle(x, (Height - iconSize) / 2, iconSize, iconSize));
            }
            else
            {
                using (SolidBrush b = new SolidBrush(Theme.AccentText))
                {
                    g.FillEllipse(b, x, (Height - iconSize) / 2f, iconSize, iconSize);
                }
            }
            x += iconSize + Gfx.S(this, 10);

            Font ft = Theme.UiFont(Theme.FsCardTitle, Theme.WeightSemiBold, DeviceDpi);
            Size ts = TextRenderer.MeasureText(title, ft);
            Gfx.Text(g, title, ft, Theme.Fore,
                new Rectangle(x, 0, Math.Max(0, ts.Width + 4), Height), Gfx.LeftMid);
            x += ts.Width + Gfx.S(this, 10);

            if (version.Length > 0)
            {
                // .tb-sub: a plain mono 11 muted run next to the title.
                Font fm = Theme.MonoFont(this, Theme.FsMono);
                Size vs = TextRenderer.MeasureText(version, fm);
                Gfx.Text(g, version, fm, Theme.ForeMuted,
                    new Rectangle(x, 0, Math.Max(0, vs.Width + 4), Height), Gfx.LeftMid);
            }

            Gfx.Line(g, 0, Height - 0.5f, Width, Height - 0.5f, Theme.Border, 1f);
        }
    }

    // ---- page container -------------------------------------------------

    // Stacks cards down a page using the design's page padding and card gap.
    // Cards are added by design height and laid out on every resize, so a
    // caller can build a page before the page has ever been sized.
    internal class PageStack : Panel, IThemed, IMotionHost
    {
        private readonly List<CardPanel> cards = new List<CardPanel>();
        private readonly List<int> heights = new List<int>();
        private PageHead head;

        // Self-managed vertical scroll. AutoScroll was the previous answer and
        // it leaked horizontal scrolling everywhere: any moment a child was
        // wider than the viewport (mid-resize, after a DPI change) the
        // horizontal bar appeared and stayed, and dragging it shoved the whole
        // page sideways. Only Y ever moves now.
        private int scrollY;
        private int maxScroll;
        private readonly List<Rectangle> cardLayout = new List<Rectangle>();
        private Rectangle headLayout;
        private bool layoutValid;
        private int layoutDpi;
        private Size layoutSize;
        private double wheelAccum;
        private bool wheelScrolling;
        private double wheelPos;
        private double wheelTarget;
        private double lastWheelTick;

        public PageStack()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Dock = DockStyle.Fill;
            BackColor = Theme.FormBack;
        }

        internal override UiaInfo UiaDescribe()
        {
            string t = head != null ? head.Title : "";
            string note = head != null ? head.Note : "";
            if (string.IsNullOrEmpty(t) && string.IsNullOrEmpty(AccessibleName)) return base.UiaDescribe();
            UiaInfo i = new UiaInfo(UiaControlType.Group);
            i.Name = UiaName(t);
            i.HelpText = string.IsNullOrEmpty(AccessibleDescription) ? note : AccessibleDescription;
            i.Enabled = Enabled;
            return i;
        }

        // Scrolling repositions every card HWND with SetWindowPos. Without
        // composition the system moves and copies each child surface on its
        // own, and a screen capture during a wheel notch catches half-moved
        // frames: old card fragments and stale controls sitting on top of the
        // new position (the "flash" when scrolling up or down). Compositing
        // paints the whole page bottom-up off-screen and presents one finished
        // frame, so the intermediate positions are never visible. Costs about
        // 3 MB of working set on the cards-heavy General page while it exists;
        // that is the price of the atomic frame.
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Win32.WS_EX_COMPOSITED;
                return cp;
            }
        }

        // Optional page header ("h2.ph" + "p.ph-sub").
        public PageHead Head
        {
            get
            {
                if (head == null)
                {
                    head = new PageHead();
                    head.SetBounds(0, 0, 10, 10);
                    Controls.Add(head);
                    Relayout();
                }
                return head;
            }
        }

        public CardPanel AddCard(int height)
        {
            CardPanel c = new CardPanel();
            cards.Add(c);
            heights.Add(height);
            Controls.Add(c);
            Relayout();
            return c;
        }

        // Resize a card that was placed with a fixed height. The history card
        // is the caller: its row count changes with the timeline, and a card
        // sized for rows it does not have is a blank band at the bottom.
        public void SetCardHeight(CardPanel card, int height)
        {
            int i = cards.IndexOf(card);
            if (i < 0) return;
            if (heights[i] == height) return;
            heights[i] = height;
            Relayout();
        }

        public void ClearCardsAfter(int keep)
        {
            if (keep < 0) keep = 0;
            if (keep > cards.Count) return;
            for (int i = cards.Count - 1; i >= keep; i--)
            {
                CardPanel c = cards[i];
                cards.RemoveAt(i);
                heights.RemoveAt(i);
                Controls.Remove(c);
                try { c.Dispose(); } catch { }
            }
            Relayout();
        }

        public void ApplyTheme()
        {
            BackColor = Theme.FormBack;
            ForeColor = Theme.Fore;
            Invalidate(true);
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            Relayout();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            HandleMouseWheel(e.Delta);
        }

        protected internal override bool HandleMouseWheel(int delta)
        {
            EnsureLayout();
            if (maxScroll <= 0) { wheelScrolling = false; wheelAccum = 0; return false; }
            if (delta == 0) return true;
            // One 120-unit notch = three card-gap units. Instead of jumping a
            // whole notch at once, ease the viewport towards the accumulated
            // target (same exponential glide as PickerCanvas); a second notch
            // mid-flight joins the glide instead of restarting it.
            double stepPx = Gfx.S(this, Theme.GapCard) * 3.0 * (-delta / 120.0);
            if (Motion.Reduced || !Motion.CanAnimate(this))
            {
                wheelScrolling = false;
                wheelAccum += stepPx;
                int move = (int)wheelAccum;
                if (move == 0) return true;
                wheelAccum -= move;
                ScrollTo(scrollY + move);
                return true;
            }
            if (!wheelScrolling)
            {
                wheelPos = scrollY;
                wheelTarget = scrollY;
            }
            wheelTarget = Math.Max(0, Math.Min(maxScroll, wheelTarget + stepPx));
            if (wheelTarget == wheelPos) return true;
            wheelScrolling = true;
            lastWheelTick = Motion.Now;
            Motion.Pump(this);
            return true;
        }

        public bool StepMotion(double now)
        {
            if (!wheelScrolling) return false;
            double dt = now - lastWheelTick;
            lastWheelTick = now;
            if (dt <= 0) dt = 0.016;
            else if (dt > 0.08) dt = 0.08;
            double diff = wheelTarget - wheelPos;
            if (Math.Abs(diff) < 0.35)
            {
                wheelPos = wheelTarget;
                wheelScrolling = false;
            }
            else
            {
                wheelPos += diff * (1.0 - Math.Exp(-26.0 * dt));
            }
            int next = (int)Math.Round(Math.Max(0, Math.Min(maxScroll, wheelPos)));
            if (next != scrollY)
            {
                scrollY = next;
                ApplyScroll();
            }
            return wheelScrolling;
        }

        // Public because a card may have to grow after its own children
        // resized themselves (see CardPanel.Relayout).
        public void RelayoutNow()
        {
            Relayout();
        }

        public void ScrollTo(int y)
        {
            EnsureLayout();
            int next = Math.Max(0, Math.Min(maxScroll, y));
            wheelScrolling = false;
            wheelPos = wheelTarget = next;
            if (next == scrollY) return;
            scrollY = next;
            ApplyScroll();
        }

        private void EnsureLayout()
        {
            if (!layoutValid || layoutDpi != DeviceDpi || layoutSize != ClientSize)
                Relayout();
        }

        private static void Place(Control c, int x, int y, int w, int h)
        {
            if (c == null) return;
            if (c.Left == x && c.Top == y && c.Width == w && c.Height == h) return;
            c.SetBounds(x, y, w, h);
        }

        // Reposition only: reads the cached card rectangles and moves them by
        // the scroll offset without recomputing sizes, content heights or text.
        private void ApplyScroll()
        {
            if (!layoutValid) { Relayout(); return; }
            if (head != null && headLayout.Width > 0)
                Place(head, headLayout.X, headLayout.Y - scrollY, headLayout.Width, headLayout.Height);
            for (int i = 0; i < cards.Count && i < cardLayout.Count; i++)
            {
                if (!cards[i].Visible) continue;
                Rectangle r = cardLayout[i];
                Place(cards[i], r.X, r.Y - scrollY, r.Width, r.Height);
            }
            Invalidate();
        }

        // Re-run the whole stack against the live DPI. A DPI change resizes
        // this panel (and therefore its cards) while the message that carried
        // the change is still being dispatched, so every card's OnResize
        // reapplied its placements with the OLD DeviceDpi; the fixed widths
        // were then frozen at the old scale while the fonts had already grown.
        // MainForm calls this once more after the window has settled.
        public void RefreshLayout()
        {
            Relayout();
        }

        private void Relayout()
        {
            int padX = Gfx.S(this, Theme.PadX);
            int top = Gfx.S(this, Theme.PadTop);
            int gap = Gfx.S(this, Theme.GapCard);
            int w = Math.Max(0, ClientSize.Width - padX * 2);
            int y = top;

            headLayout = Rectangle.Empty;
            if (head != null)
            {
                int hh = head.PreferredHeight;
                headLayout = new Rectangle(padX, y, w, hh);
                Place(head, padX, y - scrollY, w, hh);
                y += hh + Gfx.S(this, 4);
            }

            cardLayout.Clear();
            for (int i = 0; i < cards.Count; i++)
            {
                if (!cards[i].Visible)
                {
                    cardLayout.Add(Rectangle.Empty);
                    continue;
                }
                int h = Gfx.S(this, heights[i]);
                // Size at the design height first: that resize is what applies
                // the card's placements, and the wrapped height of anything
                // inside is only known once they have run.
                Place(cards[i], padX, y - scrollY, w, h);
                int wanted = cards[i].ContentHeight;
                if (wanted > h)
                {
                    h = wanted;
                    Place(cards[i], padX, y - scrollY, w, h);
                }
                cardLayout.Add(new Rectangle(padX, y, w, h));
                y += h + gap;
            }

            int contentBottom = y - gap + Gfx.S(this, Theme.PadBottom);
            maxScroll = Math.Max(0, contentBottom - ClientSize.Height);
            if (scrollY > maxScroll) scrollY = maxScroll;
            if (scrollY < 0) scrollY = 0;
            layoutValid = true;
            layoutDpi = DeviceDpi;
            layoutSize = ClientSize;
            wheelScrolling = false;
            wheelPos = wheelTarget = scrollY;
            ApplyScroll();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (maxScroll <= 0) return;

            // A quiet 4px thumb on the right edge - the only scrolling this
            // page offers, and there is deliberately no horizontal counterpart.
            float frac = (float)ClientSize.Height / (ClientSize.Height + maxScroll);
            int track = ClientSize.Height - Gfx.S(this, 8);
            int thumbH = Math.Max(Gfx.S(this, 32), (int)(track * frac));
            int thumbY = Gfx.S(this, 4) + (int)((track - thumbH) *
                (maxScroll > 0 ? (float)scrollY / maxScroll : 0f));
            RectangleF bar = new RectangleF(
                ClientSize.Width - Gfx.S(this, 6), thumbY, Gfx.S(this, 3), thumbH);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(90, Theme.Fore)))
            {
                e.Graphics.FillRectangle(b, bar);
            }
        }
    }

    // A one-shot veil over the page host used for page switches: the new page
    // arrives through the plaster wall instead of hard-cutting. It is a real
    // child window so it also covers the pages' own child controls, and it
    // hides itself the moment the fade lands.
    // A page switch arrives as a single clean reveal: a solid sheet of the
    // plaster wall sits over the page host for the swap, then slides away
    // downward (OutQuart, ~210 ms), uncovering the new page from its header
    // down. The sheet is an opaque child window rather than an alpha veil so
    // every page control - including native child HWNDs - is uncovered cleanly,
    // and it hides itself the moment it leaves the host.
    internal sealed class PageReveal : Control, IMotionHost
    {
        private readonly MotionValue revealT = new MotionValue(1f);
        private int slideH;

        public PageReveal()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = false;
            Visible = false;
        }

        public void Play(int durationMs)
        {
            slideH = Height;
            if (Motion.Reduced || slideH <= 0)
            {
                Visible = false;
                return;
            }
            // Setting Visible first creates the child HWND, so the first page
            // switch already has a sheet to paint with.
            Visible = true;
            if (!IsHandleCreated) return;
            BringToFront();
            revealT.Snap(0f);
            revealT.To(1f, durationMs, MotionEase.OutQuart);
            Motion.Pump(this);
            Invalidate();
        }

        public bool StepMotion(double now)
        {
            bool live = revealT.Step(now);
            if (!revealT.Active && revealT.Value >= 0.999f)
            {
                if (Visible) Visible = false;
                return false;
            }
            if (live)
            {
                int top = (int)Math.Round(revealT.Value * slideH);
                SetBounds(Left, top, Width, Height);
                Invalidate();
            }
            return live;
        }

        protected override void OnPaintBackground(PaintEventArgs pevent) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(Theme.FormBack))
            {
                e.Graphics.FillRectangle(b, ClientRectangle);
            }
        }
    }

    // Page title + one-line description, per the design's "pane-head".
    internal class PageHead : Control, IThemed
    {
        private string title = "";
        private string note = "";
        private readonly List<Control> actions = new List<Control>();
        private readonly List<int> actionWs = new List<int>();

        public PageHead()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.FormBack;
        }

        public string Title
        {
            get { return title; }
            set { title = value ?? ""; Invalidate(); }
        }

        public string Note
        {
            get { return note; }
            set { note = value ?? ""; Invalidate(); }
        }

        public int PreferredHeight
        {
            get
            {
                int h = Gfx.S(this, 30);
                if (note.Length > 0) h += Gfx.S(this, 22);
                return h + Gfx.S(this, 16);
            }
        }

        // Right-aligned controls on the header line. The first one added ends
        // up rightmost (the primary action), later ones stack to its left.
        public T AddAction<T>(T c, int w) where T : Control
        {
            actions.Add(c);
            actionWs.Add(w);
            Controls.Add(c);
            LayoutActions();
            return c;
        }

        private int ActionWidthPx()
        {
            int total = 0;
            int gap = Gfx.S(this, 10);
            for (int i = 0; i < actions.Count; i++)
            {
                total += Gfx.S(this, actionWs[i]);
                if (i > 0) total += gap;
            }
            return total;
        }

        private void LayoutActions()
        {
            int right = Width;
            int gap = Gfx.S(this, 10);
            int h = Gfx.S(this, Theme.BtnH);
            int y = Gfx.S(this, 2);
            for (int i = 0; i < actions.Count; i++)
            {
                Control c = actions[i];
                if (c == null) continue;
                int w = Gfx.S(this, actionWs[i]);
                right -= w;
                c.SetBounds(Math.Max(0, right), y, w, h);
                right -= gap;
            }
        }

        public void ApplyTheme()
        {
            BackColor = Theme.FormBack;
            ForeColor = Theme.Fore;
            Invalidate(true);
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            LayoutActions();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.FormBack);

            int y = Gfx.S(this, 2);
            int actionReserve = actions.Count > 0 ? ActionWidthPx() + Gfx.S(this, 18) : 0;
            int textW = Math.Max(0, Width - actionReserve);
            Font ft = Theme.UiFont(Theme.FsPageTitle, Theme.WeightSemiBold, DeviceDpi);
            Size ts = TextRenderer.MeasureText(title, ft);
            Gfx.Text(g, title, ft, Theme.Fore,
                new Rectangle(0, y, textW, ts.Height + Gfx.S(this, 6)), Gfx.LeftTop);
            y += ts.Height + Gfx.S(this, 6);

            if (note.Length > 0)
            {
                // The page action (Add folder) sits on the title line; the
                // note has to stop before it instead of running underneath
                // (the Japanese Sources note did).
                Gfx.Text(g, note, Theme.UiFont(this, Theme.FsSub), Theme.ForeMuted,
                    new Rectangle(0, y, textW, Gfx.S(this, 20)), Gfx.Ellipsis(Gfx.LeftMid));
            }
        }
    }

    // ---- style chooser (3 x 2 grid) -------------------------------------

    // The six WallpaperStyle values, drawn as miniature layout diagrams.
    // Replaces the old combo box: the point of the grid is that the option
    // shows what it does instead of naming it.
    internal class StyleOptionGrid : Control, IThemed
    {
        private string[] items = new string[0];
        private int selected;
        private int hotIndex = -1;
        private int columns = 3;
        private int cellH = 96;
        private readonly List<Rectangle> cells = new List<Rectangle>();

        public event EventHandler SelectedIndexChanged;

        public StyleOptionGrid()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Surface;
        }

        public string[] Items
        {
            get { return items; }
            set { items = value ?? new string[0]; LayoutCells(); Invalidate(); }
        }

        public int SelectedIndex
        {
            get { return selected; }
            set
            {
                int v = value < 0 ? 0 : value;
                if (v == selected) return;
                selected = v;
                Invalidate();
            }
        }

        public int Columns
        {
            get { return columns; }
            set { columns = Math.Max(1, value); LayoutCells(); Invalidate(); }
        }

        public int CellH
        {
            get { return cellH; }
            set { cellH = Math.Max(1, value); LayoutCells(); Invalidate(); }
        }

        // Height the caller should reserve for the current width.
        public static int HeightFor(int columns, int rows, int cellH, Control c)
        {
            int gap = Gfx.S(c, 10);
            return rows * Gfx.S(c, cellH) + (rows - 1) * gap;
        }

        public void ApplyTheme()
        {
            BackColor = Theme.Surface;
            ForeColor = Theme.Fore;
            Invalidate();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            LayoutCells();
        }

        private void LayoutCells()
        {
            cells.Clear();
            if (items.Length == 0) return;
            int gap = Gfx.S(this, 10);
            int cw = (Width - gap * (columns - 1)) / columns;
            int ch = Gfx.S(this, cellH);
            for (int i = 0; i < items.Length; i++)
            {
                int r = i / columns;
                int col = i % columns;
                cells.Add(new Rectangle(col * (cw + gap), r * (ch + gap), cw, ch));
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int i = HitTest(e.Location);
            if (i == hotIndex) return;
            hotIndex = i;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hotIndex < 0) return;
            hotIndex = -1;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int i = HitTest(e.Location);
            if (i < 0 || i == selected) return;
            selected = i;
            Invalidate();
            EventHandler h = SelectedIndexChanged;
            if (h != null) h(this, EventArgs.Empty);
        }

        private int HitTest(Point p)
        {
            for (int i = 0; i < cells.Count; i++)
            {
                if (cells[i].Contains(p)) return i;
            }
            return -1;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Surface);
            if (cells.Count == 0) return;

            Font fl = Theme.UiFont(this, Theme.FsSub);
            float rad = Gfx.S(this, 9);
            for (int i = 0; i < cells.Count && i < items.Length; i++)
            {
                Rectangle rc = cells[i];
                bool on = i == selected;
                bool hot = i == hotIndex;
                RectangleF rr = new RectangleF(rc.X + 0.5f, rc.Y + 0.5f, rc.Width - 1f, rc.Height - 1f);

                Gfx.FillRound(g, rr, rad, on ? Theme.AccentSoft : (hot ? Theme.Hover : Theme.Surface));
                Gfx.StrokeRound(g, rr, rad, on ? Theme.AccentText : Theme.Border, 1f);

                // Preview: a screen rectangle with the image laid out inside.
                int pad = Gfx.S(this, 11);
                Rectangle pv = new Rectangle(rc.X + pad, rc.Y + pad,
                    Math.Max(1, rc.Width - pad * 2), Math.Max(1, rc.Height - pad * 2 - Gfx.S(this, 26)));
                DrawPreview(g, (WallpaperStyle)i, pv);

                // Label on the left, the tick appearing only when chosen.
                Rectangle lab = new Rectangle(rc.X + pad, pv.Bottom + Gfx.S(this, 6),
                    Math.Max(1, rc.Width - pad * 2), Gfx.S(this, 18));
                Gfx.Text(g, items[i], fl, Theme.Fore, lab, Gfx.LeftMid);
                if (on)
                {
                    IconPainter.Draw(g, IconKind.Check,
                        new RectangleF(lab.Right - Gfx.S(this, 15), lab.Y + (lab.Height - Gfx.S(this, 15)) / 2f,
                            Gfx.S(this, 15), Gfx.S(this, 15)),
                        Theme.AccentText, Math.Max(1f, Gfx.S(this, 2)));
                }
            }
        }

        // A 16:9-ish box standing in for the monitor, with the image book
        // drawn where the style would put it.
        private void DrawPreview(Graphics g, WallpaperStyle style, Rectangle box)
        {
            if (box.Width < 8 || box.Height < 8) return;
            float rad = Gfx.S(this, 5);
            RectangleF outer = new RectangleF(box.X + 0.5f, box.Y + 0.5f, box.Width - 1f, box.Height - 1f);
            Gfx.StrokeRound(g, outer, rad, Theme.Border, 1f);

            float inner = Gfx.S(this, 3);
            float iw = box.Width - inner * 2, ih = box.Height - inner * 2;
            float ax = box.X + inner, ay = box.Y + inner;
            Color ink = Theme.AccentText;
            float w = iw, h = ih, x = ax, y = ay;

            switch (style)
            {
                case WallpaperStyle.Fill:
                    // overflows the frame on one axis
                    w = iw * 1.34f; h = ih; x = ax - (w - iw) / 2f;
                    break;
                case WallpaperStyle.Fit:
                    w = ih * 1.78f; if (w > iw) { w = iw; h = iw / 1.78f; }
                    h = Math.Min(ih, w / 1.78f); w = h * 1.78f;
                    x = ax + (iw - w) / 2f; y = ay + (ih - h) / 2f;
                    break;
                case WallpaperStyle.Stretch:
                    break;
                case WallpaperStyle.Tile:
                    w = iw / 3f; h = ih / 3f;
                    break;
                case WallpaperStyle.Center:
                    w = iw * 0.5f; h = ih * 0.5f;
                    x = ax + (iw - w) / 2f; y = ay + (ih - h) / 2f;
                    break;
                case WallpaperStyle.Span:
                    w = iw * 2f; h = ih;
                    break;
            }

            using (SolidBrush b = new SolidBrush(ink))
            {
                if (style == WallpaperStyle.Tile)
                {
                    for (int ty = 0; ty < 3; ty++)
                    {
                        for (int tx = 0; tx < 3; tx++)
                        {
                            g.FillRectangle(b, ax + tx * w, ay + ty * h, Math.Max(1f, w - 1f), Math.Max(1f, h - 1f));
                        }
                    }
                }
                else
                {
                    GraphicsState st = g.Save();
                    RectangleF clip = new RectangleF(ax, ay, iw, ih);
                    g.SetClip(clip);
                    g.FillRectangle(b, x, y, Math.Max(1f, w), Math.Max(1f, h));
                    g.Restore(st);
                }
            }
        }
    }

    // ---- switch history timeline ---------------------------------------

    // One row per visited wallpaper, oldest first, so newer prints sit to the
    // right and "next" slides them in from the right edge. The model behind
    // it is history + forward, which is why the rows are not a simple list:
    // the current entry sits in the middle, entries after it are redo targets
    // ("restorable") and entries before are what has already been seen.
    // The switch history, as a horizontal filmstrip of thumbnails.
    //
    // It used to be a vertical list of rows: a 52x29 thumbnail, the file name
    // and a meta line per row, three rows tall. The user's note was that this
    // wastes the space - the images are what the card is about, the names are
    // noise - so the rows became 16:9 tiles with the picture filling them, the
    // current one carrying a plane and an accent border, and up to five of them
    // side by side.
    //
    // The public surface is unchanged (SetRows / PreferredHeight /
    // ItemClicked), so the card's sizing rules and the host's row mapping keep
    // working.
    internal class HistoryList : Control, IThemed, IMotionHost
    {
        private const int MaxTiles = 5;
        // Design pixels, scaled at use: they used to be applied raw, so the
        // strip kept 8px gaps and 6px padding at 150% while everything around it
        // grew, which left the tiles crowded together and the row hugging the
        // card's left edge.
        private const int PadPxDesign = 0;

        private int PadPx { get { return Gfx.S(this, PadPxDesign); } }

        private sealed class Tile
        {
            public string Name = "";
            public Image Img;
            public readonly MotionValue Slot = new MotionValue(0f);
            public int Target;
            public bool Exit;
        }

        // One tile per visible print. Slot is in slot units (0 = leftmost)
        // and animates independently, so a new print pushes the strip
        // sideways while a rapid next click retargets every tile from wherever
        // it currently sits instead of restarting from an edge.
        private readonly List<Tile> activeTiles = new List<Tile>();
        private string[] tileNames = new string[0];
        private string[] tileMetas = new string[0];
        private UiaTile[] uiaTiles = new UiaTile[0];
        private int currentIndex = -1;
        private string emptyText = "";
        private string caption = "";
        private int hotIndex = -1;
        private readonly List<Rectangle> tiles = new List<Rectangle>();
        private readonly MotionValue ringPos = new MotionValue(0f);
        private readonly MotionValue hotT = new MotionValue(0f);
        private const float TileSlideMs = 340f;
        private const float RingMs = 360f;

        public event EventHandler ItemClicked;

        // Kept so the host can still label states elsewhere; the strip itself
        // draws no per-tile text.
        public string CurrentTag = "";
        public string UndoableTag = "";
        public string BackTag = "";

        public HistoryList()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Surface;
        }

        private sealed class UiaTile : UiaVirtualElement
        {
            private readonly HistoryList list;
            private readonly int index;
            internal UiaTile(HistoryList list, int index) : base(list) { this.list = list; this.index = index; }
            internal override UiaInfo UiaDescribe()
            {
                if (index < 0 || index >= list.Count) return null;
                string name = index < list.tileNames.Length ? list.tileNames[index] : "";
                if (string.IsNullOrEmpty(name)) name = (index + 1).ToString();
                string meta = index < list.tileMetas.Length ? list.tileMetas[index] : "";
                UiaInfo i = new UiaInfo(UiaControlType.Button);
                i.Name = name;
                i.HelpText = string.IsNullOrEmpty(meta) ? (list.CurrentTag ?? "") : meta;
                i.Patterns = UiaPatterns.Invoke;
                i.Enabled = list.Enabled;
                i.KeyboardFocusable = list.Enabled && list.Visible;
                return i;
            }
            internal override Rectangle UiaBounds()
            {
                if (index >= 0 && index < list.tiles.Count) return list.RectangleToScreen(list.tiles[index]);
                return list.RectangleToScreen(list.ClientRectangle);
            }
            internal override bool UiaInvoke() { return list.ActivateUiaTile(index); }
            internal override void UiaFocus() { if (list.CanFocus) list.Focus(); }
            internal override bool UiaHasFocus() { return false; }
        }

        internal override UiaInfo UiaDescribe()
        {
            UiaInfo i = new UiaInfo(UiaControlType.List);
            i.Name = UiaName(caption);
            i.HelpText = string.IsNullOrEmpty(caption) ? (AccessibleDescription ?? "") : caption;
            i.Enabled = Enabled;
            return i;
        }

        internal override IList<IUiaElement> UiaVirtualChildren()
        {
            int n = Count;
            List<IUiaElement> list = new List<IUiaElement>(n);
            for (int k = 0; k < n; k++)
            {
                if (uiaTiles.Length < n)
                {
                    UiaTile[] grown = new UiaTile[Math.Max(n, 5)];
                    Array.Copy(uiaTiles, grown, uiaTiles.Length);
                    uiaTiles = grown;
                }
                if (uiaTiles[k] == null) uiaTiles[k] = new UiaTile(this, k);
                list.Add(uiaTiles[k]);
            }
            return list;
        }

        private void RaiseItemClicked(int index)
        {
            ClickedIndex = index;
            EventHandler h = ItemClicked;
            if (h != null) h(this, EventArgs.Empty);
        }

        internal bool ActivateUiaTile(int index)
        {
            if (!Enabled || index < 0 || index >= Count) return false;
            if (CanFocus) Focus();
            RaiseItemClicked(index);
            return true;
        }

        public string EmptyText
        {
            get { return emptyText; }
            set { emptyText = value ?? ""; Invalidate(); }
        }

        // One quiet line under the tiles, e.g. "只显示最近的 5 张壁纸". It lives
        // in this control rather than as a second card child because a card
        // places each child at an absolute position, and this line has to sit
        // directly under a strip whose height depends on how many tiles there
        // are.
        public string Caption
        {
            get { return caption; }
            set { caption = value ?? ""; Relayout(); Invalidate(); }
        }

        public bool StepMotion(double now)
        {
            bool live = false;
            live |= ringPos.Step(now);
            live |= hotT.Step(now);
            for (int i = activeTiles.Count - 1; i >= 0; i--)
            {
                Tile t = activeTiles[i];
                live |= t.Slot.Step(now);
                if (t.Exit && !t.Slot.Active)
                {
                    activeTiles.RemoveAt(i);
                    DisposeImage(t.Img);
                    t.Img = null;
                    live = true;
                }
            }
            if (live) Invalidate();
            return live;
        }

        // Entries in display order (oldest first); current is a position in the
        // same array. Names and metas are still accepted - the host builds them
        // for the click mapping - but the tiles show only the pictures.
        public void SetRows(string[] displayNames, string[] displayMetas, Image[] displayThumbs, int current)
        {
            SetRows(displayNames, displayMetas, displayThumbs, current, 0);
        }

        // sweepDirection: 0 = no directional change (startup, language change,
        // late thumbnail); +1 = forward step, tiles slide left and the new
        // print is pushed in from the right; -1 = backward step, tiles slide
        // right and the new print enters from the left. Tiles are matched by
        // name, so an interrupted animation retargets from its current slot.
        public void SetRows(string[] displayNames, string[] displayMetas, Image[] displayThumbs,
            int current, int sweepDirection)
        {
            string[] names = displayNames ?? new string[0];
            Image[] incoming = displayThumbs ?? new Image[0];
            int n = Math.Min(MaxTiles, Math.Min(names.Length, incoming.Length));
            if (n == 0)
            {
                DisposeAllTiles();
                tileNames = new string[0];
                tileMetas = new string[0];
                currentIndex = current;
                hotIndex = -1;
                hotT.Snap(0f);
                ringPos.Snap(0f);
                Relayout();
                Invalidate();
                return;
            }

            bool canAnimate = Motion.CanAnimate(this);
            bool hadRows = tileNames.Length > 0;
            int dir = sweepDirection < 0 ? -1 : (sweepDirection > 0 ? 1 : 0);
            bool animate = dir != 0 && canAnimate && hadRows;
            if (!animate) dir = 0;

            HashSet<Tile> matched = new HashSet<Tile>();
            for (int i = 0; i < n; i++)
            {
                string name = names[i] ?? "";
                Image img = incoming[i];
                Tile match = null;
                if (name.Length > 0)
                {
                    for (int k = 0; k < activeTiles.Count; k++)
                    {
                        Tile t = activeTiles[k];
                        if (t.Exit || matched.Contains(t)) continue;
                        if (string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase))
                        {
                            match = t;
                            break;
                        }
                    }
                }
                if (match != null)
                {
                    matched.Add(match);
                    match.Exit = false;
                    match.Target = i;
                    if (img != null && !ReferenceEquals(match.Img, img))
                    {
                        DisposeImage(match.Img);
                        match.Img = img;
                    }
                    if (animate)
                    {
                        match.Slot.To(i, TileSlideMs, MotionEase.OutQuart);
                    }
                    else if (!match.Slot.Active)
                    {
                        match.Slot.Snap(i);
                    }
                    else if (Math.Abs(match.Slot.Target - i) > 0.0001f)
                    {
                        match.Slot.To(i, TileSlideMs, MotionEase.OutQuart);
                    }
                }
                else
                {
                    Tile t = new Tile();
                    t.Name = name;
                    t.Img = img;
                    t.Target = i;
                    t.Slot.Snap(animate ? i + dir : i);
                    if (animate) t.Slot.To(i, TileSlideMs, MotionEase.OutQuart);
                    activeTiles.Add(t);
                    matched.Add(t);
                }
            }

            for (int k = activeTiles.Count - 1; k >= 0; k--)
            {
                Tile t = activeTiles[k];
                if (t.Exit || matched.Contains(t)) continue;
                if (animate)
                {
                    t.Exit = true;
                    int exitTarget = t.Target - dir;
                    t.Target = exitTarget;
                    t.Slot.To(exitTarget, TileSlideMs, MotionEase.OutQuart);
                }
                else
                {
                    activeTiles.RemoveAt(k);
                    DisposeImage(t.Img);
                    t.Img = null;
                }
            }
            if (!canAnimate)
            {
                for (int k = activeTiles.Count - 1; k >= 0; k--)
                {
                    if (!activeTiles[k].Exit) continue;
                    DisposeImage(activeTiles[k].Img);
                    activeTiles[k].Img = null;
                    activeTiles.RemoveAt(k);
                }
            }
            for (int i = n; i < incoming.Length; i++) DisposeImage(incoming[i]);

            tileNames = new string[n];
            Array.Copy(names, tileNames, n);
            tileMetas = new string[n];
            if (displayMetas != null) Array.Copy(displayMetas, tileMetas, Math.Min(n, displayMetas.Length));
            currentIndex = current;
            hotIndex = -1;
            hotT.Snap(0f);

            float ringTarget = current >= 0 ? current : 0f;
            bool ringMoved = Math.Abs(ringPos.Target - ringTarget) > 0.0001f
                || Math.Abs(ringPos.Value - ringTarget) > 0.0001f;
            if (canAnimate && hadRows && (animate || ringPos.Active))
            {
                if (ringMoved) ringPos.To(ringTarget, RingMs, MotionEase.OutQuart);
                if (ringPos.Active) Motion.Pump(this);
            }
            else
            {
                ringPos.Snap(ringTarget);
            }
            if (animate) Motion.Pump(this);
            Relayout();
            Invalidate();
        }

        private static void DisposeImage(Image img)
        {
            if (img == null) return;
            try { img.Dispose(); } catch { }
        }

        private void DisposeAllTiles()
        {
            for (int i = 0; i < activeTiles.Count; i++)
            {
                DisposeImage(activeTiles[i].Img);
                activeTiles[i].Img = null;
            }
            activeTiles.Clear();
        }

        // Height one row of tiles needs, plus the strip's padding and caption,
        // in DESIGN pixels. The caller scales it through Gfx.S like every other
        // card height. It is computed from the 684px card body rather than from
        // the live Width because ApplyPlacements asks for it before the control
        // has been given its new bounds - and because using device pixels here
        // made the host multiply by the DPI a second time (a 25% too-tall card
        // at 120%, double at 200%).
        public int PreferredHeight
        {
            get
            {
                if (Count == 0) return 34;
                // Five 128px tiles and their gaps fill the 684px body exactly,
                // and the tile size is fixed so the filmstrip keeps the same
                // height whether it holds one print or five - a one-entry
                // history used to make its single tile grow to 168px and push
                // the card 22px taller than the overview window.
                int w = 128;
                int h = (int)Math.Round(w * 9.0 / 16.0);
                int cap = caption.Length == 0 ? 0 : 22;
                return h + cap;
            }
        }

        private int TileH()
        {
            int w = TileW();
            // 16:9, the shape of the pictures themselves.
            return Math.Max(Gfx.S(this, 24), (int)Math.Round(w * 9.0 / 16.0));
        }

        public void ApplyTheme()
        {
            BackColor = Theme.Surface;
            ForeColor = Theme.Fore;
            Invalidate();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            Relayout();
        }

        private int Count { get { return Math.Min(MaxTiles, tileNames.Length); } }

        // Fixed 128px-wide prints (16:9 → 72 high): five of them plus the 8px
        // gaps and 6px side padding fill the 684px body exactly, and the strip
        // never changes height as history fills up.
        private const int TileWDesign = 128;

        private int TileW()
        {
            return Gfx.S(this, TileWDesign);
        }

        // Tile positions for one row of the filmstrip. The gap is computed for
        // the full MaxTiles grid regardless of how many tiles are present, so a
        // short history keeps the fixed slot rhythm. Dividing by count-1
        // instead stretched two entries to opposite ends of the card and made
        // the previous print jump to the far right on every switch.
        internal static List<Rectangle> LayoutRects(int width, int pad, int tileW, int tileH,
            int count, int maxTiles, int minGap)
        {
            List<Rectangle> rects = new List<Rectangle>();
            if (count <= 0 || maxTiles < 1) return rects;
            int gap = maxTiles > 1
                ? Math.Max(minGap, (width - pad * 2 - maxTiles * tileW) / (maxTiles - 1))
                : 0;
            for (int i = 0; i < count; i++)
                rects.Add(new Rectangle(pad + i * (tileW + gap), pad, tileW, tileH));
            return rects;
        }

        private void Relayout()
        {
            tiles.Clear();
            tiles.AddRange(LayoutRects(Width, PadPx, TileW(), TileH(), Count, MaxTiles, Gfx.S(this, 4)));
        }

        private int HitTest(Point p)
        {
            for (int i = 0; i < tiles.Count; i++)
            {
                if (tiles[i].Contains(p)) return i;
            }
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int i = HitTest(e.Location);
            if (i == hotIndex) return;
            hotIndex = i;
            Cursor = i >= 0 ? Cursors.Hand : Cursors.Default;
            hotT.Snap(0f);
            if (i >= 0 && Motion.CanAnimate(this))
            {
                hotT.To(1f, 150f, MotionEase.OutCubic);
                Motion.Pump(this);
            }
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            Cursor = Cursors.Default;
            if (hotIndex < 0) return;
            hotIndex = -1;
            hotT.Snap(0f);
            Invalidate();
        }

        private int pressedIndex = -1;

        // Row index passed with the last ItemClicked (a display index, not a
        // timeline index - the host owns that mapping).
        public int ClickedIndex { get; private set; }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            pressedIndex = HitTest(e.Location);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int i = HitTest(e.Location);
            if (i < 0 || i != pressedIndex) { pressedIndex = -1; return; }
            pressedIndex = -1;
            RaiseItemClicked(i);
        }

        private float SlotPitch()
        {
            List<Rectangle> slots = LayoutRects(Width, PadPx, TileW(), TileH(), 2, MaxTiles, Gfx.S(this, 4));
            if (slots.Count >= 2) return slots[1].X - slots[0].X;
            return TileW() + Gfx.S(this, 4);
        }

        private RectangleF SlotRect(float slot, float pitch)
        {
            int y = tiles.Count > 0 ? tiles[0].Y : PadPx;
            return new RectangleF(PadPx + slot * pitch, y, TileW(), TileH());
        }

        private void DrawTile(Graphics g, Tile t, float pitch, float rad, bool isCur, bool isHot, float hotVal)
        {
            RectangleF rr = SlotRect(t.Slot.Value, pitch);
            if (rr.Right < -1f || rr.X > Width + 1f) return;
            Image img = t.Img;
            if (img != null)
            {
                GraphicsState st = g.Save();
                using (GraphicsPath clip = Gfx.Round(rr, rad))
                {
                    g.SetClip(clip, CombineMode.Intersect);
                    float scale = Math.Max(rr.Width / img.Width, rr.Height / img.Height);
                    float dw = img.Width * scale, dh = img.Height * scale;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(img, rr.X + (rr.Width - dw) / 2f, rr.Y + (rr.Height - dh) / 2f, dw, dh);
                }
                g.Restore(st);
            }
            else
            {
                Gfx.FillRound(g, rr, rad, Theme.TilePlaceholder);
            }

            float hv = isHot ? Gfx.Clamp01(hotVal) : 0f;
            // The print currently on the wall carries a safelight wash; a
            // hovered tile lifts quietly with a tint and border.
            if (isCur)
            {
                using (SolidBrush b = new SolidBrush(Gfx.Fade(Theme.Accent, 34f / 255f)))
                using (GraphicsPath p = Gfx.Round(rr, rad)) g.FillPath(b, p);
            }
            else if (hv > 0.001f)
            {
                using (SolidBrush b = new SolidBrush(Gfx.Fade(Theme.Fore, (26f / 255f) * hv)))
                using (GraphicsPath p = Gfx.Round(rr, rad)) g.FillPath(b, p);
            }

            Color border = isCur ? Theme.Accent : Gfx.Mix(Theme.Border, Theme.ForeMuted, hv * 0.65f);
            Gfx.StrokeRound(g, rr, rad, border, isCur ? 2f : 1f);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Surface);

            if (Count == 0 && activeTiles.Count == 0)
            {
                if (emptyText.Length > 0)
                {
                    Gfx.Text(g, emptyText, Theme.UiFont(this, Theme.FsSub), Theme.ForeMuted,
                        new Rectangle(Gfx.S(this, 4), 0, Math.Max(0, Width - Gfx.S(this, 8)),
                            Math.Max(Gfx.S(this, 28), Height)),
                        Gfx.LeftMid);
                }
                return;
            }

            float rad = Gfx.S(this, Theme.RadTile);
            float pitch = SlotPitch();
            // Clip the strip band so entering and exiting prints slide out of
            // (and into) the card edge instead of painting over the caption
            // or outside the control.
            GraphicsState outer = g.Save();
            g.SetClip(new RectangleF(0, 0, Width, PadPx + TileH()), CombineMode.Intersect);
            for (int i = 0; i < activeTiles.Count; i++)
            {
                Tile t = activeTiles[i];
                bool isCur = !t.Exit && t.Target == currentIndex;
                bool isHot = !t.Exit && !isCur && t.Target == hotIndex;
                DrawTile(g, t, pitch, rad, isCur, isHot, hotT.Value);
            }
            if (currentIndex >= 0 && activeTiles.Count > 0)
            {
                // Glides from the old current slot to the new one, including
                // when a rapid second click interrupts the first glide.
                RectangleF ring = SlotRect(ringPos.Value, pitch);
                Gfx.StrokeRound(g, ring, rad, Theme.Accent, 2f);
            }
            g.Restore(outer);

            // The caption sits directly under the tiles, indented to line up
            // with the first tile's left edge.
            if (caption.Length > 0)
            {
                Gfx.Text(g, caption, Theme.UiFont(this, Theme.FsCap), Theme.ForeMuted,
                    new Rectangle(PadPx, PadPx + TileH() + Gfx.S(this, 4),
                        Math.Max(0, Width - PadPx * 2), Gfx.S(this, 18)),
                    Gfx.Ellipsis(Gfx.LeftMid));
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DisposeAllTiles();
                tileNames = new string[0];
            }
            base.Dispose(disposing);
        }
    }

    // ---- preview thumbnail ----------------------------------------------

    // The design's ".shot": a rounded 16:9 thumbnail of the current
    // wallpaper, cropped to fill (object-fit:cover), with an optional pill
    // floating in the top-left corner.
    internal class PreviewBox : Control, IThemed, IMotionHost
    {
        private Image image;
        private Image oldImage;
        private string pill = "";
        private string caption = "";
        private string emptyText = "";
        private readonly MotionValue swapT = new MotionValue(1f);
        private ImageAttributes fadeAttrs;
        private int sweepDir = 1;

        public PreviewBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Surface;
        }

        // Direction of the next print change: +1 (next / forward) sweeps the
        // new print in from the left moving right, -1 (previous) from the
        // right moving left. Set by the host just before assigning a new Image.
        public int SweepDirection
        {
            get { return sweepDir; }
            set { sweepDir = value < 0 ? -1 : 1; }
        }

        public Image Image
        {
            get { return image; }
            set
            {
                // ThumbCache.Get hands out a NEW Bitmap on every call, so the
                // box owns its current and outgoing images and disposes both
                // when replaced. The previous picture stays alive only for the
                // length of the print-change transition.
                Image previous = image;
                if (ReferenceEquals(previous, value)) return;
                bool canAnimate = previous != null && value != null && Motion.CanAnimate(this);
                if (!canAnimate)
                {
                    DisposeOutgoing();
                    image = value;
                    if (previous != null)
                    {
                        try { previous.Dispose(); } catch { }
                    }
                    swapT.Snap(1f);
                }
                else
                {
                    // A rapid second switch continues from the current blend
                    // progress instead of flashing the whole old print back.
                    float start = swapT.Active ? Math.Min(0.82f, Math.Max(0.12f, swapT.Value)) : 0f;
                    DisposeOutgoing();
                    image = value;
                    oldImage = previous;
                    swapT.Snap(start);
                    int ms = (int)Math.Round(440f * (1f - start));
                    swapT.To(1f, Math.Max(180, ms), MotionEase.OutQuart);
                    Motion.Pump(this);
                }
                Invalidate();
            }
        }

        public string Pill
        {
            get { return pill; }
            set { pill = value ?? ""; Invalidate(); }
        }

        // File name printed over the bottom scrim, like a caption on a print.
        public string Caption
        {
            get { return caption; }
            set { caption = value ?? ""; Invalidate(); }
        }

        public string EmptyText
        {
            get { return emptyText; }
            set { emptyText = value ?? ""; Invalidate(); }
        }

        public void ApplyTheme()
        {
            BackColor = Theme.Surface;
            Invalidate();
        }

        internal override UiaInfo UiaDescribe()
        {
            string name = UiaName(string.IsNullOrEmpty(caption) ? emptyText : caption);
            if (string.IsNullOrEmpty(name)) return base.UiaDescribe();
            UiaInfo i = new UiaInfo(UiaControlType.Image);
            i.Name = name;
            string desc = AccessibleDescription ?? "";
            if (!string.IsNullOrEmpty(pill))
            {
                if (desc.Length > 0) desc += " · ";
                desc += pill;
            }
            i.HelpText = desc;
            i.Enabled = Enabled;
            return i;
        }

        public bool StepMotion(double now)
        {
            bool live = swapT.Step(now);
            if (!swapT.Active && oldImage != null)
            {
                try { oldImage.Dispose(); } catch { }
                oldImage = null;
                live = true;
            }
            if (live) Invalidate();
            return live;
        }

        private void DisposeOutgoing()
        {
            if (oldImage == null) return;
            try { oldImage.Dispose(); } catch { }
            oldImage = null;
        }

        private Rectangle CoverSource(Image img)
        {
            float boxAspect = Width / (float)Height;
            float imgAspect = img.Width / (float)img.Height;
            int srcW, srcH;
            if (imgAspect > boxAspect)
            {
                srcH = img.Height;
                srcW = (int)Math.Round(img.Height * boxAspect);
            }
            else
            {
                srcW = img.Width;
                srcH = (int)Math.Round(img.Width / boxAspect);
            }
            srcW = Math.Max(1, Math.Min(srcW, img.Width));
            srcH = Math.Max(1, Math.Min(srcH, img.Height));
            return new Rectangle(
                (img.Width - srcW) / 2, (img.Height - srcH) / 2, srcW, srcH);
        }

        // Draws the picture cover-cropped into the box, intersected with any
        // clip the caller already set.
        private void DrawCover(Graphics g, Image img, RectangleF rr, float rad)
        {
            if (img == null || Width <= 2 || Height <= 2) return;
            Rectangle src = CoverSource(img);
            GraphicsState st = g.Save();
            using (GraphicsPath clip = Gfx.Round(rr, rad))
            {
                g.SetClip(clip, CombineMode.Intersect);
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.DrawImage(img, new Rectangle(0, 0, Width, Height), src, GraphicsUnit.Pixel);
            }
            g.Restore(st);
        }

        private void DrawCoverAlpha(Graphics g, Image img, Rectangle src,
            float x0, float x1, float alpha)
        {
            if (fadeAttrs == null) fadeAttrs = new ImageAttributes();
            fadeAttrs.SetAlpha(alpha);
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            float sx = src.X + src.Width * (x0 / Width);
            float sw = src.Width * ((x1 - x0) / Width);
            g.DrawImage(img,
                new RectangleF(x0, 0f, x1 - x0, Height),
                new RectangleF(sx, src.Y, sw, src.Height),
                GraphicsUnit.Pixel, fadeAttrs);
        }

        // The authored print change: the new print arrives behind a feathered
        // safelight gradient band that travels with sweepDir. The band is a
        // stepped alpha ramp (the shim has no gradient brush) drawn over the
        // outgoing print, so the swap reads as a developing print instead of
        // a hard wipe.
        private void DrawGradientReveal(Graphics g, RectangleF rr, float rad,
            Image oldImg, Image newImg, float t, int dir)
        {
            DrawCover(g, oldImg, rr, rad);
            Rectangle src = CoverSource(newImg);
            float w = Width, h = Height;
            float band = Math.Max(Gfx.S(this, 52), Math.Min(w * 0.36f, Gfx.S(this, 132)));
            float u0 = -band + (w + band) * t;
            float u1 = u0 + band;
            float x0 = dir < 0 ? w - u1 : u0;
            float x1 = dir < 0 ? w - u0 : u1;

            using (GraphicsPath clip = Gfx.Round(rr, rad))
            {
                // Fully revealed side of the band.
                float fullA = dir < 0 ? x1 : 0f;
                float fullB = dir < 0 ? w : x0;
                if (fullB > fullA + 0.01f)
                {
                    GraphicsState st = g.Save();
                    g.SetClip(clip, CombineMode.Intersect);
                    g.SetClip(new RectangleF(fullA, 0f, fullB - fullA, h), CombineMode.Intersect);
                    DrawCover(g, newImg, rr, rad);
                    g.Restore(st);
                }

                const int Slices = 24;
                for (int k = 0; k < Slices; k++)
                {
                    float sx0 = x0 + (x1 - x0) * k / Slices;
                    float sx1 = x0 + (x1 - x0) * (k + 1) / Slices;
                    float a0 = Math.Max(0f, sx0);
                    float a1 = Math.Min(w, sx1);
                    if (a1 - a0 <= 0.01f) continue;
                    float alpha = dir >= 0
                        ? 1f - (k + 0.5f) / Slices
                        : (k + 0.5f) / Slices;
                    if (alpha <= 0.01f) continue;
                    GraphicsState st = g.Save();
                    g.SetClip(clip, CombineMode.Intersect);
                    g.SetClip(new RectangleF(a0, 0f, a1 - a0, h), CombineMode.Intersect);
                    DrawCoverAlpha(g, newImg, src, a0, a1, alpha);
                    g.Restore(st);
                }
            }

            float wave = (float)Math.Sin(Math.PI * Gfx.Clamp01(t));
            if (wave > 0.01f)
            {
                float edge = dir < 0 ? x0 : x1;
                GraphicsState st2 = g.Save();
                using (GraphicsPath clip2 = Gfx.Round(rr, rad)) g.SetClip(clip2);
                Gfx.SweepLine(g, new RectangleF(0f, 0f, w, h), edge, wave * 0.8f, Gfx.S(this, 1.8f));
                g.Restore(st2);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Surface);

            float rad = Gfx.S(this, 10);
            RectangleF rr = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            bool hasOld = oldImage != null && Width > 2 && Height > 2;
            bool hasImage = image != null && Width > 2 && Height > 2;
            Gfx.FillRound(g, rr, rad, Theme.Subtle);

            if (hasOld) DrawCover(g, oldImage, rr, rad);
            if (hasImage)
            {
                if (hasOld)
                {
                    DrawGradientReveal(g, rr, rad, oldImage, image,
                        Gfx.Clamp01(swapT.Value), sweepDir);
                }
                else
                {
                    DrawCover(g, image, rr, rad);
                }

                // Bottom scrim so the file name stays readable over any
                // picture. Painted as stepped bands: the shim has no gradient
                // brush, and 14 bands at this size read as a smooth fade.
                if (caption.Length > 0)
                {
                    int gh = (int)Math.Min(Height * 0.52f, Gfx.S(this, 66));
                    GraphicsState st2 = g.Save();
                    using (GraphicsPath clip = Gfx.Round(rr, rad))
                    {
                        g.SetClip(clip, CombineMode.Intersect);
                        // One 1px row per alpha step: overlapping translucent
                        // bands compounded at the seams and showed as stripes.
                        for (int row = 0; row < gh; row++)
                        {
                            float t = (row + 1) / (float)gh;
                            int a = (int)(Theme.ThumbGradient.A * t * t);
                            using (SolidBrush b = new SolidBrush(Color.FromArgb(a, Theme.ThumbGradient)))
                            {
                                g.FillRectangle(b, 0, Height - gh + row, Width, 1);
                            }
                        }
                    }
                    g.Restore(st2);
                    Font fcap = Theme.UiFont(Theme.FsBodySm, Theme.WeightSemiBold, DeviceDpi);
                    int pad = Gfx.S(this, 12);
                    int capH = Gfx.S(this, 20);
                    Gfx.Text(g, caption, fcap, Color.White,
                        new Rectangle(pad, Height - Gfx.S(this, 10) - capH,
                            Math.Max(0, Width - pad * 2), capH),
                        Gfx.Ellipsis(Gfx.LeftMid));
                }
            }
            else if (emptyText.Length > 0)
            {
                Gfx.Text(g, emptyText, Theme.UiFont(this, Theme.FsSub), Theme.ForeMuted,
                    new Rectangle(0, 0, Width, Height), Gfx.CenterMid);
            }

            Gfx.StrokeRound(g, rr, rad, Theme.Border, 1f);

            if (hasImage && pill.Length > 0 && Width > Gfx.S(this, 40))
            {
                Font fp = Theme.UiFont(Theme.FsCap, Theme.WeightSemiBold, DeviceDpi);
                int dot = Gfx.S(this, 6);
                int padX = Gfx.S(this, 9);
                int w = TextRenderer.MeasureText(pill, fp).Width + dot + padX * 2 + Gfx.S(this, 6);
                int h = Gfx.S(this, 22);
                RectangleF pr = new RectangleF(Gfx.S(this, 10), Gfx.S(this, 10), w, h);
                Gfx.FillRound(g, pr, h / 2f, Theme.NowPill);
                Color dotInk = Theme.IsDark ? Theme.Accent : Color.FromArgb(0xFF, 0xB3, 0x7E);
                using (SolidBrush b = new SolidBrush(dotInk))
                {
                    g.FillEllipse(b, pr.X + padX, pr.Y + (h - dot) / 2f, dot, dot);
                }
                Gfx.Text(g, pill, fp, Color.White,
                    new Rectangle((int)pr.X + padX + dot + Gfx.S(this, 6), (int)pr.Y,
                        w, (int)h), Gfx.LeftMid);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DisposeOutgoing();
                if (fadeAttrs != null)
                {
                    fadeAttrs.Dispose();
                    fadeAttrs = null;
                }
                if (image != null)
                {
                    try { image.Dispose(); } catch { }
                    image = null;
                }
            }
            base.Dispose(disposing);
        }
    }

    // ---- key cap (hotkey capture) ---------------------------------------

    // The design's ".keycap": a mono key box that takes a click and then
    // waits for a key combination. Only Ctrl+digit is meaningful to this
    // program (that is what HotkeyManager can register), so capture accepts
    // exactly that, plus Delete for "none" and Escape to back out.
    internal sealed class KeyCapButton : Control, IThemed, IMotionHost
    {
        private bool hover;
        private bool capturing;
        private int value = -1;          // -1 none, 0-9 = Ctrl+digit
        private string noneText = "";
        private string captureText = "";
        private readonly MotionValue hoverT = new MotionValue(0f);
        private readonly MotionValue capT = new MotionValue(0f);

        // Raised when the user commits (including "none"). The host reads
        // Value and persists it.
        public event EventHandler Captured;

        public KeyCapButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable, true);
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            TabStop = true;
        }

        public int Value
        {
            get { return value; }
            set { this.value = value; Invalidate(); }
        }

        public string NoneText
        {
            get { return noneText; }
            set { noneText = value ?? ""; Invalidate(); }
        }

        public string CaptureText
        {
            get { return captureText; }
            set { captureText = value ?? ""; Invalidate(); }
        }

        public bool Capturing
        {
            get { return capturing; }
        }

        // The host gates its global-hotkey handling on this while a capture
        // is in flight: otherwise pressing Ctrl+9 to bind it would also
        // switch the wallpaper.
        public static bool AnyCapturing;

        public void BeginCapture()
        {
            if (capturing) return;
            capturing = true;
            AnyCapturing = true;
            Focus();
            if (Motion.CanAnimate(this))
            {
                if (capT.To(1f, 180f, MotionEase.OutCubic)) Motion.Pump(this);
            }
            else capT.Snap(1f);
            Invalidate();
        }

        public void CancelCapture()
        {
            if (!capturing) return;
            capturing = false;
            AnyCapturing = false;
            if (Motion.CanAnimate(this))
            {
                if (capT.To(0f, 160f, MotionEase.OutCubic)) Motion.Pump(this);
            }
            else capT.Snap(0f);
            Invalidate();
        }

        public void ApplyTheme()
        {
            ForeColor = Theme.Fore;
            Invalidate();
        }

        internal override UiaInfo UiaDescribe()
        {
            string shown = capturing
                ? (captureText.Length > 0 ? captureText : "...")
                : (value >= 0 ? "Ctrl+" + value : noneText);
            UiaInfo i = new UiaInfo(UiaControlType.Button);
            i.Name = UiaName(string.IsNullOrEmpty(AccessibleName) ? noneText : AccessibleName);
            i.Value = shown;
            i.HelpText = capturing ? shown : ((AccessibleDescription ?? "") + (string.IsNullOrEmpty(AccessibleDescription) ? "" : " · ") + shown);
            i.Patterns = UiaPatterns.Invoke;
            i.Enabled = Enabled;
            i.KeyboardFocusable = Enabled && Visible && TabStop;
            return i;
        }

        internal override bool UiaInvokeAction()
        {
            if (!Enabled) return false;
            // Same order as a pointer press: take keyboard focus first, then
            // arm capture.  Arming before Focus could let a focus transition's
            // LostFocus cancel the capture that was just started.
            if (CanFocus) Focus();
            BeginCapture();
            return true;
        }

        internal override void UiaFocusAction() { if (CanFocus) Focus(); }

        public bool StepMotion(double now)
        {
            bool live = false;
            live |= hoverT.Step(now);
            live |= capT.Step(now);
            if (live) Invalidate();
            return live;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hover = true;
            base.OnMouseEnter(e);
            if (hoverT.To(1f, 140f, MotionEase.OutCubic)) Motion.Pump(this);
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hover = false;
            base.OnMouseLeave(e);
            if (hoverT.To(0f, 140f, MotionEase.OutCubic)) Motion.Pump(this);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            BeginCapture();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            CancelCapture();
        }

        protected override bool IsInputKey(Keys keyData)
        {
            if (capturing) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!capturing) return;

            if (e.KeyCode == Keys.Escape)
            {
                CancelCapture();
                e.Handled = true;
                return;
            }

            if (e.KeyCode == Keys.Delete || e.KeyCode == Keys.Back)
            {
                value = -1;
                CancelCapture();
                EventHandler h0 = Captured;
                if (h0 != null) h0(this, EventArgs.Empty);
                e.Handled = true;
                return;
            }

            // Ctrl+digit only - that is the whole space HotkeyManager can
            // register, so anything else is rejected rather than stored and
            // silently failing at RegisterHotKey time.
            if (e.Control && e.KeyCode >= Keys.D0 && e.KeyCode <= Keys.D9)
            {
                value = e.KeyCode - Keys.D0;
                CancelCapture();
                EventHandler h = Captured;
                if (h != null) h(this, EventArgs.Empty);
                e.Handled = true;
                return;
            }
            if (e.Control && e.KeyCode >= Keys.NumPad0 && e.KeyCode <= Keys.NumPad9)
            {
                value = e.KeyCode - Keys.NumPad0;
                CancelCapture();
                EventHandler h = Captured;
                if (h != null) h(this, EventArgs.Empty);
                e.Handled = true;
                return;
            }
            e.Handled = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Surface);

            float rad = Gfx.S(this, Theme.RadBtn);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);

            float hv = Gfx.Clamp01(hoverT.Value);
            float cv = Gfx.Clamp01(capT.Value);
            Color back = Gfx.Mix(Gfx.Mix(Theme.Surface, Theme.Hover, hv), Theme.AccentSoft, cv);
            Color border = Gfx.Mix(Theme.Border, Theme.AccentText, cv);
            Color fore = Gfx.Mix(Theme.Fore, Theme.AccentText, cv);
            Gfx.FillRound(g, r, rad, back);
            Gfx.StrokeRound(g, r, rad, border, 1f);

            string label = capturing
                ? (captureText.Length > 0 ? captureText : "...")
                : (value >= 0 ? "Ctrl+" + value.ToString() : noneText);

            Font f = Theme.MonoFont(this, Theme.FsBodySm);
            Gfx.Text(g, label, f, fore,
                new Rectangle(0, 0, Width, Height), Gfx.Ellipsis(Gfx.CenterMid));

            if (InputMode.Keyboard && Focused && !capturing) Gfx.FocusRing(g, r, rad, this);
        }
    }

    // ---- labels ---------------------------------------------------------

    // A Label that paints itself, so its font is resolved from the control's
    // *current* DPI every frame. A plain Label takes a Font instance once, at
    // construction, when the control is still at the 96 DPI default - on a
    // 150% monitor it then renders at the wrong size until something rescales
    // it. Everything else in this kit draws text through Theme.UiFont(control).
    internal enum LabelStyle
    {
        PageTitle, PreviewName, CardTitle, CardNote, Body, BodyBold, Sub, Cap,
        Mono, MonoSm, StatNum, SectionTitle
    }

    internal class KitLabel : Control, IThemed, IMotionHost
    {
        private LabelStyle style = LabelStyle.Body;
        private bool muted;
        private bool wrap;
        private bool ellipsis = true;
        private Color? ink;
        private ContentAlignment align = ContentAlignment.MiddleLeft;
        // Numeric labels used by the overview facts can count to their new
        // value instead of jumping; Text always holds the settled value so
        // diagnostics read the truth.
        private bool countMode;
        private bool countAnim;
        private long countFrom;
        private long countTo;
        private readonly MotionValue countT = new MotionValue(1f);

        public void SetCount(long value, bool animate = true)
        {
            countMode = true;
            Text = value.ToString();
            if (!countAnim && countTo == value) return;
            long shownNow = countAnim
                ? (long)Math.Round(countFrom + (countTo - countFrom) * countT.Value)
                : countTo;
            if (!animate || !Motion.CanAnimate(this) || shownNow == value)
            {
                countFrom = countTo = value;
                countT.Snap(1f);
                countAnim = false;
                Invalidate();
                return;
            }
            countFrom = shownNow;
            countTo = value;
            countT.Snap(0f);
            countT.To(1f, 360f, MotionEase.OutCubic);
            countAnim = true;
            Motion.Pump(this);
            Invalidate();
        }

        public bool StepMotion(double now)
        {
            if (!countAnim) return false;
            bool live = countT.Step(now);
            if (!countT.Active) countAnim = false;
            if (live) Invalidate();
            return live;
        }

        public KitLabel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        internal override UiaInfo UiaDescribe()
        {
            string name = UiaName(Text);
            if (string.IsNullOrEmpty(name)) return base.UiaDescribe();
            UiaInfo i = new UiaInfo(UiaControlType.Text);
            i.Name = name;
            i.HelpText = AccessibleDescription ?? "";
            i.Enabled = Enabled;
            return i;
        }

        public LabelStyle Style
        {
            get { return style; }
            set { style = value; Invalidate(); }
        }

        public bool Muted
        {
            get { return muted; }
            set { muted = value; Invalidate(); }
        }

        // Wrap instead of clipping, for multi-line explanations.
        public bool Wrap
        {
            get { return wrap; }
            set { wrap = value; Invalidate(); }
        }

        public bool Ellipsis
        {
            get { return ellipsis; }
            set { ellipsis = value; Invalidate(); }
        }

        public ContentAlignment Align
        {
            get { return align; }
            set { align = value; Invalidate(); }
        }

        // Explicit ink, for the cases where the caller knows better than the
        // style (accent, warn, ...).
        public Color? Ink
        {
            get { return ink; }
            set { ink = value; Invalidate(); }
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            Invalidate();
        }

        public void ApplyTheme()
        {
            ForeColor = muted ? Theme.MutedStrong : Theme.Fore;
            Invalidate();
        }

        // Dependent rows grey their caption (and note) through the standard
        // Control.Enabled flag, using the same disabled ink as buttons and
        // fields. Repaint when that flag flips.
        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Invalidate();
        }

        private Font ResolveFont()
        {
            switch (style)
            {
                case LabelStyle.PageTitle:
                    return Theme.UiFont(Theme.FsPageTitle, Theme.WeightSemiBold, DeviceDpi);
                case LabelStyle.PreviewName:
                    return Theme.UiFont(Theme.FsPreviewName, Theme.WeightSemiBold, DeviceDpi);
                case LabelStyle.CardTitle:
                    return Theme.UiFont(Theme.FsCardTitle, Theme.WeightSemiBold, DeviceDpi);
                case LabelStyle.CardNote:
                    return Theme.UiFont(this, Theme.FsCardNote);
                case LabelStyle.BodyBold:
                    return Theme.UiFont(Theme.FsBodySm, Theme.WeightSemiBold, DeviceDpi);
                case LabelStyle.Sub:
                    return Theme.UiFont(this, Theme.FsSub);
                case LabelStyle.Cap:
                    return Theme.UiFont(this, Theme.FsCap);
                case LabelStyle.Mono:
                    return Theme.MonoFont(this, Theme.FsMono);
                case LabelStyle.MonoSm:
                    return Theme.MonoFont(this, Theme.FsMonoSm);
                case LabelStyle.StatNum:
                    // Numerals in the UI face, not monospace: they are facts
                    // about the collection, not code.
                    return Theme.UiFont(Theme.FsStatNum, Theme.WeightSemiBold, DeviceDpi);
                case LabelStyle.SectionTitle:
                    return Theme.UiFont(15f, Theme.WeightSemiBold, DeviceDpi);
                default:
                    return Theme.UiFont(this, Theme.FsBodySm);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // Transparent: let the card behind show through.
            if (Parent != null) { g.Clear(Parent.BackColor); }

            Color c = !Enabled ? Theme.DisabledText : (ink ?? (muted ? Theme.MutedStrong : Theme.Fore));
            Font f = ResolveFont();
            string draw = Text;
            if (countMode && countAnim)
            {
                long v = (long)Math.Round(countFrom + (countTo - countFrom) * countT.Value);
                draw = v.ToString();
            }
            Size need = wrap
                ? TextRenderer.MeasureText(draw, f, new Size(Math.Max(1, Width), 0),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix)
                : TextRenderer.MeasureText(draw, f);

            Rectangle box = new Rectangle(0, 0, Width, Height);
            if (!wrap)
            {
                box.Height = Math.Min(Height, need.Height);
                if (align == ContentAlignment.MiddleLeft || align == ContentAlignment.MiddleCenter ||
                    align == ContentAlignment.MiddleRight)
                {
                    box.Y = Math.Max(0, (Height - box.Height) / 2);
                }
            }
            if (wrap && need.Height > Height)
            {
                box.Height = Height;
            }

            TextFormatFlags flags;
            switch (align)
            {
                case ContentAlignment.MiddleCenter:
                    flags = Gfx.CenterMid; break;
                case ContentAlignment.MiddleRight:
                case ContentAlignment.TopRight:
                    flags = Gfx.RightMid; break;
                default:
                    flags = wrap ? Gfx.LeftTop : Gfx.LeftMid; break;
            }
            if (!wrap && ellipsis) flags = Gfx.Ellipsis(flags);
            Gfx.Text(g, draw, f, c, box, flags);
        }
    }

    // ---- grouped sub-rows plate ------------------------------------------

    // The recessed plate that groups the rows belonging to one master switch
    // inside a card. It is a real container: the rows live inside it, so their
    // labels (which clear with Parent.BackColor) paint on the plate's own fill
    // instead of punching holes in it, and the switches are laid out against
    // the plate's width rather than the card's.
    internal sealed class GroupPlate : Panel, IThemed
    {
        private const int RowH = 48;
        private const int Pad = 18;
        private const int RowGap = 12;
        private KitLabel[] titles;
        private KitLabel[] notes;
        private ToggleSwitch[] switches;
        private ResetButton[] resets;
        private bool[] rowModified;

        public GroupPlate()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = false;
            BackColor = Theme.InputBack;
        }

        public void SetRows(KitLabel[] rowTitles, KitLabel[] rowNotes, ToggleSwitch[] rowSwitches)
        {
            titles = rowTitles;
            notes = rowNotes;
            switches = rowSwitches;
            for (int i = 0; i < titles.Length; i++)
            {
                Controls.Add(titles[i]);
                Controls.Add(notes[i]);
                Controls.Add(switches[i]);
            }
            LayoutRows();
        }

        public void SetRowResets(ResetButton[] rowResets, bool[] modified)
        {
            resets = rowResets;
            rowModified = modified;
            if (resets != null)
            {
                for (int i = 0; i < resets.Length; i++)
                    if (resets[i] != null) Controls.Add(resets[i]);
            }
            LayoutRows();
        }

        public ResetButton ResetAt(int i)
        {
            return resets != null && i >= 0 && i < resets.Length ? resets[i] : null;
        }

        public void ApplyResetState(int i, bool modified)
        {
            if (rowModified == null || i < 0 || i >= rowModified.Length) return;
            if (rowModified[i] == modified) return;
            rowModified[i] = modified;
            Invalidate();
        }

        // Design coordinates scaled to the live DPI: rows are 48 tall, text
        // starts 18 in from the left, switches end 18 from the right and the
        // text column stops short of them.
        public void LayoutRows()
        {
            if (titles == null) return;
            int pad = Gfx.S(this, Pad);
            int swW = Gfx.S(this, Theme.SwitchW);
            int swH = Gfx.S(this, Theme.SwitchH);
            int resetW = resets != null ? Gfx.S(this, 24) : 0;
            int resetGap = resets != null ? Gfx.S(this, 6) : 0;
            int textW = Math.Max(0, Width - pad * 2 - swW - Gfx.S(this, RowGap) - resetW - resetGap);
            for (int i = 0; i < titles.Length; i++)
            {
                int top = Gfx.S(this, i * RowH);
                titles[i].SetBounds(pad, top + Gfx.S(this, 7), textW, Gfx.S(this, 18));
                notes[i].SetBounds(pad, top + Gfx.S(this, 26), textW, Gfx.S(this, 16));
                int swX = Width - pad - swW;
                switches[i].SetBounds(swX, top + Gfx.S(this, 8), swW, swH);
                if (resets != null && resets[i] != null)
                    resets[i].SetBounds(swX - resetGap - resetW, top + Gfx.S(this, 12), resetW, Gfx.S(this, 24));
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutRows();
        }

        public void ApplyTheme()
        {
            BackColor = Theme.InputBack;
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs pevent) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Surface);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            Gfx.FillRound(g, r, Gfx.S(this, Theme.RadInput), Theme.InputBack);
            Gfx.StrokeRound(g, r, Gfx.S(this, Theme.RadInput), Theme.Border, 1f);
            if (rowModified != null)
            {
                float bw = Math.Max(2f, Gfx.S(this, 3));
                for (int i = 0; i < rowModified.Length && i < titles.Length; i++)
                {
                    if (!rowModified[i]) continue;
                    int top = Gfx.S(this, i * RowH);
                    Gfx.FillRound(g, new RectangleF(Gfx.S(this, 5), top + Gfx.S(this, 9),
                        bw, Math.Max(4f, Gfx.S(this, RowH - 18))), bw / 2f, Theme.Accent);
                }
            }
        }
    }

    // ---- hairline separator ---------------------------------------------

    // The design's ".sep": a full-width hairline in the border colour.
    internal sealed class Rule : Control, IThemed
    {
        public Rule()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Height = 1;
        }

        public void ApplyTheme()
        {
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent != null ? Parent.BackColor : Theme.Surface);
            Gfx.Line(e.Graphics, 0, 0.5f, Width, 0.5f, Theme.Border, 1f);
        }
    }

    // ---- wallpaper source list ------------------------------------------

    // One row per source folder: a switch, the folder name, its path, how many
    // wallpapers the last scan found, and a remove button. Owner-drawn for the
    // same reason as the other lists here - a ListView cannot follow the
    // palette or the DPI.
    //
    // The control holds no policy. The caller hands it a folder list and a set
    // of switched-off folders and gets Changed back when a row is clicked;
    // whether that means "write the config now" or "mark the window dirty" is
    // the window's decision. Counts arrive later, one source at a time, from
    // whatever background scan the caller runs.
    internal sealed class CloudRow
    {
        public string Id = "";
        public string Name = "";
        public string Status = "";
        public string CountText = "";
        public bool Enabled = true;
        public bool Warn;
    }

    internal class SourceList : Control, IThemed, IMotionHost
    {
        private readonly List<string> folders = new List<string>();
        private readonly List<CloudRow> cloudRows = new List<CloudRow>();
        private const string CloudKeyPrefix = "\u0001cloud:";
        private readonly HashSet<string> off = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> counts =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        // One knob channel per row, keyed by folder so row reordering never
        // carries another folder's animation across.
        private readonly Dictionary<string, MotionValue> onAnims =
            new Dictionary<string, MotionValue>(StringComparer.OrdinalIgnoreCase);
        private readonly MotionValue rowHotT = new MotionValue(0f);
        private readonly MotionValue killHotT = new MotionValue(0f);

        private int hotRow = -1;
        private int hotKill = -1;
        private readonly Dictionary<string, UiaRowToggle> uiaToggles =
            new Dictionary<string, UiaRowToggle>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, UiaRowRemove> uiaRemoves =
            new Dictionary<string, UiaRowRemove>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, UiaCloudToggle> uiaCloudToggles =
            new Dictionary<string, UiaCloudToggle>(StringComparer.OrdinalIgnoreCase);

        public event EventHandler Changed;
        public event Action<string, bool> CloudToggled;

        public int RowH = 48;

        public string EmptyText = "";
        public string PendingText = "";
        public string UnavailableText = "";

        private int FindFolder(string folder)
        {
            for (int i = 0; i < folders.Count; i++)
                if (string.Equals(folders[i], folder, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        private sealed class UiaRowToggle : UiaVirtualElement
        {
            private readonly SourceList list;
            private readonly string folder;
            internal UiaRowToggle(SourceList list, string folder) : base(list) { this.list = list; this.folder = folder; }
            internal override UiaInfo UiaDescribe()
            {
                int idx = list.FindFolder(folder);
                if (idx < 0) return null;
                UiaInfo i = new UiaInfo(UiaControlType.CheckBox);
                i.Name = SourceNames.Display(folder);
                string detail = folder;
                int n = list.CountOf(folder);
                string ct = list.IsPending(folder) ? list.PendingText : (n < 0 ? list.UnavailableText : Loc.F("src.row.count", n));
                if (!string.IsNullOrEmpty(ct)) detail += " · " + ct;
                i.HelpText = detail;
                i.Patterns = UiaPatterns.Toggle;
                i.Enabled = list.Enabled;
                i.ToggleState = list.IsOn(folder) ? 1 : 0;
                i.KeyboardFocusable = list.Enabled && list.Visible;
                return i;
            }
            internal override Rectangle UiaBounds()
            {
                int idx = list.FindFolder(folder);
                if (idx < 0) return Rectangle.Empty;
                int rowH = Gfx.S(list, list.RowH);
                int w = Math.Max(0, list.Width - list.KillW);
                return list.RectangleToScreen(new Rectangle(0, idx * rowH, w, rowH));
            }
            internal override bool UiaToggle() { return list.ToggleRowForUia(folder); }
            internal override void UiaFocus() { if (list.CanFocus) list.Focus(); }
            internal override bool UiaHasFocus() { return false; }
        }

        private sealed class UiaRowRemove : UiaVirtualElement
        {
            private readonly SourceList list;
            private readonly string folder;
            internal UiaRowRemove(SourceList list, string folder) : base(list) { this.list = list; this.folder = folder; }
            internal override UiaInfo UiaDescribe()
            {
                int idx = list.FindFolder(folder);
                if (idx < 0) return null;
                UiaInfo i = new UiaInfo(UiaControlType.Button);
                i.Name = Loc.T("src.row.remove") + " " + SourceNames.Display(folder);
                i.Patterns = UiaPatterns.Invoke;
                i.Enabled = list.Enabled;
                i.KeyboardFocusable = list.Enabled && list.Visible;
                return i;
            }
            internal override Rectangle UiaBounds()
            {
                int idx = list.FindFolder(folder);
                if (idx < 0) return Rectangle.Empty;
                int rowH = Gfx.S(list, list.RowH);
                int kw = list.KillW;
                return list.RectangleToScreen(new Rectangle(list.Width - kw - Gfx.S(list, 2), idx * rowH + (rowH - kw) / 2, kw, kw));
            }
            internal override bool UiaInvoke() { return list.RemoveRowForUia(folder); }
            internal override void UiaFocus() { if (list.CanFocus) list.Focus(); }
            internal override bool UiaHasFocus() { return false; }
        }

        private sealed class UiaCloudToggle : UiaVirtualElement
        {
            private readonly SourceList list;
            private readonly string id;
            internal UiaCloudToggle(SourceList list, string id) : base(list) { this.list = list; this.id = id; }
            internal override UiaInfo UiaDescribe()
            {
                int idx = list.FindCloud(id);
                if (idx < 0) return null;
                CloudRow row = list.cloudRows[idx];
                UiaInfo i = new UiaInfo(UiaControlType.CheckBox);
                i.Name = row.Name;
                i.HelpText = row.Status + (string.IsNullOrEmpty(row.CountText) ? "" : " · " + row.CountText);
                i.Patterns = UiaPatterns.Toggle;
                i.Enabled = list.Enabled;
                i.ToggleState = row.Enabled ? 1 : 0;
                i.KeyboardFocusable = list.Enabled && list.Visible;
                return i;
            }
            internal override Rectangle UiaBounds()
            {
                int idx = list.FindCloud(id);
                if (idx < 0) return Rectangle.Empty;
                int rowH = Gfx.S(list, list.RowH);
                return list.RectangleToScreen(new Rectangle(0, (list.folders.Count + idx) * rowH, list.Width, rowH));
            }
            internal override bool UiaToggle() { return list.ToggleCloudForUia(id); }
            internal override void UiaFocus() { if (list.CanFocus) list.Focus(); }
            internal override bool UiaHasFocus() { return false; }
        }

        private void RaiseChanged()
        {
            EventHandler h = Changed;
            if (h != null) h(this, EventArgs.Empty);
        }

        private int FindCloud(string id)
        {
            if (string.IsNullOrEmpty(id)) return -1;
            for (int i = 0; i < cloudRows.Count; i++)
            {
                if (string.Equals(cloudRows[i].Id, id, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        internal bool ToggleCloudForUia(string id)
        {
            if (!Enabled) return false;
            int idx = FindCloud(id);
            if (idx < 0) return false;
            CloudRow row = cloudRows[idx];
            bool next = !row.Enabled;
            row.Enabled = next;
            SetRowOn(CloudKeyPrefix + row.Id, next);
            Invalidate();
            Action<string, bool> h = CloudToggled;
            if (h != null) h(row.Id, next);
            return true;
        }

        internal bool ToggleRowForUia(string folder)
        {
            if (!Enabled) return false;
            int idx = FindFolder(folder);
            if (idx < 0) return false;
            string f = folders[idx];
            bool currentlyOff = off.Contains(f);
            if (!SetOnCore(f, currentlyOff)) return false;
            RaiseChanged();
            return true;
        }

        internal bool RemoveRowForUia(string folder)
        {
            if (!Enabled) return false;
            int idx = FindFolder(folder);
            if (idx < 0) return false;
            RemoveAt(idx);
            RaiseChanged();
            return true;
        }

        internal override UiaInfo UiaDescribe()
        {
            UiaInfo i = new UiaInfo(UiaControlType.List);
            i.Name = UiaName(EmptyText);
            i.HelpText = folders.Count == 0 && cloudRows.Count == 0 ? EmptyText : (AccessibleDescription ?? "");
            i.Enabled = Enabled;
            return i;
        }

        internal override IList<IUiaElement> UiaVirtualChildren()
        {
            List<IUiaElement> list = new List<IUiaElement>((folders.Count + cloudRows.Count) * 2);
            for (int k = 0; k < folders.Count; k++)
            {
                string f = folders[k];
                UiaRowToggle t;
                if (!uiaToggles.TryGetValue(f, out t)) { t = new UiaRowToggle(this, f); uiaToggles[f] = t; }
                UiaRowRemove r;
                if (!uiaRemoves.TryGetValue(f, out r)) { r = new UiaRowRemove(this, f); uiaRemoves[f] = r; }
                list.Add(t);
                list.Add(r);
            }
            for (int k = 0; k < cloudRows.Count; k++)
            {
                string id = cloudRows[k].Id;
                UiaCloudToggle t;
                if (!uiaCloudToggles.TryGetValue(id, out t)) { t = new UiaCloudToggle(this, id); uiaCloudToggles[id] = t; }
                list.Add(t);
            }
            return list;
        }

        public SourceList()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = false;
        }

        public void ApplyTheme()
        {
            Invalidate();
        }

        public bool StepMotion(double now)
        {
            bool live = false;
            live |= rowHotT.Step(now);
            live |= killHotT.Step(now);
            foreach (MotionValue v in onAnims.Values) live |= v.Step(now);
            if (live) Invalidate();
            return live;
        }

        private void SetRowOn(string folder, bool on)
        {
            MotionValue v;
            if (!onAnims.TryGetValue(folder, out v))
            {
                v = new MotionValue(on ? 0f : 1f);
                onAnims[folder] = v;
            }
            float target = on ? 1f : 0f;
            if (Motion.CanAnimate(this))
            {
                if (v.To(target, 190f, MotionEase.OutCubic)) Motion.Pump(this);
            }
            else v.Snap(target);
            Invalidate();
        }

        public int SourceCount { get { return folders.Count; } }

        public int CloudCount { get { return cloudRows.Count; } }

        public IList<CloudRow> CloudRows { get { return cloudRows; } }

        public int PreferredHeight
        {
            get
            {
                int total = folders.Count + cloudRows.Count;
                return total == 0 ? 56 : total * RowH;
            }
        }

        public void SetCloudRows(List<CloudRow> rows)
        {
            cloudRows.Clear();
            if (rows != null)
            {
                foreach (CloudRow r in rows)
                {
                    if (r != null && !string.IsNullOrEmpty(r.Id)) cloudRows.Add(r);
                }
            }
            hotRow = -1;
            hotKill = -1;
            rowHotT.Snap(0f);
            killHotT.Snap(0f);
            HashSet<string> live = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (CloudRow r in cloudRows)
            {
                string key = CloudKeyPrefix + r.Id;
                live.Add(key);
                float target = r.Enabled ? 1f : 0f;
                MotionValue v;
                if (!onAnims.TryGetValue(key, out v))
                {
                    onAnims[key] = new MotionValue(target);
                }
                else if (Math.Abs(v.Value - target) > 0.001f)
                {
                    if (Motion.CanAnimate(this))
                    {
                        if (v.To(target, 190f, MotionEase.OutCubic)) Motion.Pump(this);
                    }
                    else v.Snap(target);
                }
            }
            List<string> prune = new List<string>();
            foreach (string k in onAnims.Keys)
            {
                if (k.StartsWith(CloudKeyPrefix, StringComparison.Ordinal) && !live.Contains(k)) prune.Add(k);
            }
            foreach (string k in prune) onAnims.Remove(k);
            SyncHeight();
        }

        public void SetSources(List<string> list, HashSet<string> disabled)
        {
            folders.Clear();
            foreach (string f in list)
            {
                if (f != null && f.Trim().Length > 0) folders.Add(f.Trim());
            }
            off.Clear();
            foreach (string d in disabled)
            {
                if (d != null) off.Add(d.Trim());
            }
            PruneCounts();
            hotRow = -1;
            hotKill = -1;
            rowHotT.Snap(0f);
            killHotT.Snap(0f);
            onAnims.Clear();
            foreach (string f in folders) onAnims[f] = new MotionValue(off.Contains(f) ? 0f : 1f);
            foreach (CloudRow r in cloudRows)
            {
                string key = CloudKeyPrefix + r.Id;
                onAnims[key] = new MotionValue(r.Enabled ? 1f : 0f);
            }
            SyncHeight();
        }

        public bool IsOn(string folder)
        {
            return !off.Contains(folder);
        }

        // Single-row semantic toggle (same state change the mouse row click
        // performs): updates off / animation / repaint and returns whether the
        // row exists. Does not raise Changed; callers save/apply explicitly.
        private bool SetOnCore(string folder, bool on)
        {
            if (folder == null) return false;
            string want = folder.Trim();
            int idx = -1;
            for (int i = 0; i < folders.Count; i++)
            {
                if (string.Equals(folders[i], want, StringComparison.OrdinalIgnoreCase))
                {
                    idx = i;
                    break;
                }
            }
            if (idx < 0) return false;
            string f = folders[idx];
            if (on) off.Remove(f);
            else off.Add(f);
            SetRowOn(f, on);
            Invalidate();
            return true;
        }

        public bool SetOn(string folder, bool on)
        {
            return SetOnCore(folder, on);
        }

        public IList<string> Sources { get { return folders; } }

        // Off folders in list order, which is also the order they are written
        // to the config in.
        public List<string> DisabledList()
        {
            List<string> list = new List<string>();
            foreach (string f in folders)
            {
                if (off.Contains(f)) list.Add(f);
            }
            return list;
        }

        // False when the folder is already in the list - the caller uses that
        // to say "already a source" instead of adding a duplicate.
        public bool AddSource(string folder)
        {
            if (folder == null || folder.Trim().Length == 0) return false;
            string f = folder.Trim();
            foreach (string existing in folders)
            {
                if (string.Equals(existing, f, StringComparison.OrdinalIgnoreCase)) return false;
            }
            folders.Add(f);
            off.Remove(f);
            onAnims[f] = new MotionValue(1f);
            SyncHeight();
            return true;
        }

        public void SetAll(bool on)
        {
            off.Clear();
            if (!on)
            {
                foreach (string f in folders) off.Add(f);
            }
            bool animate = Motion.CanAnimate(this);
            for (int i = 0; i < folders.Count; i++)
            {
                string f = folders[i];
                MotionValue v;
                if (!onAnims.TryGetValue(f, out v))
                {
                    v = new MotionValue(on ? 0f : 1f);
                    onAnims[f] = v;
                }
                float target = on ? 1f : 0f;
                if (animate)
                {
                    // Bulk actions ripple down the rows, capped so a long list
                    // still settles promptly.
                    float delay = Math.Min(i, 7) * 16f;
                    v.To(target, 190f, MotionEase.OutCubic, delay);
                }
                else v.Snap(target);
            }
            if (animate && folders.Count > 0) Motion.Pump(this);
            Invalidate();
        }

        public void RemoveAt(int index)
        {
            if (index < 0 || index >= folders.Count) return;
            string f = folders[index];
            folders.RemoveAt(index);
            off.Remove(f);
            counts.Remove(f);
            onAnims.Remove(f);
            hotRow = -1;
            hotKill = -1;
            rowHotT.Snap(0f);
            killHotT.Snap(0f);
            SyncHeight();
        }

        // ---- counts ---------------------------------------------------------

        public void ClearCounts()
        {
            counts.Clear();
            Invalidate();
        }

        public bool IsPending(string folder)
        {
            return !counts.ContainsKey(folder);
        }

        public int CountOf(string folder)
        {
            int n;
            return counts.TryGetValue(folder, out n) ? n : 0;
        }

        // n < 0 means the folder is gone or unreadable, which is worth saying
        // out loud in the row rather than showing a misleading 0.
        public void SetCount(string folder, int n)
        {
            counts[folder] = n;
            Invalidate();
        }

        private void PruneCounts()
        {
            if (counts.Count == 0) return;
            List<string> kill = new List<string>();
            foreach (string k in counts.Keys)
            {
                bool live = false;
                foreach (string f in folders)
                {
                    if (string.Equals(f, k, StringComparison.OrdinalIgnoreCase)) { live = true; break; }
                }
                if (!live) kill.Add(k);
            }
            foreach (string k in kill) counts.Remove(k);
        }

        private void SyncHeight()
        {
            int want = Gfx.S(this, PreferredHeight);
            if (Height != want) Height = want;
            Invalidate();
            Control p = Parent;
            while (p != null)
            {
                CardPanel card = p as CardPanel;
                if (card != null) { card.Relayout(); return; }
                PageStack ps = p as PageStack;
                if (ps != null) { ps.RelayoutNow(); return; }
                p = p.Parent;
            }
        }

        // ---- hit testing ----------------------------------------------------

        private int Rows
        {
            get { return folders.Count + cloudRows.Count; }
        }

        private int RowAt(int y)
        {
            int rowH = Gfx.S(this, RowH);
            if (rowH <= 0) return -1;
            int i = y / rowH;
            return (i >= 0 && i < Rows) ? i : -1;
        }

        private int KillW { get { return Gfx.S(this, 28); } }

        private int KillBoxX { get { return Width - KillW - Gfx.S(this, 2); } }

        private bool KillHit(Rectangle row, int x)
        {
            return x >= row.Right - KillW - Gfx.S(this, 2) && x <= row.Right;
        }

        private void SetHot(Rectangle row, int eX, int r)
        {
            // Cloud rows have no edit/remove buttons: the whole row toggles.
            int k = (r < folders.Count && KillHit(row, eX)) ? r : -1;
            Cursor = (k >= 0 || r >= 0) && Enabled ? Cursors.Hand : Cursors.Default;
            if (r != hotRow || k != hotKill)
            {
                bool rowChanged = r != hotRow;
                bool killChanged = k != hotKill;
                hotRow = r;
                hotKill = k;
                if (rowChanged)
                {
                    rowHotT.Snap(0f);
                    if (r >= 0 && Motion.CanAnimate(this))
                    {
                        rowHotT.To(1f, 130f, MotionEase.OutCubic);
                        Motion.Pump(this);
                    }
                }
                if (killChanged)
                {
                    killHotT.Snap(0f);
                    if (k >= 0 && Motion.CanAnimate(this))
                    {
                        killHotT.To(1f, 130f, MotionEase.OutCubic);
                        Motion.Pump(this);
                    }
                }
                Invalidate();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int r = RowAt(e.Y);
            if (r < 0)
            {
                if (hotRow < 0 && hotKill < 0) return;
                hotRow = -1;
                hotKill = -1;
                Cursor = Cursors.Default;
                rowHotT.Snap(0f);
                killHotT.Snap(0f);
                Invalidate();
                return;
            }
            int top = r * Gfx.S(this, RowH);
            Rectangle row = new Rectangle(0, top, Width, Gfx.S(this, RowH));
            SetHot(row, e.X, r);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hotRow < 0 && hotKill < 0) return;
            hotRow = -1;
            hotKill = -1;
            Cursor = Cursors.Default;
            rowHotT.Snap(0f);
            killHotT.Snap(0f);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!Enabled) return;
            int r = RowAt(e.Y);
            if (r < 0) return;
            int top = r * Gfx.S(this, RowH);
            Rectangle row = new Rectangle(0, top, Width, Gfx.S(this, RowH));

            if (r < folders.Count)
            {
                string picked = folders[r];
                if (KillHit(row, e.X)) RemoveRowForUia(picked);
                else ToggleRowForUia(picked);
                return;
            }
            CloudRow cr = cloudRows[r - folders.Count];
            ToggleCloudForUia(cr.Id);
        }

        // ---- painting -------------------------------------------------------

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Surface);

            Font fName = Theme.UiFont(Theme.FsBodySm, Theme.WeightSemiBold, DeviceDpi);
            Font fPath = Theme.MonoFont(this, Theme.FsMonoSm);
            Font fCap = Theme.UiFont(this, Theme.FsCap);

            if (Rows == 0)
            {
                Gfx.Text(g, EmptyText, fCap, Theme.MutedStrong,
                    new Rectangle(0, 0, Width, Height), Gfx.LeftMid);
                return;
            }

            int rowH = Gfx.S(this, RowH);
            int swW = Gfx.S(this, Theme.SwitchW);
            int swH = Gfx.S(this, Theme.SwitchH);
            int killW = KillW;
            int textX = swW + Gfx.S(this, 14);
            int countW = Gfx.S(this, 92);
            int folderCountX = KillBoxX - Gfx.S(this, 4) - countW;
            int cloudCountX = Width - Gfx.S(this, 14) - countW;

            for (int i = 0; i < Rows; i++)
            {
                bool isCloud = i >= folders.Count;
                CloudRow cr = isCloud ? cloudRows[i - folders.Count] : null;
                int top = i * rowH;
                Rectangle row = new Rectangle(0, top, Width, rowH);
                bool on = isCloud ? cr.Enabled : IsOn(folders[i]);
                string animKey = isCloud ? CloudKeyPrefix + cr.Id : folders[i];
                MotionValue onV;
                float onT = onAnims.TryGetValue(animKey, out onV) ? Gfx.Clamp01(onV.Value) : (on ? 1f : 0f);
                float rowT = i == hotRow ? Gfx.Clamp01(rowHotT.Value) : 0f;

                if (rowT > 0.001f)
                {
                    Gfx.FillRound(g, new RectangleF(row.X, top + Gfx.S(this, 2),
                            row.Width, rowH - Gfx.S(this, 4)),
                        Gfx.S(this, Theme.RadBtnSm), Gfx.Fade(Theme.Hover, rowT));
                }

                SwitchDraw.Draw(g, this,
                    new RectangleF(row.X + 0.5f, top + (rowH - swH) / 2f + 0.5f,
                        swW - 1f, swH - 1f),
                    onT, rowT, true, false);

                int countX = isCloud ? cloudCountX : folderCountX;
                int nameW = Math.Max(0, countX - Gfx.S(this, 10) - textX);
                string title = isCloud ? cr.Name : SourceNames.Display(folders[i]);
                Gfx.Text(g, title, fName,
                    Gfx.Mix(Theme.MutedStrong, Theme.Fore, onT),
                    new Rectangle(textX, top + Gfx.S(this, 6), nameW, Gfx.S(this, 19)),
                    Gfx.Ellipsis(Gfx.LeftMid));
                if (!isCloud)
                {
                    Gfx.Text(g, folders[i], fPath, Theme.MutedStrong,
                        new Rectangle(textX, top + Gfx.S(this, 26), nameW, Gfx.S(this, 16)),
                        Gfx.Ellipsis(Gfx.LeftMid));

                    int n = CountOf(folders[i]);
                    string ct = IsPending(folders[i])
                        ? PendingText
                        : (n < 0 ? UnavailableText : n.ToString());
                    Color cc = on ? (n < 0 && !IsPending(folders[i]) ? Theme.Warn : Theme.MutedStrong)
                                  : Theme.MutedStrong;
                    Gfx.Text(g, ct, fCap, cc,
                        new Rectangle(countX, top, countW, rowH), Gfx.RightMid);
                }
                else
                {
                    Gfx.Text(g, cr.Status, fCap,
                        cr.Warn ? Theme.Warn : Theme.MutedStrong,
                        new Rectangle(textX, top + Gfx.S(this, 26), nameW, Gfx.S(this, 16)),
                        Gfx.Ellipsis(Gfx.LeftMid));

                    int ci = Gfx.S(this, 16);
                    RectangleF cbox = new RectangleF(countX, top + (rowH - ci) / 2f, ci, ci);
                    IconPainter.Draw(g, IconKind.Cloud, cbox,
                        on ? Theme.MutedStrong : Theme.DisabledText, 1.5f);
                    int ctX = countX + Gfx.S(this, 20);
                    Gfx.Text(g, cr.CountText, fCap, Theme.MutedStrong,
                        new Rectangle(ctX, top, Math.Max(0, countX + countW - ctX), rowH), Gfx.RightMid);
                }

                if (!isCloud)
                {
                    float killT = i == hotKill ? Gfx.Clamp01(killHotT.Value) : 0f;
                    Color kc = Gfx.Mix(Theme.MutedStrong, Theme.Warn, killT);
                    Rectangle kbox = new Rectangle(row.Right - killW - Gfx.S(this, 2),
                        top + (rowH - killW) / 2, killW, killW);
                    if (killT > 0.001f)
                    {
                        Gfx.FillRound(g, kbox, Gfx.S(this, Theme.RadBtnSm), Gfx.Fade(Theme.Subtle, killT));
                    }
                    IconPainter.Draw(g, IconKind.Trash,
                        new RectangleF(kbox.X + Gfx.S(this, 7), kbox.Y + Gfx.S(this, 7),
                            kbox.Width - Gfx.S(this, 14), kbox.Height - Gfx.S(this, 14)),
                        kc, 1.6f);
                }

                if (i < Rows - 1)
                {
                    Gfx.Line(g, textX, top + rowH - 0.5f, Width, top + rowH - 0.5f,
                        Theme.Border, 1f);
                }
            }
        }
    }
}
