using System;
using System.Runtime.InteropServices;

namespace System.Drawing
{
    // GDI+ / GDI / USER32 flat P/Invoke for the System.Drawing shim.
    // Owned by sd-drawing. Nothing here is part of the public API surface used by app code.

    [StructLayout(LayoutKind.Sequential)]
    internal struct GdiplusStartupInput
    {
        public uint GdiplusVersion;
        public IntPtr DebugEventCallback;
        public int SuppressBackgroundThread;
        public int SuppressExternalCodecs;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeRect
    {
        public int left;
        public int top;
        public int right;
        public int bottom;
    }

    internal static class GdiPlusRuntime
    {
        private static int s_started;
        private static UIntPtr s_token;

        internal static void Ensure()
        {
            if (s_started != 0) return;
            lock (typeof(GdiPlusRuntime))
            {
                if (s_started != 0) return;
                GdiplusStartupInput input = new GdiplusStartupInput();
                input.GdiplusVersion = 1;
                UIntPtr token;
                int st = GdiPlusNative.GdiplusStartup(out token, ref input, IntPtr.Zero);
                if (st == 0)
                {
                    s_token = token;
                    s_started = 1;
                    try { AppDomain.CurrentDomain.ProcessExit += OnProcessExit; } catch { }
                }
            }
        }

        private static void OnProcessExit(object sender, EventArgs e)
        {
            if (s_started == 0) return;
            s_started = 0;
            try { GdiPlusNative.GdiplusShutdown(s_token); } catch { }
        }
    }

    internal static class GdiPlusNative
    {
        private const string G = "gdiplus.dll";
        private const string K = "gdi32.dll";
        private const string U = "user32.dll";
        private const string S = "shell32.dll";

        // ---- startup -------------------------------------------------------
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdiplusStartup(out UIntPtr token, ref GdiplusStartupInput input, IntPtr output);
        [DllImport(G, ExactSpelling = true)]
        internal static extern void GdiplusShutdown(UIntPtr token);

        // ---- graphics lifecycle -------------------------------------------
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipCreateFromHDC(IntPtr hdc, out IntPtr graphics);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipDeleteGraphics(IntPtr graphics);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipGetImageGraphicsContext(IntPtr image, out IntPtr graphics);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipGraphicsClear(IntPtr graphics, uint color);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipGetDC(IntPtr graphics, out IntPtr hdc);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipReleaseDC(IntPtr graphics, IntPtr hdc);

        // ---- graphics state ------------------------------------------------
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipSetSmoothingMode(IntPtr graphics, int mode);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipGetSmoothingMode(IntPtr graphics, out int mode);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipSetInterpolationMode(IntPtr graphics, int mode);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipGetInterpolationMode(IntPtr graphics, out int mode);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipSetPixelOffsetMode(IntPtr graphics, int mode);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipGetPixelOffsetMode(IntPtr graphics, out int mode);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipSetCompositingQuality(IntPtr graphics, int quality);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipGetCompositingQuality(IntPtr graphics, out int quality);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipSetCompositingMode(IntPtr graphics, int mode);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipGetCompositingMode(IntPtr graphics, out int mode);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipSetTextRenderingHint(IntPtr graphics, int hint);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipGetTextRenderingHint(IntPtr graphics, out int hint);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipSetPageUnit(IntPtr graphics, int unit);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipGetPageUnit(IntPtr graphics, out int unit);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipGetDpiX(IntPtr graphics, out float dpi);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipGetDpiY(IntPtr graphics, out float dpi);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipSaveGraphics(IntPtr graphics, out uint state);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipRestoreGraphics(IntPtr graphics, uint state);

        // ---- clipping / transform ------------------------------------------
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipSetClipRect(IntPtr graphics, float x, float y, float w, float h, int combineMode);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipSetClipRectI(IntPtr graphics, int x, int y, int w, int h, int combineMode);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipSetClipPath(IntPtr graphics, IntPtr path, int combineMode);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipSetClipRegion(IntPtr graphics, IntPtr region, int combineMode);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipGetClip(IntPtr graphics, IntPtr region);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipResetClip(IntPtr graphics);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipTranslateWorldTransform(IntPtr graphics, float dx, float dy, int order);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipScaleWorldTransform(IntPtr graphics, float sx, float sy, int order);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipRotateWorldTransform(IntPtr graphics, float angle, int order);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipResetWorldTransform(IntPtr graphics);

        // ---- fills ---------------------------------------------------------
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipFillRectangle(IntPtr graphics, IntPtr brush, float x, float y, float w, float h);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipFillRectangleI(IntPtr graphics, IntPtr brush, int x, int y, int w, int h);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipFillEllipse(IntPtr graphics, IntPtr brush, float x, float y, float w, float h);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipFillEllipseI(IntPtr graphics, IntPtr brush, int x, int y, int w, int h);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipFillPath(IntPtr graphics, IntPtr brush, IntPtr path);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipFillPolygon(IntPtr graphics, IntPtr brush, [In] PointF[] points, int count, int fillMode);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipFillPolygonI(IntPtr graphics, IntPtr brush, [In] Point[] points, int count, int fillMode);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipFillRegion(IntPtr graphics, IntPtr brush, IntPtr region);

        // ---- strokes -------------------------------------------------------
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipDrawLine(IntPtr graphics, IntPtr pen, float x1, float y1, float x2, float y2);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipDrawLineI(IntPtr graphics, IntPtr pen, int x1, int y1, int x2, int y2);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipDrawLines(IntPtr graphics, IntPtr pen, [In] PointF[] points, int count);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipDrawLinesI(IntPtr graphics, IntPtr pen, [In] Point[] points, int count);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipDrawArc(IntPtr graphics, IntPtr pen, float x, float y, float w, float h, float startAngle, float sweepAngle);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipDrawArcI(IntPtr graphics, IntPtr pen, int x, int y, int w, int h, float startAngle, float sweepAngle);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipDrawEllipse(IntPtr graphics, IntPtr pen, float x, float y, float w, float h);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipDrawEllipseI(IntPtr graphics, IntPtr pen, int x, int y, int w, int h);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipDrawRectangle(IntPtr graphics, IntPtr pen, float x, float y, float w, float h);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipDrawRectangleI(IntPtr graphics, IntPtr pen, int x, int y, int w, int h);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipDrawPath(IntPtr graphics, IntPtr pen, IntPtr path);

        // ---- images --------------------------------------------------------
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipDrawImage(IntPtr graphics, IntPtr image, float x, float y);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipDrawImageI(IntPtr graphics, IntPtr image, int x, int y);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipDrawImageRect(IntPtr graphics, IntPtr image, float x, float y, float w, float h);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipDrawImageRectI(IntPtr graphics, IntPtr image, int x, int y, int w, int h);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipDrawImageRectRect(IntPtr graphics, IntPtr image,
            float dstx, float dsty, float dstw, float dsth,
            float srcx, float srcy, float srcw, float srch,
            int srcUnit, IntPtr imageAttributes, IntPtr callback, IntPtr callbackData);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipDrawImageRectRectI(IntPtr graphics, IntPtr image,
            int dstx, int dsty, int dstw, int dsth,
            int srcx, int srcy, int srcw, int srch,
            int srcUnit, IntPtr imageAttributes, IntPtr callback, IntPtr callbackData);

        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipCreateImageAttributes(out IntPtr imageattr);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipDisposeImageAttributes(IntPtr imageattr);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipSetImageAttributesColorMatrix(IntPtr imageattr, int type,
            [MarshalAs(UnmanagedType.Bool)] bool enableFlag, IntPtr colorMatrix,
            IntPtr grayMatrix, int flags);

        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipCreateBitmapFromScan0(int width, int height, int stride, int format, IntPtr scan0, out IntPtr bitmap);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipDisposeImage(IntPtr image);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipGetImageWidth(IntPtr image, out uint width);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipGetImageHeight(IntPtr image, out uint height);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipGetImagePixelFormat(IntPtr image, out int format);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipGetImageHorizontalResolution(IntPtr image, out float dpi);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipGetImageVerticalResolution(IntPtr image, out float dpi);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipBitmapSetResolution(IntPtr bitmap, float dpiX, float dpiY);
        [DllImport(G, ExactSpelling = true, CharSet = CharSet.Unicode)]
        internal static extern int GdipCreateBitmapFromFile([MarshalAs(UnmanagedType.LPWStr)] string filename, out IntPtr bitmap);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipCreateBitmapFromStream(IntPtr stream, out IntPtr bitmap);
        [DllImport(G, ExactSpelling = true, CharSet = CharSet.Unicode)]
        internal static extern int GdipSaveImageToFile(IntPtr image, [MarshalAs(UnmanagedType.LPWStr)] string filename, ref Guid clsidEncoder, IntPtr encoderParams);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipSaveImageToStream(IntPtr image, IntPtr stream, ref Guid clsidEncoder, IntPtr encoderParams);

        // ---- brushes / pens / paths / regions ------------------------------
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipCreateSolidFill(uint color, out IntPtr brush);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipDeleteBrush(IntPtr brush);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipSetSolidFillColor(IntPtr brush, uint color);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipGetSolidFillColor(IntPtr brush, out uint color);

        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipCreatePen1(uint color, float width, int unit, out IntPtr pen);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipDeletePen(IntPtr pen);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipSetPenColor(IntPtr pen, uint color);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipGetPenColor(IntPtr pen, out uint color);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipSetPenWidth(IntPtr pen, float width);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipGetPenWidth(IntPtr pen, out float width);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipSetPenStartCap(IntPtr pen, int startCap);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipSetPenEndCap(IntPtr pen, int endCap);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipSetPenLineJoin(IntPtr pen, int lineJoin);
        // NOTE: GdipSetPenAlignment is not exported by the Windows gdiplus.dll flat API.
        // Pen.Alignment is a no-op in this shim (PenAlignment.Center is GDI+'s default anyway).
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipSetPenDashStyle(IntPtr pen, int dashStyle);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipSetPenMiterLimit(IntPtr pen, float miterLimit);

        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipCreatePath(int fillMode, out IntPtr path);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipDeletePath(IntPtr path);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipAddPathArc(IntPtr path, float x, float y, float width, float height, float startAngle, float sweepAngle);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipAddPathRectangle(IntPtr path, float x, float y, float width, float height);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipAddPathLine(IntPtr path, float x1, float y1, float x2, float y2);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipAddPathEllipse(IntPtr path, float x, float y, float width, float height);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipAddPathPolygon(IntPtr path, [In] PointF[] points, int count);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipClosePathFigure(IntPtr path);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipStartPathFigure(IntPtr path);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipResetPath(IntPtr path);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipSetPathFillMode(IntPtr path, int fillMode);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipGetPathFillMode(IntPtr path, out int fillMode);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipGetPointCount(IntPtr path, out int count);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipGetPathWorldBounds(IntPtr path, out RectangleF bounds, IntPtr matrix, IntPtr pen);

        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipCreateRegion(out IntPtr region);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipCreateRegionRect(ref RectangleF rect, out IntPtr region);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipCreateRegionPath(IntPtr path, out IntPtr region);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipDeleteRegion(IntPtr region);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipSetInfinite(IntPtr region);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipSetEmpty(IntPtr region);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipGetRegionHRgn(IntPtr region, IntPtr graphics, out IntPtr hrgn);

        // ---- fonts / text ---------------------------------------------------
        [DllImport(G, ExactSpelling = true, CharSet = CharSet.Unicode)]
        internal static extern int GdipCreateFontFamilyFromName([MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr fontCollection, out IntPtr family);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipDeleteFontFamily(IntPtr family);
        [DllImport(G, ExactSpelling = true, CharSet = CharSet.Unicode)]
        internal static extern int GdipGetFamilyName(IntPtr family, System.Text.StringBuilder name, int language);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipIsStyleAvailable(IntPtr family, int style, out int isStyleAvailable);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipNewInstalledFontCollection(out IntPtr fonts);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipGetFontCollectionFamilyCount(IntPtr fonts, out int count);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipGetFontCollectionFamilyList(IntPtr fonts, int numSought, [Out] IntPtr[] gpfamilies, out int numFound);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipCreateFont(IntPtr family, float emSize, int style, int unit, out IntPtr font);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipDeleteFont(IntPtr font);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipGetFontHeightGivenDPI(IntPtr font, float dpi, out float height);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipCreateStringFormat(int formatAttributes, int language, out IntPtr format);
        [DllImport(G, ExactSpelling = true)]
        internal static extern int GdipDeleteStringFormat(IntPtr format);
        [DllImport(G, ExactSpelling = true, CharSet = CharSet.Unicode)]
        internal static extern int GdipDrawString(IntPtr graphics, [MarshalAs(UnmanagedType.LPWStr)] string text, int length, IntPtr font, ref RectangleF layoutRect, IntPtr stringFormat, IntPtr brush);
        [DllImport(G, ExactSpelling = true, CharSet = CharSet.Unicode)]
        internal static extern int GdipMeasureString(IntPtr graphics, [MarshalAs(UnmanagedType.LPWStr)] string text, int length, IntPtr font, ref RectangleF layoutRect, IntPtr stringFormat, out RectangleF boundingBox, out int codepointsFitted, out int linesFilled);

        // ---- GDI (gdi32) ----------------------------------------------------
        [DllImport(K, ExactSpelling = true, CharSet = CharSet.Unicode)]
        internal static extern IntPtr CreateFontW(int cHeight, int cWidth, int cEscapement, int cOrientation, int cWeight,
            uint bItalic, uint bUnderline, uint bStrikeOut, uint iCharSet, uint iOutPrecision,
            uint iClipPrecision, uint iQuality, uint iPitchAndFamily, string pszFaceName);
        [DllImport(K, ExactSpelling = true)]
        internal static extern IntPtr SelectObject(IntPtr hdc, IntPtr hObject);
        [DllImport(K, ExactSpelling = true)]
        internal static extern int DeleteObject(IntPtr hObject);
        [DllImport(K, ExactSpelling = true)]
        internal static extern uint SetTextColor(IntPtr hdc, uint color);
        [DllImport(K, ExactSpelling = true)]
        internal static extern int SetBkMode(IntPtr hdc, int mode);
        [DllImport(K, ExactSpelling = true)]
        internal static extern int GetTextMetricsW(IntPtr hdc, IntPtr lptm);
        [DllImport(K, ExactSpelling = true)]
        internal static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport(K, ExactSpelling = true)]
        internal static extern int DeleteDC(IntPtr hdc);
        [DllImport(K, ExactSpelling = true)]
        internal static extern int GetDeviceCaps(IntPtr hdc, int index);
        [DllImport(K, ExactSpelling = true)]
        internal static extern int GetObjectW(IntPtr hObject, int c, out BITMAP lpObject);

        // ---- USER32 ---------------------------------------------------------
        [DllImport(U, ExactSpelling = true, CharSet = CharSet.Unicode)]
        internal static extern int DrawTextExW(IntPtr hdc, [MarshalAs(UnmanagedType.LPWStr)] string lpchText, int cchText, ref NativeRect lprc, uint dwDTFormat, IntPtr lpDTParams);
        [DllImport(U, ExactSpelling = true)]
        internal static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport(U, ExactSpelling = true)]
        internal static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport(K, ExactSpelling = true)]
        internal static extern int GetViewportOrgEx(IntPtr hdc, out NativePoint lpPoint);
        [DllImport(K, ExactSpelling = true)]
        internal static extern int GetWindowOrgEx(IntPtr hdc, out NativePoint lpPoint);
        [DllImport(S, ExactSpelling = true, CharSet = CharSet.Unicode)]
        internal static extern uint ExtractIconExW(string lpszFile, int nIconIndex, out IntPtr phiconLarge, out IntPtr phiconSmall, uint nIcons);
        [DllImport(U, ExactSpelling = true)]
        internal static extern int DestroyIcon(IntPtr hIcon);
        [DllImport(U, ExactSpelling = true)]
        internal static extern int DrawIconEx(IntPtr hdc, int xLeft, int yTop, IntPtr hIcon, int cxWidth, int cyWidth, uint istepIfAniCur, IntPtr hbrFlickerFreeDraw, uint diFlags);
        [DllImport(U, ExactSpelling = true)]
        internal static extern int GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);
        [DllImport(U, ExactSpelling = true, CharSet = CharSet.Unicode)]
        internal static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);
        [DllImport(U, ExactSpelling = true)]
        internal static extern int GetSystemMetrics(int nIndex);

        [StructLayout(LayoutKind.Sequential)]
        internal struct ICONINFO
        {
            public int fIcon;
            public int xHotspot;
            public int yHotspot;
            public IntPtr hbmMask;
            public IntPtr hbmColor;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct BITMAP
        {
            public int bmType;
            public int bmWidth;
            public int bmHeight;
            public int bmWidthBytes;
            public ushort bmPlanes;
            public ushort bmBitsPixel;
            public IntPtr bmBits;
        }

        // ---- COM stream helpers (ole32 / shlwapi) ---------------------------
        [DllImport("ole32.dll", ExactSpelling = true)]
        internal static extern int CreateStreamOnHGlobal(IntPtr hGlobal, bool fDeleteOnRelease, out IntPtr ppstm);
        [DllImport("ole32.dll", ExactSpelling = true)]
        internal static extern int GetHGlobalFromStream(IntPtr pstm, out IntPtr phglobal);
        [DllImport("kernel32.dll", ExactSpelling = true)]
        internal static extern IntPtr GlobalLock(IntPtr hMem);
        [DllImport("kernel32.dll", ExactSpelling = true)]
        internal static extern int GlobalUnlock(IntPtr hMem);
        [DllImport("kernel32.dll", ExactSpelling = true)]
        internal static extern UIntPtr GlobalSize(IntPtr hMem);
        [DllImport("shlwapi.dll", ExactSpelling = true)]
        internal static extern IntPtr SHCreateMemStream(IntPtr pInit, uint cbInit);

        internal static unsafe void ComRelease(IntPtr p)
        {
            if (p == IntPtr.Zero) return;
            IntPtr* vtbl = *(IntPtr**)p;
            delegate* unmanaged[Stdcall]<IntPtr, uint> release = (delegate* unmanaged[Stdcall]<IntPtr, uint>)vtbl[2];
            release(p);
        }
    }
}
