using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace SideCompare
{
    public sealed class GridCol
    {
        public string Title; public int Width; public bool Right, Fill;
        /// <summary>A sample makes the column wide enough for a value like it, whatever the font.</summary>
        public GridCol(string title, int width, bool right = false, bool fill = false, string sample = "") { Title = title; Width = Math.Max(Theme.S(width), TextRenderer.MeasureText(sample, Theme.Ui).Width + Theme.S(9)); Right = right; Fill = fill; }
    }

    public sealed class GridRow
    {
        public int Depth;
        public bool CanExpand, Expanded, Heading;
        public object Tag;
        public string[][] Cells;        // one array per side, or null where the side has nothing
        public Color?[] Colors;         // text colour per side
        public bool[] Diff;             // highlighted columns
        public string[] Icons;          // small icon name per side
        public string Mid; public Color MidColor;
        public bool Tint;               // difference background
        public bool Differs;            // a stop for next and previous difference
    }

    /// <summary>Virtual grid that shows aligned rows for two or more sides, with a status column between two sides.</summary>
    public sealed class PairGrid : Control, IThemed
    {
        public List<GridRow> Rows = new List<GridRow>();
        public GridCol[] Cols = new GridCol[0];
        public string[] SideTitles;
        /// <summary>Column titles for one side, where they differ from the shared ones.</summary>
        public readonly Dictionary<int, string[]> OwnTitles = new Dictionary<int, string[]>();
        public string EmptyText = "";
        readonly int sides; int top, left, focus = -1, anchor = -1;
        readonly HashSet<int> selected = new HashSet<int>();
        readonly ScrollStrip vbar = new ScrollStrip(true), hbar = new ScrollStrip(false);
        public int ActiveSide;
        public event Action<int> RowActivated, Toggled, MidClicked;
        public event Action SelectionChanged;
        public event Action<int> ColumnClicked;

        public PairGrid(int sides)
        {
            this.sides = sides;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.Opaque, true);
            TabStop = true; Font = Theme.Ui; AccessibleRole = AccessibleRole.Table;
            Controls.Add(vbar); Controls.Add(hbar);
            vbar.Scrolled += delegate { top = vbar.Value; Invalidate(); };
            hbar.Scrolled += delegate { left = hbar.Value; Invalidate(); };
        }

        public void ThemeChanged() { Invalidate(); }
        public static int RowH { get { return Theme.S(20); } }
        int HeadH { get { return Theme.S(22) + (SideTitles != null ? Theme.S(20) : 0); } }
        int MidW { get { return sides == 2 ? Theme.S(30) : 0; } }
        int BodyW { get { return Math.Max(1, Width - ScrollStrip.Thick); } }
        int SideW { get { return Math.Max(1, (BodyW - MidW - (sides > 2 ? (sides - 1) * Theme.S(4) : 0)) / sides); } }
        int SideX(int s) { return s * (SideW + (sides == 2 ? MidW : Theme.S(4))); }
        int PageRows { get { return Math.Max(1, (Height - HeadH - (hbar.Visible ? ScrollStrip.Thick : 0)) / RowH); } }
        public int FocusRow { get { return focus; } }
        public int Count { get { return Rows.Count; } }

        int[] Widths()
        {
            int[] w = Cols.Select(c => c.Width).ToArray();
            int fill = Array.FindIndex(Cols, c => c.Fill), total = w.Sum();
            if (fill >= 0) w[fill] = Math.Max(Theme.S(120), SideW - (total - w[fill]));
            return w;
        }

        /// <summary>Replaces the rows, keeping the selection for rows whose tags survive.</summary>
        public void SetRows(List<GridRow> rows)
        {
            HashSet<object> tags = new HashSet<object>(selected.Where(i => i < Rows.Count && Rows[i].Tag != null).Select(i => Rows[i].Tag));
            object focusTag = focus >= 0 && focus < Rows.Count ? Rows[focus].Tag : null;
            Rows = rows; selected.Clear(); focus = -1;
            for (int i = 0; i < rows.Count; i++)
            {
                object t = rows[i].Tag;
                if (t == null) continue;
                if (tags.Contains(t)) selected.Add(i);
                if (focusTag != null && focusTag.Equals(t)) focus = i;
            }
            anchor = focus;
            PerformLayout(); Invalidate();
            if (SelectionChanged != null) SelectionChanged();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            int t = ScrollStrip.Thick, total = Widths().Sum();
            hbar.Visible = total > SideW + 2;
            int bottom = hbar.Visible ? t : 0;
            vbar.SetBounds(Width - t, HeadH, t, Math.Max(0, Height - HeadH - bottom)); hbar.SetBounds(0, Height - t, Math.Max(0, Width - t), t);
            vbar.Set(top, Rows.Count, PageRows); top = vbar.Value;
            hbar.Set(hbar.Visible ? left : 0, total, SideW); left = hbar.Value;
        }

        // ---- selection ----

        public IEnumerable<GridRow> SelectedRows { get { return selected.OrderBy(i => i).Select(i => Rows[i]); } }
        public int SelectedCount { get { return selected.Count; } }
        public void SelectOnly(int row) { MoveFocus(row, false, false); }
        public void SelectAll() { selected.Clear(); for (int i = 0; i < Rows.Count; i++) if (!Rows[i].Heading) selected.Add(i); Changed(); }
        void Changed() { Invalidate(); if (SelectionChanged != null) SelectionChanged(); }

        void MoveFocus(int row, bool extend, bool keep)
        {
            if (Rows.Count == 0) return;
            row = Math.Max(0, Math.Min(Rows.Count - 1, row));
            focus = row;
            if (extend && anchor >= 0)
            {
                if (!keep) selected.Clear();
                for (int i = Math.Min(anchor, row); i <= Math.Max(anchor, row); i++) selected.Add(i);
            }
            else if (keep) { if (!selected.Remove(row)) selected.Add(row); anchor = row; }
            else { selected.Clear(); selected.Add(row); anchor = row; }
            if (row < top) top = row; else if (row >= top + PageRows) top = row - PageRows + 1;
            vbar.Set(top, Rows.Count, PageRows); top = vbar.Value;
            Changed();
        }

        /// <summary>Moves to the next row accepted by the test. Returns false when there is none.</summary>
        public bool Find(int direction, Func<GridRow, bool> test)
        {
            for (int i = focus + direction; i >= 0 && i < Rows.Count; i += direction) if (test(Rows[i])) { MoveFocus(i, false, false); return true; }
            return false;
        }

        protected override bool IsInputKey(Keys k)
        {
            switch (k & Keys.KeyCode) { case Keys.Up: case Keys.Down: case Keys.Left: case Keys.Right: case Keys.Enter: return (k & Keys.Alt) == 0; }
            return base.IsInputKey(k);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled || e.Alt || Rows.Count == 0) return;
            GridRow r = focus >= 0 ? Rows[focus] : null;
            e.Handled = true;
            switch (e.KeyCode)
            {
                case Keys.Up: MoveFocus(focus - 1, e.Shift, false); break;
                case Keys.Down: MoveFocus(focus + 1, e.Shift, false); break;
                case Keys.PageUp: MoveFocus(focus - PageRows, e.Shift, false); break;
                case Keys.PageDown: MoveFocus(focus + PageRows, e.Shift, false); break;
                case Keys.Home: MoveFocus(0, e.Shift, false); break;
                case Keys.End: MoveFocus(Rows.Count - 1, e.Shift, false); break;
                case Keys.Left:
                    if (r != null && r.CanExpand && r.Expanded) Toggle(focus);
                    else if (r != null && r.Depth > 0) { int i = focus; while (i > 0 && Rows[i].Depth >= r.Depth) i--; MoveFocus(i, false, false); }
                    break;
                case Keys.Right: if (r != null && r.CanExpand && !r.Expanded) Toggle(focus); else if (r != null && r.CanExpand) MoveFocus(focus + 1, false, false); break;
                case Keys.Enter: if (focus >= 0 && RowActivated != null) RowActivated(focus); break;
                case Keys.Tab: e.Handled = false; break;
                default: e.Handled = false; break;
            }
        }

        void Toggle(int row) { if (Toggled != null) Toggled(row); }

        // ---- mouse ----

        int RowAt(int y) { if (y < HeadH) return -1; int r = top + (y - HeadH) / RowH; return r < Rows.Count ? r : -1; }
        int SideAt(int x) { for (int s = sides - 1; s > 0; s--) if (x >= SideX(s)) return s; return 0; }

        /// <summary>The column under a point of the grid, or -1.</summary>
        public int ColumnAt(int x)
        {
            int[] w = Widths(); x = x - SideX(SideAt(x)) + left;
            for (int i = 0; i < w.Length; i++) { if (x < w[i]) return i; x -= w[i]; }
            return -1;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus(); base.OnMouseDown(e);
            if (e.Y < HeadH) { int c = ColumnAt(e.X); if (c >= 0 && ColumnClicked != null) ColumnClicked(c); return; }
            int row = RowAt(e.Y); ActiveSide = SideAt(e.X);
            if (row < 0) { if (selected.Count > 0) { selected.Clear(); Changed(); } return; }
            if (e.Button == MouseButtons.Right) { if (!selected.Contains(row)) MoveFocus(row, false, false); return; }
            GridRow r = Rows[row];
            int x = e.X - SideX(ActiveSide) + left;
            if (sides == 2 && ActiveSide == 0 && e.X >= SideW && MidClicked != null) { MoveFocus(row, false, false); MidClicked(row); return; }
            if (r.CanExpand && x >= r.Depth * Theme.S(16) && x < r.Depth * Theme.S(16) + Theme.S(18)) { Toggle(row); return; }
            MoveFocus(row, (ModifierKeys & Keys.Shift) != 0, (ModifierKeys & Keys.Control) != 0);
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            int row = RowAt(e.Y);
            if (row < 0 || e.Button != MouseButtons.Left) return;
            if (Rows[row].CanExpand && e.X - SideX(SideAt(e.X)) + left < Rows[row].Depth * Theme.S(16) + Theme.S(18)) return;
            if (RowActivated != null) RowActivated(row);
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            HandledMouseEventArgs h = e as HandledMouseEventArgs; if (h != null) h.Handled = true;
            if ((ModifierKeys & Keys.Shift) != 0 && hbar.Visible) { hbar.Set(left - Math.Sign(e.Delta) * Theme.S(60), Widths().Sum(), SideW); left = hbar.Value; }
            else { vbar.Set(top - Math.Sign(e.Delta) * Math.Max(1, Math.Abs(e.Delta) * SystemInformation.MouseWheelScrollLines / 120), Rows.Count, PageRows); top = vbar.Value; }
            Invalidate();
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); if (focus < 0 && Rows.Count > 0) { focus = 0; anchor = 0; } Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        // ---- painting ----

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.Clear(Theme.Editor);
            int[] w = Widths(); int sideW = SideW, y0 = HeadH, bodyH = Height - (hbar.Visible ? ScrollStrip.Thick : 0);
            for (int s = 0; s < sides; s++)
            {
                g.SetClip(new Rectangle(SideX(s), 0, sideW, bodyH));
                int x = SideX(s) - left, hy = 0;
                Theme.Fill(g, Theme.Panel, new Rectangle(SideX(s), 0, sideW, y0));
                if (SideTitles != null) { Theme.Write(g, SideTitles[s], Theme.UiBold, Theme.Text, new Rectangle(SideX(s) + Theme.S(4), 0, sideW - Theme.S(4), Theme.S(20))); hy = Theme.S(20); }
                for (int c = 0; c < Cols.Length; c++)
                {
                    Theme.Write(g, OwnTitles.ContainsKey(s) ? OwnTitles[s][c] : Cols[c].Title, Font, Theme.Dim, new Rectangle(x + Theme.S(4), hy, w[c] - Theme.S(8), Theme.S(22)), Cols[c].Right ? TextFormatFlags.Right : TextFormatFlags.Left);
                    x += w[c]; Theme.Fill(g, Theme.Border, new Rectangle(x - 1, hy + Theme.S(4), 1, Theme.S(14)));
                }
            }
            g.ResetClip();
            if (sides == 2) Theme.Fill(g, Theme.Panel, new Rectangle(sideW, 0, MidW, y0));

            if (Rows.Count == 0 && EmptyText.Length > 0)
                TextRenderer.DrawText(g, EmptyText, Theme.UiLarge, new Rectangle(Theme.S(20), y0 + Theme.S(30), BodyW - Theme.S(40), Theme.S(90)), Theme.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);

            for (int i = top; i < Rows.Count && y0 + (i - top) * RowH < bodyH; i++)
            {
                GridRow r = Rows[i]; int y = y0 + (i - top) * RowH; bool sel = selected.Contains(i);
                Rectangle band = new Rectangle(0, y, BodyW, RowH);
                if (r.Heading) Theme.Fill(g, Theme.Panel, band);
                else if (r.Tint)
                    for (int s = 0; s < sides; s++)
                    {
                        Rectangle part = new Rectangle(SideX(s), y, sideW, RowH);
                        if (r.Cells[s] == null) Theme.FillGap(g, part); else Theme.Fill(g, Theme.DiffBack, part);
                    }
                if (sel) Theme.Fill(g, Focused ? Theme.Select : Theme.SelectDim, band);
                for (int s = 0; s < sides; s++) PaintSide(g, r, s, y, w, sideW, sel, bodyH, y0);
                g.SetClip(new Rectangle(0, y0, BodyW, bodyH - y0));
                if (sides == 2 && r.Mid != null) Theme.Write(g, r.Mid, Theme.UiBold, r.MidColor, new Rectangle(sideW, y, MidW, RowH), TextFormatFlags.HorizontalCenter);
                if (i == focus && Focused) Theme.Box(g, Theme.Accent, band);
                g.ResetClip();
            }
            Theme.Fill(g, Theme.Border, new Rectangle(0, y0 - 1, BodyW, 1));
            if (sides == 2) { Theme.Fill(g, Theme.Border, new Rectangle(sideW, y0, 1, bodyH)); Theme.Fill(g, Theme.Border, new Rectangle(sideW + MidW - 1, y0, 1, bodyH)); }
            else for (int s = 1; s < sides; s++) Theme.Fill(g, Theme.Border, new Rectangle(SideX(s) - Theme.S(2), 0, 1, bodyH));
            Theme.Fill(g, Theme.Gutter, new Rectangle(Width - ScrollStrip.Thick, 0, ScrollStrip.Thick, y0));
            if (hbar.Visible) Theme.Fill(g, Theme.Gutter, new Rectangle(Width - ScrollStrip.Thick, bodyH, ScrollStrip.Thick, ScrollStrip.Thick));
        }

        void PaintSide(Graphics g, GridRow r, int s, int y, int[] w, int sideW, bool sel, int bodyH, int y0)
        {
            g.SetClip(Rectangle.Intersect(new Rectangle(SideX(s), y, sideW, RowH), new Rectangle(0, y0, BodyW, bodyH - y0)));
            string[] cells = r.Cells[s];
            int x = SideX(s) - left, indent = r.Depth * Theme.S(16);
            if (r.CanExpand && cells != null) DrawChevron(g, x + indent + Theme.S(9), y + RowH / 2, r.Expanded);
            if (cells == null) return;
            Color color = r.Colors != null && r.Colors[s].HasValue ? r.Colors[s].Value : Theme.Text;
            bool tree = r.CanExpand || r.Icons != null || indent > 0;
            for (int c = 0; c < Cols.Length && c < cells.Length; c++)
            {
                Rectangle cell = new Rectangle(x + Theme.S(4), y, w[c] - Theme.S(8), RowH);
                if (r.Diff != null && c < r.Diff.Length && r.Diff[c] && !sel) Theme.Fill(g, Theme.DiffMark, new Rectangle(x, y, w[c], RowH));
                if (c == 0 && tree)
                {
                    int dx = indent + Theme.S(16);
                    if (r.Icons != null && r.Icons[s] != null) { Bitmap b = Icons.Small(r.Icons[s]); g.DrawImageUnscaled(b, x + dx, y + (RowH - b.Height) / 2); dx += Theme.S(18); }
                    cell.X += dx; cell.Width -= dx;
                }
                if (cell.Width > 0 && cells[c] != null) Theme.Write(g, cells[c].Length > 500 ? cells[c].Substring(0, 500) : cells[c].Replace('\n', ' ').Replace('\r', ' '), r.Heading ? Theme.UiBold : Font, color, cell, Cols[c].Right ? TextFormatFlags.Right : TextFormatFlags.Left);
                x += w[c];
            }
        }

        static void DrawChevron(Graphics g, int x, int y, bool open)
        {
            int s = Theme.S(3);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (Pen p = new Pen(Theme.Dim, 1.4f * Theme.Scale))
                g.DrawLines(p, open ? new Point[] { new Point(x - s - 1, y - s / 2 - 1), new Point(x, y + s / 2 + 1), new Point(x + s + 1, y - s / 2 - 1) } : new Point[] { new Point(x - s / 2, y - s - 1), new Point(x + s / 2 + 1, y), new Point(x - s / 2, y + s + 1) });
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.Default;
        }
    }
}
