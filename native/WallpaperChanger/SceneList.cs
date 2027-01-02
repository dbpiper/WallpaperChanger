using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace WallpaperChanger
{
    internal sealed class SceneDetailLine
    {
        public string Label = "";
        public string Text = "";
        public bool Warn;
    }

    internal enum SceneBadgeKind { Normal, Current, Warn }

    internal sealed class SceneBadge
    {
        public readonly string Text;
        public readonly SceneBadgeKind Kind;

        public SceneBadge(string text, SceneBadgeKind kind)
        {
            Text = text ?? "";
            Kind = kind;
        }
    }

    internal sealed class SceneRowView
    {
        public string Id = "";
        public bool IsDefault;
        public bool Current;
        public string Name = "";
        public string TriggerSummary = "";
        public List<SceneBadge> Badges = new List<SceneBadge>();
        public List<SceneDetailLine> Details = new List<SceneDetailLine>();
    }

    // Self-drawn scene list: one row per scene, click to expand a compact
    // snapshot summary, a three-dot button that opens the edit/delete menu.
    // The default scene's delete entry is disabled inside the menu.
    internal sealed class SceneList : Control, IThemed
    {
        private const int RowH = 64;
        private const int DetailPadX = 44;
        private const int LabelW = 132;
        private const int DotsW = 28;

        private readonly List<SceneRowView> rows = new List<SceneRowView>();
        private readonly HashSet<string> expanded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<int> rowTops = new List<int>();
        private readonly List<int> rowHeights = new List<int>();
        private readonly List<int> designTops = new List<int>();
        private readonly List<int> designHeights = new List<int>();
        private readonly List<List<int>> designLineHeights = new List<List<int>>();
        private readonly List<int> nameWidths = new List<int>();
        private readonly List<List<int>> badgeWidths = new List<List<int>>();
        private bool designDirty = true;
        private bool deviceDirty = true;
        private int cachedDpi;
        private int cachedWidth = -1;
        private int totalDesignH = 1;
        private int hotRow = -1;
        private int hotDots = -1;
        private int focusRow = -1;
        private bool dotsPressed;

        public event EventHandler ExpandedChanged;
        public event Action<string> ActivateRequested;
        public event Action<string> EditRequested;
        public event Action<string> DuplicateRequested;
        public event Action<string> DeleteRequested;

        public string EmptyText = "";

        public SceneList()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable, true);
            TabStop = true;
            Cursor = Cursors.Default;
            AccessibleName = Loc.T("scene.list.title");
        }

        public int PreferredHeight
        {
            get
            {
                EnsureDesign();
                return Math.Max(1, totalDesignH);
            }
        }

        public void ApplyTheme() { Invalidate(); }

        public void SetRows(List<SceneRowView> list)
        {
            rows.Clear();
            if (list != null) rows.AddRange(list);
            // Drop expansion state for scenes that disappeared.
            List<string> keep = new List<string>();
            foreach (SceneRowView r in rows)
                if (expanded.Contains(r.Id)) keep.Add(r.Id);
            expanded.Clear();
            foreach (string id in keep) expanded.Add(id);
            if (focusRow >= rows.Count) focusRow = rows.Count - 1;
            InvalidateLayout();
            SyncHeight();
        }

        private void InvalidateLayout()
        {
            designDirty = true;
            deviceDirty = true;
        }

        public bool IsExpanded(string id)
        {
            return expanded.Contains(id ?? "");
        }

        public void ToggleExpanded(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            if (!expanded.Remove(id)) expanded.Add(id);
            InvalidateLayout();
            SyncHeight();
            EventHandler h = ExpandedChanged;
            if (h != null) h(this, EventArgs.Empty);
        }

        private void SyncHeight()
        {
            int want = Gfx.S(this, PreferredHeight);
            bool changed = Height != want;
            if (changed) Height = want;
            Invalidate();
            if (!changed) return;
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

        // Pure design-pixel line height at 96 DPI: never calls Gfx.S, so the
        // design measurement is not scaled a second time by PreferredHeight.
        private static int MeasureLineHDesign(SceneDetailLine line, int widthDesign)
        {
            Font f = Theme.UiFont(Theme.FsSub, Theme.WeightRegular, 96);
            int labelW = LabelW;
            int textW = Math.Max(40, widthDesign - DetailPadX * 2 - LabelW - 10);
            Size lm = TextRenderer.MeasureText(line.Label ?? "", f, new Size(labelW, 0),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            Size tm = TextRenderer.MeasureText(line.Text ?? "", f, new Size(textW, 0),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            int h = Math.Max(lm.Height, tm.Height);
            return Math.Max(18, h) + 6;
        }

        // All layout arithmetic is done in design pixels at 96 DPI so the
        // card's ContentHeight (which scales PreferredHeight by Gfx.S) agrees
        // with what OnPaint draws at the live DPI.
        private void EnsureDesign()
        {
            if (!designDirty) return;
            MeasureDesign();
            designDirty = false;
            deviceDirty = true;
        }

        private void MeasureDesign()
        {
            designTops.Clear();
            designHeights.Clear();
            designLineHeights.Clear();
            int y = 0;
            int designW = 684;
            foreach (SceneRowView r in rows)
            {
                int h = RowH;
                List<int> lineHs = new List<int>();
                if (expanded.Contains(r.Id))
                {
                    h += 10;
                    foreach (SceneDetailLine line in r.Details)
                    {
                        int lh = MeasureLineHDesign(line, designW);
                        lineHs.Add(lh);
                        h += lh;
                    }
                    h += 12;
                }
                designTops.Add(y);
                designHeights.Add(h);
                designLineHeights.Add(lineHs);
                y += h;
            }
            totalDesignH = Math.Max(1, y + 4);
        }

        private void MeasureDevice()
        {
            // Derive every device coordinate from the single design layout so
            // hit testing, painting and the control height always agree.
            EnsureDesign();
            int dpi = DeviceDpi > 0 ? DeviceDpi : 96;
            if (!deviceDirty && cachedDpi == dpi && cachedWidth == Width) return;
            rowTops.Clear();
            rowHeights.Clear();
            for (int i = 0; i < designTops.Count; i++)
            {
                rowTops.Add(Gfx.S(this, designTops[i]));
                rowHeights.Add(Gfx.S(this, designHeights[i]));
            }
            nameWidths.Clear();
            badgeWidths.Clear();
            Font nameFont = Theme.UiFont(Theme.FsBodySm, Theme.WeightSemiBold, dpi);
            foreach (SceneRowView r in rows)
            {
                Size ns = TextRenderer.MeasureText(r.Name ?? "", nameFont, new Size(10000, 0),
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                nameWidths.Add(ns.Width);
                List<int> ws = new List<int>();
                foreach (SceneBadge badge in r.Badges)
                    ws.Add(BadgeWidth(this, badge.Text, badge.Kind != SceneBadgeKind.Normal));
                badgeWidths.Add(ws);
            }
            cachedDpi = dpi;
            cachedWidth = Width;
            deviceDirty = false;
        }

        private Rectangle DotsRectDevice(int i)
        {
            int s = Gfx.S(this, DotsW);
            int pad = Gfx.S(this, 10);
            int right = Width - pad - s;
            int top = (rowTops.Count > i ? rowTops[i] : 0) + (Gfx.S(this, RowH) - s) / 2;
            return new Rectangle(right, top, s, s);
        }

        private int RowAtY(int y)
        {
            for (int i = 0; i < rowHeights.Count; i++)
            {
                if (y >= rowTops[i] && y < rowTops[i] + rowHeights[i]) return i;
            }
            return -1;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            deviceDirty = true;
            Invalidate();
        }

        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            deviceDirty = true;
            Invalidate();
        }

        internal override UiaInfo UiaDescribe()
        {
            UiaInfo i = new UiaInfo(UiaControlType.List);
            i.Name = UiaName(EmptyText);
            i.Enabled = Enabled;
            return i;
        }

        internal override IList<IUiaElement> UiaVirtualChildren()
        {
            List<IUiaElement> list = new List<IUiaElement>();
            for (int k = 0; k < rows.Count; k++) list.Add(new UiaRow(this, rows[k].Id));
            return list;
        }

        private sealed class UiaRow : UiaVirtualElement
        {
            private readonly SceneList owner;
            private readonly string id;
            internal UiaRow(SceneList owner, string id) : base(owner) { this.owner = owner; this.id = id; }
            private SceneRowView Row()
            {
                foreach (SceneRowView r in owner.rows) if (r.Id == id) return r;
                return null;
            }
            internal override UiaInfo UiaDescribe()
            {
                return owner.RunUi(delegate ()
                {
                    SceneRowView r = Row();
                    if (r == null) return null;
                    UiaInfo i = new UiaInfo(UiaControlType.ListItem);
                    i.Name = r.Name;
                    i.HelpText = r.TriggerSummary;
                    i.Patterns = UiaPatterns.Invoke | UiaPatterns.ExpandCollapse;
                    i.Enabled = owner.Enabled;
                    i.Selected = r.Current;
                    i.ExpandCollapseState = owner.IsExpanded(id) ? 1 : 0;
                    i.KeyboardFocusable = owner.Enabled && owner.Visible;
                    return i;
                });
            }
            internal override IList<IUiaElement> UiaChildren()
            {
                return new List<IUiaElement>(1) { new UiaRowMenu(owner, id) };
            }
            internal override Rectangle UiaBounds()
            {
                return owner.RunUi(delegate ()
                {
                    owner.MeasureDevice();
                    for (int i = 0; i < owner.rows.Count; i++)
                    {
                        if (owner.rows[i].Id != id) continue;
                        return owner.RectangleToScreen(new Rectangle(0, owner.rowTops[i], owner.Width, owner.rowHeights[i]));
                    }
                    return Rectangle.Empty;
                });
            }
            internal override bool UiaInvoke()
            {
                return owner.RunUi(delegate () { return owner.ToggleForUia(id); });
            }
            internal override bool UiaExpand()
            {
                return owner.RunUi(delegate () { return owner.SetExpandedForUia(id, true); });
            }
            internal override bool UiaCollapse()
            {
                return owner.RunUi(delegate () { return owner.SetExpandedForUia(id, false); });
            }
            internal override void UiaFocus()
            {
                owner.RunUi(delegate ()
                {
                    if (owner.CanFocus) owner.Focus();
                    return true;
                });
            }
            internal override bool UiaHasFocus() { return false; }
        }

        private sealed class UiaRowMenu : UiaVirtualElement
        {
            private readonly SceneList owner;
            private readonly string id;
            internal UiaRowMenu(SceneList owner, string id) : base(owner) { this.owner = owner; this.id = id; }
            internal override UiaInfo UiaDescribe()
            {
                return owner.RunUi(delegate ()
                {
                    bool found = false;
                    foreach (SceneRowView r in owner.rows)
                        if (r.Id == id) { found = true; break; }
                    if (!found) return null;
                    UiaInfo i = new UiaInfo(UiaControlType.Button);
                    i.Name = Loc.T("scene.row.menu");
                    i.Patterns = UiaPatterns.Invoke;
                    i.Enabled = owner.Enabled;
                    i.KeyboardFocusable = false;
                    return i;
                });
            }
            internal override Rectangle UiaBounds()
            {
                return owner.RunUi(delegate ()
                {
                    owner.MeasureDevice();
                    for (int i = 0; i < owner.rows.Count; i++)
                    {
                        if (!string.Equals(owner.rows[i].Id, id, StringComparison.OrdinalIgnoreCase)) continue;
                        return owner.RectangleToScreen(owner.DotsRectDevice(i));
                    }
                    return Rectangle.Empty;
                });
            }
            internal override bool UiaInvoke()
            {
                return owner.RunUi(delegate () { return owner.OpenMenuForUia(id); });
            }
        }

        internal T RunUi<T>(Func<T> work)
        {
            if (work == null) return default(T);
            if (!InvokeRequired) return work();
            object result = Invoke(work, new object[0]);
            return result == null ? default(T) : (T)result;
        }

        internal bool OpenMenuForUia(string id)
        {
            if (!Enabled) return false;
            MeasureDevice();
            for (int i = 0; i < rows.Count; i++)
            {
                if (!string.Equals(rows[i].Id, id, StringComparison.OrdinalIgnoreCase)) continue;
                if (CanFocus) Focus();
                OpenMenu(i);
                return true;
            }
            return false;
        }

        internal bool ToggleForUia(string id)
        {
            if (!Enabled) return false;
            ToggleExpanded(id);
            return true;
        }

        internal bool SetExpandedForUia(string id, bool on)
        {
            if (!Enabled) return false;
            bool cur = expanded.Contains(id ?? "");
            if (cur != on)
            {
                if (on) expanded.Add(id); else expanded.Remove(id);
                InvalidateLayout();
                SyncHeight();
                EventHandler h = ExpandedChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
            return true;
        }

        // The menu model for a row: default scenes never get a live delete.
        public sealed class MenuItem
        {
            public string Text = "";
            public bool Enabled = true;
            public string Tooltip = "";
            public Action Chosen;
        }

        public List<MenuItem> BuildMenu(string id)
        {
            SceneRowView row = null;
            foreach (SceneRowView r in rows) if (r.Id == id) { row = r; break; }
            List<MenuItem> menu = new List<MenuItem>();
            if (row == null) return menu;
            SceneRowView r2 = row;
            bool isCurrent = r2.Current;
            menu.Add(new MenuItem
            {
                Text = Loc.T("scene.menu.activate"),
                Enabled = true,
                Tooltip = isCurrent ? Loc.T("scene.menu.activate.currentHint") : "",
                Chosen = delegate { Action<string> h = ActivateRequested; if (h != null) h(r2.Id); }
            });
            menu.Add(new MenuItem
            {
                Text = Loc.T("scene.menu.duplicate"),
                Enabled = true,
                Chosen = delegate { Action<string> h = DuplicateRequested; if (h != null) h(r2.Id); }
            });
            menu.Add(new MenuItem
            {
                Text = Loc.T("scene.menu.edit"),
                Enabled = true,
                Chosen = delegate { Action<string> h = EditRequested; if (h != null) h(r2.Id); }
            });
            bool canDelete = !r2.IsDefault;
            MenuItem del = new MenuItem
            {
                Text = Loc.T("scene.menu.delete"),
                Enabled = canDelete,
                Tooltip = canDelete ? "" : Loc.T("scene.menu.delete.defaultHint")
            };
            if (canDelete)
            {
                del.Chosen = delegate { Action<string> h = DeleteRequested; if (h != null) h(r2.Id); };
            }
            menu.Add(del);
            return menu;
        }

        private void OpenMenu(int rowIndex)
        {
            if (rowIndex < 0 || rowIndex >= rows.Count) return;
            MeasureDevice();
            string id = rows[rowIndex].Id;
            List<MenuItem> items = BuildMenu(id);
            Rectangle rc = RectangleToScreen(DotsRectDevice(rowIndex));
            SceneMenuForm form = new SceneMenuForm(items);
            form.ShowMenu(new Point(rc.Left, rc.Bottom + 2), this);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys code = keyData & Keys.KeyCode;
            if (code == Keys.Up || code == Keys.Down || code == Keys.Enter || code == Keys.Space
                || code == (Keys)0x5D) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (rows.Count == 0) return;
            if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Up)
            {
                int step = e.KeyCode == Keys.Down ? 1 : -1;
                if (focusRow < 0) focusRow = step > 0 ? 0 : rows.Count - 1;
                else focusRow = (focusRow + step + rows.Count) % rows.Count;
                Invalidate();
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
            {
                if (focusRow >= 0 && focusRow < rows.Count) ToggleExpanded(rows[focusRow].Id);
                e.Handled = true;
            }
            else if (e.KeyCode == (Keys)0x5D || (e.KeyCode == Keys.F10 && e.Shift))
            {
                if (focusRow >= 0) OpenMenu(focusRow);
                e.Handled = true;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            MeasureDevice();
            int r = RowAtY(e.Y);
            bool overHeader = InHeader(r, e.Y);
            int hot = overHeader ? r : -1;
            int dots = overHeader && DotsRectDevice(r).Contains(e.Location) ? r : -1;
            if (hot != hotRow || dots != hotDots)
            {
                hotRow = hot;
                hotDots = dots;
                Cursor = hot >= 0 ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hotRow != -1 || hotDots != -1)
            {
                hotRow = -1;
                hotDots = -1;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (CanFocus) Focus();
            MeasureDevice();
            int r = RowAtY(e.Y);
            if (r < 0) return;
            focusRow = r;
            // Only the 64px header (chevron/name/badges) toggles expansion;
            // clicking the expanded detail grid must not collapse the row.
            if (!InHeader(r, e.Y)) { Invalidate(); return; }
            if (DotsRectDevice(r).Contains(e.Location))
            {
                OpenMenu(r);
                return;
            }
            ToggleExpanded(rows[r].Id);
        }

        private bool InHeader(int rowIndex, int y)
        {
            if (rowIndex < 0 || rowIndex >= rowTops.Count) return false;
            int headBottom = rowTops[rowIndex] + Gfx.S(this, RowH);
            return y >= rowTops[rowIndex] && y < headBottom;
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            if (rows.Count > 0 && (focusRow < 0 || focusRow >= rows.Count)) focusRow = 0;
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs pevent) { }

        private static int BadgeWidth(Control c, string text, bool bold)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            Font f = Theme.UiFont(Theme.FsCap, bold ? Theme.WeightSemiBold : Theme.WeightRegular, c.DeviceDpi > 0 ? c.DeviceDpi : 96);
            Size sz = TextRenderer.MeasureText(text, f, new Size(10000, 0), TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            return sz.Width + Gfx.S(c, 8) * 2;
        }

        private int CachedBadgeWidth(int rowIndex, int badgeIndex, SceneBadge badge)
        {
            if (rowIndex >= 0 && rowIndex < badgeWidths.Count)
            {
                List<int> ws = badgeWidths[rowIndex];
                if (badgeIndex >= 0 && badgeIndex < ws.Count) return ws[badgeIndex];
            }
            return BadgeWidth(this, badge.Text, badge.Kind != SceneBadgeKind.Normal);
        }

        private static float DrawBadge(Graphics g, Control c, string text, int w, int x, int y, Color back, Color fore, bool bold)
        {
            if (string.IsNullOrEmpty(text) || w <= 0) return 0;
            Font f = Theme.UiFont(Theme.FsCap, bold ? Theme.WeightSemiBold : Theme.WeightRegular, c.DeviceDpi > 0 ? c.DeviceDpi : 96);
            int h = Gfx.S(c, 20);
            RectangleF r = new RectangleF(x, y, w, h);
            Gfx.FillRound(g, r, h / 2f, back);
            Gfx.Text(g, text, f, fore, new Rectangle(x, y, w, h), Gfx.CenterMid);
            return w + Gfx.S(c, 6);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Surface);
            MeasureDevice();
            int dpi = DeviceDpi > 0 ? DeviceDpi : 96;
            bool kb = InputMode.Keyboard;

            if (rows.Count == 0)
            {
                Gfx.Text(g, EmptyText, Theme.UiFont(this, Theme.FsBodySm), Theme.ForeMuted,
                    new Rectangle(Gfx.S(this, 12), Gfx.S(this, 18), Math.Max(0, Width - Gfx.S(this, 24)), Gfx.S(this, 24)),
                    Gfx.LeftMid);
                return;
            }

            Font nameFont = Theme.UiFont(Theme.FsBodySm, Theme.WeightSemiBold, dpi);
            Font subFont = Theme.UiFont(Theme.FsCap, Theme.WeightRegular, dpi);
            int padL = Gfx.S(this, 10);
            int padR = Gfx.S(this, 10);

            for (int i = 0; i < rows.Count; i++)
            {
                SceneRowView r = rows[i];
                Rectangle rr = new Rectangle(0, rowTops[i], Width, rowHeights[i]);
                int rh = Gfx.S(this, RowH);
                Rectangle head = new Rectangle(0, rowTops[i], Width, rh);

                if (i == hotRow || (Focused && kb && i == focusRow))
                {
                    Gfx.FillRound(g, new RectangleF(2, rr.Top + 2, Math.Max(0, Width - 4), rr.Height - 4),
                        Gfx.S(this, Theme.RadBtnSm), i == hotRow ? Theme.Hover : Theme.Subtle);
                }
                if (r.Current)
                {
                    float bw = Math.Max(2f, Gfx.S(this, 3));
                    Gfx.FillRound(g, new RectangleF(Gfx.S(this, 4), rr.Top + Gfx.S(this, 10), bw, rh - Gfx.S(this, 20)),
                        bw / 2f, Theme.Accent);
                }

                // chevron
                int chev = Gfx.S(this, 18);
                RectangleF cbox = new RectangleF(padL + Gfx.S(this, 8), head.Top + (rh - chev) / 2f, chev, chev);
                IconPainter.Draw(g, IconKind.ChevronDown, cbox, Theme.ForeMuted, Math.Max(1.2f, Gfx.S(this, 1.6f)),
                    expanded.Contains(r.Id) ? 180f : 0f);

                // name + badges: measure badges first, reserve their area and
                // keep the three-dot button clear on the right.
                int nameX = Gfx.S(this, 40);
                int nameW = Math.Max(0, Width - nameX - Gfx.S(this, DotsW) - padR - Gfx.S(this, 20));
                int badgeRight = DotsRectDevice(i).X - Gfx.S(this, 8);
                int minName = Gfx.S(this, 56);
                Rectangle nameRect = new Rectangle(nameX, head.Top + Gfx.S(this, 9), nameW, Gfx.S(this, 22));
                int nameWidth = i < nameWidths.Count ? nameWidths[i] : 0;
                int totalBadge = 0;
                for (int bi = 0; bi < r.Badges.Count; bi++)
                {
                    int bwOnly = CachedBadgeWidth(i, bi, r.Badges[bi]);
                    if (bwOnly <= 0) continue;
                    if (totalBadge > 0) totalBadge += Gfx.S(this, 6);
                    totalBadge += bwOnly;
                }
                int avail = Math.Max(0, badgeRight - nameX);
                int reserve = totalBadge > 0
                    ? Math.Min(totalBadge, Math.Max(0, avail - minName - Gfx.S(this, 8))) : 0;
                int maxName = Math.Min(nameW, Math.Max(0, Math.Min(nameWidth + 2,
                    avail - reserve - (reserve > 0 ? Gfx.S(this, 8) : 0))));
                maxName = Math.Max(0, maxName);
                Gfx.Text(g, r.Name ?? "", nameFont, Theme.Fore, new Rectangle(nameX, nameRect.Y, maxName, nameRect.Height),
                    Gfx.Ellipsis(Gfx.LeftMid));
                int bx = nameX + maxName + Gfx.S(this, 8);
                int by = head.Top + Gfx.S(this, 10);
                for (int bi = 0; bi < r.Badges.Count; bi++)
                {
                    SceneBadge badge = r.Badges[bi];
                    bool warn = badge.Kind == SceneBadgeKind.Warn;
                    bool cur = badge.Kind == SceneBadgeKind.Current;
                    bool emphasize = warn || cur;
                    int bwOnly = CachedBadgeWidth(i, bi, badge);
                    if (bwOnly <= 0) continue;
                    if (bx + bwOnly > badgeRight) break;
                    Color back = warn ? Theme.WarnSoft : (cur ? Theme.AccentSoft : Theme.Subtle);
                    Color fore = warn ? Theme.Warn : (cur ? Theme.AccentText : Theme.ForeMuted);
                    int drawn = (int)DrawBadge(g, this, badge.Text, bwOnly, bx, by, back, fore, emphasize);
                    bx += drawn;
                }

                // trigger summary
                Gfx.Text(g, r.TriggerSummary ?? "", subFont, Theme.ForeMuted,
                    new Rectangle(nameX, head.Top + Gfx.S(this, 33), Math.Max(0, Width - nameX - padR - Gfx.S(this, DotsW) - Gfx.S(this, 14)), Gfx.S(this, 18)),
                    Gfx.Ellipsis(Gfx.LeftMid));

                // three-dot button (always visible)
                Rectangle dotsRc = DotsRectDevice(i);
                if (i == hotDots || (Focused && kb && i == focusRow))
                {
                    Gfx.FillRound(g, new RectangleF(dotsRc.X, dotsRc.Y, dotsRc.Width, dotsRc.Height),
                        Gfx.S(this, Theme.RadBtnSm), i == hotDots ? Theme.Selected : Theme.Subtle);
                }
                float dr = Math.Max(1.6f, Gfx.S(this, 1.8f));
                float cx = dotsRc.X + dotsRc.Width / 2f;
                float cy = dotsRc.Y + dotsRc.Height / 2f;
                using (SolidBrush sb = new SolidBrush(Theme.ForeMuted))
                {
                    g.FillEllipse(sb, cx - dr, cy - Gfx.S(this, 6) - dr, dr * 2, dr * 2);
                    g.FillEllipse(sb, cx - dr, cy - dr, dr * 2, dr * 2);
                    g.FillEllipse(sb, cx - dr, cy + Gfx.S(this, 6) - dr, dr * 2, dr * 2);
                }

                if (expanded.Contains(r.Id))
                {
                    int y = head.Bottom + Gfx.S(this, 8);
                    int labelW = Gfx.S(this, LabelW);
                    int textX = Gfx.S(this, DetailPadX) + labelW + Gfx.S(this, 8);
                    int textW = Math.Max(Gfx.S(this, 40), Width - textX - Gfx.S(this, 16));
                    Font lf = Theme.UiFont(Theme.FsSub, Theme.WeightRegular, dpi);
                    List<int> lineHs = i < designLineHeights.Count ? designLineHeights[i] : null;
                    for (int li = 0; li < r.Details.Count; li++)
                    {
                        SceneDetailLine line = r.Details[li];
                        int lhDesign = lineHs != null && li < lineHs.Count
                            ? lineHs[li] : MeasureLineHDesign(line, 684);
                        int lh = Gfx.S(this, lhDesign);
                        Color lc = line.Warn ? Theme.Warn : Theme.ForeMuted;
                        Color tc = line.Warn ? Theme.Warn : Theme.Fore;
                        Gfx.Text(g, line.Label ?? "", lf, lc,
                            new Rectangle(Gfx.S(this, DetailPadX), y, labelW, lh), Gfx.LeftTop);
                        Gfx.Text(g, line.Text ?? "", lf, tc,
                            new Rectangle(textX, y + Gfx.S(this, 1), textW, lh), Gfx.LeftTop);
                        y += lh;
                    }
                }

                if (i < rows.Count - 1)
                {
                    int sepY = rr.Bottom - 1;
                    Gfx.Line(g, Gfx.S(this, 10), sepY, Width - Gfx.S(this, 10), sepY, Theme.Border, 1f);
                }
            }

            if (Focused && kb && focusRow >= 0 && focusRow < rowTops.Count)
            {
                Gfx.FocusRing(g, new RectangleF(2, rowTops[focusRow] + 2, Math.Max(0, Width - 4), rowHeights[focusRow] - 4),
                    Gfx.S(this, Theme.RadBtnSm), this);
            }
        }
    }

    // Small self-drawn popup menu with disabled-item support. Same look and
    // behavior as ResetMenuForm, extended to several rows. Clicking outside
    // or pressing Esc closes it; the owner receives no focus steal beyond
    // the popup's own activation.
    internal sealed class SceneMenuForm : Form, IThemed
    {
        private readonly List<SceneList.MenuItem> items;
        private int hot = -1;
        private int tipRow = -1;
        private HoverTip tip;
        private int openedAt;
        private bool laidOut;

        public SceneMenuForm(List<SceneList.MenuItem> items)
        {
            this.items = items ?? new List<SceneList.MenuItem>();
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
            int padX = Gfx.S(this, 14);
            int rowH = Gfx.S(this, Theme.MenuItemH);
            Font f = Theme.UiFont(this, Theme.FsSub);
            int w = Gfx.S(this, 130);
            foreach (SceneList.MenuItem it in items)
            {
                Size m = TextRenderer.MeasureText(it.Text ?? "", f, new Size(10000, 0),
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                w = Math.Max(w, m.Width + padX * 2);
            }
            int h = items.Count * rowH + Gfx.S(this, 8);
            Rectangle wa = Screen.FromPoint(at).WorkingArea;
            int x = at.X, y = at.Y;
            if (x + w > wa.Right) x = wa.Right - w;
            if (x < wa.Left) x = wa.Left;
            if (y + h > wa.Bottom) y = at.Y - h;
            if (y < wa.Top) y = wa.Top;
            Bounds = new Rectangle(x, y, w, h);
            laidOut = true;
            Show();
            Activate();
            openedAt = Environment.TickCount;
        }

        public void ApplyTheme() { Invalidate(); }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (unchecked(Environment.TickCount - openedAt) < 200) return;
            HideItemTip();
            Close();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int rowH = Gfx.S(this, Theme.MenuItemH);
            int pad = Gfx.S(this, 4);
            int row = -1;
            if (e.X >= 0 && e.X < Width && e.Y >= pad && e.Y < Height - pad)
            {
                int i = (e.Y - pad) / rowH;
                if (i >= 0 && i < items.Count) row = i;
            }
            int idx = row >= 0 && items[row].Enabled ? row : -1;
            if (idx != hot) { hot = idx; Invalidate(); }
            if (row != tipRow)
            {
                tipRow = row;
                if (row >= 0 && !string.IsNullOrEmpty(items[row].Tooltip))
                    ShowItemTip(row, items[row].Tooltip);
                else
                    HideItemTip();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hot != -1) { hot = -1; Invalidate(); }
            tipRow = -1;
            HideItemTip();
        }

        private void ShowItemTip(int index, string text)
        {
            if (index < 0 || index >= items.Count || string.IsNullOrEmpty(text)) return;
            int pad = Gfx.S(this, 4);
            int rowH = Gfx.S(this, Theme.MenuItemH);
            Rectangle rc = RectangleToScreen(new Rectangle(0, pad + index * rowH, Width, rowH));
            if (tip == null) tip = new HoverTip();
            tip.ShowHint(text, rc, this);
        }

        private void HideItemTip()
        {
            if (tip != null) tip.HideHint();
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

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            HideItemTip();
            int rowH = Gfx.S(this, Theme.MenuItemH);
            int pad = Gfx.S(this, 4);
            int row = e.Y >= pad && e.Y < Height - pad ? (e.Y - pad) / rowH : -1;
            if (row < 0 || row >= items.Count) row = -1;
            tipRow = row;
            if (e.Button != MouseButtons.Left) { Close(); return; }
            int i = row;
            if (i >= 0 && items[i].Enabled) Choose(i);
            else if (i < 0) Close();
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            Keys code = keyData & Keys.KeyCode;
            HideItemTip();
            tipRow = -1;
            if (code == Keys.Escape) { Close(); return true; }
            if (code == Keys.Down || code == Keys.Up)
            {
                int start = hot < 0 ? (code == Keys.Down ? items.Count : -1) : hot;
                for (int n = 0; n < items.Count; n++)
                {
                    start = (start + (code == Keys.Down ? 1 : -1) + items.Count) % items.Count;
                    if (items[start].Enabled) { hot = start; Invalidate(); break; }
                }
                return true;
            }
            if (code == Keys.Enter || code == Keys.Space)
            {
                int pick = hot;
                if (pick < 0)
                {
                    for (int i = 0; i < items.Count; i++) if (items[i].Enabled) { pick = i; break; }
                }
                if (pick >= 0) Choose(pick);
                return true;
            }
            return base.ProcessDialogKey(keyData);
        }

        private void Choose(int i)
        {
            SceneList.MenuItem it = i >= 0 && i < items.Count ? items[i] : null;
            if (it == null || !it.Enabled) return;
            Action a = it.Chosen;
            HideItemTip();
            Close();
            if (a != null) a();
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
            int pad = Gfx.S(this, 4);
            int rowH = Gfx.S(this, Theme.MenuItemH);
            Font f = Theme.UiFont(this, Theme.FsSub);
            for (int i = 0; i < items.Count; i++)
            {
                Rectangle row = new Rectangle(pad, pad + i * rowH, Math.Max(0, Width - pad * 2), rowH);
                if (i == hot && items[i].Enabled)
                    Gfx.FillRound(g, row, Gfx.S(this, Theme.RadInput), Theme.MenuHover);
                Color c = items[i].Enabled ? Theme.MenuFore : Theme.DisabledText;
                Rectangle tr = new Rectangle(row.X + Gfx.S(this, 10), row.Y, row.Width - Gfx.S(this, 20), row.Height);
                Gfx.Text(g, items[i].Text ?? "", f, c, tr, Gfx.Ellipsis(Gfx.LeftMid));
            }
        }
    }
}
