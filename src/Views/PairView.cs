using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace SideCompare
{
    /// <summary>Base of the views that compare one left and one right location.</summary>
    public abstract class PairView : SessionView
    {
        public readonly PathBar LeftBox, RightBox;
        protected RowFilter filter = RowFilter.All;
        Control content, extra;

        protected PairView(SessionInfo s, bool withSave) : base(s)
        {
            LeftBox = new PathBar(withSave, "Left location") { Recent = delegate { return Settings.RecentPaths(0, s.Type); } };
            RightBox = new PathBar(withSave, "Right location") { Recent = delegate { return Settings.RecentPaths(1, s.Type); } };
            LeftBox.PathChosen += delegate(string p) { if (ConfirmClose()) { LeftBox.Path = p; Load_(); } else LeftBox.Path = LeftBox.Path; };
            RightBox.PathChosen += delegate(string p) { if (ConfirmClose()) { RightBox.Path = p; Load_(); } else RightBox.Path = RightBox.Path; };
            Enum.TryParse(s.Get("filter", "All"), out filter);
        }

        protected void SetContent(Toolbar toolbar, Control main, Control under)
        {
            bar = toolbar; content = main; extra = under;
            Controls.AddRange(new Control[] { LeftBox, RightBox, main });
            if (under != null) Controls.Add(under);
            Controls.Add(bar);
            AcceptDrop(main, delegate(string[] f)
            {
                if (!ConfirmClose()) return;
                bool right = main.PointToClient(MousePosition).X > main.Width / 2;
                if (f.Length > 1) { LeftBox.Path = f[0]; RightBox.Path = f[1]; } else if (right) RightBox.Path = f[0]; else LeftBox.Path = f[0];
                Load_();
            });
        }

        /// <summary>Reads both locations and shows the result.</summary>
        protected abstract void Compare();
        protected abstract void ShowRows();
        void Load_() { Remember(LeftBox.Path, RightBox.Path); Compare(); Raise(); }

        public override void Start()
        {
            LeftBox.Path = Session.Path(0); RightBox.Path = Session.Path(1);
            Load_(); content.Focus();
        }

        protected void Reload() { if (ConfirmClose()) { Compare(); Raise(); } }

        protected Cmd[] FilterCmds()
        {
            Func<RowFilter, string, string, string, Color?, Cmd> make = delegate(RowFilter f, string text, string shortName, string glyph, Color? c)
            {
                return new Cmd(text, delegate { filter = f; Session.Options["filter"] = f.ToString(); ShowRows(); Raise(); }) { Short = shortName, Glyph = glyph, Color = c, Checked = delegate { return filter == f; } };
            };
            return new Cmd[] { make(RowFilter.All, "Show all", "All", Icons.List, null), make(RowFilter.Diffs, "Show differences", "Changes", "\u2260", Theme.DiffText), make(RowFilter.Same, "Show same", "Same", "=", null) };
        }
        protected bool Passes(bool differs) { return filter == RowFilter.All || differs == (filter == RowFilter.Diffs); }

        protected Cmd SwapCmd { get { return new Cmd("Swap sides", delegate { if (!ConfirmClose()) return; string l = LeftBox.Path; LeftBox.Path = RightBox.Path; RightBox.Path = l; Load_(); }) { Short = "Swap", Glyph = Icons.Swap }; } }
        protected Cmd ReloadCmd { get { return new Cmd("Reload", Reload, Keys.F5) { Glyph = Icons.Refresh, Color = Theme.Arrow }; } }
        protected Cmd[] StepCmds(PairGrid g)
        {
            Func<GridRow, bool> differs = delegate(GridRow r) { return r.Tint || r.Differs; };
            return new Cmd[]
            {
                new Cmd("Next difference", delegate { if (!g.Find(1, differs)) System.Media.SystemSounds.Beep.Play(); }, Keys.F8) { Short = "Next", Glyph = Icons.Down, Color = Theme.Warn },
                new Cmd("Previous difference", delegate { if (!g.Find(-1, differs)) System.Media.SystemSounds.Beep.Play(); }, Keys.Shift | Keys.F8) { Short = "Previous", Glyph = Icons.Up, Color = Theme.Warn }
            };
        }

        protected Cmd GridReport(PairGrid g)
        {
            return new Cmd("Export HTML report…", delegate
            {
                SaveReport("HTML report|*.html", "comparison.html", delegate(string f)
                {
                    List<string> cols = new List<string>();
                    foreach (string side in new string[] { "Left ", "Right " }) foreach (GridCol c in g.Cols) cols.Add(side + c.Title.ToLowerInvariant());
                    return Report.Grid("Comparison: " + SessionInfo.TypeName(Session.Type).ToLowerInvariant(), new string[] { "Left: " + LeftBox.Path, "Right: " + RightBox.Path, "Created: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") }, cols.ToArray(),
                        g.Rows.Select(r => new KeyValuePair<string, string[]>(r.Tint || r.Differs ? "d" : r.Heading ? "g" : "", Pad(r, 0, g.Cols.Length).Concat(Pad(r, 1, g.Cols.Length)).ToArray())));
                });
            }) { Enabled = delegate { return g.Count > 0; } };
        }
        static IEnumerable<string> Pad(GridRow r, int side, int n)
        {
            for (int i = 0; i < n; i++) yield return r.Cells[side] == null || i >= r.Cells[side].Length ? "" : (i == 0 ? new string('\u00A0', r.Depth * 3) : "") + r.Cells[side][i];
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (bar == null || content == null) return;
            int top = bar.Bottom + Theme.S(3), gap = Theme.S(5), w = (Width - gap) / 2, h = Theme.S(26);
            LeftBox.SetBounds(0, top, w, h); RightBox.SetBounds(w + gap, top, Width - w - gap, h);
            top += h + Theme.S(4);
            if (extra != null) { extra.SetBounds(0, top, Width, Theme.S(28)); top += Theme.S(31); }
            content.SetBounds(0, top, Width, Math.Max(0, Height - top));
        }
    }

    /// <summary>Media and Version Compare: aligned lists of named properties.</summary>
    public sealed class PropsView : PairView
    {
        readonly PairGrid grid = new PairGrid(2); readonly MenuGroup[] menus;
        List<Prop> left = new List<Prop>(), right = new List<Prop>();
        readonly HashSet<string> closed = new HashSet<string>();

        public PropsView(SessionInfo s) : base(s, false)
        {
            bool media = s.Type == SessionType.MediaCompare;
            grid.Cols = new GridCol[] { new GridCol("Property", 210), new GridCol("Value", 100, false, true) };
            grid.EmptyText = media ? "Choose two audio or video files to compare their tags and technical details." : "Choose two programs or libraries to compare their version details.";
            LeftBox.Filter = RightBox.Filter = media ? "Media files|*.mp3;*.flac;*.wav;*.m4a;*.wma;*.ogg;*.mp4;*.mkv;*.avi;*.mov;*.wmv|All files|*.*" : "Programs|*.exe;*.dll;*.sys;*.ocx|All files|*.*";
            grid.Toggled += delegate(int r) { string g = (string)grid.Rows[r].Tag; if (!closed.Remove(g)) closed.Add(g); ShowRows(); };
            grid.RowActivated += delegate(int r) { if (grid.Rows[r].CanExpand) { string g = (string)grid.Rows[r].Tag; if (!closed.Remove(g)) closed.Add(g); ShowRows(); } };
            Cmd[] f = FilterCmds(), n = StepCmds(grid); Cmd swap = SwapCmd, reload = ReloadCmd;
            Cmd copy = new Cmd("Copy values", delegate { Clip.Set(string.Join("\r\n", grid.SelectedRows.Where(r => !r.Heading).Select(r => ((r.Cells[0] ?? r.Cells[1])[0]) + "\t" + (r.Cells[0] == null ? "" : r.Cells[0][1]) + "\t" + (r.Cells[1] == null ? "" : r.Cells[1][1])))); }, Keys.Control | Keys.C) { Enabled = delegate { return grid.SelectedCount > 0; } };
            Cmd hex = new Cmd("Open as hex", delegate { SessionInfo h = new SessionInfo { Type = SessionType.HexCompare }; h.Paths.Add(LeftBox.Path); h.Paths.Add(RightBox.Path); Host.Open(h); });
            menus = new MenuGroup[] { new MenuGroup("File", GridReport(grid), hex, null, reload), new MenuGroup("Edit", copy, new Cmd("Select all", grid.SelectAll, Keys.Control | Keys.A)), new MenuGroup("View", f.Concat(new Cmd[] { null }).Concat(n).Concat(new Cmd[] { null, swap }).ToArray()) };
            SetContent(new Toolbar(new Cmd[] { HomeCmd, SessionsCmd, null }.Concat(f).Concat(new Cmd[] { null }).Concat(n).Concat(new Cmd[] { null, swap, reload })), grid, null);
        }

        public override MenuGroup[] Menus { get { return menus; } }

        List<Prop> Read(string path)
        {
            List<Prop> r = new List<Prop>();
            if (path.Length > 0) Try("Could not read this file:\n" + path, delegate { r = Session.Type == SessionType.MediaCompare ? MediaProps.Read(path) : VersionProps.Read(path); });
            return r;
        }

        protected override void Compare() { left = Read(LeftBox.Path); right = Read(RightBox.Path); ShowRows(); }

        protected override void ShowRows()
        {
            List<GridRow> rows = new List<GridRow>(); int diffs = 0;
            foreach (string g in left.Concat(right).Select(p => p.Group).Distinct().ToList())
            {
                List<Prop> l = left.Where(p => p.Group == g).ToList(), r = right.Where(p => p.Group == g).ToList(); List<GridRow> body = new List<GridRow>(); int differ = 0;
                foreach (string name in l.Concat(r).Select(p => p.Name).Distinct())
                {
                    // A name can repeat, for example when a program has two sections with the same name.
                    List<Prop> a = l.Where(p => p.Name == name).ToList(), b = r.Where(p => p.Name == name).ToList();
                    for (int i = 0; i < Math.Max(a.Count, b.Count); i++)
                    {
                        Prop x = i < a.Count ? a[i] : null, y = i < b.Count ? b[i] : null;
                        bool d = x == null || y == null || x.Value != y.Value;
                        if (d) differ++;
                        if (!Passes(d)) continue;
                        body.Add(new GridRow { Depth = 1, Tag = g + "/" + name + "/" + i, Tint = d, Diff = new bool[] { false, d }, Cells = new string[][] { x == null ? null : new string[] { x.Name, x.Value }, y == null ? null : new string[] { y.Name, y.Value } }, Mid = y == null ? "\u2212" : x == null ? "+" : d ? "\u2260" : "=", MidColor = x == null || y == null ? Theme.OrphanText : d ? Theme.DiffText : Theme.Dim });
                    }
                }
                diffs += differ;
                if (body.Count == 0) continue;
                bool open = !closed.Contains(g);
                rows.Add(new GridRow { Heading = true, CanExpand = true, Expanded = open, Tag = g, Cells = new string[][] { new string[] { g, differ == 0 ? "" : differ + (differ == 1 ? " difference" : " differences") }, new string[] { g, "" } } });
                if (open) rows.AddRange(body);
            }
            grid.SetRows(rows);
            Status = left.Count == 0 && right.Count == 0 ? "" : diffs == 0 ? "No differences" : diffs + (diffs == 1 ? " difference" : " differences");
        }
    }
}
