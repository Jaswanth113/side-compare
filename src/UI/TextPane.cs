using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace SideCompare
{
    /// <summary>A piece of text on a fixed character grid.</summary>
    public sealed class TextRun { public string Text; public int[] Dx; public int X, Y; public Color Color; public Rectangle Clip; public bool IsNumber; }

    /// <summary>
    /// Text editor surface. The owner supplies which document line each visual row shows, so two
    /// panes can stay aligned with gaps where the other side has extra lines.
    /// </summary>
    public sealed class TextPane : Control, IThemed
    {
        public readonly TextDoc Doc = new TextDoc();
        public Highlighter Syntax = Highlighter.None;
        public bool ReadOnly, ShowArrows, ArrowPointsRight, HideNumbers;
        /// <summary>Differences for a visual row. Null means the pane shows a plain document.</summary>
        public Func<int, RowKind> KindOf;
        public Func<int, List<Span>> MarksOf;
        public Func<int, Color?> BackOf;
        /// <summary>Replaces the line number, using a gutter this many characters wide.</summary>
        public Func<int, string> LabelOf;
        public int LabelCells;
        public Func<int, bool> IsCurrent, HasBreakAbove;
        /// <summary>The number of the change a row belongs to, or -1.</summary>
        public Func<int, int> SectionAt;
        public event Action Scrolled, CaretMoved, Activated, ZoomChanged;
        public event Action<int> ArrowClicked;

        int[] rowLine;             // null means row n shows line n
        int[] lineRow;
        int topRow, leftCell;
        Pos caret, anchor;
        int wantCell = -1;
        bool caretOn, dragging;
        int clicks; DateTime lastClick; Point lastPoint;
        int cw, lh, maxCells;
        Font font;
        bool[] blockState = new bool[1]; int blockValid = 1;
        readonly ScrollStrip vbar = new ScrollStrip(true), hbar = new ScrollStrip(false);
        readonly Timer blink = new Timer { Interval = 530 }, autoScroll = new Timer { Interval = 40 };

        public TextPane()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.Opaque, true);
            TabStop = true; Cursor = Cursors.IBeam; vbar.Cursor = hbar.Cursor = Cursors.Default; AccessibleRole = AccessibleRole.Text;
            Controls.Add(vbar); Controls.Add(hbar);
            vbar.Scrolled += delegate { ScrollTo(vbar.Value, leftCell); };
            hbar.Scrolled += delegate { ScrollTo(topRow, hbar.Value); };
            blink.Tick += delegate { caretOn = !caretOn; InvalidateCaret(); };
            autoScroll.Tick += delegate { DragTo(PointToClient(MousePosition)); };
            Doc.Changed += delegate(int at, int removed, int added)
            {
                blockValid = Math.Min(blockValid, at + 1);
                caret = Doc.Clamp(caret); anchor = Doc.Clamp(anchor);
                if (rowLine == null) Measure();
                Invalidate();
            };
            LoadFont();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { blink.Dispose(); autoScroll.Dispose(); font.Dispose(); }
            base.Dispose(disposing);
        }

        public void LoadFont()
        {
            if (font != null) font.Dispose();
            font = new Font(Settings.EditorFont, Settings.EditorSize);
            Size cell = Gdi.Cell(this, font);
            cw = cell.Width; lh = cell.Height + Theme.S(2);
            PerformLayout(); Measure(); Invalidate();
        }
        public void ThemeChanged() { LoadFont(); }

        // ---- rows and scrolling ----

        public int RowCount { get { return rowLine == null ? Doc.Count : rowLine.Length; } }
        public int LineAt(int row) { return row < 0 || row >= RowCount ? -1 : rowLine == null ? row : rowLine[row]; }
        /// <summary>The row that shows a line, or the row nearest to it when the line is filtered out.</summary>
        public int RowOf(int line) { return rowLine == null ? line : line < lineRow.Length ? lineRow[line] : Math.Max(0, rowLine.Length - 1); }
        public int TopRow { get { return topRow; } }
        public int LeftCell { get { return leftCell; } }
        public int PageRows { get { return Math.Max(1, TextArea.Height / lh); } }
        int PageCells { get { return Math.Max(1, TextArea.Width / cw); } }
        public int LineHeight { get { return lh; } }
        Rectangle TextArea { get { int g = GutterWidth; return new Rectangle(g, 0, Math.Max(1, Width - g - ScrollStrip.Thick), Math.Max(1, Height - ScrollStrip.Thick)); } }
        bool Numbers { get { return Settings.ShowLineNumbers && !HideNumbers; } }
        int GutterWidth
        {
            get { return (LabelOf != null ? LabelCells * cw + Theme.S(12) : Numbers ? Math.Max(3, Doc.Count.ToString().Length) * cw + Theme.S(10) : Theme.S(6)) + (ShowArrows ? Theme.S(16) : 0); }
        }

        public void SetRows(int[] rows)
        {
            rowLine = rows;
            if (rows != null)
            {
                lineRow = new int[Doc.Count];
                int row = 0, line = 0;
                for (; row < rows.Length; row++)
                    if (rows[row] >= 0) while (line <= rows[row] && line < lineRow.Length) lineRow[line++] = row;
                while (line < lineRow.Length) lineRow[line++] = Math.Max(0, rows.Length - 1);
            }
            Measure(); Invalidate();
        }

        void Measure()
        {
            maxCells = 0;
            for (int i = 0; i < Doc.Count; i++) { string s = Doc[i]; int n = s.Length; if (n * 2 > maxCells) { n = Cells(s, s.Length); if (n > maxCells) maxCells = n; } }
            UpdateBars();
        }

        /// <summary>Lets paired panes share one horizontal range so they scroll together.</summary>
        public int ExtraCells;
        public int OwnCells { get { return maxCells; } }
        public void UpdateBars()
        {
            vbar.Set(topRow, RowCount, PageRows); hbar.Set(leftCell, Math.Max(maxCells, ExtraCells) + 2, PageCells);
            topRow = vbar.Value; leftCell = hbar.Value;
        }

        public void ScrollTo(int row, int cell)
        {
            int oldTop = topRow, oldLeft = leftCell;
            topRow = row; leftCell = cell; UpdateBars();
            if (topRow == oldTop && leftCell == oldLeft) return;
            Invalidate();
            if (Scrolled != null) Scrolled();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            if (font == null) return;       // still being constructed
            int t = ScrollStrip.Thick;
            vbar.SetBounds(Width - t, 0, t, Math.Max(0, Height - t)); hbar.SetBounds(0, Height - t, Math.Max(0, Width - t), t);
            UpdateBars();
        }

        public void EnsureVisible(Pos p)
        {
            int row = RowOf(p.Line), cell = Cells(Doc[p.Line], p.Col), top = topRow, left = leftCell;
            if (row < top) top = row; else if (row >= top + PageRows) top = row - PageRows + 1;
            if (cell < left) left = Math.Max(0, cell - 8); else if (cell >= left + PageCells - 1) left = cell - PageCells + 8;
            ScrollTo(top, left);
        }
        public void CenterRow(int row) { ScrollTo(Math.Max(0, row - PageRows / 3), leftCell); }

        // ---- measuring text in character cells ----

        static int CellWidth(string s, int i, int cell)
        {
            char c = s[i];
            if (c == '\t') return Settings.TabWidth - cell % Settings.TabWidth;
            if (c < 0x300) return 1;
            if (char.IsHighSurrogate(c)) return i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]) ? 2 : 1;
            if (char.IsLowSurrogate(c)) return i > 0 && char.IsHighSurrogate(s[i - 1]) ? 0 : 1;
            if (c >= 0x1100 && (c <= 0x115F || c >= 0x2E80 && c <= 0xA4CF || c >= 0xAC00 && c <= 0xD7A3 || c >= 0xF900 && c <= 0xFAFF || c >= 0xFE30 && c <= 0xFE6F || c >= 0xFF00 && c <= 0xFF60 || c >= 0xFFE0 && c <= 0xFFE6)) return 2;
            UnicodeCategory k = char.GetUnicodeCategory(c);
            return k == UnicodeCategory.NonSpacingMark || k == UnicodeCategory.EnclosingMark || k == UnicodeCategory.Format ? 0 : 1;
        }
        static int Cells(string s, int upTo) { int n = 0; for (int i = 0; i < upTo; i++) n += CellWidth(s, i, n); return n; }
        static int IndexAt(string s, double cell)
        {
            int n = 0;
            for (int i = 0; i < s.Length; i++)
            {
                int w = CellWidth(s, i, n);
                if (w > 0 && cell < n + w / 2.0) return i;
                n += w;
            }
            return s.Length;
        }
        static int Next(string s, int i)
        {
            i++;
            while (i < s.Length && (char.IsLowSurrogate(s[i]) && char.IsHighSurrogate(s[i - 1]) || char.GetUnicodeCategory(s[i]) == UnicodeCategory.NonSpacingMark)) i++;
            return i;
        }
        static int Prev(string s, int i)
        {
            i--;
            while (i > 0 && (char.IsLowSurrogate(s[i]) && char.IsHighSurrogate(s[i - 1]) || char.GetUnicodeCategory(s[i]) == UnicodeCategory.NonSpacingMark)) i--;
            return i;
        }

        // ---- caret and selection ----

        public Pos Caret { get { return caret; } }
        public bool HasSelection { get { return caret != anchor; } }
        public Pos SelStart { get { return caret < anchor ? caret : anchor; } }
        public Pos SelEnd { get { return caret < anchor ? anchor : caret; } }
        public string SelectedText { get { return Doc.GetText(SelStart, SelEnd); } }
        public int CaretCell { get { return Cells(Doc[caret.Line], caret.Col); } }

        public void Select(Pos from, Pos to, bool scroll = true)
        {
            anchor = Doc.Clamp(from); caret = Doc.Clamp(to); wantCell = -1;
            ShowCaret(scroll);
        }
        void MoveTo(Pos p, bool extend, bool keepColumn = false)
        {
            caret = Doc.Clamp(p); if (!extend) anchor = caret; if (!keepColumn) wantCell = -1;
            ShowCaret(true);
        }
        void ShowCaret(bool scroll)
        {
            caretOn = true; if (Focused) { blink.Stop(); blink.Start(); }
            if (scroll) EnsureVisible(caret);
            Invalidate();
            if (CaretMoved != null) CaretMoved();
        }
        public void SelectAll() { Select(new Pos(0, 0), Doc.End, false); }

        /// <summary>Where the caret is on screen, for input methods.</summary>
        public Rectangle CaretBox { get { return new Rectangle(GutterWidth + (CaretCell - leftCell) * cw, (RowOf(caret.Line) - topRow) * lh, 1, lh); } }

        void InvalidateCaret()
        {
            int row = RowOf(caret.Line), y = (row - topRow) * lh;
            if (y >= -lh && y <= Height) Invalidate(new Rectangle(0, y, Width, lh));
        }

        // ---- editing ----

        public void Insert(string text, bool typing = false)
        {
            if (ReadOnly) return;
            Pos p = Doc.Replace(SelStart, SelEnd, text, caret, typing && !HasSelection);
            caret = anchor = Doc.Clamp(p); wantCell = -1;
            ShowCaret(true);
        }
        public void Cut() { if (HasSelection && !ReadOnly) { Clip.Set(SelectedText); Insert(""); } }
        public void Copy() { if (HasSelection) Clip.Set(SelectedText); }
        public void Paste() { string s = Clip.Get(); if (s.Length > 0) Insert(s); }
        public void Undo() { Pos? p = Doc.Undo(); if (p.HasValue) MoveTo(p.Value, false); }
        public void Redo() { Pos? p = Doc.Redo(); if (p.HasValue) MoveTo(p.Value, false); }

        string IndentText()
        {
            for (int i = 0; i < Math.Min(Doc.Count, 2000); i++) { string s = Doc[i]; if (s.Length > 1 && s[0] == '\t') return "\t"; if (s.StartsWith("  ")) return new string(' ', Settings.TabWidth); }
            return "\t";
        }

        void Indent(bool outdent)
        {
            Pos a = SelStart, b = SelEnd;
            int last = b.Line > a.Line && b.Col == 0 ? b.Line - 1 : b.Line;
            string unit = IndentText();
            List<Line> neu = new List<Line>();
            for (int i = a.Line; i <= last; i++)
            {
                string s = Doc[i];
                if (!outdent) s = s.Length > 0 ? unit + s : s;
                else if (s.StartsWith("\t")) s = s.Substring(1);
                else { int n = 0; while (n < Settings.TabWidth && n < s.Length && s[n] == ' ') n++; s = s.Substring(n); }
                neu.Add(new Line(s, Doc.GetLine(i).End));
            }
            Pos end = last == b.Line ? new Pos(last, neu[neu.Count - 1].Text.Length) : b;
            Doc.ReplaceLines(a.Line, neu.Count, neu, caret, end);
            Select(new Pos(a.Line, 0), end);
        }

        static int Kind(char c) { return char.IsWhiteSpace(c) ? 0 : char.IsLetterOrDigit(c) || c == '_' || char.IsSurrogate(c) ? 1 : 2; }
        Pos WordLeft(Pos p)
        {
            if (p.Col == 0) return p.Line == 0 ? p : new Pos(p.Line - 1, Doc[p.Line - 1].Length);
            string s = Doc[p.Line]; int i = p.Col;
            while (i > 0 && Kind(s[i - 1]) == 0) i--;
            if (i > 0) { int k = Kind(s[i - 1]); while (i > 0 && Kind(s[i - 1]) == k) i--; }
            return new Pos(p.Line, i);
        }
        Pos WordRight(Pos p)
        {
            string s = Doc[p.Line]; int i = p.Col;
            if (i >= s.Length) return p.Line == Doc.Count - 1 ? p : new Pos(p.Line + 1, 0);
            int k = Kind(s[i]); while (i < s.Length && Kind(s[i]) == k) i++;
            while (i < s.Length && Kind(s[i]) == 0) i++;
            return new Pos(p.Line, i);
        }

        void MoveRows(int delta, bool extend)
        {
            if (wantCell < 0) wantCell = CaretCell;
            int row = RowOf(caret.Line), step = Math.Sign(delta), target = Math.Max(0, Math.Min(RowCount - 1, row + delta));
            // Skip gap rows in the direction of travel, or come back to the nearest line.
            int r = target;
            while (r >= 0 && r < RowCount && LineAt(r) < 0) r += step;
            if (r < 0 || r >= RowCount) { r = target; while (r != row && LineAt(r) < 0) r -= step; }
            int line = LineAt(r);
            if (line < 0) return;
            MoveTo(new Pos(line, IndexAt(Doc[line], wantCell + .01)), extend, true);
        }

        protected override bool IsInputKey(Keys k)
        {
            switch (k & Keys.KeyCode) { case Keys.Left: case Keys.Right: case Keys.Up: case Keys.Down: case Keys.Tab: case Keys.Enter: return (k & Keys.Alt) == 0 && k != (Keys.Tab | Keys.Control) && k != (Keys.Tab | Keys.Control | Keys.Shift); }
            return base.IsInputKey(k);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled || e.Alt) return;
            bool sh = e.Shift, ct = e.Control; string s = Doc[caret.Line];
            e.Handled = true;
            switch (e.KeyCode)
            {
                case Keys.Left:
                    if (HasSelection && !sh && !ct) MoveTo(SelStart, false);
                    else MoveTo(ct ? WordLeft(caret) : caret.Col > 0 ? new Pos(caret.Line, Prev(s, caret.Col)) : caret.Line > 0 ? new Pos(caret.Line - 1, Doc[caret.Line - 1].Length) : caret, sh);
                    break;
                case Keys.Right:
                    if (HasSelection && !sh && !ct) MoveTo(SelEnd, false);
                    else MoveTo(ct ? WordRight(caret) : caret.Col < s.Length ? new Pos(caret.Line, Next(s, caret.Col)) : caret.Line < Doc.Count - 1 ? new Pos(caret.Line + 1, 0) : caret, sh);
                    break;
                case Keys.Up: if (ct) ScrollTo(topRow - 1, leftCell); else MoveRows(-1, sh); break;
                case Keys.Down: if (ct) ScrollTo(topRow + 1, leftCell); else MoveRows(1, sh); break;
                case Keys.PageUp: ScrollTo(topRow - PageRows + 1, leftCell); MoveRows(-PageRows + 1, sh); break;
                case Keys.PageDown: ScrollTo(topRow + PageRows - 1, leftCell); MoveRows(PageRows - 1, sh); break;
                case Keys.Home:
                    if (ct) MoveTo(new Pos(0, 0), sh);
                    else { int f = 0; while (f < s.Length && char.IsWhiteSpace(s[f])) f++; MoveTo(new Pos(caret.Line, caret.Col == f ? 0 : f), sh); }
                    break;
                case Keys.End: MoveTo(ct ? Doc.End : new Pos(caret.Line, s.Length), sh); break;
                case Keys.Back:
                    if (ReadOnly) break;
                    if (!HasSelection) anchor = ct ? WordLeft(caret) : caret.Col > 0 ? new Pos(caret.Line, Prev(s, caret.Col)) : caret.Line > 0 ? new Pos(caret.Line - 1, Doc[caret.Line - 1].Length) : caret;
                    if (HasSelection) Insert("");
                    break;
                case Keys.Delete:
                    if (ReadOnly || sh) { e.Handled = false; break; }
                    if (!HasSelection) anchor = ct ? WordRight(caret) : caret.Col < s.Length ? new Pos(caret.Line, Next(s, caret.Col)) : caret.Line < Doc.Count - 1 ? new Pos(caret.Line + 1, 0) : caret;
                    if (HasSelection) Insert("");
                    break;
                case Keys.Enter:
                    if (ct || ReadOnly) { e.Handled = false; break; }
                    string cur = Doc[SelStart.Line]; int ws = 0;
                    while (ws < SelStart.Col && (cur[ws] == ' ' || cur[ws] == '\t')) ws++;
                    Insert("\n" + cur.Substring(0, ws));
                    break;
                case Keys.Tab:
                    if (ct || ReadOnly) { e.Handled = false; break; }
                    if (SelStart.Line != SelEnd.Line || sh) Indent(sh);
                    else { string unit = IndentText(); Insert(unit == "\t" ? unit : new string(' ', Settings.TabWidth - Cells(cur = Doc[SelStart.Line], SelStart.Col) % Settings.TabWidth)); }
                    break;
                default: e.Handled = false; break;
            }
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            if (e.Handled || ReadOnly || e.KeyChar < ' ' || e.KeyChar == 127) return;
            if ((ModifierKeys & (Keys.Control | Keys.Alt)) == Keys.Control) return;
            Insert(e.KeyChar.ToString(), true);
            e.Handled = true;
        }

        // ---- mouse ----

        Pos Hit(Point p)
        {
            int row = topRow + (int)Math.Floor((double)p.Y / lh);
            row = Math.Max(0, Math.Min(RowCount - 1, row));
            int r = row; while (r > 0 && LineAt(r) < 0) r--;
            if (LineAt(r) < 0) { r = row; while (r < RowCount - 1 && LineAt(r) < 0) r++; }
            int line = LineAt(r);
            if (line < 0) return new Pos(0, 0);
            if (r < row) return new Pos(line, Doc[line].Length);
            return new Pos(line, IndexAt(Doc[line], leftCell + (double)(p.X - GutterWidth) / cw));
        }

        public int RowAt(int y) { int r = topRow + y / lh; return r >= RowCount ? -1 : r; }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus(); base.OnMouseDown(e);
            Pos p = Hit(e.Location); int gutter = GutterWidth;
            if (e.Button == MouseButtons.Right) { if (!HasSelection || p < SelStart || p > SelEnd) MoveTo(p, false); return; }
            if (e.Button != MouseButtons.Left) return;
            if (e.X < gutter)
            {
                int row = RowAt(e.Y);
                if (ShowArrows && InArrow(e.X) && SectionEdge(row, -1)) { if (ArrowClicked != null) ArrowClicked(row); return; }
                Select(new Pos(p.Line, 0), p.Line < Doc.Count - 1 ? new Pos(p.Line + 1, 0) : new Pos(p.Line, Doc[p.Line].Length), false);
                return;
            }
            bool again = (DateTime.Now - lastClick).TotalMilliseconds < SystemInformation.DoubleClickTime && Math.Abs(e.X - lastPoint.X) < 4 && Math.Abs(e.Y - lastPoint.Y) < 4;
            clicks = again ? clicks % 3 + 1 : 1; lastClick = DateTime.Now; lastPoint = e.Location;
            string s = Doc[p.Line];
            if (clicks == 2 && s.Length > 0)
            {
                int a = Math.Min(p.Col, s.Length - 1), b = a, k = Kind(s[a]);
                while (a > 0 && Kind(s[a - 1]) == k) a--;
                while (b < s.Length && Kind(s[b]) == k) b++;
                Select(new Pos(p.Line, a), new Pos(p.Line, b), false);
            }
            else if (clicks == 3) Select(new Pos(p.Line, 0), new Pos(p.Line, s.Length), false);
            else { MoveTo(p, (ModifierKeys & Keys.Shift) != 0); dragging = true; autoScroll.Start(); }
        }

        /// <summary>True on the first row of a change, or on the last one when step is 1.</summary>
        bool SectionEdge(int row, int step)
        {
            if (SectionAt == null || row < 0 || row >= RowCount || SectionAt(row) < 0) return false;
            int next = row + step; return next < 0 || next >= RowCount || SectionAt(next) != SectionAt(row);
        }

        bool InArrow(int x) { int right = GutterWidth; return x >= right - Theme.S(17) && x < right; }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging) { DragTo(e.Location); return; }
            int row = RowAt(e.Y);
            Cursor = e.X >= GutterWidth ? Cursors.IBeam : ShowArrows && InArrow(e.X) && SectionEdge(row, -1) ? Cursors.Hand : Cursors.Default;
        }
        void DragTo(Point p)
        {
            if (!dragging || MouseButtons != MouseButtons.Left) { StopDrag(); return; }
            Rectangle t = TextArea;
            if (p.Y < 0) ScrollTo(topRow - 1, leftCell); else if (p.Y > t.Bottom) ScrollTo(topRow + 1, leftCell);
            Pos q = Hit(new Point(p.X, Math.Max(0, Math.Min(t.Bottom - 1, p.Y))));
            if (q != caret) { caret = q; wantCell = -1; EnsureVisible(new Pos(q.Line, q.Col)); Invalidate(); if (CaretMoved != null) CaretMoved(); }
        }
        void StopDrag() { dragging = false; autoScroll.Stop(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); StopDrag(); }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            HandledMouseEventArgs h = e as HandledMouseEventArgs; if (h != null) h.Handled = true;
            if ((ModifierKeys & Keys.Control) != 0)
            {
                Settings.EditorSize = Math.Max(6, Math.Min(40, Settings.EditorSize + Math.Sign(e.Delta)));
                if (ZoomChanged != null) ZoomChanged(); else LoadFont();
                return;
            }
            int n = -Math.Sign(e.Delta) * Math.Max(1, Math.Abs(e.Delta) * SystemInformation.MouseWheelScrollLines / 120);
            if ((ModifierKeys & Keys.Shift) != 0) ScrollTo(topRow, leftCell + n * 3); else ScrollTo(topRow + n, leftCell);
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); caretOn = true; blink.Start(); Invalidate(); if (Activated != null) Activated(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); caretOn = false; blink.Stop(); StopDrag(); Invalidate(); }

        // ---- painting ----

        bool StartsInBlock(int line)
        {
            if (!Syntax.HasBlocks) return false;
            if (blockState.Length < Doc.Count + 1) Array.Resize(ref blockState, Doc.Count + 1024);
            for (; blockValid <= line; blockValid++) blockState[blockValid] = Syntax.Run(Doc[blockValid - 1], blockState[blockValid - 1], null);
            return blockState[line];
        }
        public void SetSyntax(Highlighter h) { Syntax = h; blockValid = 1; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; Rectangle area = TextArea; int gutter = area.X;
            Theme.Fill(g, Theme.Editor, new Rectangle(gutter, 0, Width, Height));
            Theme.Fill(g, Theme.Gutter, new Rectangle(0, 0, gutter, Height));
            Theme.Fill(g, Theme.Gutter, new Rectangle(area.Right, area.Bottom, Width, Height));
            List<TextRun> runs = new List<TextRun>();
            int rows = Math.Min(RowCount - topRow, area.Height / lh + 1), first = Math.Max(0, e.ClipRectangle.Top / lh), stop = Math.Min(rows, e.ClipRectangle.Bottom / lh + 1);
            Pos s0 = SelStart, s1 = SelEnd;
            Rectangle caretBox = Rectangle.Empty;
            g.SetClip(new Rectangle(0, 0, area.Right, area.Bottom), System.Drawing.Drawing2D.CombineMode.Intersect);

            for (int i = first; i < stop; i++)
            {
                int row = topRow + i, line = LineAt(row), y = i * lh;
                Rectangle band = new Rectangle(gutter, y, area.Width, lh);
                RowKind kind = KindOf == null ? RowKind.Same : KindOf(row);
                bool minor = kind == RowKind.Minor, current = IsCurrent != null && IsCurrent(row);
                if (line < 0) { Theme.FillGap(g, band); }
                else
                {
                    Color? custom = BackOf == null ? null : BackOf(row);
                    if (custom.HasValue) Theme.Fill(g, custom.Value, band);
                    else if (kind != RowKind.Same) Theme.Fill(g, minor ? Theme.MinorBack : Theme.DiffBack, band);
                }
                if (current) Theme.Fill(g, minor ? Theme.MinorText : Theme.DiffText, new Rectangle(gutter - Theme.S(3), y, Theme.S(3), lh));
                if (HasBreakAbove != null && HasBreakAbove(row)) Theme.Fill(g, Theme.Dim, new Rectangle(0, y, area.Right, 1));
                if (ShowArrows && SectionAt != null && SectionAt(row) >= 0)
                {
                    // An arrow on the first line copies the change. A line below it shows how far the change goes.
                    int x = gutter - Theme.S(11), mid = y + lh / 2; bool start = SectionEdge(row, -1), end = SectionEdge(row, 1);
                    if (!start) { Theme.Fill(g, Theme.Dim, new Rectangle(x, y, 1, end ? lh - Theme.S(3) : lh)); if (end) Theme.Fill(g, Theme.Dim, new Rectangle(x, y + lh - Theme.S(3), Theme.S(5), 1)); }
                    else { if (!end) Theme.Fill(g, Theme.Dim, new Rectangle(x, mid + Theme.S(6), 1, y + lh - mid - Theme.S(6))); Theme.DrawArrow(g, x, mid, Theme.S(5), ArrowPointsRight, Theme.Arrow); }
                }
                if (LabelOf != null) { string t = LabelOf(row); runs.Add(new TextRun { Text = t, Dx = Enumerable.Repeat(cw, t.Length).ToArray(), X = Theme.S(6), Y = y, IsNumber = true, Color = kind == RowKind.Same ? Theme.Dim : Theme.Text }); }
                if (line < 0) continue;

                if (Numbers && LabelOf == null)
                {
                    string n = (line + 1).ToString();
                    int right = gutter - Theme.S(6) - (ShowArrows ? Theme.S(16) : 0);
                    runs.Add(new TextRun { Text = n, Dx = Enumerable.Repeat(cw, n.Length).ToArray(), X = right - n.Length * cw, Y = y, IsNumber = true, Color = line == caret.Line && Focused ? Theme.Text : Theme.Dim });
                }
                PaintLine(g, runs, row, line, y, kind, s0, s1, area);
                if (line == caret.Line && caretOn && Focused)
                {
                    int x = gutter + (Cells(Doc[line], caret.Col) - leftCell) * cw;
                    if (x >= gutter) caretBox = new Rectangle(x, y + 1, Math.Max(1, Theme.S(2) - 1), lh - 2);
                }
            }

            Rectangle numbers = new Rectangle(0, 0, gutter, area.Bottom);
            foreach (TextRun r in runs) { r.Y += Theme.S(1); r.Clip = r.IsNumber ? numbers : area; }
            Gdi.Draw(g, font, runs);
            if (!caretBox.IsEmpty) Theme.Fill(g, Theme.Text, caretBox);
        }

        void PaintLine(Graphics g, List<TextRun> runs, int row, int line, int y, RowKind kind, Pos s0, Pos s1, Rectangle area)
        {
            string s = Doc[line];
            byte[] syn = null;
            if (Syntax != Highlighter.None && s.Length > 0 && s.Length < 20000) { syn = new byte[s.Length]; Syntax.Run(s, StartsInBlock(line), syn); }
            List<Span> marks = MarksOf == null ? null : MarksOf(row);
            bool sel = s0 != s1 && line >= s0.Line && line <= s1.Line;
            int selA = sel ? line == s0.Line ? s0.Col : 0 : -1, selB = sel ? line == s1.Line ? s1.Col : int.MaxValue : -1;
            int gutter = area.X, lastCell = leftCell + area.Width / cw + 2, mi = 0;

            System.Text.StringBuilder text = new System.Text.StringBuilder(); List<int> dx = new List<int>();
            Color color = Theme.Text; int runX = 0, cell = 0;
            for (int i = 0; i < s.Length && cell < lastCell; i++)
            {
                int w = CellWidth(s, i, cell);
                if (cell + w > leftCell || w == 0 && text.Length > 0)
                {
                    int x = gutter + (cell - leftCell) * cw;
                    while (marks != null && mi < marks.Count && marks[mi].End <= i) mi++;
                    bool mark = marks != null && mi < marks.Count && i >= marks[mi].Start;
                    bool chosen = i >= selA && i < selB;
                    if (w > 0 && (mark || chosen)) Theme.Fill(g, chosen ? Focused ? Theme.Select : Theme.SelectDim : kind == RowKind.Minor ? Theme.MinorMark : Theme.DiffMark, new Rectangle(x, y, w * cw, lh));
                    Color c = mark ? kind == RowKind.Minor ? Theme.MinorText : Theme.DiffText : SyntaxColor(syn, i);
                    char ch = s[i];
                    if (ch == '\t') ch = Settings.ShowWhitespace ? '\u2192' : ' ';
                    else if (ch == ' ') ch = Settings.ShowWhitespace ? '\u00B7' : ' ';
                    else if (ch < ' ') ch = (char)(0x2400 + ch);
                    if (Settings.ShowWhitespace && (s[i] == '\t' || s[i] == ' ')) c = Theme.Dim;
                    if (text.Length == 0) { runX = x; color = c; }
                    else if (c != color && w > 0)
                    {
                        runs.Add(new TextRun { Text = text.ToString(), Dx = dx.ToArray(), X = runX, Y = y, Color = color });
                        text.Clear(); dx.Clear(); runX = x; color = c;
                    }
                    text.Append(ch); dx.Add(w * cw);
                }
                cell += w;
            }
            if (text.Length > 0) runs.Add(new TextRun { Text = text.ToString(), Dx = dx.ToArray(), X = runX, Y = y, Color = color });
            // Show that a selection includes the line break.
            if (sel && line < s1.Line && cell >= leftCell && cell < lastCell) Theme.Fill(g, Focused ? Theme.Select : Theme.SelectDim, new Rectangle(gutter + (cell - leftCell) * cw, y, cw / 2 + 1, lh));
        }

        static Color SyntaxColor(byte[] syn, int i)
        {
            if (syn == null) return Theme.Text;
            switch (syn[i]) { case Highlighter.Keyword: return Theme.SynKeyword; case Highlighter.Str: return Theme.SynString; case Highlighter.Comment: return Theme.SynComment; case Highlighter.Number: return Theme.SynNumber; default: return Theme.Text; }
        }
    }
}
