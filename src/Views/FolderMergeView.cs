using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace SideCompare
{
    /// <summary>Merges two changed copies of a folder, using their common ancestor when there is one.</summary>
    public sealed class FolderMergeView : SessionView
    {
        // Sides in the grid and scanner: left, base, right. The output is only written to.
        readonly PathBar[] boxes = new PathBar[4]; readonly PairGrid grid = new PairGrid(4); readonly MenuGroup[] menus;
        readonly HashSet<string> expanded = new HashSet<string>(Os.Names);
        readonly Dictionary<string, MergeAction> plan = new Dictionary<string, MergeAction>(Os.Names);
        readonly Dictionary<string, string> results = new Dictionary<string, string>(Os.Names);
        FolderScanner scanner; Node root; CancellationTokenSource cancel; bool busy, writing, changesOnly;
        static readonly string[] Labels = { "Left folder", "Common ancestor (optional)", "Right folder", "Output folder" };
        static readonly int[] PathOrder = { 0, 2, 1, 3 };      // sessions store left, right, base, output

        public FolderMergeView(SessionInfo s) : base(s)
        {
            for (int i = 0; i < 4; i++)
            {
                int n = i;
                boxes[i] = new PathBar(false, Labels[i]) { Folders = true, Recent = delegate { return Settings.RecentPaths(PathOrder[n], SessionType.FolderMerge); } };
                boxes[i].PathChosen += delegate(string p) { if (writing) { boxes[n].Path = boxes[n].Path; return; } boxes[n].Path = p; if (n == 3) Store(); else Scan(); Raise(); };
                Controls.Add(boxes[i]);
            }
            grid.SideTitles = new string[] { "Left", "Base", "Right", "Output" };
            grid.Cols = new GridCol[] { new GridCol("Name", 120, false, true), new GridCol("Size", 96, true) };
            grid.OwnTitles[3] = new string[] { "Name", "Action" };
            grid.EmptyText = "Choose a left, a right and an output folder. A common ancestor lets unchanged files resolve by themselves.";
            grid.Toggled += Toggle; grid.RowActivated += Activate;
            Func<bool> any = delegate { return !busy && grid.SelectedCount > 0; };
            Cmd go = new Cmd("Merge now…", Run) { Short = "Merge Now", Glyph = Icons.Play, Color = Theme.Ok, Enabled = delegate { return !busy && root != null && boxes[3].Path.Length > 0; } };
            Cmd left = new Cmd("Take left", delegate { Choose(MergeAction.TakeLeft); }, Keys.Control | Keys.D1) { Glyph = Icons.Left, Color = Theme.Added, Enabled = any }, right = new Cmd("Take right", delegate { Choose(MergeAction.TakeRight); }, Keys.Control | Keys.D3) { Glyph = Icons.Right, Color = Theme.Added, Enabled = any };
            Cmd leave = new Cmd("Leave for later", delegate { Choose(MergeAction.Conflict); }) { Short = "Leave", Glyph = Icons.Remove, Enabled = any };
            Cmd open = new Cmd("Merge this file by hand", delegate { if (grid.FocusRow >= 0) Activate(grid.FocusRow); }) { Short = "Open", Glyph = Icons.Edit, Enabled = any };
            Cmd changes = new Cmd("Show only changes", delegate { changesOnly = !changesOnly; ShowRows(); Raise(); }) { Short = "Changes", Glyph = "\u2260", Color = Theme.DiffText, Checked = delegate { return changesOnly; } };
            Cmd expand = new Cmd("Expand all", delegate { if (root != null) foreach (Node n in All(root)) if (n.IsDir) expanded.Add(n.Rel); ShowRows(); }) { Short = "Expand", Glyph = Icons.Expand }, collapse = new Cmd("Collapse all", delegate { expanded.Clear(); ShowRows(); }) { Short = "Collapse", Glyph = Icons.Collapse };
            Cmd next = new Cmd("Next conflict", delegate { if (!grid.Find(1, r => r.Differs)) System.Media.SystemSounds.Beep.Play(); }, Keys.F7) { Glyph = Icons.Down, Color = Theme.DiffText }, refresh = new Cmd("Refresh", Scan, Keys.F5) { Glyph = Icons.Refresh, Enabled = delegate { return !writing; } };
            Cmd stop = new Cmd("Stop", delegate { if (cancel != null) cancel.Cancel(); }) { Glyph = Icons.Stop, Enabled = delegate { return busy; } };
            menus = new MenuGroup[] { new MenuGroup("File", go, open, null, refresh, stop), new MenuGroup("Edit", new Cmd("Select all", grid.SelectAll, Keys.Control | Keys.A), null, left, right, leave), new MenuGroup("View", changes, expand, collapse, null, next) };
            bar = new Toolbar(new Cmd[] { HomeCmd, SessionsCmd, null, go, null, left, right, leave, open, null, changes, next, null, expand, collapse, null, refresh, stop });
            ContextMenuStrip m = new ContextMenuStrip { Font = Theme.Ui }; m.Items.Add("");
            m.Opening += delegate(object o, System.ComponentModel.CancelEventArgs e) { e.Cancel = grid.SelectedCount == 0; Cmd.Fill(m.Items, new Cmd[] { open, null, left, right, leave }); };
            grid.ContextMenuStrip = m;
            Controls.Add(grid); Controls.Add(bar);
        }

        protected override void Dispose(bool disposing) { if (disposing && cancel != null) cancel.Cancel(); base.Dispose(disposing); }
        public override MenuGroup[] Menus { get { return menus; } }
        public bool Busy { get { return busy; } }
        public override bool ConfirmClose()
        {
            if (!writing) return true;
            Dlg.Info(this, "Merge folders", "Files are still being written. Wait for that to finish, or choose Stop first.");
            return false;
        }
        public override void Start()
        {
            for (int i = 0; i < 4; i++) boxes[PathOrder[i]].Path = Session.Path(i);
            Scan(); grid.Focus();
        }
        void Store() { Remember(boxes[0].Path, boxes[2].Path, boxes[1].Path, boxes[3].Path); }

        void Scan()
        {
            if (writing) return;
            if (cancel != null) cancel.Cancel();
            root = null; plan.Clear(); results.Clear(); busy = false; Store();
            if (boxes[0].Path.Length == 0 || boxes[2].Path.Length == 0) { ShowRows(); Status = "Choose the folders to merge"; return; }
            for (int i = 0; i < 3; i++) if (boxes[i].Path.Length > 0 && !Directory.Exists(FileIO.Long(boxes[i].Path))) { ShowRows(); Dlg.Info(this, "Merge folders", "This folder was not found:\n" + boxes[i].Path); return; }
            cancel = new CancellationTokenSource(); CancellationTokenSource mine = cancel; busy = true; Status = "Comparing folders…";
            FolderScanner sc = new FolderScanner(new string[] { boxes[0].Path, boxes[1].Path, boxes[2].Path }, CompareMode.Contents, new NameFilter(""), null, mine.Token);
            Node found = null; Dictionary<string, MergeAction> actions = new Dictionary<string, MergeAction>(Os.Names); bool hasBase = boxes[1].Path.Length > 0;
            Background(delegate
            {
                found = sc.Scan();
                foreach (Node n in All(found))
                {
                    if (n.IsDir) continue;
                    MergeAction a;
                    try
                    {
                        a = n.Sides.Any(x => x.HasValue && x.Value.IsLink) ? MergeAction.Conflict : FolderMergePlan.For(n, hasBase, delegate(int i, int j) { return sc.SameFile(n, i, j); });
                        // Try the merge now, so that conflicts show up before anything is written.
                        TextEncoding enc;
                        if (a == MergeAction.Combine && Merged(sc, n, out enc) == null) a = MergeAction.Conflict;
                    }
                    catch (IOException e) { n.Error = e.Message; a = MergeAction.Conflict; }
                    catch (UnauthorizedAccessException e) { n.Error = e.Message; a = MergeAction.Conflict; }
                    actions[n.Rel] = a;
                }
            }, delegate(Exception e)
            {
                if (cancel != mine) return;
                busy = false;
                if (e is OperationCanceledException) { Status = "Stopped"; return; }
                if (e != null) { Dlg.Info(this, "Merge folders", "The folders could not be compared.\n\n" + e.Message); return; }
                scanner = sc; root = found; foreach (KeyValuePair<string, MergeAction> a in actions) plan[a.Key] = a.Value;
                ShowRows(); Raise();
            });
            Raise();
        }

        static IEnumerable<Node> All(Node n) { foreach (Node c in n.Children) { yield return c; foreach (Node k in All(c)) yield return k; } }

        static string ActionText(MergeAction a)
        {
            switch (a) { case MergeAction.Unchanged: return "Copy"; case MergeAction.TakeLeft: return "Take left"; case MergeAction.TakeRight: return "Take right"; case MergeAction.Combine: return "Merge"; case MergeAction.Delete: return "Delete"; default: return "Conflict"; }
        }
        Color ColorOf(MergeAction a) { return a == MergeAction.Conflict ? Theme.DiffText : a == MergeAction.Unchanged ? Theme.Dim : a == MergeAction.Delete ? Theme.Warn : a == MergeAction.Combine ? Theme.Ok : Theme.Added; }

        void ShowRows()
        {
            List<GridRow> rows = new List<GridRow>();
            if (root != null) Add(root, 0, rows);
            grid.SetRows(rows);
            if (root == null) return;
            int conflicts = plan.Values.Count(a => a == MergeAction.Conflict), changed = plan.Values.Count(a => a != MergeAction.Unchanged);
            Status = plan.Count.ToString("N0") + " files, " + changed + " changed, " + conflicts + (conflicts == 1 ? " conflict" : " conflicts") + (boxes[3].Path.Length == 0 ? "     Choose an output folder to continue" : "");
        }

        bool Changed(Node n) { return n.IsDir ? n.Children.Any(Changed) : plan[n.Rel] != MergeAction.Unchanged; }

        void Add(Node dir, int depth, List<GridRow> rows)
        {
            foreach (Node n in dir.Children)
            {
                if (changesOnly && !Changed(n)) continue;
                bool open = n.IsDir && expanded.Contains(n.Rel);
                MergeAction a = n.IsDir ? n.Children.Any(HasConflict) ? MergeAction.Conflict : MergeAction.Unchanged : plan[n.Rel];
                GridRow r = new GridRow { Tag = n.Rel, Depth = depth, CanExpand = n.IsDir && n.Children.Count > 0, Expanded = open, Cells = new string[4][], Colors = new Color?[4], Icons = new string[4], Differs = !open && a == MergeAction.Conflict };
                for (int s = 0; s < 3; s++)
                {
                    if (!n.Exists(s)) continue;
                    r.Cells[s] = new string[] { n.Sides[s].Value.Name, n.IsDir ? "" : n.Sides[s].Value.Size.ToString("N0") }; r.Icons[s] = n.IsDir ? "folder" : "file";
                    if (!n.IsDir && (a == MergeAction.Conflict && s != 1 || a == MergeAction.Combine && s != 1 || a == MergeAction.TakeLeft && s == 0 || a == MergeAction.TakeRight && s == 2)) r.Colors[s] = a == MergeAction.Conflict ? Theme.DiffText : Theme.Added;
                }
                string done;
                r.Cells[3] = new string[] { n.Name, n.IsDir ? a == MergeAction.Conflict ? "Has conflicts" : "" : results.TryGetValue(n.Rel, out done) ? done : ActionText(a) }; r.Icons[3] = n.IsDir ? "folder" : "file"; r.Colors[3] = n.IsDir && a != MergeAction.Conflict ? (Color?)null : ColorOf(a);
                rows.Add(r);
                if (open) Add(n, depth + 1, rows);
            }
        }
        bool HasConflict(Node n) { return n.IsDir ? n.Children.Any(HasConflict) : plan[n.Rel] == MergeAction.Conflict; }

        Node Find(string rel) { return All(root).FirstOrDefault(n => Os.Names.Equals(n.Rel, rel)); }
        void Toggle(int row) { string rel = (string)grid.Rows[row].Tag; if (!expanded.Remove(rel)) expanded.Add(rel); ShowRows(); }
        string In(Node n, int side) { return n.Exists(side) ? Path.Combine(scanner.Roots[side], n.Rel) : ""; }

        void Activate(int row)
        {
            Node n = Find((string)grid.Rows[row].Tag);
            if (n == null || busy) return;
            if (n.IsDir) { Toggle(row); return; }
            if (!n.Exists(0) || !n.Exists(2)) { Dlg.Info(this, "Merge folders", "This file exists on only one side. Use Take left or Take right to decide what happens to it."); return; }
            if (n.Mixed) { Dlg.Info(this, "Merge folders", n.Error); return; }
            if (boxes[3].Path.Length == 0) { Dlg.Info(this, "Merge folders", "Choose an output folder first."); return; }
            SessionInfo s = new SessionInfo { Type = SessionType.TextMerge };
            s.Paths.AddRange(new string[] { In(n, 0), In(n, 2), In(n, 1), Path.Combine(boxes[3].Path, n.Rel) });
            Try("The output folder could not be created.", delegate { Directory.CreateDirectory(FileIO.Long(Path.GetDirectoryName(s.Paths[3]))); Host.Open(s); });
        }

        void Choose(MergeAction a)
        {
            foreach (GridRow g in grid.SelectedRows.ToList())
            {
                Node n = Find((string)g.Tag); if (n == null) continue;
                foreach (Node f in n.Files())
                {
                    if (f.IsDir || f.Mixed || f.Error != null || f.Sides.Any(x => x.HasValue && x.Value.IsLink)) continue;
                    results.Remove(f.Rel);
                    // Taking a side that does not have the file means the file goes away.
                    plan[f.Rel] = a == MergeAction.TakeLeft && !f.Exists(0) || a == MergeAction.TakeRight && !f.Exists(2) ? MergeAction.Delete : a;
                }
            }
            ShowRows();
        }

        public void Run()
        {
            string output = boxes[3].Path;
            int conflicts = plan.Values.Count(a => a == MergeAction.Conflict), deletes = plan.Count(a => a.Value == MergeAction.Delete && File.Exists(FileIO.Long(Path.Combine(output, a.Key))));
            if (Dlg.Ask(this, "Merge folders", "Write the merged files to this folder? Existing files with the same names are replaced.\n" + output + (deletes > 0 ? "\n\n" + deletes + " removed file(s) will move from it to the " + Os.Bin + "." : "") + (conflicts > 0 ? "\n\n" + conflicts + " conflict(s) will be left for you to resolve." : ""), "Merge", "Cancel") != 0) return;
            if (cancel != null) cancel.Cancel();
            cancel = new CancellationTokenSource(); CancellationToken token = cancel.Token; busy = writing = true; Status = "Merging…"; Raise();
            Dictionary<string, MergeAction> after = new Dictionary<string, MergeAction>(); Dictionary<string, string> done = new Dictionary<string, string>(); List<Node> files = All(root).Where(n => !n.IsDir).ToList();
            Background(delegate
            {
                foreach (Node n in files)
                {
                    if (token.IsCancellationRequested) break;
                    string to = Path.Combine(output, n.Rel);
                    try
                    {
                        switch (plan[n.Rel])
                        {
                            case MergeAction.Unchanged: case MergeAction.TakeLeft: CopyTo(In(n, 0), to); done[n.Rel] = "Done"; break;
                            case MergeAction.TakeRight: CopyTo(In(n, 2), to); done[n.Rel] = "Done"; break;
                            case MergeAction.Delete: FileIO.Recycle(to); done[n.Rel] = "Deleted"; break;
                            case MergeAction.Combine:
                                if (Combine(n, to)) done[n.Rel] = "Merged"; else after[n.Rel] = MergeAction.Conflict;
                                break;
                        }
                    }
                    catch (IOException e) { done[n.Rel] = "Failed: " + e.Message; }
                    catch (UnauthorizedAccessException e) { done[n.Rel] = "Failed: " + e.Message; }
                }
            }, delegate(Exception e)
            {
                busy = writing = false;
                foreach (KeyValuePair<string, MergeAction> a in after) plan[a.Key] = a.Value;
                foreach (KeyValuePair<string, string> d in done) results[d.Key] = d.Value;
                ShowRows(); Raise();
                int left = plan.Values.Count(a => a == MergeAction.Conflict), failed = done.Values.Count(v => v.StartsWith("Failed"));
                if (e != null) Dlg.Info(this, "Merge folders", "The merge stopped early.\n\n" + e.Message);
                else Dlg.Info(this, "Merge folders", (token.IsCancellationRequested ? "Stopped. " : "") + done.Count(d => !d.Value.StartsWith("Failed")) + " files written or updated." + (failed > 0 ? "\n\n" + failed + " failed. The Action column shows why." : "") + (left > 0 ? "\n\n" + left + " conflict(s) left. Double-click one to resolve it in Text Merge." : ""));
            });
        }

        static void CopyTo(string from, string to) { if (!Os.Names.Equals(from, to)) FileIO.CopyFile(from, to); }

        /// <summary>The merged text, or null when the changes conflict or a file is not text.</summary>
        static string Merged(FolderScanner sc, Node n, out TextEncoding enc)
        {
            TextDoc[] d = new TextDoc[3]; enc = null;
            for (int s = 0; s < 3; s++)
            {
                string path = Path.Combine(sc.Roots[s], n.Rel);
                if (TextDoc.LooksBinary(FileIO.ReadAll(path))) return null;
                d[s] = new TextDoc(); d[s].Load(path);
            }
            string text = Merge3.Combine(d[0], d[1], d[2]);
            if (text != null) enc = d[0].Encoding.CanWrite(text) ? d[0].Encoding : TextEncoding.Utf8;
            return text;
        }

        bool Combine(Node n, string to)
        {
            TextEncoding enc; string text = Merged(scanner, n, out enc);
            if (text == null) return false;
            Directory.CreateDirectory(FileIO.Long(Path.GetDirectoryName(to)));
            FileIO.WriteAll(to, enc.Encode(text), Settings.Backup);
            return true;
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (bar == null) return;
            int top = bar.Bottom + Theme.S(3), gap = Theme.S(5), w = (Width - gap) / 2, h = Theme.S(26);
            boxes[0].SetBounds(0, top, w, h); boxes[2].SetBounds(w + gap, top, Width - w - gap, h); top += h + Theme.S(4);
            boxes[1].SetBounds(0, top, w, h); boxes[3].SetBounds(w + gap, top, Width - w - gap, h); top += h + Theme.S(4);
            grid.SetBounds(0, top, Width, Math.Max(0, Height - top));
        }
    }
}
