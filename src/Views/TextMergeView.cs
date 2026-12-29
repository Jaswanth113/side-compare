using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace SideCompare
{
    /// <summary>Three-way merge: left, base and right on top, editable result below.</summary>
    public sealed class TextMergeView : SessionView
    {
        /// <summary>The part of the result that came from one chunk. It follows edits made around it.</summary>
        public sealed class Part { public Chunk Chunk; public int Start, Length; }

        public readonly DocPanel LeftDoc, BaseDoc, RightDoc, Output;
        readonly FindBar find; readonly MenuGroup[] menus;
        List<Chunk> plan = new List<Chunk>();
        public readonly List<Part> Parts = new List<Part>();
        int[] chunkOfRow = new int[0];
        int current = -1;                 // index in Regions
        bool loading, syncing;
        TextPane active;
        const string Marker = "<<<<<<< ";

        public TextMergeView(SessionInfo s) : base(s)
        {
            LeftDoc = Panel(0, "Left file"); RightDoc = Panel(1, "Right file"); BaseDoc = Panel(2, "Common ancestor (optional)"); Output = new DocPanel(this, SessionType.TextMerge, 3, "Result file") { Caption = "Merge result" };
            Output.PathBox.ForSaving = true;
            active = Output.Pane;
            find = new FindBar(delegate { return active; });
            Func<bool> has = delegate { return current >= 0; };
            Cmd tl = new Cmd("Take left", delegate { Take(1); }, Keys.Control | Keys.D1) { Glyph = Icons.Left, Color = Theme.Added, Enabled = has }, tb = new Cmd("Take base", delegate { Take(2); }, Keys.Control | Keys.D2) { Glyph = Icons.Down, Enabled = delegate { return has() && HasBase; } },
                tr = new Cmd("Take right", delegate { Take(3); }, Keys.Control | Keys.D3) { Glyph = Icons.Right, Color = Theme.Added, Enabled = has }, both = new Cmd("Take left, then right", delegate { Take(4); }, Keys.Control | Keys.D4) { Short = "Take both", Glyph = Icons.Add, Enabled = has };
            Cmd nc = new Cmd("Next conflict", delegate { Go(1, true); }, Keys.F7) { Glyph = Icons.Down, Color = Theme.DiffText, Enabled = delegate { return Unresolved > 0; } }, pc = new Cmd("Previous conflict", delegate { Go(-1, true); }, Keys.Shift | Keys.F7) { Short = "Prev Conflict", Glyph = Icons.Up, Color = Theme.DiffText, Enabled = delegate { return Unresolved > 0; } },
                nd = new Cmd("Next change", delegate { Go(1, false); }, Keys.F8) { Glyph = Icons.Down, Color = Theme.Warn, Enabled = delegate { return Parts.Count > 0; } }, pd = new Cmd("Previous change", delegate { Go(-1, false); }, Keys.Shift | Keys.F8) { Short = "Prev change", Glyph = Icons.Up, Color = Theme.Warn, Enabled = delegate { return Parts.Count > 0; } };
            Cmd save = new Cmd("Save result", delegate { Output.Save(); }, Keys.Control | Keys.S) { Short = "Save", Glyph = Icons.Save, Enabled = delegate { return Output.Doc.Modified; } };
            Cmd reload = new Cmd("Reload and merge again", delegate { if (Output.ConfirmSave()) Open(LeftDoc.Doc.Path, RightDoc.Doc.Path, BaseDoc.Doc.Path, Output.PathBox.Path); }, Keys.F5) { Short = "Reload", Glyph = Icons.Refresh };
            bar = new Toolbar(new Cmd[] { HomeCmd, SessionsCmd, null, save, null, nc, pc, nd, pd, null, tl, tb, tr, both, null, reload });
            menus = new MenuGroup[]
            {
                new MenuGroup("File", save, new Cmd("Save result as…", delegate { Output.SaveAs(); }), null, reload),
                new MenuGroup("Edit", TextCmds.Edit(delegate { return active; }).Concat(new Cmd[] { null, tl, tb, tr, both }).ToArray()),
                new MenuGroup("Search", TextCmds.Search(delegate { return active; }, find).Concat(new Cmd[] { null, nc, pc, nd, pd }).ToArray())
            };
            Controls.AddRange(new Control[] { LeftDoc, BaseDoc, RightDoc, Output, find, bar });
            foreach (DocPanel d in Inputs) Setup(d);
            TextPane o = Output.Pane;
            o.Activated += delegate { active = o; }; o.ZoomChanged += OptionsChanged;
            o.BackOf = OutputBack;
            o.IsCurrent = delegate(int r) { return current >= 0 && r >= Parts[current].Start && r < Parts[current].Start + Parts[current].Length; };
            o.CaretMoved += delegate { if (!syncing && o.Focused) { int r = Parts.FindIndex(x => o.Caret.Line >= x.Start && o.Caret.Line < x.Start + x.Length); if (r >= 0 && r != current) SetCurrent(r, false); } ShowStatus(); };
            Output.Doc.Changed += Follow;
            Output.BeforeSave = delegate { int n = Unresolved; return n == 0 || Dlg.Ask(this, "Merge text", n + (n == 1 ? " conflict is" : " conflicts are") + " not resolved. The result will contain conflict markers.", "Save anyway", "Cancel") == 0; };
            Output.PathPicked = delegate(string p) { SetOutput(p); Remember(LeftDoc.Doc.Path, RightDoc.Doc.Path, BaseDoc.Doc.Path, p); };
            TextCmds.ContextMenu(o, delegate { return new Cmd[] { tl, tb, tr, both }; });
        }

        DocPanel[] Inputs { get { return new DocPanel[] { LeftDoc, BaseDoc, RightDoc }; } }
        bool HasBase { get { return BaseDoc.Doc.Path.Length > 0; } }

        DocPanel Panel(int side, string label) { DocPanel d = new DocPanel(this, SessionType.TextMerge, side, label); d.Pane.ReadOnly = true; return d; }

        void Setup(DocPanel d)
        {
            TextPane p = d.Pane; int side = d == LeftDoc ? 0 : d == BaseDoc ? 1 : 2;
            p.BackOf = delegate(int r)
            {
                if (r >= chunkOfRow.Length) return null;
                ChunkKind k = plan[chunkOfRow[r]].Kind;
                if (k == ChunkKind.Conflict) return Theme.DiffBack;
                return k == ChunkKind.Left && side == 0 || k == ChunkKind.Right && side == 2 || k == ChunkKind.Both && side != 1 ? Theme.MinorBack : (Color?)null;
            };
            p.IsCurrent = delegate(int r) { return current >= 0 && r < chunkOfRow.Length && plan[chunkOfRow[r]] == Parts[current].Chunk; };
            p.Scrolled += delegate { foreach (DocPanel x in Inputs) if (x != d) x.Pane.ScrollTo(p.TopRow, p.LeftCell); };
            p.Activated += delegate { active = p; }; p.ZoomChanged += OptionsChanged;
            p.CaretMoved += delegate
            {
                if (syncing || !p.Focused) return;
                int row = p.RowOf(p.Caret.Line);
                if (row < chunkOfRow.Length) { int r = Parts.FindIndex(x => x.Chunk == plan[chunkOfRow[row]]); if (r >= 0) SetCurrent(r, true, false); }
            };
            d.Loaded += delegate { if (!loading) Merge(); };
            AcceptDrop(p, delegate(string[] f) { d.Load(f[0]); });
            TextCmds.ContextMenu(p, null);
        }

        public override MenuGroup[] Menus { get { return menus; } }
        public override bool Modified { get { return Output.Doc.Modified; } }
        /// <summary>The result is saved with no conflicts left. Still correct after the tab is closed.</summary>
        public bool Completed { get { return !Modified && Unresolved == 0 && LeftDoc.Doc.Path.Length > 0 && RightDoc.Doc.Path.Length > 0; } }
        public override bool ConfirmClose() { return Output.ConfirmSave(); }
        public override void CheckDisk() { if (!Output.Doc.Modified) foreach (DocPanel d in Inputs) d.CheckDisk(); }
        public override void OptionsChanged() { foreach (DocPanel d in Inputs) d.Pane.LoadFont(); Output.Pane.LoadFont(); }
        public override void Start() { Open(Session.Path(0), Session.Path(1), Session.Path(2), Session.Path(3)); Output.Pane.Focus(); }

        /// <summary>Loads the inputs and merges them. output may be empty.</summary>
        public void Open(string left, string right, string bas, string output)
        {
            loading = true;
            try
            {
                if (left.Length > 0) LeftDoc.Load(left); else LeftDoc.Clear();
                if (right.Length > 0) RightDoc.Load(right); else RightDoc.Clear();
                if (bas.Length > 0) BaseDoc.Load(bas); else BaseDoc.Clear();
            }
            finally { loading = false; }
            // The output is set first, so that the merge is remembered once and with all its paths.
            if (output.Length > 0) SetOutput(output);
            Merge();
        }

        // Sets where to save. The file that is already there is not loaded.
        void SetOutput(string path)
        {
            Output.Doc.Path = path; Output.Doc.FileSize = -1; Output.PathBox.Path = path; Output.UpdateInfo();
        }

        void Merge()
        {
            if (LeftDoc.Doc.Path.Length == 0 || RightDoc.Doc.Path.Length == 0) { plan = new List<Chunk>(); Parts.Clear(); current = -1; chunkOfRow = new int[0]; Status = "Choose a left and a right file to merge. The common ancestor is optional but resolves most changes by itself."; return; }
            plan = Merge3.Plan(LeftDoc.Doc.Texts, HasBase ? BaseDoc.Doc.Texts : null, RightDoc.Doc.Texts);

            List<int> l = new List<int>(), b = new List<int>(), r = new List<int>(), map = new List<int>();
            List<Line> result = new List<Line>(); Parts.Clear(); current = -1;
            for (int c = 0; c < plan.Count; c++)
            {
                Chunk k = plan[c];
                int n = Math.Max(k.L1 - k.L0, Math.Max(k.R1 - k.R0, k.B1 - k.B0));
                for (int i = 0; i < n; i++)
                {
                    l.Add(k.L0 + i < k.L1 ? k.L0 + i : -1); b.Add(k.B0 + i < k.B1 ? k.B0 + i : -1); r.Add(k.R0 + i < k.R1 ? k.R0 + i : -1); map.Add(c);
                }
                List<Line> part = k.Kind == ChunkKind.Conflict ? ConflictText(k) : k.Kind == ChunkKind.Right ? Lines(RightDoc, k.R0, k.R1) : Lines(LeftDoc, k.L0, k.L1);
                if (k.Kind != ChunkKind.Same) Parts.Add(new Part { Chunk = k, Start = result.Count, Length = part.Count });
                result.AddRange(part);
            }
            chunkOfRow = map.ToArray();
            LeftDoc.Pane.SetRows(l.ToArray()); RightDoc.Pane.SetRows(r.ToArray()); if (HasBase) BaseDoc.Pane.SetRows(b.ToArray());
            foreach (DocPanel d in Inputs) { d.Pane.ExtraCells = Inputs.Max(x => x.Pane.OwnCells); d.Pane.UpdateBars(); }

            loading = true;
            try { Output.Doc.Encoding = LeftDoc.Doc.Encoding; Output.Doc.SetText(TextDoc.Join(result, LeftDoc.Doc.DefaultEol)); Output.Doc.DefaultEol = LeftDoc.Doc.DefaultEol; Output.Doc.MarkUnsaved(); }
            finally { loading = false; }
            Output.Pane.SetSyntax(LeftDoc.Pane.Syntax); Output.UpdateInfo();
            Remember(LeftDoc.Doc.Path, RightDoc.Doc.Path, BaseDoc.Doc.Path, Output.Doc.Path);
            PerformLayout();
            int first = Parts.FindIndex(IsUnresolved);
            if (first < 0 && Parts.Count > 0) first = 0;
            if (first >= 0) SetCurrent(first, true);
            ShowStatus();
        }

        static List<Line> Lines(DocPanel d, int from, int to) { return d.Doc.GetLines(from, to - from).ToList(); }

        List<Line> ConflictText(Chunk k)
        {
            List<Line> r = new List<Line> { new Line(Marker + "LEFT", Eol.None) };
            r.AddRange(Lines(LeftDoc, k.L0, k.L1));
            if (HasBase) { r.Add(new Line("||||||| BASE", Eol.None)); r.AddRange(Lines(BaseDoc, k.B0, k.B1)); }
            r.Add(new Line("=======", Eol.None)); r.AddRange(Lines(RightDoc, k.R0, k.R1)); r.Add(new Line(">>>>>>> RIGHT", Eol.None));
            return r;
        }

        /// <summary>A conflict is open while its opening marker is still in the result.</summary>
        bool IsUnresolved(Part r)
        {
            if (r.Chunk.Kind != ChunkKind.Conflict) return false;
            for (int i = r.Start; i < r.Start + r.Length && i < Output.Doc.Count; i++) if (Output.Doc[i].StartsWith(Marker, StringComparison.Ordinal)) return true;
            return false;
        }
        public int Unresolved { get { return Parts.Count(IsUnresolved); } }

        Color? OutputBack(int row)
        {
            foreach (Part r in Parts) if (row >= r.Start && row < r.Start + r.Length) return IsUnresolved(r) ? Theme.DiffBack : Theme.MinorBack;
            return null;
        }

        // Keeps regions attached to their text when lines are added or removed.
        void Follow(int at, int removed, int added)
        {
            if (loading) return;
            int delta = added - removed;
            foreach (Part r in Parts)
            {
                int end = r.Start + r.Length;
                if (r.Length == 0 && removed == 0 && at == r.Start) r.Length = added;
                else if (r.Start >= at + removed) r.Start += delta;
                else if (end > at) { int s = Math.Min(r.Start, at), e = Math.Max(end + delta, at + added); if (r.Start > at) s = Math.Min(r.Start, at + added); r.Start = s; r.Length = Math.Max(0, e - s); }
            }
            Raise(); ShowStatus();
        }

        public void Take(int what)
        {
            if (current < 0) return;
            Part r = Parts[current]; Chunk k = r.Chunk;
            List<Line> add = what == 1 ? Lines(LeftDoc, k.L0, k.L1) : what == 2 ? Lines(BaseDoc, k.B0, k.B1) : Lines(RightDoc, k.R0, k.R1);
            if (what == 4) add.InsertRange(0, Lines(LeftDoc, k.L0, k.L1));
            int start = Math.Min(r.Start, Output.Doc.Count), len = Math.Min(r.Length, Output.Doc.Count - start);
            Output.Doc.ReplaceLines(start, len, add, Output.Pane.Caret, new Pos(start, 0));
            r.Start = start; r.Length = add.Count;
            Output.Pane.Invalidate(); Raise(); ShowStatus();
            int next = Parts.FindIndex(current, IsUnresolved);
            if (next < 0) next = Parts.FindIndex(IsUnresolved);
            if (next >= 0) SetCurrent(next, true);
        }

        void Go(int direction, bool conflicts)
        {
            for (int i = current + direction; i >= 0 && i < Parts.Count; i += direction)
                if (!conflicts || IsUnresolved(Parts[i])) { SetCurrent(i, true); return; }
            System.Media.SystemSounds.Beep.Play();
        }

        public void SetCurrent(int region, bool scrollOutput, bool scrollInputs = true)
        {
            current = region; syncing = true;
            try
            {
                Part r = Parts[region];
                if (scrollOutput)
                {
                    Pos p = new Pos(Math.Min(r.Start, Output.Doc.Count - 1), 0); Output.Pane.Select(p, p, false);
                    if (r.Start < Output.Pane.TopRow || r.Start + r.Length > Output.Pane.TopRow + Output.Pane.PageRows) Output.Pane.CenterRow(r.Start);
                }
                if (scrollInputs)
                {
                    int row = Array.IndexOf(chunkOfRow, plan.IndexOf(r.Chunk));
                    if (row >= 0 && (row < LeftDoc.Pane.TopRow || row + 2 > LeftDoc.Pane.TopRow + LeftDoc.Pane.PageRows)) LeftDoc.Pane.CenterRow(row);
                }
            }
            finally { syncing = false; }
            foreach (DocPanel d in Inputs) d.Pane.Invalidate();
            Output.Pane.Invalidate(); Raise(); ShowStatus();
        }

        void ShowStatus()
        {
            int n = Unresolved;
            Status = Parts.Count == 0 ? "The files are identical" : (n == 0 ? "All conflicts are resolved" : n + (n == 1 ? " conflict" : " conflicts") + " to resolve") + ", " + Parts.Count + (Parts.Count == 1 ? " change" : " changes") + " in total" + (current >= 0 ? "     Change " + (current + 1) + " of " + Parts.Count : "");
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (bar == null || find == null) return;
            int top = bar.Bottom + Theme.S(3), bottom = find.Visible ? find.Top : Height, gap = Theme.S(5), h = Math.Max(0, (bottom - top - gap) / 2);
            int w = (Width - 2 * gap) / 3;
            LeftDoc.SetBounds(0, top, w, h); BaseDoc.SetBounds(w + gap, top, w, h); RightDoc.SetBounds(2 * (w + gap), top, Width - 2 * (w + gap), h);
            Output.SetBounds(0, top + h + gap, Width, Math.Max(0, bottom - top - h - gap));
        }
    }
}
