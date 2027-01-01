using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace WallpaperChanger
{
    // Per-monitor wallpaper-source picker. A checkbox list of the enabled
    // sources; each toggle binds/unbinds immediately (no OK needed, 完成 only
    // closes). Ticking nothing means "follow the global pool": every enabled
    // source, which is how the app behaved before this binding existed.
    internal sealed class DisplaySourceOption
    {
        public string Token = "";
        public string Title = "";
        public string Description = "";
    }

    // Everything the picker needs to show and apply a monitor binding. The
    // display page builds one against Config (writes back and saves); the
    // scene form builds one against its snapshot draft (only updates draft).
    internal sealed class DisplaySourceContext
    {
        public string MonitorLabel = "";
        public List<DisplaySourceOption> Options = new List<DisplaySourceOption>();
        public List<string> Bound = new List<string>();
        public Action<List<string>> Apply;
    }

    internal sealed class DisplaySourceForm : Form, IThemed
    {
        private const int DesignW = 520;
        private const int RowDesignH = 66;
        private const int RowGap = 8;
        private const int MaxVisibleRows = 6;

        private readonly DisplaySourceContext context;
        private readonly List<string> tokens = new List<string>();
        private readonly List<CloudPickRow> rows = new List<CloudPickRow>();

        private KitLabel lblTitle;
        private KitLabel lblNote;
        private Rule ruleTop;
        private Rule ruleFoot;
        private FlatButton btnDone;
        private bool laidOut;
        private int listTop;
        private int viewportH;
        private int visibleRows;
        private int scrollOffset;

        public DisplaySourceForm(string monitorId, string monitorLabel, Action changed)
            : this(BuildConfigContext(monitorId, monitorLabel, changed))
        {
        }

        internal static DisplaySourceContext BuildConfigContext(string monitorId,
            string monitorLabel, Action changed)
        {
            DisplaySourceContext ctx = new DisplaySourceContext();
            ctx.MonitorLabel = monitorLabel ?? "";
            ctx.Bound = Config.GetMonitorSources(monitorId ?? "");
            foreach (string folder in Config.EnabledFolders())
            {
                ctx.Options.Add(new DisplaySourceOption
                {
                    Token = folder,
                    Title = MainForm.SourceName(folder),
                    Description = ""
                });
            }
            foreach (CloudSourceConfig cs in Config.CloudSources)
            {
                if (cs == null || !cs.Enabled || string.IsNullOrEmpty(cs.Id)) continue;
                ctx.Options.Add(new DisplaySourceOption
                {
                    Token = Config.CloudBindingToken(cs.Id),
                    Title = cs.DisplayName(),
                    Description = CloudRowDescription(cs)
                });
            }
            string mid = monitorId ?? "";
            ctx.Apply = delegate (List<string> selected)
            {
                Config.SetMonitorSources(mid, selected);
                if (Config.Save() && changed != null) changed();
            };
            return ctx;
        }

        internal DisplaySourceForm(DisplaySourceContext context)
        {
            this.context = context ?? new DisplaySourceContext();
            Text = Loc.T("disp.bind.title");
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.Surface;
            Font = Theme.UiFont(this, Theme.FsBodySm);
            BuildUi();
            Theme.ApplyTo(this);
        }

        public void ApplyTheme()
        {
            BackColor = Theme.Surface;
            ForeColor = Theme.Fore;
            Invalidate();
        }

        // Where the form sits once its real size is known (LayoutUi runs on
        // load): centred over the window that opened it, clamped to the screen.
        public void CenterOver(Form owner)
        {
            int w = Width > 0 ? Width : S(DesignW);
            int h = Height > 0 ? Height : S(200);
            Rectangle wa = Screen.FromRectangle(owner != null ? owner.Bounds : Bounds).WorkingArea;
            int x = owner != null ? owner.Bounds.X + (owner.Bounds.Width - w) / 2
                : wa.Left + (wa.Width - w) / 2;
            int y = owner != null ? owner.Bounds.Y + (owner.Bounds.Height - h) / 2
                : wa.Top + (wa.Height - h) / 2;
            if (x < wa.Left) x = wa.Left;
            if (y < wa.Top) y = wa.Top;
            if (x + w > wa.Right) x = wa.Right - w;
            if (y + h > wa.Bottom) y = wa.Bottom - h;
            Location = new Point(x, y);
        }

        private int S(float v)
        {
            int dpi = DeviceDpi > 0 ? DeviceDpi : 96;
            return (int)Math.Round(v * dpi / 96f);
        }

        private KitLabel MakeLabel(LabelStyle style, bool muted, bool wrap)
        {
            KitLabel l = new KitLabel();
            l.Style = style;
            l.Muted = muted;
            l.Wrap = wrap;
            return l;
        }

        private void BuildUi()
        {
            lblTitle = MakeLabel(LabelStyle.BodyBold, false, false);
            lblTitle.Text = Loc.F("disp.bind.form.title", context.MonitorLabel);
            Controls.Add(lblTitle);

            lblNote = MakeLabel(LabelStyle.CardNote, true, true);
            Controls.Add(lblNote);
            FocusWindowDrag.Attach(this, this, lblTitle, lblNote);

            ruleTop = new Rule();
            Controls.Add(ruleTop);
            ruleFoot = new Rule();
            Controls.Add(ruleFoot);

            btnDone = new FlatButton();
            btnDone.Kind = BtnKind.Primary;
            btnDone.Text = Loc.T("disp.bind.form.done");
            btnDone.Click += delegate { Close(); };
            btnDone.KeyDown += delegate (object sender, KeyEventArgs ke)
            {
                if (ke.KeyCode == Keys.Up || ke.KeyCode == Keys.Down)
                {
                    MoveFocus(ke.KeyCode == Keys.Down ? 1 : -1);
                    ke.Handled = true;
                }
            };
            Controls.Add(btnDone);

            List<string> bound = context.Bound ?? new List<string>();
            foreach (DisplaySourceOption opt in context.Options)
            {
                if (opt == null || string.IsNullOrEmpty(opt.Token)) continue;
                CloudPickRow row = new CloudPickRow(opt.Title, opt.Description, "");
                row.ShowCheck = true;
                row.Checked = Contains(bound, opt.Token);
                row.Activated += delegate
                {
                    row.Checked = !row.Checked;
                    ApplySelection();
                };
                row.KeyDown += delegate (object sender, KeyEventArgs ke)
                {
                    if (ke.KeyCode == Keys.Up || ke.KeyCode == Keys.Down)
                    {
                        MoveFocus(ke.KeyCode == Keys.Down ? 1 : -1);
                        ke.Handled = true;
                    }
                };
                tokens.Add(opt.Token);
                rows.Add(row);
                Controls.Add(row);
            }
            lblNote.Text = Loc.T(rows.Count == 0 ? "disp.bind.empty" : "disp.bind.form.note");
        }

        internal static string CloudRowDescription(CloudSourceConfig cs)
        {
            List<string> labels = new List<string>();
            string tags = CloudTopics.Normalize(cs.Tags);
            if (tags.Length > 0)
            {
                foreach (string t in tags.Split(' '))
                {
                    if (t.Length == 0) continue;
                    labels.Add(CloudTopics.Label(t));
                }
            }
            if (labels.Count == 0) return Loc.T("disp.bind.cloud.desc");
            string sep = Loc.Language == Loc.En ? ", " : "、";
            return string.Join(sep, labels.ToArray());
        }

        private static bool Contains(List<string> list, string value)
        {
            foreach (string s in list)
            {
                if (string.Equals(s, value, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        // The checked rows are the binding. Sources that are currently disabled
        // (or missing from the list) keep whatever binding they already had, so
        // turning a source back on in the sources page restores it.
        private void ApplySelection()
        {
            List<string> selected = new List<string>();
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].Checked) selected.Add(tokens[i]);
            }
            List<string> bound = context.Bound ?? new List<string>();
            foreach (string old in bound)
            {
                if (old == null) continue;
                if (!Contains(tokens, old) && !Contains(selected, old)) selected.Add(old);
            }
            if (context.Apply != null) context.Apply(selected);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            LayoutUi();
            CenterOver(Owner);
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            if (laidOut) LayoutUi();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Activate();
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].Visible && rows[i].Enabled && rows[i].CanFocus)
                {
                    rows[i].Focus();
                    return;
                }
            }
            if (btnDone != null && btnDone.CanFocus) btnDone.Focus();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Gfx.Line(g, 0.5f, 0.5f, Width - 0.5f, 0.5f, Theme.Border, 1f);
            Gfx.Line(g, Width - 0.5f, 0.5f, Width - 0.5f, Height - 0.5f, Theme.Border, 1f);
            Gfx.Line(g, 0.5f, Height - 0.5f, Width - 0.5f, Height - 0.5f, Theme.Border, 1f);
            Gfx.Line(g, 0.5f, 0.5f, 0.5f, Height - 0.5f, Theme.Border, 1f);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            HandleMouseWheel(e.Delta);
        }

        protected internal override bool HandleMouseWheel(int delta)
        {
            if (rows.Count <= visibleRows) return false;
            int next = scrollOffset + (delta < 0 ? 1 : -1);
            if (next < 0) next = 0;
            if (next > rows.Count - visibleRows) next = rows.Count - visibleRows;
            if (next == scrollOffset) return true;
            scrollOffset = next;
            LayoutRows();
            return true;
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            Keys code = keyData & Keys.KeyCode;
            if (code == Keys.Escape)
            {
                Close();
                return true;
            }
            if (code == Keys.Enter)
            {
                FocusedRowActivate();
                return true;
            }
            if (code == Keys.Up || code == Keys.Down)
            {
                MoveFocus(code == Keys.Down ? 1 : -1);
                return true;
            }
            if (code == Keys.Tab)
            {
                MoveFocus((keyData & Keys.Shift) == Keys.Shift ? -1 : 1);
                return true;
            }
            return base.ProcessDialogKey(keyData);
        }

        private void FocusedRowActivate()
        {
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].Focused) { rows[i].Checked = !rows[i].Checked; ApplySelection(); return; }
            }
            btnDone.PerformClick();
        }

        private void MoveFocus(int step)
        {
            List<Control> order = new List<Control>();
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].Enabled) order.Add(rows[i]);
            }
            if (btnDone.Visible && btnDone.Enabled) order.Add(btnDone);
            if (order.Count == 0) return;
            int at = -1;
            for (int i = 0; i < order.Count; i++)
            {
                if (order[i].Focused) { at = i; break; }
            }
            int next = at < 0 ? (step < 0 ? order.Count - 1 : 0)
                : (at + step + order.Count) % order.Count;
            Control target = order[next];
            for (int i = 0; i < rows.Count; i++)
            {
                if (!object.ReferenceEquals(rows[i], target)) continue;
                EnsureRowVisible(i);
                break;
            }
            target.Focus();
        }

        private void EnsureRowVisible(int index)
        {
            if (index < 0 || index >= rows.Count) return;
            if (rows.Count <= visibleRows) return;
            if (index < scrollOffset) scrollOffset = index;
            else if (index >= scrollOffset + visibleRows) scrollOffset = index - visibleRows + 1;
            if (scrollOffset < 0) scrollOffset = 0;
            if (scrollOffset > rows.Count - visibleRows) scrollOffset = rows.Count - visibleRows;
            LayoutRows();
        }

        private void LayoutUi()
        {
            if (!IsHandleCreated) return;
            laidOut = true;
            int w = S(DesignW);
            int innerW = Math.Max(0, w - S(56));
            lblTitle.SetBounds(S(28), S(18), innerW, S(26));
            lblNote.SetBounds(S(28), S(46), innerW, S(56));
            ruleTop.SetBounds(S(28), S(108), innerW, S(1));
            listTop = S(120);

            int rowH = S(RowDesignH);
            int gap = S(RowGap);
            visibleRows = Math.Min(Math.Max(rows.Count, 1), MaxVisibleRows);
            viewportH = visibleRows * rowH + (visibleRows - 1) * gap;

            LayoutRows();

            int footY = listTop + viewportH + S(16);
            ruleFoot.SetBounds(S(28), footY, innerW, S(1));
            btnDone.SetBounds(w - S(28) - S(120), footY + S(12), S(120), S(38));
            int h = footY + S(12) + S(38) + S(18);
            if (Width != w || Height != h) Size = new Size(w, h);
        }

        private void LayoutRows()
        {
            if (!IsHandleCreated) return;
            int innerW = Math.Max(0, S(DesignW) - S(56));
            int rowH = S(RowDesignH);
            int gap = S(RowGap);
            int bottom = listTop + viewportH;
            for (int i = 0; i < rows.Count; i++)
            {
                int y = listTop + (i - scrollOffset) * (rowH + gap);
                bool fits = i >= scrollOffset && i < scrollOffset + visibleRows;
                rows[i].SetBounds(S(28), y, innerW, rowH);
                rows[i].Visible = fits && y + rowH <= bottom;
            }
            Invalidate();
        }
    }
}
