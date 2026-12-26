using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
// WIC (Windows Imaging Component) managed wrappers, referenced only for the
// WebP fallback decoder. Aliased so System.Windows.Media.Color cannot clash
// with System.Drawing.Color elsewhere in this file.
using WicBitmapDecoder = System.Windows.Media.Imaging.BitmapDecoder;
using WicBitmapSource = System.Windows.Media.Imaging.BitmapSource;
using WicFormatConvertedBitmap = System.Windows.Media.Imaging.FormatConvertedBitmap;
using WicInt32Rect = System.Windows.Int32Rect;
using WicPixelFormats = System.Windows.Media.PixelFormats;

namespace WallpaperChanger
{
    // Virtualized thumbnail grid for the manual wallpaper picker.
    //
    // Design (industry standard: ListView virtual mode / Explorer large-icon
    // view / Lightroom grid). It NEVER renders the whole library and NEVER
    // bakes one giant bitmap, because both of those froze the UI:
    //
    //   1. First attempt: ~200 WallpaperTile Controls inside a FlowLayoutPanel
    //      -- every scroll relocated+painted all children (single-digit FPS,
    //      tearing on fast drags).
    //   2. Second attempt: one PickerCanvas that pre-baked every tile into a
    //      single large Bitmap on Configure(). Any window-size change changed
    //      the column layout, forcing a full synchronous re-bake on the UI
    //      thread (~37 MB alloc + 200 Graphics passes), so opening the dialog
    //      froze ~6 s and maximize dead-locked the form.
    //
    // What this control does instead:
    //   - Data (paths + picked indices) and drawing are fully decoupled.
    //   - AutoScroll only moves the scrollbar offset; there are no children.
    //   - OnPaint draws ONLY the tiles inside the visible viewport (a screen
    //     holds ~35 tiles, whatever the library size is). Each tile is a 1:1
    //     blit from the thumbnail cache when ready, or a placeholder when the
    //     decode is still running.
    //   - Thumbnails decode in the background (at most 4 at a time) keyed by
    //     the file path, so scrolling, filtering and re-layout reuse them.
    //     Queue bookkeeping stays on the UI thread; workers only hand the
    //     finished bitmap back through Invoke.
    //   - Scrolling / resizing only Invalidate() and repaint the viewport.
    //     Layout recomputation on resize is debounced so dragging the window
    //     never triggers work in a tight loop.
    internal class PickerCanvas : ScrollableControl, IMotionHost
    {
        // Baseline tile count, used only for the dialog's minimum width (see
        // ManualPickerForm.OnLoad). The grid itself no longer uses a fixed
        // count: Relayout derives the real column count from the window width,
        // so a wide or maximised window fills edge to edge instead of leaving
        // an empty band on the right. 258px is the tile size the design reads
        // at.
        public const int DesignCols = 5;
        private const int DesignCellW = 258;
        private const int DesignCellImgH = 145;
        private const int DesignSpacing = 8;
        private const int MaxConcurrentDecodes = 4;

        private readonly List<string> paths = new List<string>();
        private readonly HashSet<int> picked = new HashSet<int>();
        private readonly Dictionary<string, UiaTileElement> uiaTiles =
            new Dictionary<string, UiaTileElement>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Bitmap> thumbCache =
            new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
        private readonly Queue<string> decodeQueue = new Queue<string>();
        private readonly HashSet<string> decoding = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // The whole decode pipeline (decodeQueue / decoding / the pump) runs on
        // the UI thread only; workers just hand finished thumbnails back. The
        // flag keeps a burst of completions from queueing overlapping pumps.
        private bool pumpQueued;
        private readonly System.Windows.Forms.Timer relayoutTimer;
        private Font labelFont;
        private Font placeholderFont;

        // Motion state. Pick/fade channels are keyed by path so a filter or
        // sort never carries a half-animated tile onto a different picture.
        private int hotIndex = -1;
        private readonly MotionValue hotT = new MotionValue(0f);
        private readonly Dictionary<string, MotionValue> pickAnims =
            new Dictionary<string, MotionValue>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, MotionValue> fadeAnims =
            new Dictionary<string, MotionValue>(StringComparer.OrdinalIgnoreCase);
        // Smooth wheel scrolling over the native scrollbar's scroll offset.
        private bool wheelScrolling;
        private bool wheelProgrammatic;
        private double wheelPos;
        private double wheelTarget;
        private double lastWheelStep;

        private float scaleFactor = 1f;
        private int spacing = DesignSpacing;
        private int cellW = DesignCellW;
        private int cellImgH = DesignCellImgH;
        private int cellLabelH = 22;
        private int cols = DesignCols;
        private int rows;

        public event Action<int, bool> TileToggled;

        public int ItemCount { get { return paths.Count; } }
        public string ItemAt(int idx) { return paths[idx]; }
        public bool IsPicked(int idx) { return picked.Contains(idx); }

        public float ScaleFactor
        {
            get { return scaleFactor; }
            set
            {
                if (value < 0.5f) value = 1f;
                scaleFactor = value;
                cellW = (int)(DesignCellW * value);
                cellImgH = (int)(DesignCellImgH * value);
                spacing = Math.Max(4, (int)(DesignSpacing * value));
                cellLabelH = Math.Max(20,
                    TextRenderer.MeasureText("Ag", labelFont).Height + 6);
            }
        }

        public int CellWidth { get { return cellW; } }
        public int Spacing { get { return spacing; } }

        public PickerCanvas()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.Opaque, true);
            AutoScroll = true;
            BackColor = Theme.FormBack;
            TabStop = false;
            labelFont = new Font("Microsoft YaHei UI", 9F);
            placeholderFont = new Font(labelFont, FontStyle.Regular);
            relayoutTimer = new System.Windows.Forms.Timer();
            relayoutTimer.Interval = 200;
            relayoutTimer.Tick += delegate { relayoutTimer.Stop(); Relayout(false); };
        }

        private sealed class UiaTileElement : UiaVirtualElement
        {
            private readonly PickerCanvas canvas;
            private readonly string path;
            internal UiaTileElement(PickerCanvas canvas, string path) : base(canvas) { this.canvas = canvas; this.path = path; }
            internal override UiaInfo UiaDescribe()
            {
                int idx = canvas.paths.IndexOf(path);
                if (idx < 0) return null;
                UiaInfo i = new UiaInfo(UiaControlType.CheckBox);
                i.Name = Path.GetFileName(path);
                i.HelpText = path;
                i.Patterns = UiaPatterns.Toggle;
                i.Enabled = canvas.Enabled;
                i.ToggleState = canvas.picked.Contains(idx) ? 1 : 0;
                i.KeyboardFocusable = canvas.Enabled && canvas.Visible;
                return i;
            }
            internal override Rectangle UiaBounds()
            {
                int idx = canvas.paths.IndexOf(path);
                if (idx < 0) return Rectangle.Empty;
                return canvas.RectangleToScreen(canvas.TileRectOnScreen(idx));
            }
            internal override bool UiaToggle() { return canvas.TogglePathForUia(path); }
            internal override void UiaFocus() { if (canvas.CanFocus) canvas.Focus(); }
            internal override bool UiaHasFocus() { return false; }
        }

        internal override UiaInfo UiaDescribe()
        {
            UiaInfo i = new UiaInfo(UiaControlType.List);
            i.Name = UiaName("");
            i.HelpText = AccessibleDescription ?? "";
            i.Enabled = Enabled;
            return i;
        }

        internal override IList<IUiaElement> UiaVirtualChildren()
        {
            List<IUiaElement> list = new List<IUiaElement>(paths.Count);
            for (int k = 0; k < paths.Count; k++)
            {
                string p = paths[k];
                UiaTileElement t;
                if (!uiaTiles.TryGetValue(p, out t)) { t = new UiaTileElement(this, p); uiaTiles[p] = t; }
                list.Add(t);
            }
            return list;
        }

        internal bool TogglePathForUia(string path)
        {
            if (!Enabled) return false;
            return ToggleTileAt(paths.IndexOf(path));
        }

        // Replace the dataset (the display subset after filtering) and reset
        // the layout. prePicked holds indices into paths that are checked.
        // Thumbnail cache survives (keyed by file path), except when the cell
        // geometry changed, in which case thumbnails are discarded and
        // re-decoded at the new size.
        public void SetWallpapers(List<string> displayPaths, IEnumerable<int> prePicked)
        {
            paths.Clear();
            picked.Clear();
            pickAnims.Clear();
            fadeAnims.Clear();
            hotIndex = -1;
            hotT.Snap(0f);
            wheelScrolling = false;
            if (displayPaths != null) paths.AddRange(displayPaths);
            if (prePicked != null) foreach (int i in prePicked) picked.Add(i);

            if (paths.Count == 0)
            {
                AutoScrollMinSize = Size.Empty;
                Invalidate();
                return;
            }
            Relayout(true);
            PrimeDecodeQueue();
            DispatchDecoder();
        }

        // Bulk replacement of the picked set (全选/全不选/反选 or toggle from
        // the data layer). Redraws only the tiles whose state flipped.
        public void ApplyPicked(HashSet<int> newPicked)
        {
            if (paths.Count == 0) return;
            bool animate = Motion.CanAnimate(this);
            List<int> flipped = new List<int>();
            int wave = 0;
            for (int i = 0; i < paths.Count; i++)
            {
                bool want = newPicked != null && newPicked.Contains(i);
                bool have = picked.Contains(i);
                if (want == have) continue;
                if (want) picked.Add(i); else picked.Remove(i);
                flipped.Add(i);
                string path = paths[i];
                if (!animate)
                {
                    pickAnims.Remove(path);
                    continue;
                }
                // Only the tiles on screen take part in the selection wave;
                // off-screen checkmarks settle immediately, so "select all"
                // over a library of thousands still costs ~35 channels.
                Rectangle vr = TileRectOnScreen(i);
                if (!vr.IntersectsWith(ClientRectangle))
                {
                    pickAnims.Remove(path);
                    continue;
                }
                MotionValue v;
                if (!pickAnims.TryGetValue(path, out v))
                {
                    v = new MotionValue(want ? 0f : 1f);
                    pickAnims[path] = v;
                }
                float delay = Math.Min(wave, 14) * 12f;
                wave++;
                v.To(want ? 1f : 0f, 170f, MotionEase.OutCubic, delay);
            }
            if (animate && wave > 0) Motion.Pump(this);
            Invalidate(flipped);
        }

        // Uncheck every tile at once (used by "彻底关闭手动选择壁纸").
        public void ClearSelection()
        {
            if (picked.Count == 0) return;
            picked.Clear();
            pickAnims.Clear();
            Invalidate();
        }

        public int PickedCount { get { return picked.Count; } }

        // Push one freshly decoded thumbnail. Ownership transfers to the
        // cache. The affected tile is repainted if it is on screen.
        public void SetThumb(string path, Bitmap bmp)
        {
            if (bmp == null) return;
            if (IsDisposed || Disposing)
            {
                bmp.Dispose();
                return;
            }
            Bitmap old;
            if (thumbCache.TryGetValue(path, out old))
            {
                if (ReferenceEquals(old, bmp)) { bmp.Dispose(); return; }
                if (old != null) old.Dispose();
            }
            thumbCache[path] = bmp;
            if (Motion.CanAnimate(this))
            {
                MotionValue f;
                if (!fadeAnims.TryGetValue(path, out f))
                {
                    f = new MotionValue(0f);
                    fadeAnims[path] = f;
                }
                else f.Snap(0f);
                f.To(1f, 240f, MotionEase.OutCubic);
                Motion.Pump(this);
            }
            else fadeAnims.Remove(path);
            Invalidate(TileRectByPath(path));
        }

        protected override void OnScroll(ScrollEventArgs se)
        {
            base.OnScroll(se);
            if (!wheelProgrammatic) wheelScrolling = false;
            Invalidate();
            // The decode queue now only covers the visible window, so scrolling
            // has to ask for the rows it just brought in.
            if (paths.Count > 0 && !Disposing)
            {
                PrimeDecodeQueue();
                DispatchDecoder();
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (paths.Count == 0 || Disposing) return;
            // Debounce: dragging the window fires many resizes; only relayout
            // once the user pauses.
            relayoutTimer.Stop();
            relayoutTimer.Start();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx = HitTest(e.Location);
            if (idx == hotIndex) return;
            hotIndex = idx;
            Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default;
            hotT.Snap(0f);
            if (idx >= 0 && Motion.CanAnimate(this))
            {
                hotT.To(1f, 150f, MotionEase.OutCubic);
                Motion.Pump(this);
            }
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hotIndex < 0) return;
            hotIndex = -1;
            hotT.Snap(0f);
            Cursor = Cursors.Default;
            Invalidate();
        }

        // Smooth wheel scrolling: accumulate notches into a target and let the
        // engine ease the viewport towards it (an exponential approach, so a
        // second notch mid-flight joins the glide instead of restarting it).
        // The native scrollbar thumb tracks AutoScrollPosition, so it follows.
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (paths.Count == 0 || e.Delta == 0)
            {
                if (paths.Count == 0) base.OnMouseWheel(e);
                return;
            }
            int max = Math.Max(0, AutoScrollMinSize.Height - ClientSize.Height);
            if (max <= 0) return;
            int lines = SystemInformation.MouseWheelScrollLines;
            if (lines <= 0) lines = 3;
            int notches = e.Delta / 120;
            if (notches == 0) notches = e.Delta > 0 ? 1 : -1;
            int step = lines * 20;
            int curScroll = -AutoScrollPosition.Y;
            if (Motion.Reduced || !Motion.CanAnimate(this))
            {
                wheelScrolling = false;
                int ns = Math.Max(0, Math.Min(max, curScroll - notches * step));
                AutoScrollPosition = new Point(AutoScrollPosition.X, -ns);
                return;
            }
            if (!wheelScrolling)
            {
                wheelPos = curScroll;
                wheelTarget = curScroll;
            }
            wheelTarget = Math.Max(0, Math.Min(max, wheelTarget - notches * step));
            wheelScrolling = true;
            lastWheelStep = Motion.Now;
            Motion.Pump(this);
        }

        private bool StepWheel(double now)
        {
            double dt = now - lastWheelStep;
            lastWheelStep = now;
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
            int max = Math.Max(0, AutoScrollMinSize.Height - ClientSize.Height);
            int sy = (int)Math.Round(Math.Max(0, Math.Min(max, wheelPos)));
            wheelProgrammatic = true;
            try { AutoScrollPosition = new Point(AutoScrollPosition.X, -sy); }
            finally { wheelProgrammatic = false; }
            return wheelScrolling;
        }

        public bool StepMotion(double now)
        {
            bool live = false;
            live |= hotT.Step(now);
            foreach (MotionValue v in pickAnims.Values) live |= v.Step(now);
            foreach (MotionValue v in fadeAnims.Values) live |= v.Step(now);
            if (wheelScrolling) live |= StepWheel(now);
            if (live) Invalidate();
            return live;
        }

        private float FadeValue(string path)
        {
            MotionValue f;
            return fadeAnims.TryGetValue(path, out f) ? Gfx.Clamp01(f.Value) : 1f;
        }

        private void Relayout(bool forceResetScroll)
        {
            relayoutTimer.Stop();
            if (paths.Count == 0 || ClientSize.Width < 40) return;

            int rowH = cellImgH + cellLabelH;

            // Columns follow the real window width instead of a fixed design
            // count, so a wide (or maximised) window is filled instead of
            // leaving a large empty band on the right. Tiles keep their size,
            // so the thumbnail cache stays valid across resizes.
            cols = ColumnsFor(ClientSize.Width);
            rows = (paths.Count + cols - 1) / cols;
            int contentH = spacing + rows * (rowH + spacing);

            // The vertical scrollbar is a real child control sitting INSIDE the
            // client area, so its width has to come off the usable width. Only
            // bother when the layout is actually taller than the viewport, and
            // note this can never oscillate: dropping a column adds a row, so
            // the scrollbar is still needed afterwards.
            if (contentH > ClientSize.Height)
            {
                int narrower = ColumnsFor(ClientSize.Width - SystemInformation.VerticalScrollBarWidth);
                if (narrower < cols)
                {
                    cols = narrower;
                    rows = (paths.Count + cols - 1) / cols;
                    contentH = spacing + rows * (rowH + spacing);
                }
            }

            // contentW is capped at the width it was computed from, so in
            // practice no horizontal scrollbar appears.
            int contentW = spacing + cols * (cellW + spacing);
            AutoScrollMinSize = new Size(contentW, contentH);
            if (forceResetScroll)
            {
                wheelScrolling = false;
                wheelPos = 0;
                wheelTarget = 0;
                AutoScrollPosition = new Point(0, 0);
            }
            Invalidate();
            // Queued items survive a relayout; make sure a drain is coming.
            DispatchDecoder();
        }

        // How many tiles fit in the given width. Needs at least one tile to fit
        // (the dialog's MinimumSize guarantees that), in which case contentW
        // stays within the width it was computed from and no horizontal
        // scrollbar appears.
        private int ColumnsFor(int availableWidth)
        {
            int pitch = cellW + spacing;
            if (pitch <= 0) return 1;
            int n = (availableWidth - spacing) / pitch;
            return n < 1 ? 1 : n;
        }

        // Refill the queue with what is worth decoding now: the visible rows plus
        // one screen either side. Callers follow up with DispatchDecoder(); this
        // method itself only touches queue state and must run on the UI thread.
        //
        // It used to enqueue the WHOLE library, so opening the picker on a folder
        // of 2000 pictures decoded 2000 thumbnails at four at a time: minutes of
        // disk reads and CPU, and 0.3-0.7 GB of bitmaps held until the modal
        // closed. The class comment already claimed "only the visible area is
        // rendered" - now the decode side matches it. Scrolling and filtered
        // views refill through the same path.
        private void PrimeDecodeQueue()
        {
            if (paths.Count == 0) return;
            decodeQueue.Clear();
            int total = paths.Count;
            int perRow = Math.Max(1, cols);
            int firstRow = VisibleRowStart();
            // One screen of slack above and below: a wheel notch usually lands
            // inside what is already queued.
            int fromRow = Math.Max(0, firstRow - 1);
            int toRow = Math.Min(Math.Max(0, rows - 1), firstRow + VisibleRowCount());
            int from = fromRow * perRow;
            int to = Math.Min(total - 1, (toRow + 1) * perRow - 1);
            for (int idx = from; idx <= to && idx < total; idx++)
            {
                string p = paths[idx];
                if (!thumbCache.ContainsKey(p) && !decoding.Contains(p))
                    decodeQueue.Enqueue(p);
            }
        }

        // How many rows fit in the viewport right now (at least one).
        private int VisibleRowCount()
        {
            int rowH = Math.Max(1, cellImgH + cellLabelH + spacing);
            int h = ClientSize.Height - spacing;
            int n = h / rowH;
            return Math.Max(1, n);
        }

        // Ask for a drain. Safe from any thread: the marshal hop makes the
        // actual work run on the UI thread, which is the only owner of
        // decodeQueue / decoding.
        private void DispatchDecoder()
        {
            if (pumpQueued) return;
            pumpQueued = true;
            SafeUi(PumpDecoder);
        }

        // Drain the queue on the UI thread. Every mutation of decodeQueue and
        // decoding happens here, so no locking is needed. Each job is handed
        // to a worker that only decodes and posts the result back.
        private void PumpDecoder()
        {
            pumpQueued = false;
            if (IsDisposed || Disposing) return;
            while (decoding.Count < MaxConcurrentDecodes && decodeQueue.Count > 0)
            {
                string path = decodeQueue.Dequeue();
                if (thumbCache.ContainsKey(path) || decoding.Contains(path)) continue;
                decoding.Add(path);
                int w = cellW;
                int h = cellImgH;
                Task.Run(delegate
                {
                    Bitmap result = null;
                    try
                    {
                        result = ThumbCache.Get(path, w, h);
                        if (result == null)
                        {
                            ThumbCache.Generate(path, w, h);
                            result = ThumbCache.Get(path, w, h);
                        }
                    }
                    catch
                    {
                        result = null;
                    }
                    Bitmap done = result;
                    SafeUi(delegate
                    {
                        OnDecodeFinished(path, done);
                        PumpDecoder();
                    });
                });
            }
        }

        // Runs on the UI thread once a worker returns. A null bitmap means the
        // file could not be decoded; remembering it stops that path from being
        // queued again on every scroll.
        private void OnDecodeFinished(string path, Bitmap bmp)
        {
            decoding.Remove(path);
            if (bmp != null) SetThumb(path, bmp);
            else thumbCache[path] = null;
        }

        private int VisibleRowStart()
        {
            if (cols <= 0) return 0;
            int oy = -AutoScrollPosition.Y;
            int rowH = cellImgH + cellLabelH + spacing;
            int r = oy / Math.Max(1, rowH);
            return Math.Max(0, r * cols);
        }

        private void Invalidate(List<int> tileIndices)
        {
            foreach (int i in tileIndices)
            {
                Rectangle r = TileRectOnScreen(i);
                if (r.IntersectsWith(ClientRectangle)) Invalidate(r);
            }
        }

        private Rectangle TileRectByPath(string path)
        {
            int idx = paths.IndexOf(path);
            if (idx < 0) return Rectangle.Empty;
            return TileRectOnScreen(idx);
        }

        private Rectangle TileRectOnScreen(int idx)
        {
            if (cols <= 0) return Rectangle.Empty;
            int col = idx % cols;
            int row = idx / cols;
            int rowH = cellImgH + cellLabelH;
            int x = spacing + col * (cellW + spacing) + AutoScrollPosition.X;
            int y = spacing + row * (rowH + spacing) + AutoScrollPosition.Y;
            return new Rectangle(x, y, cellW, rowH);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            if (paths.Count == 0)
            {
                g.Clear(BackColor);
                return;
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.CompositingQuality = CompositingQuality.HighSpeed;
            g.InterpolationMode = InterpolationMode.Low;

            // The Graphics of a ScrollableControl is NOT translated by the
            // scroll offset, so map content coordinates to viewport
            // coordinates ourselves. AutoScrollPosition is <= 0 once the
            // viewport is scrolled into the content, and ADDING it to a
            // content coordinate yields the viewport coordinate.
            //
            // Use the physical viewport (ClientRectangle) for visibility
            // math so we never draw into the scrollbar area.
            Rectangle viewport = ClientRectangle;
            int ox = AutoScrollPosition.X;
            int oy = AutoScrollPosition.Y;

            // The Opaque control style skips OnPaintBackground, so the area
            // of the viewport not covered by tiles must be filled here,
            // otherwise it keeps stale/black pixels.
            using (SolidBrush bg = new SolidBrush(BackColor))
            {
                g.FillRectangle(bg, viewport);
            }
            int rowH = cellImgH + cellLabelH;
            int pitchX = cellW + spacing;
            int pitchY = rowH + spacing;

            int firstCol = Math.Max(0, (viewport.Left - ox - spacing) / pitchX);
            int lastCol = Math.Min(cols - 1,
                (viewport.Right - ox - spacing) / pitchX);
            int firstRow = Math.Max(0, (viewport.Top - oy - spacing) / pitchY);
            int lastRow = Math.Min(rows - 1,
                (viewport.Bottom - oy - spacing) / pitchY);

            for (int r = firstRow; r <= lastRow; r++)
            {
                for (int c = firstCol; c <= lastCol; c++)
                {
                    int idx = r * cols + c;
                    if (idx >= paths.Count) continue;
                    int x = ox + spacing + c * pitchX;
                    int y = oy + spacing + r * pitchY;
                    DrawTile(g, idx, x, y);
                }
            }
        }

        private void DrawTile(Graphics g, int idx, int x, int y)
        {
            bool sel = picked.Contains(idx);
            string path = paths[idx];
            MotionValue pa;
            float pickT = pickAnims.TryGetValue(path, out pa) ? Gfx.Clamp01(pa.Value) : (sel ? 1f : 0f);
            bool hot = idx == hotIndex;
            float hv = hot ? Gfx.Clamp01(hotT.Value) : 0f;
            // Hover lifts the tile 2 design px inside the 8px grid gap. Hit
            // testing stays on the resting rect, so the pointer never slips
            // off the edge of a moving target.
            int sy = y + (int)Math.Round(-2f * scaleFactor * hv);

            Bitmap thumb;
            thumbCache.TryGetValue(path, out thumb);

            // image area
            Rectangle imgRect = new Rectangle(x, sy, cellW, cellImgH);
            if (thumb != null)
            {
                g.DrawImage(thumb, new RectangleF(imgRect.X, imgRect.Y, imgRect.Width, imgRect.Height),
                    new RectangleF(0, 0, thumb.Width, thumb.Height), GraphicsUnit.Pixel);
                // Fresh decodes lift out of the placeholder plane instead of
                // popping in; cached thumbs (fade entry absent) are at 1.
                float fv = FadeValue(path);
                if (fv < 0.999f)
                {
                    int fa = (int)Math.Round(255 * (1f - fv));
                    if (fa > 0)
                    {
                        using (SolidBrush ob = new SolidBrush(Color.FromArgb(fa, Theme.TilePlaceholder)))
                        {
                            g.FillRectangle(ob, imgRect);
                        }
                    }
                }
            }
            else
            {
                using (SolidBrush b = new SolidBrush(Theme.TilePlaceholder))
                {
                    g.FillRectangle(b, imgRect);
                }
                TextRenderer.DrawText(g, "...", placeholderFont, imgRect, Theme.ForeMuted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            if (hv > 0.001f)
            {
                using (SolidBrush hb = new SolidBrush(Gfx.Fade(Theme.Fore, 0.055f * hv)))
                {
                    g.FillRectangle(hb, imgRect);
                }
            }
            if (pickT > 0.001f)
            {
                int tintA = Theme.IsDark ? 64 : 30;
                using (SolidBrush b = new SolidBrush(Color.FromArgb((int)Math.Round(tintA * pickT), Theme.Accent)))
                {
                    g.FillRectangle(b, imgRect);
                }
            }
            DrawCheckBox(g, x + 6, sy + 6, pickT);

            // file-name strip
            if (cellLabelH > 0)
            {
                Rectangle labelRect = new Rectangle(x, sy + cellImgH, cellW, cellLabelH);
                using (SolidBrush b = new SolidBrush(Theme.TileLabelBack))
                {
                    g.FillRectangle(b, labelRect);
                }
                TextRenderer.DrawText(g, Path.GetFileName(path), labelFont,
                    new Rectangle(x + 3, sy + cellImgH, cellW - 6, cellLabelH - 2),
                    Theme.TileLabelFore,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine |
                    TextFormatFlags.NoPrefix);
            }

            Color borderC = Gfx.Mix(Gfx.Mix(Theme.TileBorder, Theme.ForeMuted, hv * 0.8f), Theme.Accent, pickT);
            using (Pen pen = new Pen(borderC, 1f + pickT))
            {
                g.DrawRectangle(pen, x, sy, cellW - 1,
                    cellImgH + cellLabelH - 1);
            }
        }

        private static void DrawCheckBox(Graphics g, int x, int y, float t)
        {
            float k = Gfx.Clamp01(t);
            const int box = 18;
            Color fill = Gfx.Mix(Theme.TileCheckBack, Theme.Accent, k);
            using (SolidBrush b = new SolidBrush(fill))
            {
                g.FillRectangle(b, x, y, box, box);
            }
            Color edge = Gfx.Mix(Theme.TileCheckBorder, Theme.Accent, k);
            using (Pen border = new Pen(edge, 1.5f))
            {
                g.DrawRectangle(border, x + 1, y + 1, box - 3, box - 3);
            }
            if (k > 0.01f)
            {
                // The tick fades in and settles from 60% to full size around
                // the box centre as the safelight fill arrives under it.
                float sc = 0.6f + 0.4f * k;
                float cx = x + 9f;
                float cy = y + 9f;
                using (Pen tick = new Pen(Gfx.Fade(Theme.TileCheckTick, k), 2f))
                {
                    tick.StartCap = LineCap.Round;
                    tick.EndCap = LineCap.Round;
                    tick.LineJoin = LineJoin.Round;
                    g.DrawLine(tick, cx - 4.5f * sc, cy + 0.5f * sc, cx - 1.5f * sc, cy + 3.5f * sc);
                    g.DrawLine(tick, cx - 1.5f * sc, cy + 3.5f * sc, cx + 4.5f * sc, cy - 4.0f * sc);
                }
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            ToggleTileAt(HitTest(e.Location));
        }

        // Shared by a pointer press and UIA Toggle, so both change the same
        // picked set and raise TileToggled exactly once.
        internal bool ToggleTileAt(int idx)
        {
            if (!Enabled || idx < 0 || idx >= paths.Count) return false;
            bool nowPicked;
            if (picked.Contains(idx)) { picked.Remove(idx); nowPicked = false; }
            else { picked.Add(idx); nowPicked = true; }
            string path = paths[idx];
            if (Motion.CanAnimate(this))
            {
                MotionValue v;
                if (!pickAnims.TryGetValue(path, out v))
                {
                    v = new MotionValue(nowPicked ? 0f : 1f);
                    pickAnims[path] = v;
                }
                v.To(nowPicked ? 1f : 0f, 170f, MotionEase.OutCubic);
                Motion.Pump(this);
            }
            else pickAnims.Remove(path);
            Invalidate(TileRectOnScreen(idx));
            Action<int, bool> h = TileToggled;
            if (h != null) h(idx, nowPicked);
            return true;
        }

        private int HitTest(Point pt)
        {
            if (paths.Count == 0 || cols <= 0) return -1;
            int x = pt.X - AutoScrollPosition.X - spacing;
            int y = pt.Y - AutoScrollPosition.Y - spacing;
            // C# integer division truncates towards zero, so -5 / 266 is 0, not
            // -1: a click in the 8px margin above or left of the first tile came
            // out as column 0 / row 0 and silently toggled the first wallpaper.
            // The bounds check below could never catch it because the value was
            // already a legitimate index.
            if (x < 0 || y < 0) return -1;
            int rowH = cellImgH + cellLabelH;
            int col = x / Math.Max(1, cellW + spacing);
            int row = y / Math.Max(1, rowH + spacing);
            if (col < 0 || col >= cols || row < 0) return -1;
            // Rows are laid out as tile + gap; a click in the gap between rows is
            // not on a tile either.
            if (y % Math.Max(1, rowH + spacing) >= rowH) return -1;
            int idx = row * cols + col;
            if (idx >= paths.Count) return -1;
            return idx;
        }

        // ---- thumbnail decoding (shared by every layout) ----

        private static Bitmap MakeThumb(string path, int w, int h)
        {
            if (w < 8 || h < 8) return null;
            try
            {
                using (Image src = DecodeAny(path))
                {
                    if (src == null || src.Width < 8 || src.Height < 8) return null;
                    float scale = Math.Max((float)w / src.Width, (float)h / src.Height);
                    float cropW = Math.Min(src.Width, w / scale);
                    float cropH = Math.Min(src.Height, h / scale);
                    float sx = (src.Width - cropW) / 2f;
                    float sy = (src.Height - cropH) / 2f;
                    Bitmap bmp = new Bitmap(w, h);
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.SmoothingMode = SmoothingMode.HighQuality;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.CompositingQuality = CompositingQuality.HighQuality;
                        g.DrawImage(src, new RectangleF(0, 0, w, h),
                            new RectangleF(sx, sy, cropW, cropH), GraphicsUnit.Pixel);
                    }
                    return bmp;
                }
            }
            catch
            {
                return null;
            }
        }

        private static Image DecodeAny(string path)
        {
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open,
                    FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (Image tmp = Image.FromStream(fs))
                {
                    if (tmp.Width < 8 || tmp.Height < 8) return null;
                    return CopyToArgb(tmp);
                }
            }
            catch
            {
            }
            try
            {
                using (WicBitmapDecoder dec = WicBitmapDecoder.Create(new Uri(path),
                    System.Windows.Media.Imaging.BitmapCreateOptions.IgnoreColorProfile,
                    System.Windows.Media.Imaging.BitmapCacheOption.OnLoad))
                {
                    if (dec == null || dec.Frames.Count == 0) return null;
                    using (WicBitmapSource src = dec.Frames[0])
                    {
                        if (src == null || src.PixelWidth < 8 || src.PixelHeight < 8) return null;
                        WicBitmapSource bgra = new WicFormatConvertedBitmap(src,
                            WicPixelFormats.Bgra32, null, 0);
                        Bitmap bmp = new Bitmap(bgra.PixelWidth, bgra.PixelHeight,
                            PixelFormat.Format32bppArgb);
                        BitmapData data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height),
                            ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                        try
                        {
                            bgra.CopyPixels(new WicInt32Rect(0, 0, bgra.PixelWidth, bgra.PixelHeight),
                                data.Scan0, data.Stride * bgra.PixelHeight, data.Stride);
                        }
                        finally
                        {
                            bmp.UnlockBits(data);
                        }
                        return bmp;
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        private static Bitmap CopyToArgb(Image img)
        {
            Bitmap copy = new Bitmap(img.Width, img.Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(copy))
            {
                g.Clear(Color.Transparent);
                g.DrawImage(img, 0, 0, img.Width, img.Height);
            }
            return copy;
        }

        private void SafeUi(Action a)
        {
            if (IsDisposed || Disposing) return;
            try
            {
                if (InvokeRequired) BeginInvoke(a);
                else a();
            }
            catch
            {
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                relayoutTimer.Dispose();
                decodeQueue.Clear();
                decoding.Clear();
                foreach (Bitmap b in thumbCache.Values)
                {
                    if (b != null) b.Dispose();
                }
                thumbCache.Clear();
                if (labelFont != null) { labelFont.Dispose(); labelFont = null; }
                if (placeholderFont != null) { placeholderFont.Dispose(); placeholderFont = null; }
            }
            base.Dispose(disposing);
        }
    }
}
