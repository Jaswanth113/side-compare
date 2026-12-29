using System;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace SideCompare
{
    /// <summary>Find and replace strip for text panes.</summary>
    public sealed class FindBar : Control
    {
        readonly TextBox find = new TextBox { BorderStyle = BorderStyle.FixedSingle, AccessibleName = "Find" }, replace = new TextBox { BorderStyle = BorderStyle.FixedSingle, AccessibleName = "Replace with" };
        readonly CheckBox matchCase = new CheckBox { Text = "Match case", AutoSize = true }, regex = new CheckBox { Text = "Regex", AutoSize = true };
        readonly Button next = new Button { Text = "Next" }, prev = new Button { Text = "Previous" }, one = new Button { Text = "Replace" }, all = new Button { Text = "Replace all" };
        readonly Label info = new Label { AutoSize = false, TextAlign = ContentAlignment.MiddleLeft };
        readonly FlatButton close = new FlatButton("", Icons.Close, "Close");
        readonly Func<TextPane> target;
        bool replacing;

        public FindBar(Func<TextPane> target)
        {
            this.target = target; Visible = false; Dock = DockStyle.Bottom; Theme.Cue(find, "Find"); Theme.Cue(replace, "Replace with"); Height = Theme.S(36); Font = Theme.Ui;
            Controls.AddRange(new Control[] { find, next, prev, matchCase, regex, replace, one, all, info, close });
            next.Click += delegate { Find(1); }; prev.Click += delegate { Find(-1); };
            one.Click += delegate { ReplaceOne(); }; all.Click += delegate { ReplaceAll(); }; close.Click += delegate { Close(); };
            KeyEventHandler keys = delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; if (s == replace) ReplaceOne(); else Find(e.Shift ? -1 : 1); }
                else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; Close(); }
            };
            find.KeyDown += keys; replace.KeyDown += keys;
        }

        public string Pattern { get { return find.Text; } set { find.Text = value; } }
        public string Replacement { get { return replace.Text; } set { replace.Text = value; } }
        public bool UseRegex { set { regex.Checked = value; } }
        public string Info { get { return info.Text; } }

        public void Open(bool withReplace)
        {
            string sel = target().SelectedText;
            if (sel.Length > 0 && sel.IndexOf('\n') < 0 && sel.IndexOf('\r') < 0) find.Text = sel;
            replacing = withReplace && !target().ReadOnly; Height = Theme.S(replacing ? 66 : 36); Visible = true; info.Text = "";
            PerformLayout(); find.Focus(); find.SelectAll();
        }
        void Close() { Visible = false; target().Focus(); }

        protected override void OnLayout(LayoutEventArgs e)
        {
            int x = Theme.S(8), h = Theme.S(24), y = Theme.S(6), y2 = Theme.S(36);
            find.SetBounds(x, y + Theme.S(1), Theme.S(200), h); x += Theme.S(206);
            foreach (Button b in new Button[] { next, prev }) { b.SetBounds(x, y - 1, Theme.S(72), h + 2); x += Theme.S(76); }
            matchCase.Location = new Point(x + Theme.S(4), y + Theme.S(3)); x += matchCase.PreferredSize.Width + Theme.S(8);
            regex.Location = new Point(x, y + Theme.S(3)); x += regex.PreferredSize.Width + Theme.S(8);
            replace.Visible = one.Visible = all.Visible = replacing;
            if (replacing)
            {
                // The replace row lines up with the find row above it.
                replace.SetBounds(find.Left, y2 + Theme.S(1), find.Width, h);
                one.SetBounds(next.Left, y2 - 1, next.Width, h + 2); all.SetBounds(prev.Left, y2 - 1, Theme.S(88), h + 2);
            }
            close.SetBounds(Width - Theme.S(30), y, h, h);
            info.SetBounds(x, 0, Math.Max(0, Width - x - Theme.S(34)), Theme.S(36));
        }

        Regex Build()
        {
            info.Text = "";
            if (find.Text.Length == 0) return null;
            RegexOptions o = RegexOptions.CultureInvariant | (matchCase.Checked ? 0 : RegexOptions.IgnoreCase);
            try { return new Regex(regex.Checked ? find.Text : Regex.Escape(find.Text), o, TimeSpan.FromSeconds(2)); }
            catch (ArgumentException) { info.Text = "Invalid regular expression"; return null; }
        }

        /// <summary>Searches forward (1) or backward (-1), wrapping around the document.</summary>
        public bool Find(int direction)
        {
            Regex r = Build(); TextPane p = target(); TextDoc d = p.Doc;
            if (r == null) return false;
            Pos from = direction > 0 ? p.SelEnd : p.SelStart;
            try
            {
                for (int k = 0; k <= d.Count; k++)
                {
                    int line = ((from.Line + direction * k) % d.Count + d.Count) % d.Count;
                    Match best = null;
                    foreach (Match m in r.Matches(d[line]))
                    {
                        if (m.Length == 0) continue;
                        if (k == 0 && (direction > 0 ? m.Index < from.Col : m.Index + m.Length > from.Col)) continue;
                        best = m;
                        if (direction > 0) break;
                    }
                    if (best == null) continue;
                    p.Select(new Pos(line, best.Index), new Pos(line, best.Index + best.Length));
                    if (direction > 0 ? line < from.Line || k == d.Count : line > from.Line || k == d.Count) info.Text = "Wrapped around";
                    return true;
                }
            }
            catch (RegexMatchTimeoutException) { info.Text = "The expression took too long"; return false; }
            info.Text = "Not found";
            return false;
        }

        string Expand(Match m) { return regex.Checked ? m.Result(replace.Text) : replace.Text; }

        public void ReplaceOne()
        {
            Regex r = Build(); TextPane p = target();
            if (r == null || p.ReadOnly) return;
            if (p.HasSelection && p.SelStart.Line == p.SelEnd.Line)
            {
                Match m = r.Match(p.Doc[p.SelStart.Line], p.SelStart.Col);
                if (m.Success && m.Index == p.SelStart.Col && m.Length == p.SelEnd.Col - p.SelStart.Col) p.Insert(Expand(m));
            }
            Find(1);
        }

        public int ReplaceAll()
        {
            Regex r = Build(); TextPane p = target(); int n = 0;
            if (r == null || p.ReadOnly) return 0;
            try
            {
                System.Collections.Generic.List<Line> neu = new System.Collections.Generic.List<Line>();
                foreach (Line l in p.Doc.GetLines(0, p.Doc.Count))
                {
                    int before = n;
                    string s = r.Replace(l.Text, delegate(Match m) { if (m.Length == 0) return ""; n++; return Expand(m); });
                    neu.Add(n == before ? l : new Line(s, l.End));
                }
                if (n > 0) { p.Doc.ReplaceLines(0, neu.Count, neu, p.Caret, p.Caret); p.Select(p.Caret, p.Caret); }
            }
            catch (RegexMatchTimeoutException) { info.Text = "The expression took too long"; return 0; }
            info.Text = n == 0 ? "Not found" : n + (n == 1 ? " replacement" : " replacements");
            return n;
        }

        protected override void OnPaint(PaintEventArgs e) { e.Graphics.Clear(BackColor); Theme.Fill(e.Graphics, Theme.Border, new Rectangle(0, 0, Width, 1)); }
    }
}
