using System;
using System.Drawing;

namespace System.Windows.Forms
{
    [Flags]
    public enum TextFormatFlags
    {
        Default = 0,
        Top = 0,
        Left = 0,
        HorizontalCenter = 1,
        Right = 2,
        VerticalCenter = 4,
        Bottom = 8,
        WordBreak = 16,
        SingleLine = 32,
        ExpandTabs = 64,
        NoClipping = 256,
        ExternalLeading = 512,
        NoPrefix = 2048,
        Internal = 4096,
        TextBoxControl = 8192,
        PathEllipsis = 16384,
        EndEllipsis = 32768,
        RightToLeft = 131072,
        WordEllipsis = 262144,
        NoFullWidthCharacterBreak = 524288,
        HidePrefix = 1048576,
        PrefixOnly = 2097152,
        PreserveGraphicsClipping = 16777216,
        NoPadding = 268435456,
        LeftAndRightPadding = 536870912
    }

    public static class TextRenderer
    {
        private const uint DT_TOP = 0x0000;
        private const uint DT_LEFT = 0x0000;
        private const uint DT_CENTER = 0x0001;
        private const uint DT_RIGHT = 0x0002;
        private const uint DT_VCENTER = 0x0004;
        private const uint DT_BOTTOM = 0x0008;
        private const uint DT_WORDBREAK = 0x0010;
        private const uint DT_SINGLELINE = 0x0020;
        private const uint DT_EXPANDTABS = 0x0040;
        private const uint DT_NOCLIP = 0x0100;
        private const uint DT_EXTERNALLEADING = 0x0200;
        private const uint DT_CALCRECT = 0x0400;
        private const uint DT_NOPREFIX = 0x0800;
        private const uint DT_INTERNAL = 0x1000;
        private const uint DT_EDITCONTROL = 0x2000;
        private const uint DT_PATH_ELLIPSIS = 0x4000;
        private const uint DT_END_ELLIPSIS = 0x8000;
        private const uint DT_RTLREADING = 0x20000;
        private const uint DT_WORD_ELLIPSIS = 0x40000;
        private const uint DT_NOFULLWIDTHCHARBREAK = 0x80000;
        private const uint DT_HIDEPREFIX = 0x100000;
        private const uint DT_PREFIXONLY = 0x200000;

        private static uint ToNative(TextFormatFlags flags)
        {
            uint r = 0;
            if ((flags & TextFormatFlags.HorizontalCenter) != 0) r |= DT_CENTER;
            if ((flags & TextFormatFlags.Right) != 0) r |= DT_RIGHT;
            if ((flags & TextFormatFlags.VerticalCenter) != 0) r |= DT_VCENTER;
            if ((flags & TextFormatFlags.Bottom) != 0) r |= DT_BOTTOM;
            if ((flags & TextFormatFlags.WordBreak) != 0) r |= DT_WORDBREAK;
            if ((flags & TextFormatFlags.SingleLine) != 0) r |= DT_SINGLELINE;
            if ((flags & TextFormatFlags.ExpandTabs) != 0) r |= DT_EXPANDTABS;
            if ((flags & TextFormatFlags.NoClipping) != 0) r |= DT_NOCLIP;
            if ((flags & TextFormatFlags.ExternalLeading) != 0) r |= DT_EXTERNALLEADING;
            if ((flags & TextFormatFlags.Internal) != 0) r |= DT_INTERNAL;
            if ((flags & TextFormatFlags.TextBoxControl) != 0) r |= DT_EDITCONTROL;
            if ((flags & TextFormatFlags.PathEllipsis) != 0) r |= DT_PATH_ELLIPSIS;
            if ((flags & TextFormatFlags.EndEllipsis) != 0) r |= DT_END_ELLIPSIS;
            if ((flags & TextFormatFlags.RightToLeft) != 0) r |= DT_RTLREADING;
            if ((flags & TextFormatFlags.WordEllipsis) != 0) r |= DT_WORD_ELLIPSIS;
            if ((flags & TextFormatFlags.NoFullWidthCharacterBreak) != 0) r |= DT_NOFULLWIDTHCHARBREAK;
            if ((flags & TextFormatFlags.HidePrefix) != 0) r |= DT_HIDEPREFIX;
            if ((flags & TextFormatFlags.PrefixOnly) != 0) r |= DT_PREFIXONLY;
            // TextRenderer never interprets '&' as a mnemonic prefix unless the caller
            // explicitly asks for it; default to DT_NOPREFIX.
            r |= DT_NOPREFIX;
            return r;
        }

        private static uint ToColorRef(Color c)
        {
            return (uint)(c.R | (c.G << 8) | (c.B << 16));
        }

        // ------------------------------------------------------------------
        // DrawText
        // ------------------------------------------------------------------
        public static void DrawText(Graphics dc, string text, Font font, Rectangle rect, Color foreColor)
        {
            DrawText(dc, text, font, rect, foreColor, TextFormatFlags.Default);
        }

        public static void DrawText(Graphics dc, string text, Font font, Rectangle rect, Color foreColor, TextFormatFlags flags)
        {
            if (dc == null) throw new ArgumentNullException("dc");
            if (font == null) throw new ArgumentNullException("font");
            string s = text ?? string.Empty;
            IntPtr hdc = dc.GetHdc();
            try
            {
                DrawCore(hdc, s, font, rect, foreColor, flags);
            }
            finally
            {
                dc.ReleaseHdc(hdc);
            }
        }

        public static void DrawText(Graphics dc, string text, Font font, Point pt, Color foreColor)
        {
            DrawText(dc, text, font, new Rectangle(pt.X, pt.Y, 100000, 100000), foreColor, TextFormatFlags.Default);
        }

        public static void DrawText(Graphics dc, string text, Font font, Point pt, Color foreColor, TextFormatFlags flags)
        {
            DrawText(dc, text, font, new Rectangle(pt.X, pt.Y, 100000, 100000), foreColor, flags);
        }

        public static void DrawText(Graphics dc, string text, Font font, Rectangle rect, Color foreColor, Color backColor, TextFormatFlags flags)
        {
            DrawText(dc, text, font, rect, foreColor, flags);
        }

        private static void DrawCore(IntPtr hdc, string text, Font font, Rectangle rect, Color foreColor, TextFormatFlags flags)
        {
            IntPtr hfont = font.HFont;
            IntPtr oldFont = GdiPlusNative.SelectObject(hdc, hfont);
            uint oldColor = GdiPlusNative.SetTextColor(hdc, ToColorRef(foreColor));
            int oldBk = GdiPlusNative.SetBkMode(hdc, 1 /*TRANSPARENT*/);
            try
            {
                NativeRect rc = new NativeRect();
                rc.left = rect.Left;
                rc.top = rect.Top;
                rc.right = rect.Right;
                rc.bottom = rect.Bottom;
                GdiPlusNative.DrawTextExW(hdc, text, text.Length, ref rc, ToNative(flags), IntPtr.Zero);
            }
            finally
            {
                GdiPlusNative.SetBkMode(hdc, oldBk);
                GdiPlusNative.SetTextColor(hdc, oldColor);
                GdiPlusNative.SelectObject(hdc, oldFont);
            }
        }

        // ------------------------------------------------------------------
        // MeasureText
        // ------------------------------------------------------------------
        public static Size MeasureText(string text, Font font)
        {
            return MeasureText(text, font, new Size(32767, 32767), TextFormatFlags.Default);
        }

        public static Size MeasureText(string text, Font font, TextFormatFlags flags)
        {
            return MeasureText(text, font, new Size(32767, 32767), flags);
        }

        public static Size MeasureText(string text, Font font, Size proposedSize)
        {
            return MeasureText(text, font, proposedSize, TextFormatFlags.Default);
        }

        public static Size MeasureText(string text, Font font, Size proposedSize, TextFormatFlags flags)
        {
            if (font == null) throw new ArgumentNullException("font");
            if (string.IsNullOrEmpty(text)) return Size.Empty;
            IntPtr hdc = GdiPlusNative.CreateCompatibleDC(IntPtr.Zero);
            if (hdc == IntPtr.Zero) return Size.Empty;
            try
            {
                return MeasureCore(hdc, text, font, proposedSize, flags);
            }
            finally
            {
                GdiPlusNative.DeleteDC(hdc);
            }
        }

        public static Size MeasureText(IDeviceContext dc, string text, Font font)
        {
            return MeasureText(dc, text, font, new Size(32767, 32767), TextFormatFlags.Default);
        }

        public static Size MeasureText(IDeviceContext dc, string text, Font font, Size proposedSize)
        {
            return MeasureText(dc, text, font, proposedSize, TextFormatFlags.Default);
        }

        public static Size MeasureText(IDeviceContext dc, string text, Font font, Size proposedSize, TextFormatFlags flags)
        {
            if (dc == null) throw new ArgumentNullException("dc");
            if (font == null) throw new ArgumentNullException("font");
            if (string.IsNullOrEmpty(text)) return Size.Empty;
            IntPtr hdc = dc.GetHdc();
            try
            {
                return MeasureCore(hdc, text, font, proposedSize, flags);
            }
            finally
            {
                dc.ReleaseHdc();
            }
        }

        private static Size MeasureCore(IntPtr hdc, string text, Font font, Size proposedSize, TextFormatFlags flags)
        {
            IntPtr hfont = font.HFont;
            IntPtr oldFont = GdiPlusNative.SelectObject(hdc, hfont);
            try
            {
                NativeRect rc = new NativeRect();
                rc.left = 0;
                rc.top = 0;
                rc.right = proposedSize.Width <= 0 ? 32767 : proposedSize.Width;
                rc.bottom = proposedSize.Height <= 0 ? 32767 : proposedSize.Height;
                GdiPlusNative.DrawTextExW(hdc, text, text.Length, ref rc, ToNative(flags) | DT_CALCRECT, IntPtr.Zero);
                int w = rc.right - rc.left;
                int h = rc.bottom - rc.top;
                if (w < 0) w = 0;
                if (h < 0) h = 0;
                return new Size(w, h);
            }
            finally
            {
                GdiPlusNative.SelectObject(hdc, oldFont);
            }
        }
    }
}
