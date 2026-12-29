using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace SideCompare
{
    /// <summary>One step of a copy, move, delete or sync job.</summary>
    public sealed class FileOp
    {
        public enum Kind { Copy, MakeFolder, Recycle, RemoveEmptyFolder }
        public Kind What; public string From, To;
        public FileOp(Kind k, string from, string to = null) { What = k; From = from; To = to; }

        public void Run()
        {
            switch (What)
            {
                case Kind.Copy: FileIO.CopyFile(From, To); break;
                case Kind.MakeFolder: Directory.CreateDirectory(FileIO.Long(From)); break;
                case Kind.Recycle: FileIO.Recycle(From); break;
                case Kind.RemoveEmptyFolder:
                    // Folders that still hold items, for example filtered ones, stay.
                    string p = FileIO.Long(From);
                    if (Directory.Exists(p) && !Directory.EnumerateFileSystemEntries(p).Any()) Directory.Delete(p);
                    break;
            }
        }
    }

    /// <summary>Folder Compare and Folder Sync.</summary>
    public sealed class FolderView : PairView
    {
        readonly PairGrid grid = new PairGrid(2); readonly MenuGroup[] menus;
        readonly bool sync;
        readonly TextBox filterBox = new TextBox { BorderStyle = BorderStyle.FixedSingle, AccessibleName = "Name filter" };
        readonly FlatButton modeButton = new FlatButton("", null, "How files are compared") { Arrow = true }, syncButton = new FlatButton("", null, "What the sync does") { Arrow = true };
        readonly Panel options = new Panel();
        readonly HashSet<string> expanded = new HashSet<string>(Os.Names);
        readonly Dictionary<string, SyncAction> chosen = new Dictionary<string, SyncAction>(Os.Names);
        readonly ConcurrentDictionary<string, bool> cache = new ConcurrentDictionary<string, bool>();
        readonly System.Windows.Forms.Timer progress = new System.Windows.Forms.Timer { Interval = 300 };
        CompareMode mode; SyncMode syncMode;
        FolderScanner scanner; CancellationTokenSource cancel; Node root;
        bool busy, orphansOnly; int jobDone, jobTotal;
        public Node Root { get { return root; } }
        public bool Busy { get { return busy; } }

        public FolderView(SessionInfo s) : base(s, false)
        {
            sync = s.Type == SessionType.FolderSync;
            Enum.TryParse(s.Get("mode", "Contents"), out mode); Enum.TryParse(s.Get("sync", "UpdateRight"), out syncMode);
            LeftBox.Folders = RightBox.Folders = true;
            grid.Cols = new GridCol[] { new GridCol("Name", 200, false, true), new GridCol("Size", 84, true), new GridCol("Modified", 126, sample: "2026-12-30 00:00:00") };
            grid.EmptyText = "Choose a left and a right folder to " + (sync ? "synchronise." : "compare.");
            grid.Toggled += Toggle; grid.RowActivated += Activate; grid.SelectionChanged += delegate { ShowStatus(); };
            if (sync) grid.MidClicked += CycleAction;
            filterBox.Text = s.Get("names", ""); filterBox.KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Reload(); } };
            Theme.Cue(filterBox, "Filter, for example  *.cs;-*.log;-node_modules" + Path.DirectorySeparatorChar);
            modeButton.Menu = delegate
            {
                return new Cmd[] { ModeCmd("File contents", CompareMode.Contents), ModeCmd("Size and modified time (fast)", CompareMode.SizeAndTime), ModeCmd("Size only", CompareMode.Size) };
            };
            syncButton.Menu = delegate
            {
                return new Cmd[] { SyncCmd("Update right: copy new and newer files", SyncMode.UpdateRight), SyncCmd("Update left: copy new and newer files", SyncMode.UpdateLeft), SyncCmd("Update both sides", SyncMode.UpdateBoth), null,
                    SyncCmd("Mirror to right: make right match left, including deletions", SyncMode.MirrorRight), SyncCmd("Mirror to left: make left match right, including deletions", SyncMode.MirrorLeft) };
            };
            options.Controls.Add(filterBox); options.Controls.Add(modeButton); if (sync) options.Controls.Add(syncButton);
            options.Layout += delegate
            {
                int x = Theme.S(4), h = Theme.S(24);
                if (sync) { syncButton.SetBounds(x, 1, syncButton.PreferredWidth, h); x += syncButton.Width + Theme.S(10); }
                modeButton.SetBounds(x, 1, modeButton.PreferredWidth, h); x += modeButton.Width + Theme.S(10);
                filterBox.SetBounds(x, 1, Math.Max(Theme.S(60), Math.Min(Theme.S(420), options.Width - x - Theme.S(6))), h);
            };
            progress.Tick += delegate { if (busy && jobTotal == 0 && root != null) { FolderScanner.Aggregate(root); ShowRows(); } ShowStatus(); };

            Func<bool> any = delegate { return !busy && grid.SelectedCount > 0; }, one = delegate { return !busy && grid.SelectedCount == 1; }, idle = delegate { return !busy && root != null; };
            Cmd[] f = FilterCmds(), n = StepCmds(grid);
            Cmd orphans = new Cmd("Show only items on one side", delegate { orphansOnly = !orphansOnly; ShowRows(); Raise(); }) { Short = "One Side", Glyph = "\u25D0", Color = Theme.OrphanText, Checked = delegate { return orphansOnly; } };
            Cmd right = new Cmd("Copy to right", delegate { Copy(0, 1, false); }, Keys.Control | Keys.R) { Short = "Copy Right", Glyph = Icons.Right, Color = Theme.Arrow, Enabled = any }, left = new Cmd("Copy to left", delegate { Copy(1, 0, false); }, Keys.Control | Keys.L) { Short = "Copy Left", Glyph = Icons.Left, Color = Theme.Arrow, Enabled = any };
            Cmd mright = new Cmd("Move to right", delegate { Copy(0, 1, true); }) { Enabled = any }, mleft = new Cmd("Move to left", delegate { Copy(1, 0, true); }) { Enabled = any };
            Cmd delete = new Cmd("Delete…", Delete, Keys.Delete) { Glyph = Icons.Delete, Color = Theme.DiffText, Enabled = any };
            Cmd rename = new Cmd("Rename…", Rename, Keys.F2) { Enabled = one }, folder = new Cmd("New folder…", NewFolder) { Enabled = idle };
            Cmd open = new Cmd("Open comparison", delegate { if (grid.FocusRow >= 0) Activate(grid.FocusRow); }) { Enabled = one }, explore = new Cmd("Show in " + Os.FileManager, delegate { Node x = Selected().FirstOrDefault(); if (x != null) Explore(PathOf(x, x.Exists(grid.ActiveSide) ? grid.ActiveSide : 1 - grid.ActiveSide)); }) { Enabled = one };
            Cmd exclude = new Cmd("Exclude from comparison", Exclude) { Enabled = any };
            Cmd expand = new Cmd("Expand all", delegate { if (root != null) Folders(root).ToList().ForEach(x => expanded.Add(x.Rel)); ShowRows(); }) { Short = "Expand", Glyph = Icons.Expand, Enabled = idle }, collapse = new Cmd("Collapse all", delegate { expanded.Clear(); ShowRows(); }) { Short = "Collapse", Glyph = Icons.Collapse, Enabled = idle };
            Cmd go = new Cmd("Synchronise now…", RunSync) { Short = "Sync Now", Glyph = Icons.Play, Color = Theme.Ok, Enabled = delegate { return idle() && Ready; } };
            Cmd stop = new Cmd("Stop", delegate { if (cancel != null) cancel.Cancel(); }) { Glyph = Icons.Stop, Enabled = delegate { return busy; } };
            Cmd refresh = ReloadCmd; refresh.Text = "Refresh"; Func<bool> notBusy = delegate { return !busy || jobTotal == 0; }; refresh.Enabled = notBusy; Cmd swap = SwapCmd; swap.Enabled = notBusy;
            menus = new MenuGroup[]
            {
                new MenuGroup("File", open, explore, null, GridReport(grid), refresh, stop),
                new MenuGroup("Edit", new Cmd("Select all", grid.SelectAll, Keys.Control | Keys.A), null, right, left, mright, mleft, null, delete, rename, folder, null, exclude),
                new MenuGroup("View", f.Concat(new Cmd[] { orphans, null }).Concat(n).Concat(new Cmd[] { null, expand, collapse, null, swap }).ToArray())
            };
            List<Cmd> t = new List<Cmd> { HomeCmd, SessionsCmd, null }; t.AddRange(new Cmd[] { n[1], n[0], null }); t.AddRange(f); t.Add(orphans); t.Add(null);
            if (sync) { t.Add(go); t.Add(null); menus[0].Items = new Cmd[] { go, null }.Concat(menus[0].Items).ToArray(); }
            t.AddRange(new Cmd[] { right, left, delete, null, expand, collapse, null, swap, refresh, stop });
            ContextMenuStrip m = new ContextMenuStrip { Font = Theme.Ui }; m.Items.Add("");
            m.Opening += delegate(object o, System.ComponentModel.CancelEventArgs e) { e.Cancel = grid.SelectedCount == 0; Cmd.Fill(m.Items, new Cmd[] { open, explore, null, right, left, mright, mleft, null, delete, rename, folder, null, exclude }); };
            grid.ContextMenuStrip = m;
            Labels(); SetContent(new Toolbar(t), grid, options);
        }


        protected override void Dispose(bool disposing) { if (disposing) { if (cancel != null) cancel.Cancel(); progress.Dispose(); } base.Dispose(disposing); }

        Cmd ModeCmd(string text, CompareMode m) { return new Cmd(text, delegate { mode = m; Labels(); Reload(); }) { Checked = delegate { return mode == m; } }; }
        Cmd SyncCmd(string text, SyncMode m) { return new Cmd(text, delegate { syncMode = m; chosen.Clear(); Labels(); ShowRows(); Raise(); }) { Checked = delegate { return syncMode == m; } }; }
        void Labels()
        {
            modeButton.Text = "Compare by " + (mode == CompareMode.Contents ? "contents" : mode == CompareMode.Size ? "size" : "size and time");
            syncButton.Text = syncMode == SyncMode.UpdateRight ? "Update right" : syncMode == SyncMode.UpdateLeft ? "Update left" : syncMode == SyncMode.UpdateBoth ? "Update both" : syncMode == SyncMode.MirrorRight ? "Mirror to right" : "Mirror to left";
            Session.Options["mode"] = mode.ToString(); if (sync) Session.Options["sync"] = syncMode.ToString();
            options.PerformLayout();
        }

        public override MenuGroup[] Menus { get { return menus; } }
        /// <summary>Both folders exist and were read. Deleting is never allowed without this.</summary>
        bool Ready { get { return root != null && root.Exists(0) && root.Exists(1); } }
        string PathOf(Node n, int side) { return n.Rel.Length == 0 ? scanner.Roots[side] : Path.Combine(scanner.Roots[side], n.Rel); }
        public override bool ConfirmClose()
        {
            if (!busy || jobTotal == 0) return true;
            Dlg.Info(this, "Side-Compare", "Files are still being copied or deleted. Wait for that to finish, or choose Stop first.");
            return false;
        }

        // ---- scanning ----

        protected override void Compare()
        {
            if (cancel != null) cancel.Cancel();
            Session.Options["names"] = filterBox.Text.Trim();
            string l = LeftBox.Path, r = RightBox.Path;
            if (l.Length == 0 || r.Length == 0) { root = null; busy = false; progress.Stop(); ShowRows(); return; }
            foreach (string p in new string[] { l, r }) if (!Directory.Exists(FileIO.Long(p))) { root = null; busy = false; progress.Stop(); ShowRows(); Dlg.Info(this, "Side-Compare", "This folder was not found:\n" + p); return; }
            cancel = new CancellationTokenSource();
            CancellationTokenSource mine = cancel; FolderScanner sc = new FolderScanner(new string[] { l, r }, mode, new NameFilter(filterBox.Text), cache, mine.Token);
            busy = true; jobTotal = 0; progress.Start();
            Node found = null;
            // The tree appears as soon as it is listed. File contents are read afterwards.
            Background(delegate { found = sc.Scan(); }, delegate(Exception e)
            {
                if (cancel != mine) return;
                if (e != null) { Finish(e); return; }
                scanner = sc; root = found; ShowRows();
                Background(delegate { sc.CompareContents(found); }, delegate(Exception e2) { if (cancel == mine) Finish(e2); });
            });
            Raise();
        }

        void Finish(Exception e)
        {
            busy = false; progress.Stop(); jobTotal = 0;
            if (root != null) FolderScanner.Aggregate(root);
            ShowRows(); Raise();
            if (e is OperationCanceledException) Status = "Stopped. Files marked … were not compared.";
            else if (e != null) Dlg.Info(this, "Side-Compare", "The folders could not be compared.\n\n" + e.Message);
        }

        // ---- rows ----

        static IEnumerable<Node> Folders(Node n) { foreach (Node c in n.Children) if (c.IsDir) { yield return c; foreach (Node k in Folders(c)) yield return k; } }
        static IEnumerable<Node> All(Node n) { foreach (Node c in n.Children) { yield return c; foreach (Node k in All(c)) yield return k; } }

        bool Visible_(Node n)
        {
            if (n.IsDir && n.Children.Count > 0) return n.Children.Any(Visible_);
            if (orphansOnly && n.Status != FileStatus.Orphan) return false;
            return filter == RowFilter.All || n.Status == FileStatus.Pending || n.Status == FileStatus.Same == (filter == RowFilter.Same);
        }

        public SyncAction ActionFor(Node n)
        {
            SyncAction a;
            if (chosen.TryGetValue(n.Rel, out a)) return a;
            return n.IsDir && n.Children.Count > 0 ? SyncAction.None : SyncPlan.For(n, syncMode);
        }

        protected override void ShowRows()
        {
            List<GridRow> rows = new List<GridRow>();
            if (root != null) AddRows(root, 0, rows);
            grid.SetRows(rows); ShowStatus();
        }

        void AddRows(Node dir, int depth, List<GridRow> rows)
        {
            foreach (Node n in dir.Children)
            {
                if (!Visible_(n)) continue;
                bool open = n.IsDir && expanded.Contains(n.Rel);
                GridRow r = new GridRow { Tag = n.Rel, Depth = depth, CanExpand = n.IsDir && n.Children.Count > 0, Expanded = open, Cells = new string[2][], Colors = new Color?[2], Icons = new string[2] };
                for (int s = 0; s < 2; s++)
                {
                    if (!n.Exists(s)) continue;
                    FileIO.Item it = n.Sides[s].Value;
                    r.Cells[s] = new string[] { it.Name + (it.IsLink ? "  (link)" : ""), it.IsDir ? "" : it.Size.ToString("N0"), it.TimeUtc == DateTime.MinValue ? "" : it.TimeUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") };
                    r.Icons[s] = !it.IsDir ? "file" : n.Status == FileStatus.Same ? "folder-same" : n.Status == FileStatus.Different || n.Status == FileStatus.Error ? "folder-diff" : n.Status == FileStatus.Orphan ? "folder-one" : "folder";
                    bool older = s == 0 ? n.Newer > 0 : n.Newer < 0;
                    r.Colors[s] = n.Status == FileStatus.Orphan ? Theme.OrphanText : n.Status == FileStatus.Error ? Theme.DiffText : n.Status == FileStatus.Pending ? Theme.Dim : n.Status == FileStatus.Different ? n.IsDir ? Theme.Text : older ? Theme.Dim : Theme.DiffText : (Color?)null;
                }
                r.Mid = n.Status == FileStatus.Same ? "=" : n.Status == FileStatus.Different ? "\u2260" : n.Status == FileStatus.Pending ? "\u2026" : n.Status == FileStatus.Error ? "!" : n.Exists(0) ? "\u2212" : "+";
                r.MidColor = n.Status == FileStatus.Same || n.Status == FileStatus.Pending ? Theme.Dim : n.Status == FileStatus.Orphan ? Theme.OrphanText : Theme.DiffText;
                if (sync)
                {
                    SyncAction a = ActionFor(n);
                    r.Mid = a == SyncAction.CopyRight ? "\u2192" : a == SyncAction.CopyLeft ? "\u2190" : a == SyncAction.DeleteLeft || a == SyncAction.DeleteRight ? "\u2715" : a == SyncAction.Conflict ? n.Status == FileStatus.Pending ? "\u2026" : "?" : n.Status == FileStatus.Same ? "=" : null;
                    r.MidColor = a == SyncAction.CopyRight || a == SyncAction.CopyLeft ? Theme.Arrow : a == SyncAction.None ? Theme.Dim : a == SyncAction.Conflict ? Theme.Warn : Theme.DiffText;
                }
                rows.Add(r);
                // Open folders are skipped so that stepping lands on the files inside.
                r.Differs = !open && n.Status != FileStatus.Same && n.Status != FileStatus.Pending;
                if (open) AddRows(n, depth + 1, rows);
            }
        }

        Node Find(string rel)
        {
            Node n = root;
            foreach (string part in rel.Split(Path.DirectorySeparatorChar)) { if (n == null) return null; n = n.Children.FirstOrDefault(c => Os.Names.Equals(c.Name, part)); }
            return n;
        }
        List<Node> Selected() { return root == null ? new List<Node>() : grid.SelectedRows.Select(r => Find((string)r.Tag)).Where(n => n != null).ToList(); }

        void Toggle(int row) { string rel = (string)grid.Rows[row].Tag; if (!expanded.Remove(rel)) expanded.Add(rel); ShowRows(); }

        void Activate(int row)
        {
            Node n = Find((string)grid.Rows[row].Tag);
            if (n == null) return;
            if (n.IsDir) { if (n.Children.Count > 0) Toggle(row); return; }
            if (n.Mixed) { Dlg.Info(this, "Side-Compare", n.Error); return; }
            string l = n.Exists(0) ? PathOf(n, 0) : "", r = n.Exists(1) ? PathOf(n, 1) : "";
            SessionInfo s = new SessionInfo { Type = Program.Guess(l, r) }; s.Paths.Add(l); s.Paths.Add(r);
            Host.Open(s);
        }

        void CycleAction(int row)
        {
            Node n = Find((string)grid.Rows[row].Tag);
            if (n == null || busy || n.IsDir && n.Children.Count > 0 || n.Status == FileStatus.Same || n.Status == FileStatus.Error) return;
            List<SyncAction> can = new List<SyncAction> { SyncAction.None };
            if (n.Exists(0)) can.Add(SyncAction.CopyRight); if (n.Exists(1)) can.Add(SyncAction.CopyLeft);
            if (!n.Exists(1)) can.Add(SyncAction.DeleteLeft); if (!n.Exists(0)) can.Add(SyncAction.DeleteRight);
            chosen[n.Rel] = can[(can.IndexOf(ActionFor(n)) + 1) % can.Count];
            ShowRows();
        }

        void ShowStatus()
        {
            if (busy && jobTotal > 0) { Status = "Working: " + jobDone + " of " + jobTotal; return; }
            if (busy && scanner != null && root != null && scanner.ToCompare > scanner.Compared) { Status = "Comparing contents: " + scanner.Compared + " of " + scanner.ToCompare + "     " + scanner.Current; return; }
            if (busy) { Status = "Reading folders…"; return; }
            if (root == null) { Status = ""; return; }
            int same = 0, diff = 0, lo = 0, ro = 0, bad = 0;
            foreach (Node n in root.Files().Where(x => !x.IsDir))
                if (n.Status == FileStatus.Same) same++; else if (n.Status == FileStatus.Different) diff++; else if (n.Status == FileStatus.Orphan) { if (n.Exists(0)) lo++; else ro++; } else if (n.Status == FileStatus.Error) bad++;
            string t = diff + " different, " + lo + " only on left, " + ro + " only on right, " + same + " same" + (bad > 0 ? ", " + bad + " could not be compared" : "");
            int unread = All(root).Count(x => x.IsDir && x.Error != null) + (root.Error != null ? 1 : 0);
            if (unread > 0) t += ", " + unread + (unread == 1 ? " folder" : " folders") + " could not be read";
            if (grid.SelectedCount > 1) t += "     " + grid.SelectedCount + " selected";
            Status = t;
        }

        // ---- file operations ----

        /// <summary>The steps that copy a node, skipping files that already match.</summary>
        void PlanCopy(Node n, int from, int to, List<FileOp> ops, ref int overwrite, ref int skipped)
        {
            if (!n.Exists(from)) return;
            if (n.Mixed || n.Error != null || n.Sides[from].Value.IsLink || n.Exists(to) && n.Sides[to].Value.IsLink) { skipped++; return; }
            if (n.IsDir)
            {
                if (!n.Exists(to)) ops.Add(new FileOp(FileOp.Kind.MakeFolder, PathOf(n, to)));
                foreach (Node c in n.Children) PlanCopy(c, from, to, ops, ref overwrite, ref skipped);
                return;
            }
            if (n.Status == FileStatus.Same) return;
            if (n.Exists(to)) overwrite++;
            ops.Add(new FileOp(FileOp.Kind.Copy, PathOf(n, from), PathOf(n, to)));
        }

        // Children of a selected folder are already covered by it.
        List<Node> TopSelected()
        {
            List<Node> s = Selected(); HashSet<Node> set = new HashSet<Node>(s);
            return s.Where(n => { for (Node p = n.Parent; p != null; p = p.Parent) if (set.Contains(p)) return false; return true; }).ToList();
        }

        void Copy(int from, int to, bool move)
        {
            if (!Ready) return;
            List<FileOp> ops = new List<FileOp>(); int over = 0, skipped = 0; List<Node> sel = TopSelected();
            foreach (Node n in sel) PlanCopy(n, from, to, ops, ref over, ref skipped);
            int files = ops.Count(o => o.What == FileOp.Kind.Copy); string side = to == 1 ? "right" : "left";
            List<FileOp> removes = !move || skipped > 0 ? new List<FileOp>() : sel.Where(n => n.Exists(from)).Select(n => new FileOp(FileOp.Kind.Recycle, PathOf(n, from))).ToList();
            if (ops.Count + removes.Count == 0) { Dlg.Info(this, "Side-Compare", skipped > 0 ? "The selected items are links or could not be read, so they were not copied." : "There is nothing to copy to the " + side + " side."); return; }
            string q = (move ? "Move " : "Copy ") + Count(files, "file") + " to the " + side + " side?" + (over > 0 ? "\n\n" + Count(over, "existing file") + " will be overwritten." : "") + (skipped > 0 ? "\n\n" + Count(skipped, "item") + " will be skipped because it is a link or could not be read." + (move ? " Nothing will be removed from the original side." : "") : "")
                + (removes.Count > 0 ? "\n\nThe originals go to the " + Os.Bin + "." : "");
            if (Dlg.Ask(this, "Side-Compare", q, move ? "Move" : "Copy", "Cancel") != 0) return;
            RunJob(ops, removes);
        }
        static string Count(int n, string what) { return n.ToString("N0") + " " + what + (n == 1 ? "" : "s"); }

        void Delete()
        {
            if (root == null) return;
            List<Node> sel = TopSelected(); int l = sel.Count(n => n.Exists(0)), r = sel.Count(n => n.Exists(1));
            List<int> sides = new List<int>(); string msg = "Move " + Count(sel.Count, "selected item") + " to the " + Os.Bin + "?" + (sel.Any(n => n.IsDir) ? "\n\nFolders are removed with everything in them, including items hidden by a filter." : "");
            if (l > 0 && r > 0)
            {
                int c = Dlg.Ask(this, "Delete", msg, "Left side", "Right side", "Both sides", "Cancel");
                if (c == 3) return;
                if (c != 1) sides.Add(0); if (c != 0) sides.Add(1);
            }
            else { if (Dlg.Ask(this, "Delete", msg, "Delete", "Cancel") != 0) return; sides.Add(l > 0 ? 0 : 1); }
            List<FileOp> ops = new List<FileOp>(); bool link = false;
            foreach (int s in sides) foreach (Node n in sel) if (n.Exists(s)) { if (n.Sides[s].Value.IsLink) link = true; else ops.Add(new FileOp(FileOp.Kind.Recycle, PathOf(n, s))); }
            if (link) Dlg.Info(this, "Delete", "Links are not deleted here. Remove them in " + Os.FileManager + ".");
            if (ops.Count > 0) RunJob(ops, new List<FileOp>());
        }

        void Rename()
        {
            Node n = Selected().FirstOrDefault(); if (n == null) return;
            string name = Dlg.Input(this, "Rename", "New name (used on both sides)", n.Name);
            if (string.IsNullOrWhiteSpace(name) || name == n.Name) return;
            name = name.Trim();
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) { Dlg.Info(this, "Rename", Path.DirectorySeparatorChar == '/' ? "A name cannot contain a slash." : "A name cannot contain any of these characters: \\ / : * ? \" < > |"); return; }
            Try("The item could not be renamed.", delegate
            {
                for (int s = 0; s < 2; s++)
                {
                    if (!n.Exists(s)) continue;
                    string from = FileIO.Long(PathOf(n, s)), to = FileIO.Long(Path.Combine(Path.GetDirectoryName(PathOf(n, s)), name));
                    if (n.Sides[s].Value.IsDir) { if (!Os.Names.Equals(from, to)) Directory.Move(from, to); } else File.Move(from, to);
                }
            });
            Reload();
        }

        void NewFolder()
        {
            Node at = Selected().FirstOrDefault(); if (at != null && !at.IsDir) at = at.Parent; if (at == null) at = root;
            int side = at.Exists(grid.ActiveSide) ? grid.ActiveSide : 1 - grid.ActiveSide;
            string name = Dlg.Input(this, "New folder", "Name of the new folder on the " + (side == 0 ? "left" : "right") + " side, in " + PathOf(at, side), "New folder");
            if (string.IsNullOrWhiteSpace(name)) return;
            if (Try("The folder could not be created.", delegate { Directory.CreateDirectory(FileIO.Long(Path.Combine(PathOf(at, side), name.Trim()))); })) { if (at.Rel.Length > 0) expanded.Add(at.Rel); Reload(); }
        }

        void Exclude()
        {
            string add = string.Join(";", Selected().Select(n => "-" + n.Name + (n.IsDir ? Path.DirectorySeparatorChar.ToString() : "")).Distinct());
            filterBox.Text = filterBox.Text.Trim().Length == 0 ? add : filterBox.Text.Trim().TrimEnd(';') + ";" + add;
            Reload();
        }

        /// <summary>The steps of the current sync plan.</summary>
        public List<FileOp> SyncOps(out int copies, out int overwrites, out int deletes, out int conflicts)
        {
            List<FileOp> ops = new List<FileOp>(), folders = new List<FileOp>(); copies = overwrites = deletes = conflicts = 0;
            foreach (Node n in All(root))
            {
                if (n.IsDir && n.Children.Count > 0)
                {
                    // An orphan folder goes once the files in it are gone.
                    SyncAction d = SyncPlan.For(n, syncMode);
                    if (d == SyncAction.DeleteLeft || d == SyncAction.DeleteRight) folders.Insert(0, new FileOp(FileOp.Kind.RemoveEmptyFolder, PathOf(n, d == SyncAction.DeleteLeft ? 0 : 1)));
                    continue;
                }
                switch (ActionFor(n))
                {
                    case SyncAction.CopyRight: case SyncAction.CopyLeft:
                        int from = ActionFor(n) == SyncAction.CopyRight ? 0 : 1;
                        if (n.IsDir) { ops.Add(new FileOp(FileOp.Kind.MakeFolder, PathOf(n, 1 - from))); break; }
                        copies++; if (n.Exists(1 - from)) overwrites++;
                        ops.Add(new FileOp(FileOp.Kind.Copy, PathOf(n, from), PathOf(n, 1 - from))); break;
                    case SyncAction.DeleteLeft: case SyncAction.DeleteRight:
                        int side = ActionFor(n) == SyncAction.DeleteLeft ? 0 : 1;
                        if (n.IsDir) folders.Insert(0, new FileOp(FileOp.Kind.RemoveEmptyFolder, PathOf(n, side)));
                        else { deletes++; ops.Add(new FileOp(FileOp.Kind.Recycle, PathOf(n, side))); }
                        break;
                    case SyncAction.Conflict: conflicts++; break;
                }
            }
            ops.AddRange(folders);
            return ops;
        }

        public void RunSync()
        {
            if (!Ready || busy) return;
            int copies, over, deletes, conflicts; List<FileOp> ops = SyncOps(out copies, out over, out deletes, out conflicts);
            string note = conflicts > 0 ? "\n\n" + Count(conflicts, "item") + " marked ? will be left alone. Click the ? to choose a direction." : "";
            if (ops.Count == 0) { Dlg.Info(this, "Sync folders", "There is nothing to do." + note); return; }
            string q = "Copy " + Count(copies, "file") + (over > 0 ? " (" + over + " overwriting an older or different file)" : "") + (deletes > 0 ? " and move " + Count(deletes, "file") + " to the " + Os.Bin + "" : "") + "?" + note;
            if (Dlg.Ask(this, "Sync folders", q, "Synchronise", "Cancel") == 0) RunJob(ops, new List<FileOp>());
        }

        /// <summary>Runs the steps, then the removals of a move if every step worked, and compares again.</summary>
        void RunJob(List<FileOp> ops, List<FileOp> removes)
        {
            if (busy) return;
            if (cancel != null) cancel.Cancel();
            cancel = new CancellationTokenSource(); CancellationToken token = cancel.Token;
            busy = true; jobDone = 0; jobTotal = ops.Count + removes.Count; List<string> errors = new List<string>(); chosen.Clear();
            progress.Start(); Raise();
            Background(delegate
            {
                foreach (FileOp op in ops.Concat(removes))
                {
                    if (token.IsCancellationRequested || removes.Contains(op) && errors.Count > 0) break;
                    try { op.Run(); }
                    catch (IOException e) { errors.Add(op.From + "\n" + e.Message); }
                    catch (UnauthorizedAccessException e) { errors.Add(op.From + "\n" + e.Message); }
                    jobDone++;
                }
            }, delegate(Exception e)
            {
                busy = false; jobTotal = 0; progress.Stop();
                if (e != null) errors.Add(e.Message);
                Compare(); Raise();
                if (errors.Count > 0) Dlg.Info(this, "Side-Compare", Count(errors.Count, "item") + " could not be processed.\n\n" + string.Join("\n\n", errors.Take(5)) + (errors.Count > 5 ? "\n\n…and " + (errors.Count - 5) + " more" : ""));
            });
        }
    }
}
