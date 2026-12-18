// Shim/Wic.cs — minimal drop-in for the WPF imaging types the app used.
//
// The NativeAOT build has no WPF (UseWPF existed only for WIC's BitmapDecoder).
// ThumbCache.cs and PickerCanvas.cs call a very small slice of
// System.Windows.Media.Imaging: BitmapDecoder/BitmapFrame (header-only size
// probe + the WebP fallback decode), BitmapImage with DecodePixelWidth (the
// decode-time downscaler for >50 MP sources), BitmapSource, FormatConvertedBitmap
// and PixelFormats.Bgra32.  This file provides just those names and talks to
// Windows Imaging Component straight through its COM vtables.
//
// The vtable slots are the ones verified by tmp\proto-native\Wic.cs:
//   IWICImagingFactory   3  CreateDecoderFromFilename   10  CreateFormatConverter   11  CreateBitmapScaler
//   IWICBitmapDecoder   12  GetFrameCount               13  GetFrame
//   IWICBitmapSource     3  GetSize  4  GetPixelFormat  7  CopyPixels
//   IWICFormatConverter  8  Initialize
//   IWICBitmapScaler     8  Initialize
//   IUnknown             2  Release
//
// Every BitmapSource produced here hands out BGRA32 (straight alpha) pixels:
// the decoder emits a IWICFormatConverter(32bppBGRA) source, and callers copy
// into a System.Drawing 32bppArgb bitmap whose in-memory layout is B,G,R,A.
//
// COM ownership: each wrapper owns exactly one interface pointer and releases
// it in Dispose or in its finalizer (callers such as TryGetSourceSize never
// dispose the decoder).  No factory is cached globally; one is created and
// released around each operation so nothing leaks between calls.

using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace System.Windows
{
    // Same shape as WPF's Int32Rect (WindowsBase): the four integers the app
    // passes to BitmapSource.CopyPixels.
    public struct Int32Rect
    {
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }

        public Int32Rect(int x, int y, int width, int height)
        {
            this.X = x;
            this.Y = y;
            this.Width = width;
            this.Height = height;
        }

        public static Int32Rect Empty { get { return new Int32Rect(0, 0, 0, 0); } }
    }
}

namespace System.Windows.Media
{
    // WPF's PixelFormat wraps a pixel-format GUID.  Only equality is used by
    // the app (frame.Format == PixelFormats.Bgra32).
    public struct PixelFormat : IEquatable<PixelFormat>
    {
        private readonly Guid _guid;

        internal PixelFormat(Guid guid) { this._guid = guid; }

        public Guid Guid { get { return this._guid; } }

        public bool Equals(PixelFormat other) { return this._guid == other._guid; }
        public override bool Equals(object obj) { return obj is PixelFormat && this.Equals((PixelFormat)obj); }
        public override int GetHashCode() { return this._guid.GetHashCode(); }
        public static bool operator ==(PixelFormat left, PixelFormat right) { return left._guid == right._guid; }
        public static bool operator !=(PixelFormat left, PixelFormat right) { return left._guid != right._guid; }
        public override string ToString() { return this._guid.ToString(); }
    }

    public static class PixelFormats
    {
        public static PixelFormat Bgra32
        {
            get { return new PixelFormat(System.Windows.Media.Imaging.WicNative.GuidPixelFormat32bppBgra); }
        }
    }
}

namespace System.Windows.Media.Imaging
{
    [Flags]
    public enum BitmapCreateOptions
    {
        None = 0,
        PreservePixelFormat = 1,
        IgnoreColorProfile = 2,
        DelayCreation = 4,
        IgnoreImageCache = 8
    }

    public enum BitmapCacheOption
    {
        Default = 0,
        OnLoad = 1,
        OnDemand = 2,
        None = 3
    }

    // The common base of the few bitmap source types below.  Unlike WPF this
    // is not a Freezable; it only carries the members the app touches.
    public abstract class BitmapSource : IDisposable
    {
        public abstract int PixelWidth { get; }
        public abstract int PixelHeight { get; }
        public abstract PixelFormat Format { get; }

        public abstract void CopyPixels(Int32Rect sourceRect, IntPtr buffer, int bufferSize, int stride);

        public virtual void Dispose() { }
    }

    // One frame of a BitmapDecoder.  Backed by a WIC format converter that
    // normalises the frame's native pixel format to 32bppBGRA.
    public sealed class BitmapFrame : BitmapSource
    {
        private IntPtr _source; // IWICBitmapSource (BGRA32 format converter)
        private readonly int _width;
        private readonly int _height;

        internal BitmapFrame(IntPtr bgraSource, int width, int height)
        {
            _source = bgraSource;
            _width = width;
            _height = height;
        }

        public override int PixelWidth { get { return _width; } }
        public override int PixelHeight { get { return _height; } }
        public override PixelFormat Format { get { return PixelFormats.Bgra32; } }

        public override void CopyPixels(Int32Rect sourceRect, IntPtr buffer, int bufferSize, int stride)
        {
            IntPtr source = _source;
            if (source == IntPtr.Zero) throw new ObjectDisposedException("BitmapFrame");
            WicNative.CopyPixelsFromSource(source, _width, _height, sourceRect, buffer, bufferSize, stride);
        }

        public override void Dispose()
        {
            IntPtr p = _source;
            _source = IntPtr.Zero;
            WicNative.Release(p);
            GC.SuppressFinalize(this);
        }

        ~BitmapFrame()
        {
            try { WicNative.Release(_source); _source = IntPtr.Zero; } catch { }
        }
    }

    // A WIC-decoded bitmap.  Modelled on the only WPF use in the app:
    //   BitmapImage bi = new BitmapImage();
    //   bi.BeginInit(); bi.UriSource = ...; bi.DecodePixelWidth = ...;
    //   bi.CreateOptions = ...; bi.CacheOption = ...; bi.EndInit();
    // With DecodePixelWidth set, WIC's bitmap scaler downsamples during decode
    // (that is the whole point of this type in ThumbCache.DecodeWicScaled).
    // The decoded pixels are kept in a managed BGRA32 byte[]; no COM pointer
    // survives EndInit.
    public sealed class BitmapImage : BitmapSource
    {
        private Uri _uriSource;
        private int _decodePixelWidth;
        private int _decodePixelHeight;
        private BitmapCreateOptions _createOptions;
        private BitmapCacheOption _cacheOption;

        private byte[] _pixels;
        private int _width;
        private int _height;
        private int _stride;

        public Uri UriSource { get { return _uriSource; } set { _uriSource = value; } }
        public int DecodePixelWidth { get { return _decodePixelWidth; } set { _decodePixelWidth = value; } }
        public int DecodePixelHeight { get { return _decodePixelHeight; } set { _decodePixelHeight = value; } }
        public BitmapCreateOptions CreateOptions { get { return _createOptions; } set { _createOptions = value; } }
        public BitmapCacheOption CacheOption { get { return _cacheOption; } set { _cacheOption = value; } }

        public void BeginInit() { }

        public void EndInit() { Decode(); }

        private static int ScaleLength(int sourceLength, int otherSourceLength, int requested)
        {
            double v = (double)sourceLength * requested / otherSourceLength;
            if (v < 1.0) return 1;
            if (v > int.MaxValue) return int.MaxValue;
            return (int)Math.Round(v, MidpointRounding.AwayFromZero);
        }

        private unsafe void Decode()
        {
            if (_uriSource == null) throw new InvalidOperationException("BitmapImage.UriSource is not set.");
            string path = _uriSource.IsFile ? _uriSource.LocalPath : _uriSource.OriginalString;

            IntPtr factory = WicNative.CreateFactory();
            IntPtr decoder = IntPtr.Zero;
            IntPtr frame = IntPtr.Zero;
            IntPtr converter = IntPtr.Zero;
            IntPtr scaler = IntPtr.Zero;
            try
            {
                decoder = WicNative.CreateDecoderFromFilename(factory, path);
                frame = WicNative.GetFrame(decoder, 0);
                int sw, sh;
                WicNative.GetSize(frame, out sw, out sh);

                int tw = _decodePixelWidth;
                int th = _decodePixelHeight;
                if (tw <= 0 && th <= 0) { tw = sw; th = sh; }
                else if (tw > 0 && th <= 0) { th = ScaleLength(sh, sw, tw); }
                else if (th > 0 && tw <= 0) { tw = ScaleLength(sw, sh, th); }
                if (tw < 1 || th < 1) throw new InvalidOperationException("BitmapImage decode size is empty.");

                converter = WicNative.CreateBgra32Source(factory, frame);
                IntPtr source = converter;
                if (tw != sw || th != sh)
                {
                    scaler = WicNative.CreateBitmapScaler(factory);
                    WicNative.InitializeBitmapScaler(scaler, converter, tw, th);
                    source = scaler;
                }

                int stride = checked(tw * 4);
                byte[] pixels = new byte[checked(stride * th)];
                fixed (byte* p = pixels)
                {
                    WicNative.CopyPixelsFromSource(source, tw, th,
                        new Int32Rect(0, 0, tw, th), (IntPtr)p, pixels.Length, stride);
                }

                _pixels = pixels;
                _width = tw;
                _height = th;
                _stride = stride;
            }
            finally
            {
                WicNative.Release(scaler);
                WicNative.Release(converter);
                WicNative.Release(frame);
                WicNative.Release(decoder);
                WicNative.Release(factory);
            }
        }

        public override int PixelWidth { get { return _width; } }
        public override int PixelHeight { get { return _height; } }
        public override PixelFormat Format { get { return PixelFormats.Bgra32; } }

        public override void CopyPixels(Int32Rect sourceRect, IntPtr buffer, int bufferSize, int stride)
        {
            byte[] pixels = _pixels;
            if (pixels == null) throw new InvalidOperationException("BitmapImage has not been initialized.");

            int x = sourceRect.X, y = sourceRect.Y, w = sourceRect.Width, h = sourceRect.Height;
            if (w < 0 || h < 0 || x < 0 || y < 0 || x + w > _width || y + h > _height)
                throw new ArgumentOutOfRangeException("sourceRect");
            if (w == 0 || h == 0) return;
            if (buffer == IntPtr.Zero) throw new ArgumentNullException("buffer");

            int rowBytes = w * 4;
            if (stride < rowBytes) throw new ArgumentException("stride is smaller than the row size.", "stride");
            if (bufferSize < stride * (h - 1) + rowBytes) throw new ArgumentException("buffer is too small.", "bufferSize");

            if (x == 0 && y == 0 && w == _width && h == _height && stride == _stride)
            {
                Marshal.Copy(pixels, 0, buffer, _stride * _height);
                return;
            }

            for (int row = 0; row < h; row++)
            {
                Marshal.Copy(pixels, (y + row) * _stride + x * 4,
                    new IntPtr(buffer.ToInt64() + (long)row * stride), rowBytes);
            }
        }

        public override void Dispose()
        {
            _pixels = null;
            _width = 0;
            _height = 0;
            _stride = 0;
        }
    }

    // WPF's FormatConvertedBitmap.  Our sources are already BGRA32, so this
    // is a thin pass-through that reports the requested destination format.
    public sealed class FormatConvertedBitmap : BitmapSource
    {
        private readonly BitmapSource _source;
        private readonly PixelFormat _format;

        public FormatConvertedBitmap(BitmapSource source, PixelFormat destinationFormat,
            object destinationPalette, double alphaThreshold)
        {
            if (source == null) throw new ArgumentNullException("source");
            _source = source;
            _format = destinationFormat;
        }

        public override int PixelWidth { get { return _source.PixelWidth; } }
        public override int PixelHeight { get { return _source.PixelHeight; } }
        public override PixelFormat Format { get { return _format; } }

        public override void CopyPixels(Int32Rect sourceRect, IntPtr buffer, int bufferSize, int stride)
        {
            _source.CopyPixels(sourceRect, buffer, bufferSize, stride);
        }
    }

    // The WIC decoder wrapper: BitmapDecoder.Create(...) opens the file and
    // reads the frame count from the header (no pixels touched).  Frames[i]
    // returns a BitmapFrame whose CopyPixels yields BGRA32 pixels.
    public sealed class BitmapDecoder : IDisposable
    {
        private IntPtr _factory;
        private IntPtr _decoder;
        private readonly BitmapFrameCollection _frames;

        private BitmapDecoder(IntPtr factory, IntPtr decoder)
        {
            _factory = factory;
            _decoder = decoder;
            _frames = new BitmapFrameCollection(this);
        }

        public static BitmapDecoder Create(Uri bitmapUri, BitmapCreateOptions createOptions, BitmapCacheOption cacheOption)
        {
            if (bitmapUri == null) throw new ArgumentNullException("bitmapUri");
            string path = bitmapUri.IsFile ? bitmapUri.LocalPath : bitmapUri.OriginalString;
            IntPtr factory = WicNative.CreateFactory();
            IntPtr decoder = IntPtr.Zero;
            try
            {
                decoder = WicNative.CreateDecoderFromFilename(factory, path);
            }
            catch
            {
                WicNative.Release(factory);
                throw;
            }
            return new BitmapDecoder(factory, decoder);
        }

        public BitmapFrameCollection Frames { get { return _frames; } }

        internal int FrameCount
        {
            get
            {
                IntPtr decoder = _decoder;
                if (decoder == IntPtr.Zero) throw new ObjectDisposedException("BitmapDecoder");
                return (int)WicNative.GetFrameCount(decoder);
            }
        }

        internal BitmapFrame GetFrame(int index)
        {
            IntPtr decoder = _decoder;
            if (decoder == IntPtr.Zero) throw new ObjectDisposedException("BitmapDecoder");
            if (index < 0 || (uint)index >= WicNative.GetFrameCount(decoder))
                throw new ArgumentOutOfRangeException("index");

            IntPtr frame = WicNative.GetFrame(decoder, (uint)index);
            try
            {
                int w, h;
                WicNative.GetSize(frame, out w, out h);
                IntPtr bgra = WicNative.CreateBgra32Source(_factory, frame);
                return new BitmapFrame(bgra, w, h);
            }
            finally
            {
                WicNative.Release(frame);
            }
        }

        private void ReleaseAll()
        {
            IntPtr decoder = _decoder;
            _decoder = IntPtr.Zero;
            WicNative.Release(decoder);
            IntPtr factory = _factory;
            _factory = IntPtr.Zero;
            WicNative.Release(factory);
        }

        public void Dispose()
        {
            try { ReleaseAll(); } catch { }
            GC.SuppressFinalize(this);
        }

        ~BitmapDecoder()
        {
            try { ReleaseAll(); } catch { }
        }
    }

    public sealed class BitmapFrameCollection
    {
        private readonly BitmapDecoder _owner;

        internal BitmapFrameCollection(BitmapDecoder owner) { _owner = owner; }

        public int Count { get { return _owner.FrameCount; } }

        public BitmapFrame this[int index] { get { return _owner.GetFrame(index); } }
    }

    // Direct WIC COM plumbing.  All pointers are raw IUnknown-derived COM
    // interfaces; calling a method is a vtable load + an unmanaged calli.
    internal static unsafe class WicNative
    {
        internal static readonly Guid GuidPixelFormat32bppBgra =
            new Guid(0x6fddc324, 0x4e03, 0x4bfe, 0xb1, 0x85, 0x3d, 0x77, 0x76, 0x8d, 0xc9, 0x0f);

        private static readonly Guid ClsidWicImagingFactory =
            new Guid(0xcacaf262, 0x9370, 0x4615, 0xa1, 0x3b, 0x9f, 0x55, 0x39, 0xda, 0x4c, 0x0a);

        private static readonly Guid IidWicImagingFactory =
            new Guid(0xec5ec8a9, 0xc395, 0x4314, 0x9c, 0x77, 0x54, 0xd7, 0xa9, 0x35, 0xff, 0x70);

        [StructLayout(LayoutKind.Sequential)]
        internal struct WicRect
        {
            public int X;
            public int Y;
            public int Width;
            public int Height;
        }

        [DllImport("ole32.dll")]
        private static extern int CoCreateInstance(ref Guid rclsid, IntPtr pUnkOuter,
            uint dwClsContext, ref Guid riid, out IntPtr ppv);

        [DllImport("ole32.dll")]
        private static extern int CoInitializeEx(IntPtr pvReserved, uint dwCoInit);

        [ThreadStatic]
        private static bool _comInitialized;

        // WIC objects are free-threaded.  A thread-pool thread may not have
        // initialized COM yet, so do it (idempotent; S_FALSE is success).
        // RPC_E_CHANGED_MODE just means the thread is already in an apartment.
        internal static void EnsureCom()
        {
            if (_comInitialized) return;
            _comInitialized = true;
            try { CoInitializeEx(IntPtr.Zero, 0u); } catch { } // COINIT_MULTITHREADED
        }

        private static IntPtr Slot(IntPtr comObject, int index)
        {
            return (*(IntPtr**)comObject)[index];
        }

        private static void Check(int hr)
        {
            if (hr < 0) Marshal.ThrowExceptionForHR(hr);
        }

        internal static void Release(IntPtr comObject)
        {
            if (comObject == IntPtr.Zero) return;
            try
            {
                var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint>)Slot(comObject, 2);
                fn(comObject);
            }
            catch { }
        }

        internal static IntPtr CreateFactory()
        {
            EnsureCom();
            Guid clsid = ClsidWicImagingFactory;
            Guid iid = IidWicImagingFactory;
            IntPtr factory;
            int hr = CoCreateInstance(ref clsid, IntPtr.Zero, 1u, ref iid, out factory); // CLSCTX_INPROC_SERVER
            Check(hr);
            if (factory == IntPtr.Zero) throw new InvalidOperationException("WIC imaging factory is unavailable.");
            return factory;
        }

        internal static IntPtr CreateDecoderFromFilename(IntPtr factory, string path)
        {
            IntPtr decoder = IntPtr.Zero;
            fixed (char* p = path)
            {
                var fn = (delegate* unmanaged[Stdcall]<IntPtr, char*, Guid*, uint, uint, IntPtr*, int>)Slot(factory, 3);
                int hr = fn(factory, p, null, 0x80000000u /* GENERIC_READ */, 0u /* WICDecodeMetadataCacheOnDemand */, &decoder);
                Check(hr);
            }
            if (decoder == IntPtr.Zero) throw new InvalidOperationException("WIC returned no decoder.");
            return decoder;
        }

        internal static uint GetFrameCount(IntPtr decoder)
        {
            uint count = 0;
            var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint*, int>)Slot(decoder, 12);
            Check(fn(decoder, &count));
            return count;
        }

        internal static IntPtr GetFrame(IntPtr decoder, uint index)
        {
            IntPtr frame = IntPtr.Zero;
            var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Slot(decoder, 13);
            Check(fn(decoder, index, &frame));
            if (frame == IntPtr.Zero) throw new InvalidOperationException("WIC returned no frame.");
            return frame;
        }

        internal static void GetSize(IntPtr source, out int width, out int height)
        {
            uint w = 0, h = 0;
            var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint*, uint*, int>)Slot(source, 3);
            Check(fn(source, &w, &h));
            width = (int)w;
            height = (int)h;
        }

        // Create an IWICFormatConverter that presents `source` as 32bppBGRA.
        internal static IntPtr CreateBgra32Source(IntPtr factory, IntPtr source)
        {
            IntPtr converter = IntPtr.Zero;
            var create = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(factory, 10);
            Check(create(factory, &converter));
            try
            {
                Guid format = GuidPixelFormat32bppBgra;
                var init = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, Guid*, int, IntPtr, double, int, int>)Slot(converter, 8);
                Check(init(converter, source, &format, 0 /* WICBitmapDitherTypeNone */, IntPtr.Zero, 0.0, 0));
                return converter;
            }
            catch
            {
                Release(converter);
                throw;
            }
        }

        internal static IntPtr CreateBitmapScaler(IntPtr factory)
        {
            IntPtr scaler = IntPtr.Zero;
            var fn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(factory, 11);
            Check(fn(factory, &scaler));
            if (scaler == IntPtr.Zero) throw new InvalidOperationException("WIC returned no bitmap scaler.");
            return scaler;
        }

        internal static void InitializeBitmapScaler(IntPtr scaler, IntPtr source, int width, int height)
        {
            var fn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, int, int>)Slot(scaler, 8);
            // 4 = WICBitmapInterpolationModeHighQualityCubic
            Check(fn(scaler, source, (uint)width, (uint)height, 4));
        }

        internal static void CopyPixelsFromSource(IntPtr source, int width, int height,
            Int32Rect sourceRect, IntPtr buffer, int bufferSize, int stride)
        {
            int x = sourceRect.X, y = sourceRect.Y, w = sourceRect.Width, h = sourceRect.Height;
            if (w < 0 || h < 0 || x < 0 || y < 0 || x + w > width || y + h > height)
                throw new ArgumentOutOfRangeException("sourceRect");
            if (w == 0 || h == 0) return;
            if (buffer == IntPtr.Zero) throw new ArgumentNullException("buffer");

            WicRect rect;
            rect.X = x;
            rect.Y = y;
            rect.Width = w;
            rect.Height = h;
            var fn = (delegate* unmanaged[Stdcall]<IntPtr, WicRect*, uint, uint, byte*, int>)Slot(source, 7);
            int hr = fn(source, &rect, (uint)stride, (uint)bufferSize, (byte*)buffer);
            Check(hr);
        }

        // Decodes and downscales straight into a GDI+ bitmap. BitmapImage used
        // to copy the whole frame into a managed BGRA32 byte[] first (a large
        // object heap allocation of ~0.6-2 MB per thumbnail) and then copy that
        // byte[] again into a second GDI+ bitmap. Writing WIC's CopyPixels
        // directly into the locked bitmap avoids both transient buffers and
        // the LOH churn that came with every wallpaper switch.
        //
        // The output keeps the source aspect ratio and covers at least
        // (maxW, maxH), so ThumbCache.CoverCrop can crop any aspect ratio from
        // this reduced buffer.
        internal static Bitmap DecodeScaledBitmap(string path, int maxW, int maxH)
        {
            if (maxW < 8 || maxH < 8) throw new ArgumentException("decode size");
            IntPtr factory = CreateFactory();
            IntPtr decoder = IntPtr.Zero, frame = IntPtr.Zero, converter = IntPtr.Zero, scaler = IntPtr.Zero;
            try
            {
                decoder = CreateDecoderFromFilename(factory, path);
                frame = GetFrame(decoder, 0);
                int sw, sh;
                GetSize(frame, out sw, out sh);
                if (sw < 8 || sh < 8) throw new InvalidOperationException("source too small");

                double scale = Math.Max((double)maxW / sw, (double)maxH / sh);
                int tw = Math.Max(8, (int)Math.Round(sw * scale));
                int th = Math.Max(8, (int)Math.Round(sh * scale));

                converter = CreateBgra32Source(factory, frame);
                IntPtr source = converter;
                if (tw != sw || th != sh)
                {
                    scaler = CreateBitmapScaler(factory);
                    InitializeBitmapScaler(scaler, converter, tw, th);
                    source = scaler;
                }

                Bitmap bmp = new Bitmap(tw, th, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                try
                {
                    BitmapData data = bmp.LockBits(new Rectangle(0, 0, tw, th),
                        ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                    try
                    {
                        CopyPixelsFromSource(source, tw, th, new Int32Rect(0, 0, tw, th),
                            data.Scan0, Math.Abs(data.Stride) * th, data.Stride);
                    }
                    finally { bmp.UnlockBits(data); }
                    return bmp;
                }
                catch
                {
                    bmp.Dispose();
                    throw;
                }
            }
            finally
            {
                Release(scaler);
                Release(converter);
                Release(frame);
                Release(decoder);
                Release(factory);
            }
        }
    }
}
