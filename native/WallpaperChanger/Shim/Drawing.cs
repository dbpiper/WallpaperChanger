using System;
using System.Collections.Generic;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace System.Drawing
{
    public enum ContentAlignment
    {
        TopLeft = 1,
        TopCenter = 2,
        TopRight = 4,
        MiddleLeft = 16,
        MiddleCenter = 32,
        MiddleRight = 64,
        BottomLeft = 256,
        BottomCenter = 512,
        BottomRight = 1024
    }

    [Flags]
    public enum FontStyle
    {
        Regular = 0,
        Bold = 1,
        Italic = 2,
        Underline = 4,
        Strikeout = 8
    }

    public enum GraphicsUnit
    {
        World = 0,
        Display = 1,
        Pixel = 2,
        Point = 3,
        Inch = 4,
        Document = 5,
        Millimeter = 6
    }

    public enum StringAlignment
    {
        Near = 0,
        Center = 1,
        Far = 2
    }

    public enum StringTrimming
    {
        None = 0,
        Character = 1,
        Word = 2,
        EllipsisCharacter = 3,
        EllipsisWord = 4,
        EllipsisPath = 5
    }

    [Flags]
    public enum StringFormatFlags
    {
        DirectionRightToLeft = 1,
        DirectionVertical = 2,
        NoFitBlackBox = 4,
        DisplayFormatControl = 0x20,
        NoFontFallback = 0x400,
        MeasureTrailingSpaces = 0x800,
        NoWrap = 0x1000,
        LineLimit = 0x2000,
        NoClip = 0x4000
    }

    public interface IDeviceContext : IDisposable
    {
        IntPtr GetHdc();
        void ReleaseHdc();
    }

    // ------------------------------------------------------------------
    // Region
    // ------------------------------------------------------------------
    public sealed class Region : IDisposable
    {
        internal IntPtr Native;

        public Region()
        {
            GdiPlusRuntime.Ensure();
            GdiPlusNative.GdipCreateRegion(out Native);
        }

        public Region(RectangleF rect)
        {
            GdiPlusRuntime.Ensure();
            GdiPlusNative.GdipCreateRegionRect(ref rect, out Native);
        }

        public Region(Rectangle rect)
            : this(new RectangleF(rect.X, rect.Y, rect.Width, rect.Height))
        {
        }

        public Region(GraphicsPath path)
        {
            if (path == null) throw new ArgumentNullException("path");
            GdiPlusRuntime.Ensure();
            GdiPlusNative.GdipCreateRegionPath(path.Native, out Native);
        }

        internal Region(IntPtr native)
        {
            Native = native;
        }

        public IntPtr GetHrgn(Graphics g)
        {
            IntPtr hrgn;
            GdiPlusNative.GdipGetRegionHRgn(Native, g == null ? IntPtr.Zero : g.Native, out hrgn);
            return hrgn;
        }

        public void MakeInfinite()
        {
            GdiPlusNative.GdipSetInfinite(Native);
        }

        public void MakeEmpty()
        {
            GdiPlusNative.GdipSetEmpty(Native);
        }

        public void Dispose()
        {
            if (Native != IntPtr.Zero)
            {
                GdiPlusNative.GdipDeleteRegion(Native);
                Native = IntPtr.Zero;
            }
            GC.SuppressFinalize(this);
        }

        ~Region()
        {
            Dispose();
        }
    }

    // ------------------------------------------------------------------
    // Brushes and pens
    // ------------------------------------------------------------------
    public abstract class Brush : IDisposable
    {
        internal IntPtr Native;

        protected virtual void Dispose(bool disposing)
        {
            if (Native != IntPtr.Zero)
            {
                GdiPlusNative.GdipDeleteBrush(Native);
                Native = IntPtr.Zero;
            }
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        ~Brush()
        {
            Dispose(false);
        }
    }

    public sealed class SolidBrush : Brush
    {
        public SolidBrush(Color color)
        {
            GdiPlusRuntime.Ensure();
            GdiPlusNative.GdipCreateSolidFill((uint)color.ToArgb(), out Native);
        }

        public Color Color
        {
            get
            {
                uint c;
                GdiPlusNative.GdipGetSolidFillColor(Native, out c);
                return Color.FromArgb(unchecked((int)c));
            }
            set
            {
                GdiPlusNative.GdipSetSolidFillColor(Native, (uint)value.ToArgb());
            }
        }
    }

    public sealed class Pen : IDisposable
    {
        internal IntPtr Native;

        public Pen(Color color)
            : this(color, 1f)
        {
        }

        public Pen(Color color, float width)
        {
            GdiPlusRuntime.Ensure();
            GdiPlusNative.GdipCreatePen1((uint)color.ToArgb(), width, (int)GraphicsUnit.Pixel, out Native);
        }

        public Color Color
        {
            get
            {
                uint c;
                GdiPlusNative.GdipGetPenColor(Native, out c);
                return Color.FromArgb(unchecked((int)c));
            }
            set
            {
                GdiPlusNative.GdipSetPenColor(Native, (uint)value.ToArgb());
            }
        }

        public float Width
        {
            get
            {
                float w;
                GdiPlusNative.GdipGetPenWidth(Native, out w);
                return w;
            }
            set
            {
                GdiPlusNative.GdipSetPenWidth(Native, value);
            }
        }

        public PenAlignment Alignment
        {
            set { /* no-op: GdipSetPenAlignment is not exported by the gdiplus flat API */ }
        }

        public LineCap StartCap
        {
            set { GdiPlusNative.GdipSetPenStartCap(Native, (int)value); }
        }

        public LineCap EndCap
        {
            set { GdiPlusNative.GdipSetPenEndCap(Native, (int)value); }
        }

        public LineJoin LineJoin
        {
            set { GdiPlusNative.GdipSetPenLineJoin(Native, (int)value); }
        }

        public DashStyle DashStyle
        {
            set { GdiPlusNative.GdipSetPenDashStyle(Native, (int)value); }
        }

        public float MiterLimit
        {
            set { GdiPlusNative.GdipSetPenMiterLimit(Native, value); }
        }

        public void Dispose()
        {
            if (Native != IntPtr.Zero)
            {
                GdiPlusNative.GdipDeletePen(Native);
                Native = IntPtr.Zero;
            }
            GC.SuppressFinalize(this);
        }

        ~Pen()
        {
            Dispose();
        }
    }

    // ------------------------------------------------------------------
    // Fonts
    // ------------------------------------------------------------------
    public sealed class FontFamily : IDisposable
    {
        private string _name;
        internal IntPtr Native;

        public FontFamily(string name)
        {
            if (name == null) throw new ArgumentNullException("name");
            GdiPlusRuntime.Ensure();
            IntPtr f;
            int st = GdiPlusNative.GdipCreateFontFamilyFromName(name, IntPtr.Zero, out f);
            if (st != 0 || f == IntPtr.Zero) throw new ArgumentException("Font family not found: " + name);
            Native = f;
            _name = name;
        }

        internal FontFamily(string name, bool lazy)
        {
            _name = name;
        }

        public string Name
        {
            get { return _name; }
        }

        internal IntPtr GetNative()
        {
            if (Native == IntPtr.Zero)
            {
                GdiPlusRuntime.Ensure();
                IntPtr f;
                GdiPlusNative.GdipCreateFontFamilyFromName(_name, IntPtr.Zero, out f);
                Native = f;
            }
            return Native;
        }

        public static FontFamily[] Families
        {
            get
            {
                string[] names = FontFamilyNames.Get();
                FontFamily[] result = new FontFamily[names.Length];
                for (int i = 0; i < names.Length; i++) result[i] = new FontFamily(names[i], true);
                return result;
            }
        }

        public bool IsStyleAvailable(FontStyle style)
        {
            int ok;
            GdiPlusNative.GdipIsStyleAvailable(GetNative(), (int)style, out ok);
            return ok != 0;
        }

        public void Dispose()
        {
            if (Native != IntPtr.Zero)
            {
                GdiPlusNative.GdipDeleteFontFamily(Native);
                Native = IntPtr.Zero;
            }
            GC.SuppressFinalize(this);
        }

        ~FontFamily()
        {
            Dispose();
        }
    }

    internal static class FontFamilyNames
    {
        private static string[] s_names;
        private static readonly object s_lock = new object();

        internal static string[] Get()
        {
            if (s_names != null) return s_names;
            lock (s_lock)
            {
                if (s_names != null) return s_names;
                string[] names = new string[0];
                try
                {
                    GdiPlusRuntime.Ensure();
                    IntPtr coll;
                    if (GdiPlusNative.GdipNewInstalledFontCollection(out coll) == 0)
                    {
                        int count;
                        GdiPlusNative.GdipGetFontCollectionFamilyCount(coll, out count);
                        if (count > 0)
                        {
                            IntPtr[] list = new IntPtr[count];
                            int found;
                            GdiPlusNative.GdipGetFontCollectionFamilyList(coll, count, list, out found);
                            names = new string[found];
                            for (int i = 0; i < found; i++)
                            {
                                StringBuilder sb = new StringBuilder(64);
                                GdiPlusNative.GdipGetFamilyName(list[i], sb, 0);
                                names[i] = sb.ToString();
                            }
                        }
                        // GdipDeleteFontCollection is not exported by the Windows gdiplus.dll;
                        // InstalledFontCollection is a shared process-wide object, so leave it.
                    }
                }
                catch (Exception ex)
                {
                    System.Console.Error.WriteLine("DIAG FontFamilyNames ex: " + ex);
                    names = new string[0];
                }
                s_names = names;
                return s_names;
            }
        }

        internal static bool Contains(string name)
        {
            string[] names = Get();
            for (int i = 0; i < names.Length; i++)
            {
                if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }

    public sealed class Font : IDisposable
    {
        private string _name;
        private FontFamily _family;
        private float _size;
        private FontStyle _style;
        private GraphicsUnit _unit;
        internal IntPtr GpFont;
        private IntPtr _hfont;
        private int _height;

        public Font(string familyName, float emSize)
            : this(familyName, emSize, FontStyle.Regular, GraphicsUnit.Point)
        {
        }

        public Font(string familyName, float emSize, FontStyle style)
            : this(familyName, emSize, style, GraphicsUnit.Point)
        {
        }

        public Font(string familyName, float emSize, FontStyle style, GraphicsUnit unit)
        {
            if (emSize < 0) emSize = 0;
            _name = familyName;
            _size = emSize;
            _style = style;
            _unit = unit;

            string resolved = ResolveFamilyName(familyName);
            _family = new FontFamily(resolved);
            GdiPlusRuntime.Ensure();
            int st = GdiPlusNative.GdipCreateFont(_family.GetNative(), emSize, (int)style, (int)unit, out GpFont);
            if (st != 0 || GpFont == IntPtr.Zero)
            {
                // Some faces have no bold/italic variant: fall back to regular style.
                st = GdiPlusNative.GdipCreateFont(_family.GetNative(), emSize, (int)FontStyle.Regular, (int)unit, out GpFont);
            }
            if (GpFont == IntPtr.Zero)
            {
                throw new ArgumentException("Cannot create font: " + familyName);
            }
        }

        public Font(FontFamily family, float emSize, FontStyle style, GraphicsUnit unit)
            : this(family == null ? null : family.Name, emSize, style, unit)
        {
        }

        public Font(FontFamily family, float emSize, FontStyle style)
            : this(family == null ? null : family.Name, emSize, style, GraphicsUnit.Point)
        {
        }

        public Font(FontFamily family, float emSize)
            : this(family == null ? null : family.Name, emSize, FontStyle.Regular, GraphicsUnit.Point)
        {
        }

        public Font(Font family, FontStyle style)
            : this(family == null ? null : family.Name, family == null ? 0f : family.Size, style, family == null ? GraphicsUnit.Point : family.Unit)
        {
        }

        private static string ResolveFamilyName(string requested)
        {
            if (!string.IsNullOrEmpty(requested) && FontFamilyNames.Contains(requested)) return requested;
            string[] fallbacks = new string[] { "Microsoft YaHei UI", "Segoe UI", "Arial" };
            for (int i = 0; i < fallbacks.Length; i++)
            {
                if (FontFamilyNames.Contains(fallbacks[i])) return fallbacks[i];
            }
            string[] all = FontFamilyNames.Get();
            if (all.Length > 0) return all[0];
            return "Arial";
        }

        public string Name { get { return _name; } }
        public string OriginalFontName { get { return _name; } }
        public FontFamily FontFamily { get { return _family; } }
        public float Size { get { return _size; } }
        public FontStyle Style { get { return _style; } }
        public GraphicsUnit Unit { get { return _unit; } }
        public bool Bold { get { return (_style & FontStyle.Bold) != 0; } }
        public bool Italic { get { return (_style & FontStyle.Italic) != 0; } }
        public bool Underline { get { return (_style & FontStyle.Underline) != 0; } }
        public bool Strikeout { get { return (_style & FontStyle.Strikeout) != 0; } }

        public float SizeInPoints
        {
            get
            {
                if (_unit == GraphicsUnit.Point) return _size;
                if (_unit == GraphicsUnit.Pixel) return _size * 72f / 96f;
                if (_unit == GraphicsUnit.Inch) return _size * 72f;
                if (_unit == GraphicsUnit.Millimeter) return _size * 72f / 25.4f;
                if (_unit == GraphicsUnit.Document) return _size * 72f / 300f;
                return _size;
            }
        }

        internal float EmSizeInPixels
        {
            get
            {
                if (_unit == GraphicsUnit.Pixel) return _size;
                if (_unit == GraphicsUnit.Point) return _size * 96f / 72f;
                if (_unit == GraphicsUnit.Inch) return _size * 96f;
                if (_unit == GraphicsUnit.Millimeter) return _size * 96f / 25.4f;
                if (_unit == GraphicsUnit.Document) return _size * 96f / 300f;
                return _size;
            }
        }

        internal IntPtr HFont
        {
            get
            {
                if (_hfont == IntPtr.Zero)
                {
                    int cHeight = -(int)Math.Round(EmSizeInPixels);
                    if (cHeight == 0) cHeight = -1;
                    int weight = (_style & FontStyle.Bold) != 0 ? 700 : 400;
                    uint italic = (_style & FontStyle.Italic) != 0 ? 1u : 0u;
                    uint underline = (_style & FontStyle.Underline) != 0 ? 1u : 0u;
                    uint strike = (_style & FontStyle.Strikeout) != 0 ? 1u : 0u;
                    string face = _family != null ? _family.Name : _name;
                    _hfont = GdiPlusNative.CreateFontW(cHeight, 0, 0, 0, weight, italic, underline, strike,
                        1u /*DEFAULT_CHARSET*/, 0u, 0u, 5u /*CLEARTYPE_QUALITY*/, 0u, face);
                }
                return _hfont;
            }
        }

        public IntPtr ToHfont()
        {
            return HFont;
        }

        public int Height
        {
            get
            {
                if (_height == 0) _height = ComputeHeight();
                return _height;
            }
        }

        public float GetHeight()
        {
            return Height;
        }

        public float GetHeight(float dpi)
        {
            float h;
            if (GpFont != IntPtr.Zero && GdiPlusNative.GdipGetFontHeightGivenDPI(GpFont, dpi, out h) == 0) return h;
            return Height;
        }

        public float GetHeight(Graphics graphics)
        {
            if (graphics == null) return Height;
            return GetHeight(graphics.DpiY);
        }

        private int ComputeHeight()
        {
            IntPtr hdc = GdiPlusNative.GetDC(IntPtr.Zero);
            if (hdc == IntPtr.Zero) return (int)Math.Ceiling(EmSizeInPixels * 1.3f);
            try
            {
                IntPtr old = GdiPlusNative.SelectObject(hdc, HFont);
                IntPtr buf = Marshal.AllocHGlobal(128);
                try
                {
                    for (int i = 0; i < 128; i += 8) Marshal.WriteInt64(buf, i, 0);
                    int ok = GdiPlusNative.GetTextMetricsW(hdc, buf);
                    if (ok != 0)
                    {
                        int tmHeight = Marshal.ReadInt32(buf, 0);
                        if (tmHeight > 0) return tmHeight;
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(buf);
                    GdiPlusNative.SelectObject(hdc, old);
                }
            }
            finally
            {
                GdiPlusNative.ReleaseDC(IntPtr.Zero, hdc);
            }
            return (int)Math.Ceiling(EmSizeInPixels * 1.3f);
        }

        public void Dispose()
        {
            if (GpFont != IntPtr.Zero)
            {
                GdiPlusNative.GdipDeleteFont(GpFont);
                GpFont = IntPtr.Zero;
            }
            if (_hfont != IntPtr.Zero)
            {
                GdiPlusNative.DeleteObject(_hfont);
                _hfont = IntPtr.Zero;
            }
            if (_family != null)
            {
                _family.Dispose();
                _family = null;
            }
            GC.SuppressFinalize(this);
        }

        ~Font()
        {
            Dispose();
        }
    }

    public sealed class StringFormat : IDisposable
    {
        internal IntPtr Native;

        public StringFormat()
        {
            GdiPlusRuntime.Ensure();
            GdiPlusNative.GdipCreateStringFormat(0, 0, out Native);
        }

        public StringFormat(StringFormatFlags options)
        {
            GdiPlusRuntime.Ensure();
            GdiPlusNative.GdipCreateStringFormat((int)options, 0, out Native);
        }

        public StringFormat(StringFormatFlags options, int language)
        {
            GdiPlusRuntime.Ensure();
            GdiPlusNative.GdipCreateStringFormat((int)options, language, out Native);
        }

        public StringAlignment Alignment { get; set; }
        public StringAlignment LineAlignment { get; set; }
        public StringTrimming Trimming { get; set; }
        public StringFormatFlags FormatFlags { get; set; }

        public static StringFormat GenericDefault { get { return new StringFormat(); } }
        public static StringFormat GenericTypographic { get { return new StringFormat(); } }

        public void Dispose()
        {
            if (Native != IntPtr.Zero)
            {
                GdiPlusNative.GdipDeleteStringFormat(Native);
                Native = IntPtr.Zero;
            }
            GC.SuppressFinalize(this);
        }
    }

    // ------------------------------------------------------------------
    // Images
    // ------------------------------------------------------------------
    public class Image : IDisposable
    {
        internal IntPtr GpImage;
        internal int _width;
        internal int _height;
        internal int _stride;
        internal IntPtr _pixels;
        internal bool _ownsPixels;
        internal float _dpiX = 96f;
        internal float _dpiY = 96f;
        private bool _disposed;

        internal Image()
        {
        }

        public int Width { get { return _width; } }
        public int Height { get { return _height; } }
        public Size Size { get { return new Size(_width, _height); } }

        public float HorizontalResolution { get { return _dpiX; } }
        public float VerticalResolution { get { return _dpiY; } }

        public PixelFormat PixelFormat
        {
            get
            {
                if (GpImage != IntPtr.Zero)
                {
                    int f;
                    if (GdiPlusNative.GdipGetImagePixelFormat(GpImage, out f) == 0) return (PixelFormat)f;
                }
                return PixelFormat.Format32bppArgb;
            }
        }

        internal void CheckDisposed()
        {
            if (_disposed) throw new ObjectDisposedException("Image");
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (_disposed) return;
            _disposed = true;
            if (GpImage != IntPtr.Zero)
            {
                GdiPlusNative.GdipDisposeImage(GpImage);
                GpImage = IntPtr.Zero;
            }
            if (_ownsPixels && _pixels != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_pixels);
                _pixels = IntPtr.Zero;
                _ownsPixels = false;
            }
        }

        ~Image()
        {
            Dispose(false);
        }

        // ---- construction helpers --------------------------------------
        internal static Image FromGpBitmap(IntPtr src)
        {
            uint w, h;
            GdiPlusNative.GdipGetImageWidth(src, out w);
            GdiPlusNative.GdipGetImageHeight(src, out h);
            Bitmap bmp = Bitmap.CreateBlankBitmap((int)w, (int)h);
            IntPtr g;
            if (GdiPlusNative.GdipGetImageGraphicsContext(bmp.GpImage, out g) == 0)
            {
                GdiPlusNative.GdipDrawImageRectI(g, src, 0, 0, (int)w, (int)h);
                GdiPlusNative.GdipDeleteGraphics(g);
            }
            GdiPlusNative.GdipDisposeImage(src);
            return bmp;
        }

        internal static Image FromBytes(byte[] data)
        {
            if (data == null) throw new ArgumentNullException("data");
            GdiPlusRuntime.Ensure();
            GCHandle handle = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                IntPtr stream = GdiPlusNative.SHCreateMemStream(handle.AddrOfPinnedObject(), (uint)data.Length);
                if (stream == IntPtr.Zero) throw new InvalidOperationException("SHCreateMemStream failed");
                try
                {
                    IntPtr src;
                    int st = GdiPlusNative.GdipCreateBitmapFromStream(stream, out src);
                    if (st != 0 || src == IntPtr.Zero) throw new InvalidOperationException("GdipCreateBitmapFromStream failed: " + st);
                    return FromGpBitmap(src);
                }
                finally
                {
                    GdiPlusNative.ComRelease(stream);
                }
            }
            finally
            {
                handle.Free();
            }
        }

        public static Image FromStream(Stream stream)
        {
            if (stream == null) throw new ArgumentNullException("stream");
            using (MemoryStream ms = new MemoryStream())
            {
                stream.CopyTo(ms);
                return FromBytes(ms.ToArray());
            }
        }

        public static Image FromFile(string filename)
        {
            return new Bitmap(filename);
        }

        public Bitmap ToBitmap()
        {
            return new Bitmap(this);
        }
    }

    public sealed class Bitmap : Image
    {
        internal Bitmap()
        {
        }

        public Bitmap(int width, int height)
            : this(width, height, PixelFormat.Format32bppArgb)
        {
        }

        public Bitmap(int width, int height, PixelFormat format)
        {
            if (width < 0 || height < 0) throw new ArgumentException("Width and height must be non-negative.");
            GdiPlusRuntime.Ensure();
            _width = width;
            _height = height;
            _stride = width * 4;
            long bytes = (long)width * height * 4;
            if (bytes <= 0) bytes = 0;
            _pixels = Marshal.AllocHGlobal(new IntPtr(bytes));
            _ownsPixels = true;
            if (bytes > 0) ZeroMemory(_pixels, (nuint)bytes);
            IntPtr gp;
            int st = GdiPlusNative.GdipCreateBitmapFromScan0(width, height, _stride, 0x26200A, _pixels, out gp);
            if (st != 0) throw new InvalidOperationException("GdipCreateBitmapFromScan0 failed: " + st);
            GpImage = gp;
        }

        public Bitmap(string filename)
        {
            GdiPlusRuntime.Ensure();
            IntPtr src;
            int st = GdiPlusNative.GdipCreateBitmapFromFile(filename, out src);
            if (st != 0 || src == IntPtr.Zero) throw new IOException("Cannot load image: " + filename);
            Image img = FromGpBitmap(src);
            Bitmap b = (Bitmap)img;
            _width = b._width;
            _height = b._height;
            _stride = b._stride;
            _pixels = b._pixels;
            _ownsPixels = b._ownsPixels;
            GpImage = b.GpImage;
            // Prevent b's finalizer from freeing what we just took ownership of.
            b.GpImage = IntPtr.Zero;
            b._pixels = IntPtr.Zero;
            b._ownsPixels = false;
            _dpiX = 96f;
            _dpiY = 96f;
        }

        public Bitmap(Stream stream)
        {
            Image img = Image.FromStream(stream);
            Bitmap b = (Bitmap)img;
            TakeFrom(b);
        }

        public Bitmap(Image original)
        {
            if (original == null) throw new ArgumentNullException("original");
            GdiPlusRuntime.Ensure();
            _width = original.Width;
            _height = original.Height;
            _stride = _width * 4;
            long bytes = (long)_width * _height * 4;
            _pixels = Marshal.AllocHGlobal(new IntPtr(bytes));
            _ownsPixels = true;
            if (bytes > 0) ZeroMemory(_pixels, (nuint)bytes);
            IntPtr gp;
            int st = GdiPlusNative.GdipCreateBitmapFromScan0(_width, _height, _stride, 0x26200A, _pixels, out gp);
            if (st != 0) throw new InvalidOperationException("GdipCreateBitmapFromScan0 failed: " + st);
            GpImage = gp;
            IntPtr g;
            if (GdiPlusNative.GdipGetImageGraphicsContext(GpImage, out g) == 0)
            {
                GdiPlusNative.GdipDrawImageRectI(g, original.GpImage, 0, 0, _width, _height);
                GdiPlusNative.GdipDeleteGraphics(g);
            }
        }

        private void TakeFrom(Bitmap b)
        {
            _width = b._width;
            _height = b._height;
            _stride = b._stride;
            _pixels = b._pixels;
            _ownsPixels = b._ownsPixels;
            GpImage = b.GpImage;
            b.GpImage = IntPtr.Zero;
            b._pixels = IntPtr.Zero;
            b._ownsPixels = false;
        }

        private static unsafe void ZeroMemory(IntPtr p, nuint len)
        {
            if (p == IntPtr.Zero || len == 0) return;
            new Span<byte>((void*)p, (int)len).Clear();
        }

        internal static Bitmap CreateBlankBitmap(int w, int h)
        {
            return new Bitmap(w, h, PixelFormat.Format32bppArgb);
        }

        // ---- direct pixel access ---------------------------------------
        public Color GetPixel(int x, int y)
        {
            CheckDisposed();
            if (x < 0 || y < 0 || x >= _width || y >= _height) throw new ArgumentOutOfRangeException("x");
            int argb = Marshal.ReadInt32(_pixels, y * _stride + x * 4);
            return Color.FromArgb(argb);
        }

        public void SetPixel(int x, int y, Color color)
        {
            CheckDisposed();
            if (x < 0 || y < 0 || x >= _width || y >= _height) throw new ArgumentOutOfRangeException("x");
            Marshal.WriteInt32(_pixels, y * _stride + x * 4, color.ToArgb());
        }

        // ---- LockBits -----------------------------------------------------
        public BitmapData LockBits(Rectangle rect, ImageLockMode flags, PixelFormat format)
        {
            CheckDisposed();
            if (rect.Width == 0 || rect.Height == 0)
                rect = new Rectangle(0, 0, _width, _height);
            int offset = rect.Y * _stride + rect.X * 4;
            BitmapData data = new BitmapData();
            data.Scan0 = IntPtr.Add(_pixels, offset);
            data.Stride = _stride;
            data.Width = rect.Width;
            data.Height = rect.Height;
            data.PixelFormat = PixelFormat.Format32bppArgb;
            return data;
        }

        public void UnlockBits(BitmapData bitmapdata)
        {
            GC.KeepAlive(this);
        }

        // ---- wic-codec entry point ---------------------------------------
        public static Bitmap FromBGRA(int w, int h, byte[] data, int stride, bool hasAlpha)
        {
            if (data == null) throw new ArgumentNullException("data");
            if (w <= 0 || h <= 0) throw new ArgumentException("width and height must be positive");
            Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            int srcStride = stride > 0 ? stride : w * 4;
            int copy = Math.Min(srcStride, w * 4);
            for (int y = 0; y < h; y++)
            {
                Marshal.Copy(data, y * srcStride, IntPtr.Add(bmp._pixels, y * bmp._stride), copy);
            }
            if (!hasAlpha)
            {
                for (int i = 3; i < w * h * 4; i += 4) Marshal.WriteByte(bmp._pixels, i, 255);
            }
            return bmp;
        }

        public Bitmap Clone()
        {
            CheckDisposed();
            Bitmap copy = new Bitmap(_width, _height, PixelFormat.Format32bppArgb);
            long len = (long)_width * _height * 4;
            if (len > 0) CopyMemory(copy._pixels, _pixels, (nuint)len);
            return copy;
        }

        private static unsafe void CopyMemory(IntPtr dst, IntPtr src, nuint len)
        {
            if (len == 0) return;
            new Span<byte>((void*)src, (int)len).CopyTo(new Span<byte>((void*)dst, (int)len));
        }

        public void SetResolution(float xDpi, float yDpi)
        {
            _dpiX = xDpi;
            _dpiY = yDpi;
            if (GpImage != IntPtr.Zero) GdiPlusNative.GdipBitmapSetResolution(GpImage, xDpi, yDpi);
        }

        // ---- save ---------------------------------------------------------
        public void Save(string filename)
        {
            Save(filename, ImageFormat.Png);
        }

        public void Save(string filename, ImageFormat format)
        {
            Save(filename, format, -1);
        }

        // quality >= 0 passes the JPEG quality encoder parameter (0..100);
        // -1 keeps GDI+'s default.
        public void Save(string filename, ImageFormat format, int quality)
        {
            CheckDisposed();
            Guid clsid = EncoderClsid(format);
            int st;
            if (quality < 0)
            {
                st = GdiPlusNative.GdipSaveImageToFile(GpImage, filename, ref clsid, IntPtr.Zero);
            }
            else
            {
                EncoderParametersNative pars = new EncoderParametersNative();
                pars.Count = 1;
                pars.Param0.Guid = new Guid("1d5be4b5-fa4a-452d-9cdd-5db35105e7eb");
                pars.Param0.NumberOfValues = 1;
                pars.Param0.Type = 4;
                IntPtr qPtr = Marshal.AllocHGlobal(4);
                IntPtr parsPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(EncoderParametersNative)));
                try
                {
                    Marshal.WriteInt32(qPtr, quality > 100 ? 100 : quality);
                    pars.Param0.Value = qPtr;
                    Marshal.StructureToPtr(pars, parsPtr, false);
                    st = GdiPlusNative.GdipSaveImageToFile(GpImage, filename, ref clsid, parsPtr);
                }
                finally
                {
                    Marshal.FreeHGlobal(parsPtr);
                    Marshal.FreeHGlobal(qPtr);
                }
            }
            if (st != 0) throw new IOException("GdipSaveImageToFile failed: " + st);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EncoderParameterNative
        {
            public Guid Guid;
            public uint NumberOfValues;
            public uint Type;
            public IntPtr Value;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EncoderParametersNative
        {
            public uint Count;
            public EncoderParameterNative Param0;
        }

        public void Save(Stream stream)
        {
            Save(stream, ImageFormat.Png);
        }

        public void Save(Stream stream, ImageFormat format)
        {
            CheckDisposed();
            Guid clsid = EncoderClsid(format);
            IntPtr stm;
            int hr = GdiPlusNative.CreateStreamOnHGlobal(IntPtr.Zero, true, out stm);
            if (hr != 0 || stm == IntPtr.Zero) throw new IOException("CreateStreamOnHGlobal failed: " + hr);
            try
            {
                int st = GdiPlusNative.GdipSaveImageToStream(GpImage, stm, ref clsid, IntPtr.Zero);
                if (st != 0) throw new IOException("GdipSaveImageToStream failed: " + st);
                IntPtr hglobal;
                GdiPlusNative.GetHGlobalFromStream(stm, out hglobal);
                IntPtr p = GdiPlusNative.GlobalLock(hglobal);
                try
                {
                    int size = (int)GdiPlusNative.GlobalSize(hglobal);
                    byte[] buf = new byte[size];
                    Marshal.Copy(p, buf, 0, size);
                    stream.Write(buf, 0, size);
                }
                finally
                {
                    GdiPlusNative.GlobalUnlock(hglobal);
                }
            }
            finally
            {
                GdiPlusNative.ComRelease(stm);
            }
        }

        private static Guid EncoderClsid(ImageFormat format)
        {
            if (format == null) throw new ArgumentNullException("format");
            Guid g = format.Guid;
            if (g == ImageFormat.Png.Guid) return new Guid("557cf406-1a04-11d3-9a73-0000f81ef32e");
            if (g == ImageFormat.Jpeg.Guid) return new Guid("557cf401-1a04-11d3-9a73-0000f81ef32e");
            if (g == ImageFormat.Bmp.Guid) return new Guid("557cf400-1a04-11d3-9a73-0000f81ef32e");
            if (g == ImageFormat.Gif.Guid) return new Guid("557cf402-1a04-11d3-9a73-0000f81ef32e");
            if (g == ImageFormat.Tiff.Guid) return new Guid("557cf405-1a04-11d3-9a73-0000f81ef32e");
            if (g == ImageFormat.Icon.Guid) return new Guid("557cf407-1a04-11d3-9a73-0000f81ef32e");
            throw new ArgumentException("Unsupported image format: " + format.ToString());
        }
    }

    // ------------------------------------------------------------------
    // Icons
    // ------------------------------------------------------------------
    public sealed class Icon : IDisposable
    {
        private IntPtr _handle;
        private bool _ownHandle;
        private int _width;
        private int _height;

        private Icon(IntPtr handle, bool ownHandle)
        {
            _handle = handle;
            _ownHandle = ownHandle;
            int w = 0, h = 0;
            IconSize(handle, out w, out h);
            _width = w > 0 ? w : 32;
            _height = h > 0 ? h : 32;
        }

        private static void IconSize(IntPtr handle, out int w, out int h)
        {
            w = 0;
            h = 0;
            if (handle == IntPtr.Zero) return;
            GdiPlusNative.ICONINFO info;
            if (GdiPlusNative.GetIconInfo(handle, out info) == 0) return;
            try
            {
                IntPtr hbm = info.hbmColor != IntPtr.Zero ? info.hbmColor : info.hbmMask;
                if (hbm != IntPtr.Zero)
                {
                    GdiPlusNative.BITMAP bmp;
                    if (GdiPlusNative.GetObjectW(hbm, Marshal.SizeOf(typeof(GdiPlusNative.BITMAP)), out bmp) != 0)
                    {
                        w = bmp.bmWidth;
                        h = info.hbmColor != IntPtr.Zero ? bmp.bmHeight : bmp.bmHeight / 2;
                    }
                }
            }
            finally
            {
                if (info.hbmColor != IntPtr.Zero) GdiPlusNative.DeleteObject(info.hbmColor);
                if (info.hbmMask != IntPtr.Zero) GdiPlusNative.DeleteObject(info.hbmMask);
            }
        }

        public int Width { get { return _width; } }
        public int Height { get { return _height; } }
        public Size Size { get { return new Size(_width, _height); } }
        public IntPtr Handle { get { return _handle; } }

        public static Icon ExtractAssociatedIcon(string filePath)
        {
            if (string.IsNullOrEmpty(filePath)) return null;
            try
            {
                IntPtr large, small;
                uint n = GdiPlusNative.ExtractIconExW(filePath, 0, out large, out small, 1);
                if (small != IntPtr.Zero) GdiPlusNative.DestroyIcon(small);
                if (n == 0 || large == IntPtr.Zero) return null;
                return new Icon(large, true);
            }
            catch
            {
                return null;
            }
        }

        public static Icon FromHandle(IntPtr handle)
        {
            if (handle == IntPtr.Zero) return null;
            return new Icon(handle, false);
        }

        public Bitmap ToBitmap()
        {
            Bitmap bmp = new Bitmap(_width, _height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                IntPtr hdc = g.GetHdc();
                try
                {
                    GdiPlusNative.DrawIconEx(hdc, 0, 0, _handle, _width, _height, 0, IntPtr.Zero, 3 /*DI_NORMAL*/);
                }
                finally
                {
                    g.ReleaseHdc(hdc);
                }
            }
            return bmp;
        }

        public void Dispose()
        {
            if (_handle != IntPtr.Zero && _ownHandle)
            {
                GdiPlusNative.DestroyIcon(_handle);
                _handle = IntPtr.Zero;
            }
        }
    }

    public static class SystemIcons
    {
        private static Icon s_application;

        public static Icon Application
        {
            get
            {
                if (s_application == null)
                {
                    IntPtr h = GdiPlusNative.LoadIconW(IntPtr.Zero, (IntPtr)32512);
                    if (h != IntPtr.Zero) s_application = Icon.FromHandle(h);
                }
                return s_application;
            }
        }
    }

    // ------------------------------------------------------------------
    // Graphics
    // ------------------------------------------------------------------
    public sealed class Graphics : IDisposable, IDeviceContext
    {
        internal IntPtr Native;
        private IntPtr _ownedHdc;
        private IntPtr _ownedHwnd;
        private IntPtr _heldHdc;
        private int _heldCount;
        private bool _disposed;

        private Graphics(IntPtr native)
        {
            Native = native;
        }

        private static IntPtr CreateFromHdcCore(IntPtr hdc)
        {
            GdiPlusRuntime.Ensure();
            IntPtr g;
            int st = GdiPlusNative.GdipCreateFromHDC(hdc, out g);
            if (st != 0 || g == IntPtr.Zero) throw new InvalidOperationException("GdipCreateFromHDC failed: " + st);
            // GDI+ honours the HDC's viewport origin natively (verified in shimtests:
            // SetViewportOrgEx(30,20) -> FillRectangle(0,0..) lands at device 30,20).
            // Do NOT add a world transform on top of it, that would double the offset.
            return g;
        }

        public static Graphics FromHdc(IntPtr hdc)
        {
            if (hdc == IntPtr.Zero) throw new ArgumentException("hdc is zero");
            return new Graphics(CreateFromHdcCore(hdc));
        }

        public static Graphics FromHwnd(IntPtr hwnd)
        {
            GdiPlusRuntime.Ensure();
            IntPtr hdc = GdiPlusNative.GetDC(hwnd);
            if (hdc == IntPtr.Zero) throw new InvalidOperationException("GetDC failed");
            Graphics g = new Graphics(CreateFromHdcCore(hdc));
            g._ownedHdc = hdc;
            g._ownedHwnd = hwnd;
            return g;
        }

        public static Graphics FromImage(Image image)
        {
            if (image == null) throw new ArgumentNullException("image");
            GdiPlusRuntime.Ensure();
            IntPtr g;
            int st = GdiPlusNative.GdipGetImageGraphicsContext(image.GpImage, out g);
            if (st != 0 || g == IntPtr.Zero) throw new InvalidOperationException("GdipGetImageGraphicsContext failed: " + st);
            return new Graphics(g);
        }

        public IntPtr GetHdc()
        {
            if (_disposed) throw new ObjectDisposedException("Graphics");
            if (_heldHdc == IntPtr.Zero)
            {
                IntPtr hdc;
                int st = GdiPlusNative.GdipGetDC(Native, out hdc);
                if (st != 0) throw new InvalidOperationException("GdipGetDC failed: " + st);
                _heldHdc = hdc;
            }
            _heldCount++;
            return _heldHdc;
        }

        public void ReleaseHdc(IntPtr hdc)
        {
            ReleaseHdcCore();
        }

        public void ReleaseHdc()
        {
            ReleaseHdcCore();
        }

        private void ReleaseHdcCore()
        {
            if (_heldCount <= 0) return;
            _heldCount--;
            if (_heldCount == 0 && _heldHdc != IntPtr.Zero)
            {
                GdiPlusNative.GdipReleaseDC(Native, _heldHdc);
                _heldHdc = IntPtr.Zero;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            while (_heldCount > 0) ReleaseHdcCore();
            if (Native != IntPtr.Zero)
            {
                GdiPlusNative.GdipDeleteGraphics(Native);
                Native = IntPtr.Zero;
            }
            if (_ownedHdc != IntPtr.Zero)
            {
                GdiPlusNative.ReleaseDC(_ownedHwnd, _ownedHdc);
                _ownedHdc = IntPtr.Zero;
            }
            GC.SuppressFinalize(this);
        }

        ~Graphics()
        {
            Dispose();
        }

        // ---- state --------------------------------------------------------
        public void Clear(Color color)
        {
            GdiPlusNative.GdipGraphicsClear(Native, (uint)color.ToArgb());
        }

        public SmoothingMode SmoothingMode
        {
            get { int v; GdiPlusNative.GdipGetSmoothingMode(Native, out v); return (SmoothingMode)v; }
            set { GdiPlusNative.GdipSetSmoothingMode(Native, (int)value); }
        }

        public InterpolationMode InterpolationMode
        {
            get { int v; GdiPlusNative.GdipGetInterpolationMode(Native, out v); return (InterpolationMode)v; }
            set { GdiPlusNative.GdipSetInterpolationMode(Native, (int)value); }
        }

        public PixelOffsetMode PixelOffsetMode
        {
            get { int v; GdiPlusNative.GdipGetPixelOffsetMode(Native, out v); return (PixelOffsetMode)v; }
            set { GdiPlusNative.GdipSetPixelOffsetMode(Native, (int)value); }
        }

        public CompositingQuality CompositingQuality
        {
            get { int v; GdiPlusNative.GdipGetCompositingQuality(Native, out v); return (CompositingQuality)v; }
            set { GdiPlusNative.GdipSetCompositingQuality(Native, (int)value); }
        }

        public CompositingMode CompositingMode
        {
            get { int v; GdiPlusNative.GdipGetCompositingMode(Native, out v); return (CompositingMode)v; }
            set { GdiPlusNative.GdipSetCompositingMode(Native, (int)value); }
        }

        public TextRenderingHint TextRenderingHint
        {
            get { int v; GdiPlusNative.GdipGetTextRenderingHint(Native, out v); return (TextRenderingHint)v; }
            set { GdiPlusNative.GdipSetTextRenderingHint(Native, (int)value); }
        }

        public GraphicsUnit PageUnit
        {
            get { int v; GdiPlusNative.GdipGetPageUnit(Native, out v); return (GraphicsUnit)v; }
            set { GdiPlusNative.GdipSetPageUnit(Native, (int)value); }
        }

        public float DpiX { get { float d; GdiPlusNative.GdipGetDpiX(Native, out d); return d; } }
        public float DpiY { get { float d; GdiPlusNative.GdipGetDpiY(Native, out d); return d; } }

        public GraphicsState Save()
        {
            uint s;
            GdiPlusNative.GdipSaveGraphics(Native, out s);
            return new GraphicsState(s);
        }

        public void Restore(GraphicsState gstate)
        {
            if (gstate == null) return;
            GdiPlusNative.GdipRestoreGraphics(Native, gstate.State);
        }

        // ---- clipping -----------------------------------------------------
        public void SetClip(RectangleF rect)
        {
            GdiPlusNative.GdipSetClipRect(Native, rect.X, rect.Y, rect.Width, rect.Height, 0);
        }

        public void SetClip(RectangleF rect, CombineMode combineMode)
        {
            GdiPlusNative.GdipSetClipRect(Native, rect.X, rect.Y, rect.Width, rect.Height, (int)combineMode);
        }

        public void SetClip(Rectangle rect)
        {
            GdiPlusNative.GdipSetClipRectI(Native, rect.X, rect.Y, rect.Width, rect.Height, 0);
        }

        public void SetClip(Rectangle rect, CombineMode combineMode)
        {
            GdiPlusNative.GdipSetClipRectI(Native, rect.X, rect.Y, rect.Width, rect.Height, (int)combineMode);
        }

        public void SetClip(GraphicsPath path)
        {
            GdiPlusNative.GdipSetClipPath(Native, path.Native, 0);
        }

        public void SetClip(GraphicsPath path, CombineMode combineMode)
        {
            GdiPlusNative.GdipSetClipPath(Native, path.Native, (int)combineMode);
        }

        public void ResetClip()
        {
            GdiPlusNative.GdipResetClip(Native);
        }

        public Region Clip
        {
            get
            {
                IntPtr r;
                GdiPlusNative.GdipCreateRegion(out r);
                int st = GdiPlusNative.GdipGetClip(Native, r);
                if (st != 0)
                {
                    GdiPlusNative.GdipDeleteRegion(r);
                    throw new InvalidOperationException("GdipGetClip failed: " + st);
                }
                return new Region(r);
            }
            set
            {
                if (value == null) throw new ArgumentNullException("value");
                GdiPlusNative.GdipSetClipRegion(Native, value.Native, 0);
            }
        }

        // ---- transforms ---------------------------------------------------
        public void TranslateTransform(float dx, float dy)
        {
            GdiPlusNative.GdipTranslateWorldTransform(Native, dx, dy, 1);
        }

        public void TranslateTransform(float dx, float dy, MatrixOrder order)
        {
            GdiPlusNative.GdipTranslateWorldTransform(Native, dx, dy, (int)order);
        }

        public void ScaleTransform(float sx, float sy)
        {
            GdiPlusNative.GdipScaleWorldTransform(Native, sx, sy, 1);
        }

        public void ScaleTransform(float sx, float sy, MatrixOrder order)
        {
            GdiPlusNative.GdipScaleWorldTransform(Native, sx, sy, (int)order);
        }

        public void RotateTransform(float angle)
        {
            GdiPlusNative.GdipRotateWorldTransform(Native, angle, 1);
        }

        public void RotateTransform(float angle, MatrixOrder order)
        {
            GdiPlusNative.GdipRotateWorldTransform(Native, angle, (int)order);
        }

        public void ResetTransform()
        {
            GdiPlusNative.GdipResetWorldTransform(Native);
        }

        // ---- fills --------------------------------------------------------
        public void FillRectangle(Brush brush, Rectangle rect)
        {
            GdiPlusNative.GdipFillRectangleI(Native, brush.Native, rect.X, rect.Y, rect.Width, rect.Height);
        }

        public void FillRectangle(Brush brush, RectangleF rect)
        {
            GdiPlusNative.GdipFillRectangle(Native, brush.Native, rect.X, rect.Y, rect.Width, rect.Height);
        }

        public void FillRectangle(Brush brush, int x, int y, int width, int height)
        {
            GdiPlusNative.GdipFillRectangleI(Native, brush.Native, x, y, width, height);
        }

        public void FillRectangle(Brush brush, float x, float y, float width, float height)
        {
            GdiPlusNative.GdipFillRectangle(Native, brush.Native, x, y, width, height);
        }

        public void FillEllipse(Brush brush, float x, float y, float width, float height)
        {
            GdiPlusNative.GdipFillEllipse(Native, brush.Native, x, y, width, height);
        }

        public void FillEllipse(Brush brush, int x, int y, int width, int height)
        {
            GdiPlusNative.GdipFillEllipseI(Native, brush.Native, x, y, width, height);
        }

        public void FillEllipse(Brush brush, Rectangle rect)
        {
            GdiPlusNative.GdipFillEllipseI(Native, brush.Native, rect.X, rect.Y, rect.Width, rect.Height);
        }

        public void FillEllipse(Brush brush, RectangleF rect)
        {
            GdiPlusNative.GdipFillEllipse(Native, brush.Native, rect.X, rect.Y, rect.Width, rect.Height);
        }

        public void FillPath(Brush brush, GraphicsPath path)
        {
            GdiPlusNative.GdipFillPath(Native, brush.Native, path.Native);
        }

        public void FillPolygon(Brush brush, PointF[] points)
        {
            GdiPlusNative.GdipFillPolygon(Native, brush.Native, points, points.Length, 0);
        }

        public void FillPolygon(Brush brush, PointF[] points, FillMode fillMode)
        {
            GdiPlusNative.GdipFillPolygon(Native, brush.Native, points, points.Length, (int)fillMode);
        }

        public void FillPolygon(Brush brush, Point[] points)
        {
            GdiPlusNative.GdipFillPolygonI(Native, brush.Native, points, points.Length, 0);
        }

        public void FillRegion(Brush brush, Region region)
        {
            GdiPlusNative.GdipFillRegion(Native, brush.Native, region.Native);
        }

        // ---- strokes ------------------------------------------------------
        public void DrawLine(Pen pen, float x1, float y1, float x2, float y2)
        {
            GdiPlusNative.GdipDrawLine(Native, pen.Native, x1, y1, x2, y2);
        }

        public void DrawLine(Pen pen, int x1, int y1, int x2, int y2)
        {
            GdiPlusNative.GdipDrawLineI(Native, pen.Native, x1, y1, x2, y2);
        }

        public void DrawLine(Pen pen, PointF pt1, PointF pt2)
        {
            GdiPlusNative.GdipDrawLine(Native, pen.Native, pt1.X, pt1.Y, pt2.X, pt2.Y);
        }

        public void DrawLine(Pen pen, Point pt1, Point pt2)
        {
            GdiPlusNative.GdipDrawLineI(Native, pen.Native, pt1.X, pt1.Y, pt2.X, pt2.Y);
        }

        public void DrawLines(Pen pen, PointF[] points)
        {
            GdiPlusNative.GdipDrawLines(Native, pen.Native, points, points.Length);
        }

        public void DrawLines(Pen pen, Point[] points)
        {
            GdiPlusNative.GdipDrawLinesI(Native, pen.Native, points, points.Length);
        }

        public void DrawArc(Pen pen, float x, float y, float width, float height, float startAngle, float sweepAngle)
        {
            GdiPlusNative.GdipDrawArc(Native, pen.Native, x, y, width, height, startAngle, sweepAngle);
        }

        public void DrawArc(Pen pen, int x, int y, int width, int height, float startAngle, float sweepAngle)
        {
            GdiPlusNative.GdipDrawArcI(Native, pen.Native, x, y, width, height, startAngle, sweepAngle);
        }

        public void DrawArc(Pen pen, RectangleF rect, float startAngle, float sweepAngle)
        {
            GdiPlusNative.GdipDrawArc(Native, pen.Native, rect.X, rect.Y, rect.Width, rect.Height, startAngle, sweepAngle);
        }

        public void DrawArc(Pen pen, Rectangle rect, float startAngle, float sweepAngle)
        {
            GdiPlusNative.GdipDrawArcI(Native, pen.Native, rect.X, rect.Y, rect.Width, rect.Height, startAngle, sweepAngle);
        }

        public void DrawEllipse(Pen pen, float x, float y, float width, float height)
        {
            GdiPlusNative.GdipDrawEllipse(Native, pen.Native, x, y, width, height);
        }

        public void DrawEllipse(Pen pen, int x, int y, int width, int height)
        {
            GdiPlusNative.GdipDrawEllipseI(Native, pen.Native, x, y, width, height);
        }

        public void DrawEllipse(Pen pen, RectangleF rect)
        {
            GdiPlusNative.GdipDrawEllipse(Native, pen.Native, rect.X, rect.Y, rect.Width, rect.Height);
        }

        public void DrawEllipse(Pen pen, Rectangle rect)
        {
            GdiPlusNative.GdipDrawEllipseI(Native, pen.Native, rect.X, rect.Y, rect.Width, rect.Height);
        }

        public void DrawRectangle(Pen pen, int x, int y, int width, int height)
        {
            GdiPlusNative.GdipDrawRectangleI(Native, pen.Native, x, y, width, height);
        }

        public void DrawRectangle(Pen pen, float x, float y, float width, float height)
        {
            GdiPlusNative.GdipDrawRectangle(Native, pen.Native, x, y, width, height);
        }

        public void DrawRectangle(Pen pen, Rectangle rect)
        {
            GdiPlusNative.GdipDrawRectangleI(Native, pen.Native, rect.X, rect.Y, rect.Width, rect.Height);
        }

        public void DrawRectangle(Pen pen, RectangleF rect)
        {
            GdiPlusNative.GdipDrawRectangle(Native, pen.Native, rect.X, rect.Y, rect.Width, rect.Height);
        }

        public void DrawPath(Pen pen, GraphicsPath path)
        {
            GdiPlusNative.GdipDrawPath(Native, pen.Native, path.Native);
        }

        // ---- images -------------------------------------------------------
        public void DrawImage(Image image, int x, int y)
        {
            GdiPlusNative.GdipDrawImageI(Native, image.GpImage, x, y);
        }

        public void DrawImage(Image image, float x, float y)
        {
            GdiPlusNative.GdipDrawImage(Native, image.GpImage, x, y);
        }

        public void DrawImage(Image image, int x, int y, int width, int height)
        {
            GdiPlusNative.GdipDrawImageRectI(Native, image.GpImage, x, y, width, height);
        }

        public void DrawImage(Image image, float x, float y, float width, float height)
        {
            GdiPlusNative.GdipDrawImageRect(Native, image.GpImage, x, y, width, height);
        }

        public void DrawImage(Image image, Rectangle rect)
        {
            GdiPlusNative.GdipDrawImageRectI(Native, image.GpImage, rect.X, rect.Y, rect.Width, rect.Height);
        }

        public void DrawImage(Image image, RectangleF rect)
        {
            GdiPlusNative.GdipDrawImageRect(Native, image.GpImage, rect.X, rect.Y, rect.Width, rect.Height);
        }

        public void DrawImage(Image image, Rectangle destRect, Rectangle srcRect, GraphicsUnit srcUnit)
        {
            GdiPlusNative.GdipDrawImageRectRectI(Native, image.GpImage,
                destRect.X, destRect.Y, destRect.Width, destRect.Height,
                srcRect.X, srcRect.Y, srcRect.Width, srcRect.Height,
                (int)srcUnit, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        }

        public void DrawImage(Image image, RectangleF destRect, RectangleF srcRect, GraphicsUnit srcUnit)
        {
            GdiPlusNative.GdipDrawImageRectRect(Native, image.GpImage,
                destRect.X, destRect.Y, destRect.Width, destRect.Height,
                srcRect.X, srcRect.Y, srcRect.Width, srcRect.Height,
                (int)srcUnit, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        }

        public void DrawImage(Image image, RectangleF destRect, RectangleF srcRect, GraphicsUnit srcUnit,
            ImageAttributes imageAttributes)
        {
            IntPtr attrs = imageAttributes == null ? IntPtr.Zero : imageAttributes.Native;
            GdiPlusNative.GdipDrawImageRectRect(Native, image.GpImage,
                destRect.X, destRect.Y, destRect.Width, destRect.Height,
                srcRect.X, srcRect.Y, srcRect.Width, srcRect.Height,
                (int)srcUnit, attrs, IntPtr.Zero, IntPtr.Zero);
        }

        public void DrawImage(Image image, Rectangle destRect, int srcX, int srcY, int srcWidth, int srcHeight, GraphicsUnit srcUnit)
        {
            GdiPlusNative.GdipDrawImageRectRectI(Native, image.GpImage,
                destRect.X, destRect.Y, destRect.Width, destRect.Height,
                srcX, srcY, srcWidth, srcHeight,
                (int)srcUnit, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        }

        public void DrawImage(Image image, Rectangle destRect, float srcX, float srcY, float srcWidth, float srcHeight, GraphicsUnit srcUnit)
        {
            GdiPlusNative.GdipDrawImageRectRect(Native, image.GpImage,
                destRect.X, destRect.Y, destRect.Width, destRect.Height,
                srcX, srcY, srcWidth, srcHeight,
                (int)srcUnit, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        }

        public void DrawImage(Image image, RectangleF destRect, float srcX, float srcY, float srcWidth, float srcHeight, GraphicsUnit srcUnit)
        {
            GdiPlusNative.GdipDrawImageRectRect(Native, image.GpImage,
                destRect.X, destRect.Y, destRect.Width, destRect.Height,
                srcX, srcY, srcWidth, srcHeight,
                (int)srcUnit, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        }

        // ---- GDI+ text ----------------------------------------------------
        public void DrawString(string s, Font font, Brush brush, float x, float y)
        {
            RectangleF layout = new RectangleF(x, y, 100000f, 100000f);
            GdiPlusNative.GdipDrawString(Native, s ?? string.Empty, (s ?? string.Empty).Length, font.GpFont, ref layout, IntPtr.Zero, brush.Native);
        }

        public void DrawString(string s, Font font, Brush brush, RectangleF layoutRectangle)
        {
            GdiPlusNative.GdipDrawString(Native, s ?? string.Empty, (s ?? string.Empty).Length, font.GpFont, ref layoutRectangle, IntPtr.Zero, brush.Native);
        }

        public void DrawString(string s, Font font, Brush brush, RectangleF layoutRectangle, StringFormat format)
        {
            IntPtr f = format == null ? IntPtr.Zero : format.Native;
            GdiPlusNative.GdipDrawString(Native, s ?? string.Empty, (s ?? string.Empty).Length, font.GpFont, ref layoutRectangle, f, brush.Native);
        }

        public void DrawString(string s, Font font, Brush brush, PointF point)
        {
            DrawString(s, font, brush, point.X, point.Y);
        }

        public SizeF MeasureString(string text, Font font)
        {
            return MeasureString(text, font, new SizeF(100000f, 100000f));
        }

        public SizeF MeasureString(string text, Font font, SizeF layoutArea)
        {
            if (string.IsNullOrEmpty(text)) return SizeF.Empty;
            RectangleF layout = new RectangleF(0f, 0f, layoutArea.Width, layoutArea.Height);
            RectangleF box;
            int fitted, lines;
            GdiPlusNative.GdipMeasureString(Native, text, text.Length, font.GpFont, ref layout, IntPtr.Zero, out box, out fitted, out lines);
            return new SizeF(box.Width, box.Height);
        }

        public SizeF MeasureString(string text, Font font, int width)
        {
            return MeasureString(text, font, new SizeF(width, 100000f));
        }

        public SizeF MeasureString(string text, Font font, SizeF layoutArea, StringFormat stringFormat)
        {
            if (string.IsNullOrEmpty(text)) return SizeF.Empty;
            RectangleF layout = new RectangleF(0f, 0f, layoutArea.Width, layoutArea.Height);
            RectangleF box;
            int fitted, lines;
            GdiPlusNative.GdipMeasureString(Native, text, text.Length, font.GpFont, ref layout,
                stringFormat == null ? IntPtr.Zero : stringFormat.Native, out box, out fitted, out lines);
            return new SizeF(box.Width, box.Height);
        }
    }
}

namespace System.Drawing.Drawing2D
{
    public enum SmoothingMode
    {
        Default = 0,
        HighSpeed = 1,
        HighQuality = 2,
        None = 3,
        AntiAlias = 4
    }

    public enum InterpolationMode
    {
        Default = 0,
        Low = 1,
        High = 2,
        Bilinear = 3,
        Bicubic = 4,
        NearestNeighbor = 5,
        HighQualityBilinear = 6,
        HighQualityBicubic = 7
    }

    public enum PixelOffsetMode
    {
        Default = 0,
        HighSpeed = 1,
        HighQuality = 2,
        None = 3,
        Half = 4
    }

    public enum CompositingQuality
    {
        Default = 0,
        HighSpeed = 1,
        HighQuality = 2,
        GammaCorrected = 3,
        AssumeLinear = 4,
        Invalid = 5
    }

    public enum CompositingMode
    {
        SourceOver = 0,
        SourceCopy = 1
    }

    public enum PenAlignment
    {
        Center = 0,
        Inset = 1,
        Outset = 2,
        Left = 3,
        Right = 4
    }

    public enum LineCap
    {
        Flat = 0,
        Square = 1,
        Round = 2,
        Triangle = 3,
        NoAnchor = 16,
        SquareAnchor = 17,
        RoundAnchor = 18,
        DiamondAnchor = 19,
        ArrowAnchor = 20,
        AnchorMask = 240,
        Custom = 255
    }

    public enum LineJoin
    {
        Miter = 0,
        Bevel = 1,
        Round = 2,
        MiterClipped = 3
    }

    public enum MatrixOrder
    {
        Prepend = 0,
        Append = 1
    }

    public enum FillMode
    {
        Alternate = 0,
        Winding = 1
    }

    public enum CombineMode
    {
        Replace = 0,
        Intersect = 1,
        Union = 2,
        Xor = 3,
        Exclude = 4,
        Complement = 5
    }

    public enum DashStyle
    {
        Solid = 0,
        Dash = 1,
        Dot = 2,
        DashDot = 3,
        DashDotDot = 4,
        Custom = 5
    }

    public sealed class GraphicsState
    {
        internal uint State;

        internal GraphicsState(uint state)
        {
            State = state;
        }
    }

    // Minimal colour-matrix wrapper: the app only needs constant-alpha image
    // compositing (the print-change gradient reveal). Other adjustments are
    // intentionally omitted until a caller needs them.
    public sealed class ImageAttributes : IDisposable
    {
        internal IntPtr Native;

        public ImageAttributes()
        {
            GdiPlusRuntime.Ensure();
            int st = GdiPlusNative.GdipCreateImageAttributes(out Native);
            if (st != 0) throw new InvalidOperationException("GdipCreateImageAttributes failed: " + st);
        }

        public unsafe void SetColorMatrix(float[] matrix)
        {
            if (matrix == null || matrix.Length != 25)
                throw new ArgumentException("color matrix must have 25 entries");
            float* m = stackalloc float[25];
            for (int i = 0; i < 25; i++) m[i] = matrix[i];
            int st = GdiPlusNative.GdipSetImageAttributesColorMatrix(Native, 1, true, (IntPtr)m, IntPtr.Zero, 0);
            if (st != 0) throw new InvalidOperationException("GdipSetImageAttributesColorMatrix failed: " + st);
        }

        public unsafe void SetAlpha(float alpha)
        {
            float a = alpha < 0f ? 0f : (alpha > 1f ? 1f : alpha);
            float* m = stackalloc float[25];
            for (int i = 0; i < 25; i++) m[i] = 0f;
            m[0] = 1f;
            m[6] = 1f;
            m[12] = 1f;
            m[18] = a;
            m[24] = 1f;
            int st = GdiPlusNative.GdipSetImageAttributesColorMatrix(Native, 1, true, (IntPtr)m, IntPtr.Zero, 0);
            if (st != 0) throw new InvalidOperationException("GdipSetImageAttributesColorMatrix failed: " + st);
        }

        public void Dispose()
        {
            if (Native != IntPtr.Zero)
            {
                GdiPlusNative.GdipDisposeImageAttributes(Native);
                Native = IntPtr.Zero;
            }
            GC.SuppressFinalize(this);
        }
    }

    public sealed class GraphicsPath : IDisposable
    {
        internal IntPtr Native;

        public GraphicsPath()
            : this(FillMode.Alternate)
        {
        }

        public GraphicsPath(FillMode fillMode)
        {
            GdiPlusRuntime.Ensure();
            int st = GdiPlusNative.GdipCreatePath((int)fillMode, out Native);
            if (st != 0) throw new InvalidOperationException("GdipCreatePath failed: " + st);
        }

        public FillMode FillMode
        {
            get { int v; GdiPlusNative.GdipGetPathFillMode(Native, out v); return (FillMode)v; }
            set { GdiPlusNative.GdipSetPathFillMode(Native, (int)value); }
        }

        public int PointCount
        {
            get { int c; GdiPlusNative.GdipGetPointCount(Native, out c); return c; }
        }

        public void AddArc(float x, float y, float width, float height, float startAngle, float sweepAngle)
        {
            GdiPlusNative.GdipAddPathArc(Native, x, y, width, height, startAngle, sweepAngle);
        }

        public void AddArc(RectangleF rect, float startAngle, float sweepAngle)
        {
            GdiPlusNative.GdipAddPathArc(Native, rect.X, rect.Y, rect.Width, rect.Height, startAngle, sweepAngle);
        }

        public void AddRectangle(RectangleF rect)
        {
            GdiPlusNative.GdipAddPathRectangle(Native, rect.X, rect.Y, rect.Width, rect.Height);
        }

        public void AddRectangle(Rectangle rect)
        {
            GdiPlusNative.GdipAddPathRectangle(Native, rect.X, rect.Y, rect.Width, rect.Height);
        }

        public void AddLine(float x1, float y1, float x2, float y2)
        {
            GdiPlusNative.GdipAddPathLine(Native, x1, y1, x2, y2);
        }

        public void AddLine(PointF pt1, PointF pt2)
        {
            GdiPlusNative.GdipAddPathLine(Native, pt1.X, pt1.Y, pt2.X, pt2.Y);
        }

        public void AddEllipse(float x, float y, float width, float height)
        {
            GdiPlusNative.GdipAddPathEllipse(Native, x, y, width, height);
        }

        public void AddEllipse(RectangleF rect)
        {
            GdiPlusNative.GdipAddPathEllipse(Native, rect.X, rect.Y, rect.Width, rect.Height);
        }

        public void AddPolygon(PointF[] points)
        {
            GdiPlusNative.GdipAddPathPolygon(Native, points, points.Length);
        }

        public void CloseFigure()
        {
            GdiPlusNative.GdipClosePathFigure(Native);
        }

        public void StartFigure()
        {
            GdiPlusNative.GdipStartPathFigure(Native);
        }

        public void Reset()
        {
            GdiPlusNative.GdipResetPath(Native);
        }

        public RectangleF GetBounds()
        {
            RectangleF b;
            GdiPlusNative.GdipGetPathWorldBounds(Native, out b, IntPtr.Zero, IntPtr.Zero);
            return b;
        }

        public void Dispose()
        {
            if (Native != IntPtr.Zero)
            {
                GdiPlusNative.GdipDeletePath(Native);
                Native = IntPtr.Zero;
            }
            GC.SuppressFinalize(this);
        }

        ~GraphicsPath()
        {
            Dispose();
        }
    }
}

namespace System.Drawing.Text
{
    public enum TextRenderingHint
    {
        SystemDefault = 0,
        SingleBitPerPixelGridFit = 1,
        SingleBitPerPixel = 2,
        AntiAliasGridFit = 3,
        AntiAlias = 4,
        ClearTypeGridFit = 5
    }

    public sealed class InstalledFontCollection : IDisposable
    {
        public FontFamily[] Families
        {
            get { return FontFamily.Families; }
        }

        public void Dispose()
        {
        }
    }
}

namespace System.Drawing.Imaging
{
    [Flags]
    public enum ImageLockMode
    {
        ReadOnly = 1,
        WriteOnly = 2,
        ReadWrite = 3,
        UserInputBuffer = 4
    }

    public enum PixelFormat
    {
        DontCare = 0,
        Undefined = 0,
        Max = 15,
        Indexed = 65536,
        Gdi = 131072,
        Format16bppRgb555 = 135173,
        Format16bppRgb565 = 135174,
        Format24bppRgb = 137224,
        Format32bppRgb = 139273,
        Format1bppIndexed = 196865,
        Format4bppIndexed = 197634,
        Format8bppIndexed = 198659,
        Alpha = 262144,
        Format16bppArgb1555 = 397319,
        PAlpha = 524288,
        Format32bppPArgb = 925707,
        Extended = 1048576,
        Format16bppGrayScale = 1052676,
        Format48bppRgb = 1060876,
        Format64bppPArgb = 1851406,
        Canonical = 2097152,
        Format32bppArgb = 2498570,
        Format64bppArgb = 3424269
    }

    public sealed class ImageFormat
    {
        private readonly Guid _guid;

        public ImageFormat(Guid guid)
        {
            _guid = guid;
        }

        public Guid Guid { get { return _guid; } }

        public override string ToString()
        {
            return _guid.ToString();
        }

        public override bool Equals(object obj)
        {
            ImageFormat other = obj as ImageFormat;
            return other != null && other._guid == _guid;
        }

        public override int GetHashCode()
        {
            return _guid.GetHashCode();
        }

        private static readonly ImageFormat s_memoryBmp = new ImageFormat(new Guid("b96b3caa-0728-11d3-9d7b-0000f81ef32e"));
        private static readonly ImageFormat s_bmp = new ImageFormat(new Guid("b96b3cab-0728-11d3-9d7b-0000f81ef32e"));
        private static readonly ImageFormat s_emf = new ImageFormat(new Guid("b96b3cac-0728-11d3-9d7b-0000f81ef32e"));
        private static readonly ImageFormat s_wmf = new ImageFormat(new Guid("b96b3cad-0728-11d3-9d7b-0000f81ef32e"));
        private static readonly ImageFormat s_jpeg = new ImageFormat(new Guid("b96b3cae-0728-11d3-9d7b-0000f81ef32e"));
        private static readonly ImageFormat s_png = new ImageFormat(new Guid("b96b3caf-0728-11d3-9d7b-0000f81ef32e"));
        private static readonly ImageFormat s_gif = new ImageFormat(new Guid("b96b3cb0-0728-11d3-9d7b-0000f81ef32e"));
        private static readonly ImageFormat s_tiff = new ImageFormat(new Guid("b96b3cb1-0728-11d3-9d7b-0000f81ef32e"));
        private static readonly ImageFormat s_exif = new ImageFormat(new Guid("b96b3cb2-0728-11d3-9d7b-0000f81ef32e"));
        private static readonly ImageFormat s_icon = new ImageFormat(new Guid("b96b3cb5-0728-11d3-9d7b-0000f81ef32e"));

        public static ImageFormat MemoryBmp { get { return s_memoryBmp; } }
        public static ImageFormat Bmp { get { return s_bmp; } }
        public static ImageFormat Emf { get { return s_emf; } }
        public static ImageFormat Wmf { get { return s_wmf; } }
        public static ImageFormat Jpeg { get { return s_jpeg; } }
        public static ImageFormat Png { get { return s_png; } }
        public static ImageFormat Gif { get { return s_gif; } }
        public static ImageFormat Tiff { get { return s_tiff; } }
        public static ImageFormat Exif { get { return s_exif; } }
        public static ImageFormat Icon { get { return s_icon; } }
    }

    public sealed class BitmapData
    {
        public IntPtr Scan0 { get; set; }
        public int Stride { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public PixelFormat PixelFormat { get; set; }
        public int Reserved { get; set; }
    }
}
