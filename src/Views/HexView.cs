using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace SideCompare
{
    /// <summary>Byte comparison at equal offsets, with overwrite editing.</summary>
    public sealed class HexView : PairView
    {
        sealed class Edit { public int Side, At; public byte[] Old, New; }

        readonly HexPane pane; readonly MenuGroup[] menus;
        readonly byte[][] data = { new byte[0], new byte[0] };
        readonly bool[] dirty = new bool[2];
        readonly Stack<Edit> undo = new Stack<Edit>(), redo = new Stack<Edit>();
        List<Span> runs = new List<Span>(); long different;
        string lastFind = "";

        public HexView(SessionInfo s) : base(s, true)
        {
            pane = new HexPane(this);
            LeftBox.SaveClicked += delegate { Save(0); }; RightBox.SaveClicked += delegate { Save(1); };
            Cmd next = new Cmd("Next difference", delegate { Go(1); }, Keys.F8) { Short = "Next", Glyph = Icons.Down, Color = Theme.Warn, Enabled = delegate { return runs.Count > 0; } }, prev = new Cmd("Previous difference", delegate { Go(-1); }, Keys.Shift | Keys.F8) { Short = "Previous", Glyph = Icons.Up, Color = Theme.Warn, Enabled = delegate { return runs.Count > 0; } };
            Cmd right = new Cmd("Copy difference to right", delegate { CopyRun(0, 1); }, Keys.Control | Keys.R) { Short = "Copy Right", Glyph = Icons.Right, Color = Theme.Arrow, Enabled = delegate { return RunAt(pane.Offset) >= 0; } }, left = new Cmd("Copy difference to left", delegate { CopyRun(1, 0); }, Keys.Control | Keys.L) { Short = "Copy Left", Glyph = Icons.Left, Color = Theme.Arrow, Enabled = delegate { return RunAt(pane.Offset) >= 0; } };
            Cmd find = new Cmd("Find…", delegate { string q = Dlg.Input(this, "Find", "Text, or bytes such as  hex: 0D 0A", lastFind); if (!string.IsNullOrEmpty(q)) { lastFind = q; Find(q); } }, Keys.Control | Keys.F) { Short = "Find", Glyph = Icons.Search }, again = new Cmd("Find next", delegate { if (lastFind.Length > 0) Find(lastFind); }, Keys.F3);
            Cmd go = new Cmd("Go to offset…", delegate
            {
                string q = Dlg.Input(this, "Go to offset", "Offset (start with 0x for hexadecimal)", "0x" + pane.Offset.ToString("X")); long n;
                if (q == null) return; q = q.Trim();
                bool ok = q.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? long.TryParse(q.Substring(2), NumberStyles.HexNumber, null, out n) : long.TryParse(q, out n);
                if (ok && n >= 0) pane.MoveTo((int)Math.Min(n, Math.Max(0, Longest - 1)));
            }, Keys.Control | Keys.G) { Short = "Go To", Glyph = Icons.Right };
            Cmd un = new Cmd("Undo", delegate { Step(undo, redo, true); }, Keys.Control | Keys.Z) { Glyph = Icons.Undo, Enabled = delegate { return undo.Count > 0; } }, re = new Cmd("Redo", delegate { Step(redo, undo, false); }, Keys.Control | Keys.Y) { Glyph = Icons.Redo, Enabled = delegate { return redo.Count > 0; } };
            Cmd save = new Cmd("Save", delegate { if (dirty[0]) Save(0); if (dirty[1]) Save(1); }, Keys.Control | Keys.S) { Glyph = Icons.Save, Enabled = delegate { return Modified; } }, swap = SwapCmd, reload = ReloadCmd;
            menus = new MenuGroup[] { new MenuGroup("File", save, reload), new MenuGroup("Edit", un, re, null, right, left), new MenuGroup("Search", find, again, go, null, next, prev), new MenuGroup("View", swap) };
            SetContent(new Toolbar(new Cmd[] { HomeCmd, SessionsCmd, null, save, un, re, null, next, prev, null, right, left, null, find, go, null, swap, reload }), pane, null);
        }

        public override MenuGroup[] Menus { get { return menus; } }
        public override bool Modified { get { return dirty[0] || dirty[1]; } }
        public override void OptionsChanged() { pane.LoadFont(); }
        protected override void ShowRows() { }
        public byte[] Bytes(int side) { return data[side]; }
        int Longest { get { return Math.Max(data[0].Length, data[1].Length); } }
        public int DifferenceCount { get { return runs.Count; } }
        PathBar Box(int side) { return side == 0 ? LeftBox : RightBox; }

        public override bool ConfirmClose()
        {
            return Dlg.SaveChanges(this, new int[] { 0, 1 }.Where(s => dirty[s]).Select(s => new KeyValuePair<string, Func<bool>>(Box(s).Path, () => Save(s))).ToList());
        }

        bool Save(int side)
        {
            bool ok = Try("The file was not saved.", delegate { FileIO.WriteAll(Box(side).Path, data[side], Settings.Backup); });
            if (ok) { dirty[side] = false; Raise(); Box(side).SaveEnabled = false; }
            return ok;
        }

        protected override void Compare()
        {
            for (int s = 0; s < 2; s++)
            {
                byte[] d = new byte[0]; string p = Box(s).Path;
                if (p.Length > 0) Try("Could not open this file:\n" + p, delegate { d = FileIO.ReadAll(p); });
                data[s] = d; dirty[s] = false; Box(s).SaveEnabled = false;
            }
            undo.Clear(); redo.Clear(); FindRuns(); pane.MoveTo(0);
            if (runs.Count > 0) pane.MoveTo(runs[0].Start);
        }

        void FindRuns()
        {
            runs = new List<Span>(); different = 0; byte[] a = data[0], b = data[1]; int n = Math.Min(a.Length, b.Length), max = Longest;
            for (int i = 0; i < n; i++)
            {
                if (a[i] == b[i]) continue;
                int s = i; while (i < n && a[i] != b[i]) i++;
                runs.Add(new Span(s, i - s)); different += i - s;
            }
            if (max > n)
            {
                // Join the tail that only one file has with a difference that touches it.
                int start = n; if (runs.Count > 0 && runs[runs.Count - 1].End == n) { start = runs[runs.Count - 1].Start; runs.RemoveAt(runs.Count - 1); }
                runs.Add(new Span(start, max - start)); different += max - n;
            }
            pane.Refresh_(); ShowStatus();
        }

        public int RunAt(int offset)
        {
            int lo = 0, hi = runs.Count - 1;
            while (lo <= hi) { int m = (lo + hi) / 2; if (offset < runs[m].Start) hi = m - 1; else if (offset >= runs[m].End) lo = m + 1; else return m; }
            return -1;
        }

        void Go(int d)
        {
            int at = pane.Offset, r = RunAt(at);
            int t = r >= 0 ? r + d : d > 0 ? runs.FindIndex(x => x.Start > at) : runs.FindLastIndex(x => x.Start < at);
            if (t < 0 || t >= runs.Count) System.Media.SystemSounds.Beep.Play(); else pane.MoveTo(runs[t].Start);
        }

        public void Splice(int side, int at, int remove, byte[] add)
        {
            Edit e = new Edit { Side = side, At = at, Old = data[side].Skip(at).Take(remove).ToArray(), New = add };
            redo.Clear(); undo.Push(e); Apply(e, false);
        }
        void Apply(Edit e, bool back)
        {
            byte[] d = data[e.Side], cut = back ? e.New : e.Old, put = back ? e.Old : e.New;
            if (cut.Length != put.Length)
            {
                byte[] n = new byte[d.Length - cut.Length + put.Length];
                Buffer.BlockCopy(d, 0, n, 0, e.At); Buffer.BlockCopy(d, e.At + cut.Length, n, e.At + put.Length, d.Length - e.At - cut.Length);
                data[e.Side] = d = n;
            }
            Buffer.BlockCopy(put, 0, d, e.At, put.Length);
            dirty[e.Side] = true; Box(e.Side).SaveEnabled = Box(e.Side).Path.Length > 0; FindRuns(); Raise();
        }
        void Step(Stack<Edit> from, Stack<Edit> to, bool back) { if (from.Count == 0) return; Edit e = from.Pop(); to.Push(e); Apply(e, back); pane.MoveTo(e.At); }

        public void CopyRun(int from, int to)
        {
            int r = RunAt(pane.Offset); if (r < 0) return;
            Span s = runs[r];
            byte[] src = data[from], dst = data[to];
            byte[] add = src.Skip(s.Start).Take(Math.Max(0, Math.Min(s.End, src.Length) - s.Start)).ToArray();
            Splice(to, s.Start, Math.Max(0, Math.Min(s.End, dst.Length) - s.Start), add);
        }

        void Find(string q)
        {
            List<byte[]> want = new List<byte[]>();
            if (q.StartsWith("hex:", StringComparison.OrdinalIgnoreCase))
            {
                string h = new string(q.Substring(4).Where(c => !char.IsWhiteSpace(c)).ToArray());
                if (h.Length == 0 || h.Length % 2 != 0 || h.Any(c => !Uri.IsHexDigit(c))) { Dlg.Info(this, "Find", "Enter whole bytes in hexadecimal, for example  hex: 0D 0A"); return; }
                want.Add(Enumerable.Range(0, h.Length / 2).Select(i => Convert.ToByte(h.Substring(i * 2, 2), 16)).ToArray());
            }
            else { want.Add(Encoding.UTF8.GetBytes(q)); want.Add(Encoding.Unicode.GetBytes(q)); }
            byte[] d = data[pane.Side]; int best = -1, start = pane.Offset + 1;
            foreach (byte[] w in want) { int i = IndexOf(d, w, start); if (i >= 0 && (best < 0 || i < best)) best = i; }
            if (best < 0) foreach (byte[] w in want) { int i = IndexOf(d, w, 0); if (i >= 0 && (best < 0 || i < best)) best = i; }
            if (best < 0) Dlg.Info(this, "Find", "Not found on the " + (pane.Side == 0 ? "left" : "right") + " side."); else pane.MoveTo(best);
        }
        static int IndexOf(byte[] d, byte[] w, int from)
        {
            for (int i = from; i <= d.Length - w.Length; i++)
            {
                i = Array.IndexOf(d, w[0], i, d.Length - w.Length - i + 1);
                if (i < 0) return -1;
                int k = 1; while (k < w.Length && d[i + k] == w[k]) k++;
                if (k == w.Length) return i;
            }
            return -1;
        }

        public void ShowStatus()
        {
            if (Longest == 0) { Status = "Choose two files to compare byte by byte"; return; }
            string t = runs.Count == 0 ? "The files are identical" : runs.Count.ToString("N0") + (runs.Count == 1 ? " difference" : " differences") + ", " + different.ToString("N0") + (different == 1 ? " byte" : " bytes");
            Status = t + "     Left " + data[0].Length.ToString("N0") + " bytes, right " + data[1].Length.ToString("N0") + " bytes     Offset 0x" + pane.Offset.ToString("X8") + " (" + pane.Offset.ToString("N0") + ")";
        }

        sealed class HexPane : Control, IThemed
        {
            readonly HexView view; readonly ScrollStrip vbar = new ScrollStrip(true);
            Font font; int cw, lh, top, per = 16; bool ascii, low;
            public int Side; public int Offset { get; private set; }

            public HexPane(HexView v)
            {
                view = v; SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.Opaque, true);
                TabStop = true; Controls.Add(vbar); AccessibleName = "Hexadecimal contents";
                vbar.Scrolled += delegate { top = vbar.Value; Invalidate(); };
                LoadFont();
            }
            protected override void Dispose(bool d) { if (d) font.Dispose(); base.Dispose(d); }
            public void LoadFont() { if (font != null) font.Dispose(); font = new Font(Settings.EditorFont, Settings.EditorSize); Size c = Gdi.Cell(this, font); cw = c.Width; lh = c.Height + Theme.S(3); PerformLayout(); Invalidate(); }
            public void ThemeChanged() { LoadFont(); }
            int HalfW { get { return (Width - ScrollStrip.Thick) / 2; } }
            int PageRows { get { return Math.Max(1, Height / lh); } }
            int RowCount { get { return view.Longest / per + 1; } }
            int HexX { get { return Theme.S(6) + 10 * cw; } }
            int AsciiX { get { return HexX + (per * 3 + per / 8) * cw; } }

            protected override void OnLayout(LayoutEventArgs e)
            {
                if (font == null) return;       // still being constructed
                int cells = (HalfW - Theme.S(12)) / Math.Max(1, cw) - 11; per = 4;
                foreach (int n in new int[] { 8, 16, 24, 32 }) if (n * 4 + n / 8 <= cells) per = n;
                vbar.SetBounds(Width - ScrollStrip.Thick, 0, ScrollStrip.Thick, Height); Refresh_();
            }
            public void Refresh_() { vbar.Set(top, RowCount, PageRows); top = vbar.Value; Invalidate(); }
            public void MoveTo(int offset)
            {
                Offset = Math.Max(0, Math.Min(offset, Math.Max(0, view.Longest - 1))); low = false;
                int row = Offset / per;
                if (row < top) top = Math.Max(0, row - 1); else if (row >= top + PageRows) top = row - PageRows + 2;
                Refresh_(); view.ShowStatus(); view.Raise();
            }
            protected override bool IsInputKey(Keys k) { switch (k & Keys.KeyCode) { case Keys.Left: case Keys.Right: case Keys.Up: case Keys.Down: return true; case Keys.Tab: return (k & (Keys.Control | Keys.Shift)) == 0; } return base.IsInputKey(k); }
            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e); e.Handled = true;
                switch (e.KeyCode)
                {
                    case Keys.Left: MoveTo(Offset - 1); break; case Keys.Right: MoveTo(Offset + 1); break;
                    case Keys.Up: if (Offset >= per) MoveTo(Offset - per); break; case Keys.Down: if (Offset + per < view.Longest) MoveTo(Offset + per); break;
                    case Keys.PageUp: MoveTo(Offset - per * PageRows); break; case Keys.PageDown: MoveTo(Offset + per * PageRows); break;
                    case Keys.Home: MoveTo(e.Control ? 0 : Offset - Offset % per); break; case Keys.End: MoveTo(e.Control ? int.MaxValue : Offset - Offset % per + per - 1); break;
                    case Keys.Tab: if (!ascii) ascii = true; else { ascii = false; Side = 1 - Side; } Invalidate(); break;
                    default: e.Handled = false; break;
                }
            }
            protected override void OnKeyPress(KeyPressEventArgs e)
            {
                base.OnKeyPress(e); byte[] d = view.data[Side];
                if (Offset >= d.Length || e.KeyChar < ' ' || e.KeyChar > '~') return;
                e.Handled = true; int at = Offset;
                if (ascii) { if (d[at] != (byte)e.KeyChar) view.Splice(Side, at, 1, new byte[] { (byte)e.KeyChar }); MoveTo(at + 1); return; }
                if (!Uri.IsHexDigit(e.KeyChar)) return;
                int v = Convert.ToInt32(e.KeyChar.ToString(), 16); byte b = (byte)(low ? d[at] & 0xF0 | v : d[at] & 0x0F | v << 4); bool second = low;
                if (b != d[at]) view.Splice(Side, at, 1, new byte[] { b });
                if (second) MoveTo(at + 1); else { low = true; Invalidate(); }
            }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                Focus(); base.OnMouseDown(e);
                int half = HalfW; Side = e.X >= half ? 1 : 0; int x = e.X - Side * half, row = top + e.Y / lh, col;
                if (x >= AsciiX) { ascii = true; col = (x - AsciiX) / cw; }
                else { ascii = false; int c = Math.Max(0, (x - HexX) / cw); c -= c / 25; col = c / 3; }
                MoveTo((int)Math.Min(int.MaxValue, (long)row * per + Math.Min(col, per - 1)));
            }
            protected override void OnMouseWheel(MouseEventArgs e) { HandledMouseEventArgs h = e as HandledMouseEventArgs; if (h != null) h.Handled = true; vbar.Set(top - Math.Sign(e.Delta) * 3, RowCount, PageRows); top = vbar.Value; Invalidate(); }
            protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
            protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics; g.Clear(Theme.Editor); int half = HalfW, cur = view.RunAt(Offset); List<TextRun> text = new List<TextRun>();
                for (int s = 0; s < 2; s++)
                {
                    byte[] d = view.data[s]; int x0 = s * half; Rectangle clip = new Rectangle(x0, 0, half - 1, Height);
                    Theme.Fill(g, Theme.Gutter, new Rectangle(x0, 0, HexX - cw, Height));
                    for (int r = 0; r <= Height / lh; r++)
                    {
                        long start = (long)(top + r) * per; int y = r * lh;
                        if (start >= view.Longest && start > 0) break;
                        text.Add(Run(start.ToString("X8"), x0 + Theme.S(6), y, Theme.Dim, clip));
                        for (int c = 0; c < per; c++)
                        {
                            long at = start + c; if (at >= view.Longest) break;
                            int hx = x0 + HexX + (c * 3 + c / 8) * cw, ax = x0 + AsciiX + c * cw; Rectangle hr = new Rectangle(hx - cw / 2, y, cw * 3, lh), ar = new Rectangle(ax, y, cw, lh);
                            if (at >= d.Length) { Theme.Fill(g, Theme.GapBack, hr); Theme.Fill(g, Theme.GapBack, ar); continue; }
                            int run = view.RunAt((int)at); bool diff = run >= 0;
                            if (diff) { Color back = run == cur ? Theme.DiffMark : Theme.DiffBack; Theme.Fill(g, back, hr); Theme.Fill(g, back, ar); }
                            if (at == Offset)
                            {
                                Theme.Box(g, s == Side && Focused && !ascii ? Theme.Text : Theme.Accent, hr); Theme.Box(g, s == Side && Focused && ascii ? Theme.Text : Theme.Accent, ar);
                                if (s == Side && Focused && !ascii) Theme.Fill(g, Theme.Text, new Rectangle(hx + (low ? cw : 0), y + lh - Theme.S(2), cw, Theme.S(2)));
                            }
                            byte b = d[at]; Color col = !diff && b == 0 ? Theme.Dim : Theme.Text;
                            text.Add(Run(b.ToString("X2"), hx, y, col, clip)); text.Add(Run(b >= 32 && b < 127 ? ((char)b).ToString() : "\u00B7", ax, y, b >= 32 && b < 127 ? col : Theme.Dim, clip));
                        }
                    }
                }
                Theme.Fill(g, Theme.Border, new Rectangle(half - 1, 0, 1, Height));
                Gdi.Draw(g, font, text);
            }
            TextRun Run(string s, int x, int y, Color c, Rectangle clip) { int[] dx = new int[s.Length]; for (int i = 0; i < dx.Length; i++) dx[i] = cw; return new TextRun { Text = s, Dx = dx, X = x, Y = y + Theme.S(1), Color = c, Clip = clip }; }
        }
    }
}
