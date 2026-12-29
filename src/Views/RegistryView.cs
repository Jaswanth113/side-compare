using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace SideCompare
{
    /// <summary>Compares registry keys, .reg files, or one of each.</summary>
    public sealed class RegistryView : PairView
    {
        sealed class Item { public string Name, Rel; public Item Parent; public RegKeyData[] Keys = new RegKeyData[2]; public RegValue[] Values = new RegValue[2]; public bool IsKey, Differs; public List<Item> Children = new List<Item>(); }

        readonly PairGrid grid = new PairGrid(2); readonly MenuGroup[] menus;
        readonly HashSet<string> expanded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly RegSource[] sources = new RegSource[2]; Item root; CancellationTokenSource cancel; bool busy; int differences;
        public bool Busy { get { return busy; } }
        public int Differences { get { return differences; } }

        public RegistryView(SessionInfo s) : base(s, false)
        {
            LeftBox.RegistryPaths = RightBox.RegistryPaths = true; LeftBox.Filter = RightBox.Filter = "Registry files|*.reg|All files|*.*";
            grid.Cols = new GridCol[] { new GridCol("Name", 200, false, true), new GridCol("Type", 104), new GridCol("Data", 230) };
            grid.EmptyText = Os.HasRegistry ? "Type a registry key such as HKCU\\Software\\MyApp on each side, or choose exported .reg files." : "Choose an exported .reg file on each side.";
            grid.Toggled += Toggle; grid.RowActivated += delegate(int r) { if (grid.Rows[r].CanExpand) Toggle(r); else Details(r); };
            Cmd[] f = FilterCmds(), n = StepCmds(grid); Cmd swap = SwapCmd, reload = ReloadCmd;
            Cmd right = new Cmd("Copy values to right", delegate { Copy(0, 1); }, Keys.Control | Keys.R) { Short = "Copy Right", Glyph = Icons.Right, Color = Theme.Arrow, Enabled = delegate { return CanCopy(0, 1); } }, left = new Cmd("Copy values to left", delegate { Copy(1, 0); }, Keys.Control | Keys.L) { Short = "Copy Left", Glyph = Icons.Left, Color = Theme.Arrow, Enabled = delegate { return CanCopy(1, 0); } };
            Cmd expand = new Cmd("Expand differences", delegate { if (root != null) foreach (Item i in All(root)) if (i.IsKey && i.Differs) expanded.Add(i.Rel); ShowRows(); }) { Short = "Expand", Glyph = Icons.Expand }, collapse = new Cmd("Collapse all", delegate { expanded.Clear(); ShowRows(); }) { Short = "Collapse", Glyph = Icons.Collapse };
            Cmd stop = new Cmd("Stop", delegate { if (cancel != null) cancel.Cancel(); }) { Glyph = Icons.Stop, Enabled = delegate { return busy; } };
            menus = new MenuGroup[]
            {
                new MenuGroup("File", Export(0), Export(1), GridReport(grid), null, reload, stop),
                new MenuGroup("Edit", new Cmd("Select all", grid.SelectAll, Keys.Control | Keys.A), null, right, left, null, new Cmd("Show value…", delegate { if (grid.FocusRow >= 0) Details(grid.FocusRow); })),
                new MenuGroup("View", f.Concat(new Cmd[] { null }).Concat(n).Concat(new Cmd[] { null, expand, collapse, null, swap }).ToArray())
            };
            SetContent(new Toolbar(new Cmd[] { HomeCmd, SessionsCmd, null }.Concat(f).Concat(new Cmd[] { null, right, left, null, expand, collapse, null }).Concat(n).Concat(new Cmd[] { null, swap, reload, stop })), grid, null);
        }

        Cmd Export(int side)
        {
            return new Cmd("Export " + (side == 0 ? "left" : "right") + " side as .reg…", delegate
            {
                string path = Dlg.SaveFile(this, "Registry file|*.reg", SessionInfo.Leaf(sources[side].RootName) + ".reg");
                if (path != null) Try("The file could not be saved.", delegate { FileIO.WriteAll(path, TextEncoding.Utf16Le.Encode(RegSource.Export(sources[side].Root, sources[side].RootName)), false); });
            }) { Enabled = delegate { return !busy && sources[side] != null; } };
        }

        protected override void Dispose(bool disposing) { if (disposing && cancel != null) cancel.Cancel(); base.Dispose(disposing); }
        public override MenuGroup[] Menus { get { return menus; } }

        protected override void Compare()
        {
            if (cancel != null) cancel.Cancel();
            root = null; sources[0] = sources[1] = null; ShowRows(); busy = false;
            string l = LeftBox.Path, r = RightBox.Path;
            if (l.Length == 0 && r.Length == 0) { Status = ""; return; }
            cancel = new CancellationTokenSource(); CancellationTokenSource mine = cancel; busy = true; Status = "Reading the registry…";
            RegSource[] got = new RegSource[2]; string[] errors = new string[2]; Item tree = null;
            Background(delegate
            {
                for (int s = 0; s < 2; s++)
                {
                    string p = s == 0 ? l : r; if (p.Length == 0) continue;
                    try { got[s] = RegSource.Load(p, mine.Token); }
                    catch (IOException e) { errors[s] = e.Message; } catch (UnauthorizedAccessException e) { errors[s] = e.Message; } catch (System.Security.SecurityException e) { errors[s] = e.Message; }
                    catch (ArgumentException e) { errors[s] = e.Message; } catch (NotSupportedException e) { errors[s] = e.Message; }
                }
                if (got[0] != null || got[1] != null) tree = Build("", "", got[0] == null ? null : got[0].Root, got[1] == null ? null : got[1].Root);
            }, delegate(Exception e)
            {
                if (cancel != mine) return;
                busy = false;
                if (e is OperationCanceledException) { Status = "Stopped"; Raise(); return; }
                if (e != null) errors[0] = e.Message;
                sources[0] = got[0]; sources[1] = got[1]; root = tree;
                differences = root == null ? 0 : All(root).Count(i => !i.IsKey && i.Differs || i.IsKey && (i.Keys[0] == null || i.Keys[1] == null));
                ShowRows(); Raise();
                string bad = string.Join("\n\n", errors.Where(x => x != null));
                if (bad.Length > 0) Dlg.Info(this, "Registry", bad);
            });
        }

        static Item Build(string name, string rel, RegKeyData l, RegKeyData r)
        {
            Item k = new Item { Name = name, Rel = rel, IsKey = true, Differs = l == null || r == null || l.Error != null || r.Error != null }; k.Keys[0] = l; k.Keys[1] = r;
            foreach (string s in Names(l == null ? null : l.Keys.Keys, r == null ? null : r.Keys.Keys))
            {
                RegKeyData a = null, b = null; if (l != null) l.Keys.TryGetValue(s, out a); if (r != null) r.Keys.TryGetValue(s, out b);
                Item c = Build(s, rel.Length == 0 ? s : rel + "\\" + s, a, b); c.Parent = k; k.Children.Add(c); k.Differs |= c.Differs;
            }
            foreach (string v in Names(l == null ? null : l.Values.Keys, r == null ? null : r.Values.Keys))
            {
                RegValue a = null, b = null; if (l != null) l.Values.TryGetValue(v, out a); if (r != null) r.Values.TryGetValue(v, out b);
                Item c = new Item { Name = v, Rel = rel + "\n" + v, Parent = k, Differs = a == null || !a.SameAs(b) }; c.Values[0] = a; c.Values[1] = b; k.Children.Add(c); k.Differs |= c.Differs;
            }
            return k;
        }
        static IEnumerable<string> Names(IEnumerable<string> a, IEnumerable<string> b) { return (a ?? new string[0]).Concat(b ?? new string[0]).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase); }
        static IEnumerable<Item> All(Item i) { foreach (Item c in i.Children) { yield return c; foreach (Item k in All(c)) yield return k; } }

        protected override void ShowRows()
        {
            List<GridRow> rows = new List<GridRow>(); if (root != null) Add(root, 0, rows);
            grid.SetRows(rows); if (root == null) return;
            Status = (differences == 0 ? "No differences" : differences.ToString("N0") + (differences == 1 ? " difference" : " differences")) + (sources.Any(s => s != null && s.Truncated) ? "     Only the first 400,000 entries were read. Choose a smaller key for a complete comparison." : "");
        }

        bool Shown(Item i) { return i.IsKey && i.Children.Count > 0 ? filter == RowFilter.All || i.Children.Any(Shown) : Passes(i.Differs); }

        void Add(Item key, int depth, List<GridRow> rows)
        {
            foreach (Item i in key.Children)
            {
                if (!Shown(i)) continue;
                bool open = i.IsKey && expanded.Contains(i.Rel);
                GridRow r = new GridRow { Tag = i.Rel, Depth = depth, CanExpand = i.IsKey && i.Children.Count > 0, Expanded = open, Cells = new string[2][], Icons = new string[2], Colors = new System.Drawing.Color?[2], Differs = i.Differs && !open, Tint = !i.IsKey && i.Differs };
                for (int s = 0; s < 2; s++)
                {
                    if (i.IsKey) { if (i.Keys[s] != null) { r.Cells[s] = new string[] { i.Name, "", i.Keys[s].Error ?? "" }; r.Icons[s] = i.Keys[1 - s] == null ? "folder-one" : i.Differs ? "folder-diff" : "folder-same"; } }
                    else if (i.Values[s] != null) { r.Cells[s] = new string[] { i.Name.Length == 0 ? "(Default)" : i.Name, i.Values[s].KindName, i.Values[s].Text }; r.Icons[s] = "value"; }
                    if (i.IsKey && i.Keys[1 - s] == null) r.Colors[s] = Theme.OrphanText;
                }
                bool noLeft = r.Cells[0] == null, noRight = r.Cells[1] == null;
                r.Mid = noRight ? "\u2212" : noLeft ? "+" : i.Differs ? "\u2260" : "="; r.MidColor = noLeft || noRight ? Theme.OrphanText : i.Differs ? Theme.DiffText : Theme.Dim;
                if (!i.IsKey && i.Differs && !noLeft && !noRight) r.Diff = new bool[] { false, r.Cells[0][1] != r.Cells[1][1], r.Cells[0][2] != r.Cells[1][2] };
                rows.Add(r); if (open) Add(i, depth + 1, rows);
            }
        }

        void Toggle(int row) { string k = (string)grid.Rows[row].Tag; if (!expanded.Remove(k)) expanded.Add(k); ShowRows(); }
        Item Find(string rel) { return root == null ? null : All(root).FirstOrDefault(i => i.Rel == rel); }

        void Details(int row)
        {
            Item i = Find((string)grid.Rows[row].Tag); if (i == null || i.IsKey) return;
            string l = i.Values[0] == null ? "(missing)" : i.Values[0].KindName + "\n" + i.Values[0].Text, r = i.Values[1] == null ? "(missing)" : i.Values[1].KindName + "\n" + i.Values[1].Text;
            Dlg.Info(this, i.Name.Length == 0 ? "(Default)" : i.Name, "Left\n" + l + "\n\nRight\n" + r);
        }

        bool CanCopy(int from, int to) { return !busy && grid.SelectedCount > 0 && sources[from] != null && sources[to] != null && !sources[to].IsFile; }

        void Copy(int from, int to)
        {
            HashSet<Item> values = new HashSet<Item>();
            foreach (GridRow g in grid.SelectedRows) { Item i = Find((string)g.Tag); if (i == null) continue; foreach (Item v in i.IsKey ? All(i) : new Item[] { i }) if (!v.IsKey && v.Differs && v.Values[from] != null) values.Add(v); }
            if (values.Count == 0) { Dlg.Info(this, "Registry", "There are no differing values to copy in that direction."); return; }
            if (Dlg.Ask(this, "Registry", "Write " + values.Count + (values.Count == 1 ? " value" : " values") + " to the live Windows registry?\n\n" + sources[to].RootName + "\n\nThis takes effect at once and cannot be undone here. Export that side first if you may want it back.", "Write to registry", "Cancel") != 0) return;
            Try("Not every value could be written.", delegate { foreach (Item v in values) RegSource.WriteValue(sources[to].RootName + (v.Parent.Rel.Length > 0 ? "\\" + v.Parent.Rel : ""), v.Name, v.Values[from]); });
            Reload();
        }
    }
}
