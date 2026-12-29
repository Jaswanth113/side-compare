using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace SideCompare
{
    public enum RowFilter { All, Diffs, Same, Context }

    public sealed class TextCompareView : SessionView
    {
        public readonly DocPanel LeftDoc, RightDoc;
        readonly TextPane detail = new TextPane { ReadOnly = true, HideNumbers = true };
        readonly Overview overview;
        readonly FindBar find;
        MenuGroup[] menus;
        DocPanel active;

        List<DiffRow> rows = new List<DiffRow>();
        int[] shown = new int[0];                   // visible row -> index in rows
        List<Span> sections = new List<Span>();     // runs of differing rows
        int[] sectionOf = new int[0];
        readonly Dictionary<int, List<Span>[]> marks = new Dictionary<int, List<Span>[]>();
        RowFilter filter = RowFilter.All;
        bool ignoreMinor, loading, navigating;
        CompareRules rules;
        int current;                                // index in rows

        public TextCompareView(SessionInfo s) : base(s)
        {
            rules = CompareRules.Parse(s.Get("rules", Settings.Rules.Serialize()));
            ignoreMinor = s.Get("minor", "") == "hide";
            Enum.TryParse(s.Get("filter", "All"), out filter);
            LeftDoc = new DocPanel(this, SessionType.TextCompare, 0, "File to compare from"); RightDoc = new DocPanel(this, SessionType.TextCompare, 1, "File to compare to");
            LeftDoc.Role = 0; RightDoc.Role = 1;
            active = LeftDoc;
            find = new FindBar(delegate { return active.Pane; });
            overview = new Overview(this);
            BuildCommands();
            Controls.AddRange(new Control[] { overview, LeftDoc, RightDoc, detail, find, bar });
            Setup(LeftDoc, 0); Setup(RightDoc, 1);
            detail.KindOf = delegate(int r) { return CurrentKind; };
            detail.MarksOf = delegate(int r) { return shown.Length == 0 ? null : MarksFor(current, r); };
            detail.LabelOf = delegate(int r)
            {
                int line = current >= rows.Count ? -1 : r == 0 ? rows[current].L : rows[current].R;
                return (r == 0 ? "From " : "To   ") + (line < 0 ? "\u2013" : (line + 1).ToString()).PadLeft(detail.LabelCells - 5);
            };
            detail.LabelCells = 8;
            detail.SetRows(new int[] { -1, -1 });
            Recompute();
        }

        RowKind CurrentKind { get { return current < rows.Count ? Eff(rows[current].Kind) : RowKind.Same; } }

        void Setup(DocPanel d, int side)
        {
            TextPane p = d.Pane, other = side == 0 ? RightDoc.Pane : LeftDoc.Pane;
            p.ShowArrows = true; p.ArrowPointsRight = side == 0;
            p.KindOf = delegate(int r) { return r < shown.Length ? Eff(rows[shown[r]].Kind) : RowKind.Same; };
            p.MarksOf = delegate(int r) { return r < shown.Length ? MarksFor(shown[r], side) : null; };
            p.SectionAt = delegate(int r) { return r < shown.Length ? sectionOf[shown[r]] : -1; };
            p.IsCurrent = delegate(int r) { return r < shown.Length && current < sectionOf.Length && sectionOf[current] >= 0 && sectionOf[shown[r]] == sectionOf[current]; };
            p.HasBreakAbove = delegate(int r) { return r > 0 && r < shown.Length && shown[r] != shown[r - 1] + 1; };
            p.Scrolled += delegate { other.ScrollTo(p.TopRow, p.LeftCell); overview.Invalidate(); };
            p.Activated += delegate { active = d; CaretMoved(d); };
            p.CaretMoved += delegate { if (d == active) CaretMoved(d); };
            p.ZoomChanged += OptionsChanged;
            p.ArrowClicked += delegate(int r) { CopyRows(side == 0, sections[sectionOf[shown[r]]]); };
            p.Doc.Changed += delegate { if (!loading) { Recompute(); Raise(); } };
            d.OpenAsHex = delegate(string path) { SessionInfo h = new SessionInfo { Type = SessionType.HexCompare }; h.Paths.Add(side == 0 ? path : LeftDoc.PathBox.Path); h.Paths.Add(side == 1 ? path : RightDoc.PathBox.Path); Host.Replace(this, h); };
            d.Loaded += delegate { if (!loading) { Recompute(); GoFirst(); Store(); } };
            TextCmds.ContextMenu(p, delegate { return new Cmd[] { new Cmd(side == 0 ? "Copy to right" : "Copy to left", delegate { active = d; CopyAcross(side == 0); }, side == 0 ? Keys.Control | Keys.R : Keys.Control | Keys.L) }; });
            AcceptDrop(p, delegate(string[] f)
            {
                if (!ConfirmClose()) return;
                if (f.Length > 1) Open(f[0], f[1]); else d.Load(f[0]);
            });
        }

        // ---- commands ----

        void BuildCommands()
        {
            Func<RowFilter, string, string, Color?, Cmd> show = delegate(RowFilter f, string name, string glyph, Color? c) { return new Cmd(name, delegate { filter = f; ApplyFilter(); Raise(); }) { Glyph = glyph, Color = c, Checked = delegate { return filter == f; } }; };
            Cmd all = show(RowFilter.All, "Show all", Icons.List, null), diffs = show(RowFilter.Diffs, "Show differences", "\u2260", Theme.DiffText), same = show(RowFilter.Same, "Show same", "=", null), ctx = show(RowFilter.Context, "Show differences with context", "\u22EF", Theme.DiffText);
            all.Short = "All"; diffs.Short = "Changes"; same.Short = "Same"; ctx.Short = "Context";
            Cmd minor = new Cmd("Ignore minor differences", delegate { ignoreMinor = !ignoreMinor; Recompute(); Raise(); }) { Short = "Minor", Glyph = "\u2248", Checked = delegate { return ignoreMinor; } };
            Cmd rulesCmd = new Cmd("Rules…", EditRules) { Short = "Rules", Glyph = Icons.Rules };
            Cmd format = new Cmd("Format", null) { Glyph = Icons.Options, Items = delegate { return active.FormatItems(); } };
            Cmd copy = new Cmd("Copy to other side", delegate { CopyAcross(active == LeftDoc); }) { Short = "Copy", Glyph = Icons.Right, Color = Theme.Arrow, Enabled = delegate { return CanCopy; } };
            Cmd next = new Cmd("Next difference", delegate { Go(1); }, Keys.F8) { Short = "Next", Glyph = Icons.Down, Color = Theme.Warn, Enabled = delegate { return sections.Count > 0; } };
            Cmd prev = new Cmd("Previous difference", delegate { Go(-1); }, Keys.Shift | Keys.F8) { Short = "Previous", Glyph = Icons.Up, Color = Theme.Warn, Enabled = delegate { return sections.Count > 0; } };
            Cmd swap = new Cmd("Swap sides", Swap) { Short = "Swap", Glyph = Icons.Swap };
            Cmd reload = new Cmd("Reload files", Reload, Keys.F5) { Short = "Reload", Glyph = Icons.Refresh, Color = Theme.Arrow };
            bar = new Toolbar(new Cmd[] { HomeCmd, SessionsCmd, null, prev, next, copy, null, all, diffs, ctx, same, null, minor, rulesCmd, format, null, swap, reload });

            List<Cmd> edit = TextCmds.Edit(delegate { return active.Pane; }).ToList();
            edit.AddRange(new Cmd[] { null,
                new Cmd("Copy to right", delegate { CopyAcross(true); }, Keys.Control | Keys.R) { Enabled = delegate { return CanCopy; } },
                new Cmd("Copy to left", delegate { CopyAcross(false); }, Keys.Control | Keys.L) { Enabled = delegate { return CanCopy; } },
                new Cmd("Copy all differences to right", delegate { CopyAll(true); }) { Enabled = delegate { return sections.Count > 0; } },
                new Cmd("Copy all differences to left", delegate { CopyAll(false); }) { Enabled = delegate { return sections.Count > 0; } } });
            List<Cmd> search = TextCmds.Search(delegate { return active.Pane; }, find).ToList();
            search.AddRange(new Cmd[] { null, next, prev });
            menus = new MenuGroup[]
            {
                new MenuGroup("File",
                    new Cmd("Save", delegate { active.Save(); }, Keys.Control | Keys.S) { Enabled = delegate { return active.Doc.Modified; } },
                    new Cmd("Save both", delegate { if (!LeftDoc.Doc.Modified || LeftDoc.Save()) if (RightDoc.Doc.Modified) RightDoc.Save(); }, Keys.Control | Keys.Shift | Keys.S) { Enabled = delegate { return Modified; } },
                    new Cmd("Save as…", delegate { active.SaveAs(); }), null,
                    new Cmd("Show in " + Os.FileManager, delegate { Explore(active.Doc.Path); }) { Enabled = delegate { return active.Doc.Path.Length > 0; } }, reload, null,
                    new Cmd("Export HTML report…", delegate { SaveReport("HTML report|*.html", "comparison.html", delegate(string f) { return Report.TextHtml(LeftDoc.Doc, RightDoc.Doc, shown.Select(i => rows[i]).ToList(), rules); }); }),
                    new Cmd("Export patch…", delegate { SaveReport("Patch|*.patch;*.diff", "changes.patch", delegate(string f) { return Patch(); }); }) { Enabled = delegate { return sections.Count > 0; } }),
                new MenuGroup("Edit", edit.ToArray()),
                new MenuGroup("Search", search.ToArray()),
                new MenuGroup("View", all, diffs, same, ctx, null, minor, rulesCmd, null, swap, null,
                    new Cmd("Show whitespace", delegate { Settings.ShowWhitespace = !Settings.ShowWhitespace; Host.ApplyOptions(); }) { Checked = delegate { return Settings.ShowWhitespace; } },
                    new Cmd("Switch side", delegate { (active == LeftDoc ? RightDoc : LeftDoc).Pane.Focus(); }, Keys.F6))
            };
        }

        string Patch()
        {
            string l = LeftDoc.Doc.Path.Length == 0 ? "left" : Path.GetFileName(LeftDoc.Doc.Path), r = RightDoc.Doc.Path.Length == 0 ? "right" : Path.GetFileName(RightDoc.Doc.Path);
            return Report.Unified(LeftDoc.Doc, RightDoc.Doc, "a/" + l, "b/" + r, 3);
        }

        public override MenuGroup[] Menus { get { return menus; } }
        public override bool Modified { get { return LeftDoc.Doc.Modified || RightDoc.Doc.Modified; } }
        public override bool ConfirmClose() { return DocPanel.ConfirmSave(this, LeftDoc, RightDoc); }
        public override void CheckDisk() { LeftDoc.CheckDisk(); RightDoc.CheckDisk(); }
        public override void OptionsChanged() { LeftDoc.Pane.LoadFont(); RightDoc.Pane.LoadFont(); detail.LoadFont(); ApplyFilter(); PerformLayout(); }

        public override void Start()
        {
            Open(Session.Path(0), Session.Path(1));
            active.Pane.Focus();
        }

        public void Open(string left, string right)
        {
            loading = true;
            try
            {
                if (left.Length > 0) LeftDoc.Load(left); else LeftDoc.Clear();
                if (right.Length > 0) RightDoc.Load(right); else RightDoc.Clear();
            }
            finally { loading = false; }
            Recompute(); GoFirst(); Store();
        }

        void Store()
        {
            Session.Options["rules"] = rules.Serialize(); Session.Options["minor"] = ignoreMinor ? "hide" : ""; Session.Options["filter"] = filter.ToString();
            Remember(LeftDoc.Doc.Path, RightDoc.Doc.Path); Raise();
        }

        void Reload()
        {
            if (!ConfirmClose()) return;
            int top = LeftDoc.Pane.TopRow; Pos l = LeftDoc.Pane.Caret, r = RightDoc.Pane.Caret;
            Open(LeftDoc.Doc.Path, RightDoc.Doc.Path);
            LeftDoc.Pane.Select(l, l, false); RightDoc.Pane.Select(r, r, false); active.Pane.ScrollTo(top, 0);
        }

        void Swap()
        {
            // Text without a file simply moves over, so only files with edits need saving.
            if (!DocPanel.ConfirmSave(this, new DocPanel[] { LeftDoc, RightDoc }.Where(d => d.Doc.Path.Length > 0).ToArray())) return;
            string lt = LeftDoc.Doc.Path.Length == 0 ? LeftDoc.Doc.GetText() : null, rt = RightDoc.Doc.Path.Length == 0 ? RightDoc.Doc.GetText() : null;
            Open(RightDoc.Doc.Path, LeftDoc.Doc.Path);
            if (rt != null && rt.Length > 0) LeftDoc.Pane.Insert(rt);
            if (lt != null && lt.Length > 0) RightDoc.Pane.Insert(lt);
        }

        void EditRules()
        {
            using (RulesDialog d = new RulesDialog(rules))
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                rules = d.Result; Settings.Rules = d.Result.Clone();
                Recompute(); Store();
            }
        }

        // ---- comparison ----

        RowKind Eff(RowKind k) { return k == RowKind.Minor && ignoreMinor ? RowKind.Same : k; }

        public void Recompute()
        {
            if (menus == null) return;
            rows = LineAligner.Align(LeftDoc.Doc.Texts, RightDoc.Doc.Texts, rules);
            marks.Clear();
            sections = new List<Span>(); sectionOf = new int[rows.Count];
            for (int i = 0; i < rows.Count; i++)
            {
                if (Eff(rows[i].Kind) == RowKind.Same) { sectionOf[i] = -1; continue; }
                int s = i;
                for (; i < rows.Count && Eff(rows[i].Kind) != RowKind.Same; i++) sectionOf[i] = sections.Count;
                sections.Add(new Span(s, i - s)); i--;
            }
            ApplyFilter();
        }

        void ApplyFilter()
        {
            List<int> v = new List<int>(rows.Count);
            if (filter == RowFilter.All) for (int i = 0; i < rows.Count; i++) v.Add(i);
            else if (filter == RowFilter.Context)
            {
                int done = 0;
                foreach (Span s in sections) for (int i = Math.Max(done, s.Start - Settings.ContextLines); i < Math.Min(rows.Count, s.End + Settings.ContextLines); i++) { v.Add(i); done = i + 1; }
            }
            else for (int i = 0; i < rows.Count; i++) if (sectionOf[i] >= 0 == (filter == RowFilter.Diffs)) v.Add(i);
            shown = v.ToArray();
            LeftDoc.Pane.ExtraCells = RightDoc.Pane.OwnCells; RightDoc.Pane.ExtraCells = LeftDoc.Pane.OwnCells;
            LeftDoc.Pane.SetRows(shown.Select(i => rows[i].L).ToArray()); RightDoc.Pane.SetRows(shown.Select(i => rows[i].R).ToArray());
            LeftDoc.Pane.ExtraCells = RightDoc.Pane.OwnCells; RightDoc.Pane.ExtraCells = LeftDoc.Pane.OwnCells; LeftDoc.Pane.UpdateBars(); RightDoc.Pane.UpdateBars();
            overview.SetRows(shown.Select(i => Eff(rows[i].Kind)).ToArray());
            CaretMoved(active);
        }

        List<Span> MarksFor(int row, int side)
        {
            if (row >= rows.Count || Eff(rows[row].Kind) == RowKind.Same || rows[row].L < 0 || rows[row].R < 0) return null;
            List<Span>[] m;
            if (!marks.TryGetValue(row, out m))
            {
                m = new List<Span>[2];
                InlineDiff.Compute(LeftDoc.Doc[rows[row].L], RightDoc.Doc[rows[row].R], rules.IgnoreCase && rows[row].Kind != RowKind.Minor, out m[0], out m[1]);
                marks[row] = m;
            }
            return m[side];
        }

        void CaretMoved(DocPanel d)
        {
            if (navigating) return;
            int r = d.Pane.RowOf(d.Pane.Caret.Line);
            SetCurrent(shown.Length == 0 ? 0 : shown[Math.Max(0, Math.Min(r, shown.Length - 1))]);
        }

        void SetCurrent(int row)
        {
            current = Math.Max(0, Math.Min(row, Math.Max(0, rows.Count - 1)));
            if (rows.Count > 0)
            {
                DiffRow c = rows[current];
                string l = c.L < 0 ? "" : LeftDoc.Doc[c.L], r = c.R < 0 ? "" : RightDoc.Doc[c.R];
                detail.LabelCells = 5 + Math.Max(3, Math.Max(LeftDoc.Doc.Count, RightDoc.Doc.Count).ToString().Length);
                detail.Doc.SetText(l + "\n" + r);
                detail.SetRows(new int[] { c.L < 0 ? -1 : 0, c.R < 0 ? -1 : 1 });
                if (detail.Syntax != LeftDoc.Pane.Syntax) detail.SetSyntax(LeftDoc.Pane.Syntax);
            }
            LeftDoc.Pane.Invalidate(); RightDoc.Pane.Invalidate(); detail.Invalidate();
            UpdateStatus();
        }

        void UpdateStatus()
        {
            string t;
            if (LeftDoc.Doc.IsEmpty && RightDoc.Doc.IsEmpty && LeftDoc.Doc.Path.Length + RightDoc.Doc.Path.Length == 0) t = "Open, drop or paste text on both sides to compare";
            else if (sections.Count == 0)
            {
                bool minor = rows.Any(r => r.Kind == RowKind.Minor);
                t = minor ? "No important differences" : LeftDoc.Doc.EolName != RightDoc.Doc.EolName && LeftDoc.Doc.Count > 1 ? "Text is the same, line endings differ" : "No differences";
            }
            else
            {
                int[] n = new int[5]; foreach (DiffRow r in rows) n[(int)Eff(r.Kind)]++;
                List<string> parts = new List<string>();
                Action<RowKind, string> count = delegate(RowKind k, string word) { if (n[(int)k] > 0) parts.Add(n[(int)k].ToString("N0") + " " + word); };
                count(RowKind.Diff, "changed"); count(RowKind.LeftOnly, "removed"); count(RowKind.RightOnly, "added"); count(RowKind.Minor, "minor");
                t = sections.Count + (sections.Count == 1 ? " difference" : " differences") + "     Lines: " + string.Join(", ", parts);
                if (current < sectionOf.Length && sectionOf[current] >= 0) t += "     Difference " + (sectionOf[current] + 1) + " of " + sections.Count;
            }
            Pos p = active.Pane.Caret;
            Status = t + "     " + (active == LeftDoc ? "Left" : "Right") + "  Ln " + (p.Line + 1) + ", Col " + (active.Pane.CaretCell + 1);
        }

        public int SectionCount { get { return sections.Count; } }
        public DocPanel ActivePanel { get { return active; } }

        // ---- navigation ----

        void GoFirst()
        {
            active.Pane.Select(new Pos(0, 0), new Pos(0, 0));
            if (sections.Count > 0) GoTo(0);
        }

        public void Go(int direction)
        {
            if (sections.Count == 0) return;
            int s = current < sectionOf.Length ? sectionOf[current] : -1, target;
            if (s >= 0) target = s + direction;
            else target = direction > 0 ? sections.FindIndex(x => x.Start > current) : sections.FindLastIndex(x => x.Start < current);
            if (target < 0 || target >= sections.Count) { System.Media.SystemSounds.Beep.Play(); return; }
            GoTo(target);
        }

        void GoTo(int section)
        {
            Span s = sections[section];
            int row = Array.BinarySearch(shown, s.Start); if (row < 0) row = Math.Min(~row, Math.Max(0, shown.Length - 1));
            navigating = true;
            try
            {
                foreach (DocPanel d in new DocPanel[] { LeftDoc, RightDoc })
                {
                    int line = -1;
                    for (int i = s.Start; i < s.End && line < 0; i++) line = d == LeftDoc ? rows[i].L : rows[i].R;
                    for (int i = s.Start - 1; i >= 0 && line < 0; i--) line = d == LeftDoc ? rows[i].L : rows[i].R;
                    Pos p = new Pos(Math.Max(0, line), 0);
                    d.Pane.Select(p, p, false);
                }
                TextPane a = active.Pane;
                int end = row + Math.Min(s.Length, a.PageRows) - 1;
                if (row < a.TopRow || end >= a.TopRow + a.PageRows) a.CenterRow(row);
            }
            finally { navigating = false; }
            SetCurrent(s.Start);
        }

        // ---- copying between sides ----

        bool CanCopy { get { return active.Pane.HasSelection || current < sectionOf.Length && sectionOf[current] >= 0; } }

        public void CopyAcross(bool toRight)
        {
            DocPanel src = toRight ? LeftDoc : RightDoc;
            if (src == active && active.Pane.HasSelection)
            {
                Pos a = src.Pane.SelStart, b = src.Pane.SelEnd;
                int last = b.Line > a.Line && b.Col == 0 ? b.Line - 1 : b.Line;
                int r0 = rows.FindIndex(r => (toRight ? r.L : r.R) == a.Line), r1 = rows.FindIndex(r => (toRight ? r.L : r.R) == last);
                CopyRows(toRight, new Span(r0, r1 - r0 + 1));
            }
            else if (current < sectionOf.Length && sectionOf[current] >= 0) CopyRows(toRight, sections[sectionOf[current]]);
        }

        void CopyRows(bool toRight, Span range)
        {
            TextDoc src = (toRight ? LeftDoc : RightDoc).Doc, dst = (toRight ? RightDoc : LeftDoc).Doc;
            if (dst.Count == 1) dst.DefaultEol = src.DefaultEol;      // no line endings of its own to follow
            List<Line> add = new List<Line>(); int at = -1, count = 0;
            for (int i = range.Start; i < range.End; i++)
            {
                int s = toRight ? rows[i].L : rows[i].R, d = toRight ? rows[i].R : rows[i].L;
                if (s >= 0) { Line l = src.GetLine(s); add.Add(l.End == Eol.None ? l : l.With(dst.DefaultEol)); }
                if (d >= 0) { if (at < 0) at = d; count++; }
            }
            if (at < 0)
            {
                at = 0;
                for (int i = range.Start - 1; i >= 0; i--) { int d = toRight ? rows[i].R : rows[i].L; if (d >= 0) { at = d + 1; break; } }
            }
            Pos caret = (toRight ? RightDoc : LeftDoc).Pane.Caret;
            dst.ReplaceLines(at, count, add, caret, new Pos(at, 0));
            if (loading) return;            // the caller compares again after the last section
            int row = Math.Min(range.Start, Math.Max(0, rows.Count - 1));
            SetCurrent(row); Raise();
        }

        void CopyAll(bool toRight)
        {
            TextDoc dst = (toRight ? RightDoc : LeftDoc).Doc;
            dst.BeginGroup(); loading = true;
            try { for (int i = sections.Count - 1; i >= 0; i--) CopyRows(toRight, sections[i]); }
            finally { loading = false; dst.EndGroup(); }
            Recompute(); Raise();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (bar == null || find == null) return;
            int top = bar.Bottom + Theme.S(3), bottom = find.Visible ? find.Top : Height, o = Theme.S(26), gap = Theme.S(5), mid = Theme.S(5);
            int dh = detail.LineHeight * 2 + ScrollStrip.Thick + 1;
            int h = Math.Max(0, bottom - top - dh - gap), w = (Width - o - mid) / 2;
            overview.SetBounds(0, top + Theme.S(53), o - Theme.S(4), Math.Max(0, h - Theme.S(53) - ScrollStrip.Thick));
            LeftDoc.SetBounds(o, top, w, h); RightDoc.SetBounds(o + w + mid, top, Width - o - w - mid, h);
            detail.SetBounds(o, bottom - dh, Width - o, dh);
        }

        /// <summary>Narrow map of the whole comparison. Click it to jump.</summary>
        sealed class Overview : Control
        {
            readonly TextCompareView view; RowKind[] kinds = new RowKind[0];
            public Overview(TextCompareView v)
            {
                view = v; Cursor = Cursors.Hand; AccessibleName = "Difference overview";
                SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            }
            public void SetRows(RowKind[] k) { kinds = k; Invalidate(); }
            int Extent { get { return Math.Max(1, Math.Min(Height, kinds.Length * view.LeftDoc.Pane.LineHeight)); } }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics; g.Clear(Theme.Gutter);
                int n = kinds.Length, h = Extent;
                for (int i = 0; i < n; i++)
                {
                    if (kinds[i] == RowKind.Same) continue;
                    int s = i; RowKind k = kinds[i];
                    while (i + 1 < n && kinds[i + 1] == k) i++;
                    int y0 = (int)((long)s * h / n), y1 = Math.Max(y0 + Theme.S(2), (int)((long)(i + 1) * h / n));
                    // The left half stands for the old file and the right half for the new one.
                    int x = Theme.S(3), half = (Width - 2 * x) / 2;
                    if (k != RowKind.RightOnly) Theme.Fill(g, k == RowKind.Minor ? Theme.MinorText : Theme.DiffText, new Rectangle(x, y0, half, y1 - y0));
                    if (k != RowKind.LeftOnly) Theme.Fill(g, k == RowKind.Minor ? Theme.MinorText : Theme.DiffText, new Rectangle(x + half, y0, half, y1 - y0));
                }
                TextPane p = view.LeftDoc.Pane;
                if (n > p.PageRows) Theme.Box(g, Theme.Text, new Rectangle(0, (int)((long)p.TopRow * h / n), Width, Math.Max(Theme.S(6), (int)((long)p.PageRows * h / n))));
            }
            void Jump(int y) { TextPane p = view.LeftDoc.Pane; if (kinds.Length > 0) p.ScrollTo(Math.Max(0, (int)((long)y * kinds.Length / Extent) - p.PageRows / 2), p.LeftCell); }
            protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) Jump(e.Y); }
            protected override void OnMouseMove(MouseEventArgs e) { if (e.Button == MouseButtons.Left) Jump(e.Y); }
        }
    }

    public sealed class TextEditView : SessionView
    {
        public readonly DocPanel Doc;
        readonly FindBar find; readonly MenuGroup[] menus;

        public TextEditView(SessionInfo s) : base(s)
        {
            Doc = new DocPanel(this, SessionType.TextEdit, 0, "File to edit");
            find = new FindBar(delegate { return Doc.Pane; });
            Cmd save = new Cmd("Save", delegate { Doc.Save(); }, Keys.Control | Keys.S) { Glyph = Icons.Save, Enabled = delegate { return Doc.Doc.Modified; } };
            Cmd[] edit = TextCmds.Edit(delegate { return Doc.Pane; }), search = TextCmds.Search(delegate { return Doc.Pane; }, find);
            edit[0].Glyph = Icons.Undo; edit[1].Glyph = Icons.Redo; search[0].Glyph = Icons.Search; search[0].Short = "Find"; search[1].Glyph = Icons.Edit; search[1].Short = "Replace";
            Cmd reload = new Cmd("Reload", delegate { if (Doc.Doc.Path.Length > 0 && Doc.ConfirmSave()) Doc.Load(Doc.Doc.Path); }, Keys.F5) { Glyph = Icons.Refresh, Enabled = delegate { return Doc.Doc.Path.Length > 0; } };
            Cmd format = new Cmd("Format", null) { Glyph = Icons.Options, Items = delegate { return Doc.FormatItems(); } };
            bar = new Toolbar(new Cmd[] { HomeCmd, SessionsCmd, null, save, null, edit[0], edit[1], null, search[0], search[1], null, format, reload });
            menus = new MenuGroup[]
            {
                new MenuGroup("File", save, new Cmd("Save as…", delegate { Doc.SaveAs(); }), null, new Cmd("Show in " + Os.FileManager, delegate { Explore(Doc.Doc.Path); }), reload),
                new MenuGroup("Edit", edit), new MenuGroup("Search", search),
                new MenuGroup("View", new Cmd("Show whitespace", delegate { Settings.ShowWhitespace = !Settings.ShowWhitespace; Host.ApplyOptions(); }) { Checked = delegate { return Settings.ShowWhitespace; } })
            };
            Controls.AddRange(new Control[] { Doc, find, bar });
            Doc.Doc.Changed += delegate { Raise(); };
            Doc.Pane.CaretMoved += ShowStatus; Doc.Pane.ZoomChanged += OptionsChanged;
            Doc.Loaded += delegate { Remember(Doc.Doc.Path); };
            Doc.OpenAsHex = delegate(string p) { SessionInfo h = new SessionInfo { Type = SessionType.HexCompare }; h.Paths.Add(p); Host.Replace(this, h); };
            TextCmds.ContextMenu(Doc.Pane, null);
            AcceptDrop(Doc.Pane, delegate(string[] f) { if (Doc.ConfirmSave()) Doc.Load(f[0]); });
        }

        void ShowStatus() { Pos p = Doc.Pane.Caret; Status = Doc.Doc.Count.ToString("N0") + (Doc.Doc.Count == 1 ? " line" : " lines") + "     Ln " + (p.Line + 1) + ", Col " + (Doc.Pane.CaretCell + 1); }
        public override MenuGroup[] Menus { get { return menus; } }
        public override bool Modified { get { return Doc.Doc.Modified; } }
        public override bool ConfirmClose() { return Doc.ConfirmSave(); }
        public override void CheckDisk() { Doc.CheckDisk(); }
        public override void OptionsChanged() { Doc.Pane.LoadFont(); }
        public override void Start() { if (Session.Path(0).Length > 0) Doc.Load(Session.Path(0)); Doc.Pane.Focus(); ShowStatus(); }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (bar == null || find == null) return;
            int top = bar.Bottom + Theme.S(3);
            Doc.SetBounds(0, top, Width, Math.Max(0, (find.Visible ? find.Top : Height) - top));
        }
    }
}
