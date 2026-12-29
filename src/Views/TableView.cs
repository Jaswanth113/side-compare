using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace SideCompare
{
    /// <summary>Compares delimited text and Excel sheets cell by cell.</summary>
    public sealed class TableView : PairView
    {
        readonly PairGrid grid = new PairGrid(2); readonly MenuGroup[] menus;
        readonly TableData[] tables = new TableData[2]; TableCompare result;
        List<string> keys; double tolerance; bool ignoreCase, header = true; char? delimiter;
        int cellColumn = -1;
        public TableCompare Result { get { return result; } }

        public TableView(SessionInfo s) : base(s, true)
        {
            string k = s.Get("keys", "auto"); keys = k == "auto" ? null : k.Split(new char[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            double.TryParse(s.Get("tolerance", "0"), NumberStyles.Float, CultureInfo.InvariantCulture, out tolerance); ignoreCase = s.Get("case", "") == "ignore"; header = s.Get("header", "yes") == "yes";
            LeftBox.Filter = RightBox.Filter = "Tables|*.csv;*.tsv;*.txt;*.xlsx;*.xlsm|All files|*.*";
            LeftBox.SaveClicked += delegate { Save(0); }; RightBox.SaveClicked += delegate { Save(1); };
            grid.EmptyText = "Choose two CSV, TSV or Excel files to compare them cell by cell.";
            grid.RowActivated += EditCell; grid.MouseDown += delegate(object o, MouseEventArgs e) { cellColumn = grid.ColumnAt(e.X); };
            Cmd[] f = FilterCmds(), n = StepCmds(grid); Cmd swap = SwapCmd, reload = ReloadCmd;
            Cmd keyCmd = new Cmd("Key columns…", PickKeys) { Short = "Keys", Glyph = Icons.Key, Enabled = delegate { return result != null; } };
            Cmd right = new Cmd("Copy rows to right", delegate { Copy(0, 1); }, Keys.Control | Keys.R) { Short = "Copy Right", Glyph = Icons.Right, Color = Theme.Arrow, Enabled = delegate { return CanWrite(1); } }, left = new Cmd("Copy rows to left", delegate { Copy(1, 0); }, Keys.Control | Keys.L) { Short = "Copy Left", Glyph = Icons.Left, Color = Theme.Arrow, Enabled = delegate { return CanWrite(0); } };
            Cmd rules = new Cmd("Rules", null) { Glyph = Icons.Rules, Items = delegate { return new Cmd[]
            {
                new Cmd("First row is a header", delegate { if (!ConfirmClose()) return; header = !header; Store("header", header ? "yes" : "no"); Compare(); }) { Checked = delegate { return header; } },
                new Cmd("Ignore upper and lower case", delegate { ignoreCase = !ignoreCase; Store("case", ignoreCase ? "ignore" : ""); Run(); }) { Checked = delegate { return ignoreCase; } },
                new Cmd("Numeric tolerance…", delegate { string q = Dlg.Input(this, "Numeric tolerance", "Numbers that differ by no more than this are the same", tolerance.ToString(CultureInfo.InvariantCulture)); double d; if (q != null && double.TryParse(q, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && d >= 0) { tolerance = d; Store("tolerance", d.ToString("R", CultureInfo.InvariantCulture)); Run(); } }), null,
                Delim("Detect delimiter", null), Delim("Comma", ','), Delim("Tab", '\t'), Delim("Semicolon", ';'), Delim("Pipe", '|')
            }; } };
            Cmd save = new Cmd("Save", delegate { for (int i = 0; i < 2; i++) if (tables[i] != null && tables[i].Modified) Save(i); }, Keys.Control | Keys.S) { Glyph = Icons.Save, Enabled = delegate { return Modified; } };
            Cmd edit = new Cmd("Edit cell…", delegate { if (grid.FocusRow >= 0) EditCell(grid.FocusRow); }, Keys.F2) { Enabled = delegate { return result != null && grid.SelectedCount == 1; } };
            menus = new MenuGroup[]
            {
                new MenuGroup("File", save, GridReport(grid), null, reload), new MenuGroup("Edit", new Cmd("Select all", grid.SelectAll, Keys.Control | Keys.A), null, right, left, edit),
                new MenuGroup("View", f.Concat(new Cmd[] { null }).Concat(n).Concat(new Cmd[] { null, keyCmd, rules, null, swap }).ToArray())
            };
            SetContent(new Toolbar(new Cmd[] { HomeCmd, SessionsCmd, null }.Concat(f).Concat(new Cmd[] { null, keyCmd, rules, null, right, left, null }).Concat(n).Concat(new Cmd[] { null, save, swap, reload })), grid, null);
        }

        Cmd Delim(string text, char? c) { return new Cmd(text, delegate { if (!ConfirmClose()) return; delimiter = c; Compare(); }) { Checked = delegate { return delimiter == c; } }; }
        void Store(string key, string value) { Session.Options[key] = value; Remember(LeftBox.Path, RightBox.Path); }
        PathBar Box(int s) { return s == 0 ? LeftBox : RightBox; }
        public override MenuGroup[] Menus { get { return menus; } }
        public override bool Modified { get { return tables.Any(t => t != null && t.Modified); } }
        bool CanWrite(int side) { return result != null && grid.SelectedCount > 0 && !tables[side].ReadOnly; }

        public override bool ConfirmClose()
        {
            return Dlg.SaveChanges(this, new int[] { 0, 1 }.Where(s => tables[s] != null && tables[s].Modified).Select(s => new KeyValuePair<string, Func<bool>>(tables[s].Path, () => Save(s))).ToList());
        }
        bool Save(int s)
        {
            TableData t = tables[s];
            if (!t.Encoding.CanWrite(t.ToText())) t.Encoding = TextEncoding.Utf8Bom;
            bool ok = Try("The file was not saved.", delegate { t.Save(t.Path, Settings.Backup); });
            Buttons(); return ok;
        }
        void Buttons() { for (int s = 0; s < 2; s++) Box(s).SaveEnabled = tables[s] != null && tables[s].Modified; Raise(); }

        protected override void Compare()
        {
            for (int s = 0; s < 2; s++) { tables[s] = null; string p = Box(s).Path; int n = s; if (p.Length > 0) Try("Could not open this table:\n" + p, delegate { tables[n] = TableData.Load(p, header, delimiter); }); }
            Run();
        }

        void Run()
        {
            result = tables[0] == null || tables[1] == null ? null : TableCompare.Run(tables[0], tables[1], keys, tolerance, ignoreCase);
            if (result != null)
            {
                List<GridCol> cols = new List<GridCol> { new GridCol("Row", 48, true) };
                for (int c = 0; c < result.Columns.Length; c++)
                {
                    int w = TextRenderer.MeasureText(result.Columns[c], Theme.Ui).Width;
                    // Measuring the first rows is enough to choose a sensible width.
                    for (int s = 0; s < 2; s++) { int from = s == 0 ? result.LeftCol[c] : result.RightCol[c]; foreach (TableRow r in tables[s].Rows.Take(60)) { string v = r.Cell(from); w = Math.Max(w, TextRenderer.MeasureText(v.Length > 60 ? v.Substring(0, 60) : v, Theme.Ui).Width); } }
                    GridCol g = new GridCol(result.Columns[c] + (result.Keys.Contains(c) ? " (key)" : ""), 0); g.Width = Math.Max(Theme.S(56), Math.Min(Theme.S(280), w + Theme.S(result.Keys.Contains(c) ? 44 : 14))); cols.Add(g);
                }
                grid.Cols = cols.ToArray();
            }
            ShowRows(); Buttons();
        }

        protected override void ShowRows()
        {
            List<GridRow> rows = new List<GridRow>();
            if (result == null) { grid.SetRows(rows); Status = ""; return; }
            int changed = 0, lo = 0, ro = 0;
            foreach (TablePair p in result.Rows)
            {
                if (p.L < 0) ro++; else if (p.R < 0) lo++; else if (p.Differs) changed++;
                if (!Passes(p.Differs)) continue;
                bool orphan = p.L < 0 || p.R < 0;
                GridRow r = new GridRow { Tag = p.L + ":" + p.R, Cells = new string[2][], Tint = p.Differs, Mid = p.R < 0 ? "\u2212" : p.L < 0 ? "+" : p.Differs ? "\u2260" : "=", MidColor = orphan ? Theme.OrphanText : p.Differs ? Theme.DiffText : Theme.Dim };
                for (int s = 0; s < 2; s++)
                {
                    int i = s == 0 ? p.L : p.R; if (i < 0) continue;
                    int[] map = s == 0 ? result.LeftCol : result.RightCol; string[] cells = new string[map.Length + 1]; cells[0] = (i + 1).ToString();
                    for (int c = 0; c < map.Length; c++) cells[c + 1] = tables[s].Rows[i].Cell(map[c]);
                    r.Cells[s] = cells;
                }
                if (!orphan && p.Differs) { r.Diff = new bool[result.Columns.Length + 1]; for (int c = 0; c < result.Columns.Length; c++) r.Diff[c + 1] = result.CellDiffers(tables[0].Rows[p.L], tables[1].Rows[p.R], c); }
                rows.Add(r);
            }
            grid.SetRows(rows);
            Status = changed + lo + ro == 0 ? "No differences" : changed + (changed == 1 ? " row differs, " : " rows differ, ") + lo + " only on left, " + ro + " only on right     " + (result.Keys.Length > 0 ? "Matched by " + string.Join(", ", result.Keys.Select(k => result.Columns[k])) : "Matched by content");
        }

        void PickKeys()
        {
            IEnumerable<string> shared = Enumerable.Range(0, result.Columns.Length).Where(c => result.LeftCol[c] >= 0 && result.RightCol[c] >= 0).Select(c => result.Columns[c]);
            using (PickDialog d = new PickDialog("Key columns", "Rows with the same values in these columns are compared. Tick none to match rows by content.", shared, result.Keys.Select(k => result.Columns[k]).ToList()))
                if (d.ShowDialog(this) == DialogResult.OK) { keys = d.Picked; Store("keys", string.Join("\n", keys)); Run(); }
        }

        TablePair PairOf(GridRow r) { string[] p = ((string)r.Tag).Split(':'); return new TablePair { L = int.Parse(p[0]), R = int.Parse(p[1]) }; }

        void Copy(int from, int to)
        {
            TableData src = tables[from], dst = tables[to]; int[] sm = from == 0 ? result.LeftCol : result.RightCol, dm = from == 0 ? result.RightCol : result.LeftCol;
            List<KeyValuePair<int, TableRow>> add = new List<KeyValuePair<int, TableRow>>(); int n = 0;
            foreach (GridRow g in grid.SelectedRows)
            {
                TablePair p = PairOf(g); int s = from == 0 ? p.L : p.R, d = from == 0 ? p.R : p.L; if (s < 0) continue;
                TableRow row = d >= 0 ? dst.Rows[d] : new TableRow { Cells = new string[dst.Header.Length].Select(x => "").ToArray(), Raw = "" };
                for (int c = 0; c < sm.Length; c++) if (sm[c] >= 0 && dm[c] >= 0 && (d < 0 || row.Cell(dm[c]) != src.Rows[s].Cell(sm[c]))) { dst.SetCell(row, dm[c], src.Rows[s].Cell(sm[c])); n++; }
                if (d < 0) add.Add(new KeyValuePair<int, TableRow>(InsertAt(s, from), row));
            }
            // Later positions first, so that earlier ones stay correct.
            foreach (KeyValuePair<int, TableRow> a in add.Select((a, i) => new { a, i }).OrderByDescending(x => x.a.Key).ThenByDescending(x => x.i).Select(x => x.a)) dst.Rows.Insert(a.Key, a.Value);
            if (n > 0 || add.Count > 0) { dst.Modified = true; Run(); }
        }

        // A new row goes after the row that matches its predecessor on the other side.
        int InsertAt(int sourceRow, int from)
        {
            int best = -1, at = 0;
            foreach (TablePair p in result.Rows) { int s = from == 0 ? p.L : p.R, d = from == 0 ? p.R : p.L; if (s >= 0 && d >= 0 && s < sourceRow && s > best) { best = s; at = d + 1; } }
            return at;
        }

        void EditCell(int row)
        {
            TablePair p = PairOf(grid.Rows[row]); int side = grid.ActiveSide, i = side == 0 ? p.L : p.R, c = cellColumn - 1;
            if (i < 0) return;
            if (tables[side].ReadOnly) { Dlg.Info(this, "Tables", "Excel files are read-only here. Export them as CSV to edit the values."); return; }
            if (c < 0) c = 0;
            int col = side == 0 ? result.LeftCol[c] : result.RightCol[c]; if (col < 0) return;
            string old = tables[side].Rows[i].Cell(col), v = Dlg.Input(this, "Edit cell", result.Columns[c] + ", row " + (i + 1) + " on the " + (side == 0 ? "left" : "right"), old);
            if (v == null || v == old) return;
            tables[side].SetCell(tables[side].Rows[i], col, v); Run();
        }
    }
}
