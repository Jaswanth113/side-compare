using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SideCompare
{
    /// <summary>One user action, shown on menus and toolbars and run by its shortcut key.</summary>
    public sealed class Cmd
    {
        public string Text, Short, Glyph;
        public Color? Color;
        public Keys Key;
        public Action Run;
        public Func<bool> Enabled, Checked;
        public Func<IEnumerable<Cmd>> Items;
        public Cmd(string text, Action run, Keys key = Keys.None) { Text = text; Run = run; Key = key; }
        /// <summary>Toolbar label in title case, such as "Next Conflict".</summary>
        public string Caption { get { return System.Text.RegularExpressions.Regex.Replace(Short ?? Text, @"\b[a-z]", delegate(System.Text.RegularExpressions.Match m) { return m.Value.ToUpperInvariant(); }); } }
        public bool IsEnabled { get { return Enabled == null || Enabled(); } }
        public bool IsChecked { get { return Checked != null && Checked(); } }

        public ToolStripItem MenuItem()
        {
            ToolStripMenuItem m = new ToolStripMenuItem(Text) { Enabled = IsEnabled, Checked = IsChecked };
            if (Key != Keys.None) m.ShortcutKeyDisplayString = KeyName(Key);
            if (Items != null) Fill(m.DropDownItems, Items());
            if (Run != null) m.Click += delegate { Run(); };
            return m;
        }

        /// <summary>Adds commands to a menu. A null entry becomes a separator.</summary>
        public static void Fill(ToolStripItemCollection items, IEnumerable<Cmd> cmds)
        {
            List<ToolStripItem> old = items.Cast<ToolStripItem>().ToList();
            items.Clear();
            foreach (ToolStripItem i in old) i.Dispose();
            foreach (Cmd c in cmds) items.Add(c == null ? new ToolStripSeparator() : c.MenuItem());
        }

        public static string KeyName(Keys k)
        {
            string s = (k & Keys.Control) != 0 ? Os.CtrlKey : "";
            if ((k & Keys.Alt) != 0) s += Os.AltKey;
            if ((k & Keys.Shift) != 0) s += Os.ShiftKey;
            Keys c = k & Keys.KeyCode;
            string n = c >= Keys.D0 && c <= Keys.D9 ? ((char)('0' + (c - Keys.D0))).ToString() : c == Keys.Oemplus ? "+" : c == Keys.OemMinus ? "-" : c == Keys.Delete ? "Del" : c.ToString();
            return s + n;
        }
    }

    public sealed class Toolbar : ToolStrip, IThemed
    {
        readonly List<KeyValuePair<ToolStripItem, Cmd>> map = new List<KeyValuePair<ToolStripItem, Cmd>>();

        public Toolbar(IEnumerable<Cmd> cmds)
        {
            GripStyle = ToolStripGripStyle.Hidden; Dock = DockStyle.Top; AutoSize = false; Height = Theme.S(50);
            ImageScalingSize = new Size(Theme.S(18), Theme.S(18)); Padding = new Padding(Theme.S(4), 1, 0, 1); Font = Theme.Ui; TabStop = false;
            foreach (Cmd c in cmds)
            {
                if (c == null) { Items.Add(new ToolStripSeparator { AutoSize = false, Size = new Size(Theme.S(9), Theme.S(46)) }); continue; }
                Cmd cmd = c; ToolStripItem i;
                if (c.Items != null)
                {
                    ToolStripDropDownButton d = new ToolStripDropDownButton(c.Caption);
                    d.DropDownItems.Add("");
                    d.DropDownOpening += delegate { Cmd.Fill(d.DropDownItems, cmd.Items()); };
                    i = d;
                }
                else { i = new ToolStripButton(c.Caption); i.Click += delegate { cmd.Run(); }; }
                string key = c.Key == Keys.None ? "" : " (" + Cmd.KeyName(c.Key) + ")";
                i.ToolTipText = c.Text + key;
                i.TextImageRelation = TextImageRelation.ImageAboveText; i.AutoSize = false;
                i.Size = new Size(Math.Max(Theme.S(50), TextRenderer.MeasureText(i.Text, Theme.Ui).Width + Theme.S(c.Items != null ? 24 : 10)), Theme.S(47));
                i.Margin = new Padding(1, 0, 1, 0);
                Items.Add(i); map.Add(new KeyValuePair<ToolStripItem, Cmd>(i, c));
            }
            ThemeChanged();
        }

        public void ThemeChanged()
        {
            foreach (KeyValuePair<ToolStripItem, Cmd> p in map)
            {
                Image old = p.Key.Image;
                p.Key.Image = Icons.Glyph(p.Value.Glyph ?? " ", p.Value.Color ?? Theme.Text, Theme.S(18));
                if (old != null) old.Dispose();
            }
        }

        public void UpdateState()
        {
            foreach (KeyValuePair<ToolStripItem, Cmd> p in map)
            {
                p.Key.Enabled = p.Value.IsEnabled;
                ToolStripButton b = p.Key as ToolStripButton;
                if (b != null) b.Checked = p.Value.IsChecked;
            }
        }
    }

    /// <summary>A themed scroll bar. Values run from 0 to Total - Page.</summary>
    public sealed class ScrollStrip : Control
    {
        readonly bool vertical;
        int value, total, page = 1, grab = -1;
        bool hot;
        public event Action Scrolled;
        public ScrollStrip(bool vertical)
        {
            this.vertical = vertical;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
        }
        public static int Thick { get { return Theme.S(14); } }
        public int Max { get { return Math.Max(0, total - page); } }
        public int Value { get { return value; } }

        public void Set(int newValue, int newTotal, int newPage)
        {
            total = Math.Max(0, newTotal); page = Math.Max(1, newPage);
            newValue = Math.Max(0, Math.Min(newValue, Max));
            value = newValue; Invalidate();
        }

        Rectangle Thumb()
        {
            int len = vertical ? Height : Width;
            if (Max == 0 || len < 8) return Rectangle.Empty;
            int size = Math.Min(len, Math.Max(Theme.S(24), (int)((long)len * page / total)));
            int at = (int)((long)(len - size) * value / Max);
            return vertical ? new Rectangle(Theme.S(3), at, Width - Theme.S(6), size) : new Rectangle(at, Theme.S(3), size, Height - Theme.S(6));
        }

        void Go(int v)
        {
            v = Math.Max(0, Math.Min(v, Max));
            if (v == value) return;
            value = v; Invalidate();
            if (Scrolled != null) Scrolled();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.Gutter);
            Rectangle t = Thumb();
            if (!t.IsEmpty) Theme.Fill(e.Graphics, Theme.Mix(Theme.Gutter, Theme.Text, grab >= 0 ? .55f : hot ? .42f : .28f), t);
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            Rectangle t = Thumb(); int p = vertical ? e.Y : e.X;
            if (t.IsEmpty) return;
            if (t.Contains(vertical ? new Point(t.X, p) : new Point(p, t.Y))) grab = p - (vertical ? t.Y : t.X);
            else Go(value + (p < (vertical ? t.Y : t.X) ? -page : page));
            Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!hot) { hot = true; Invalidate(); }
            if (grab < 0) return;
            Rectangle t = Thumb(); int len = vertical ? Height - t.Height : Width - t.Width;
            if (len > 0) Go((int)Math.Round((double)((vertical ? e.Y : e.X) - grab) * Max / len));
        }
        protected override void OnMouseUp(MouseEventArgs e) { grab = -1; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); }
    }

    /// <summary>A flat button that shows an icon, a text with a drop-down arrow, or both.</summary>
    public sealed class FlatButton : Control
    {
        public string Glyph; public bool Arrow; public Color? GlyphColor;
        public Func<IEnumerable<Cmd>> Menu;
        bool hot;
        public FlatButton(string text, string glyph, string tip)
        {
            Text = text; Glyph = glyph; Font = Theme.Ui; AccessibleRole = AccessibleRole.PushButton; AccessibleName = tip ?? text;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            if (tip != null) new ToolTip().SetToolTip(this, tip);
        }
        public int PreferredWidth { get { return TextRenderer.MeasureText(Text, Font).Width + Theme.S(Arrow ? 20 : 8); } }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); }
        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (Menu == null) return;
            ContextMenuStrip m = new ContextMenuStrip { Font = Theme.Ui, ShowImageMargin = true };
            Cmd.Fill(m.Items, Menu());
            m.Closed += delegate { BeginInvoke((Action)m.Dispose); };
            if (m.Items.Count > 0) m.Show(this, 0, Height);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(hot && Enabled ? Theme.Hover : Parent.BackColor);
            Color c = Enabled ? GlyphColor ?? Theme.Text : Theme.Mix(Theme.Dim, Theme.Window, .5f);
            if (Glyph != null)
            {
                int s = Theme.S(16);
                using (Bitmap b = Icons.Glyph(Glyph, c, s)) g.DrawImageUnscaled(b, (Width - s) / 2, (Height - s) / 2);
                return;
            }
            Theme.Write(g, Text, Font, c, new Rectangle(Theme.S(3), 0, Width - Theme.S(Arrow ? 17 : 3), Height));
            if (Arrow) DrawArrow(g, Width - Theme.S(12), Height / 2 - Theme.S(1), c);
        }
        public static void DrawArrow(Graphics g, int x, int y, Color c)
        {
            int s = Theme.S(4);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (Pen p = new Pen(c, 1.3f * Theme.Scale)) g.DrawLines(p, new Point[] { new Point(x - s, y - s / 2), new Point(x, y + s / 2 + 1), new Point(x + s, y - s / 2) });
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.Default;
        }
    }

    /// <summary>Path box with history, browse and optional save buttons.</summary>
    public sealed class PathBar : Control
    {
        readonly TextBox box = new TextBox { BorderStyle = BorderStyle.None, AutoCompleteMode = AutoCompleteMode.SuggestAppend, AutoCompleteSource = AutoCompleteSource.FileSystem };
        readonly FlatButton history, browse, save;
        public Func<List<string>> Recent;
        /// <summary>Raised when the user picks, types or drops a path.</summary>
        public event Action<string> PathChosen;
        public event Action SaveClicked;
        public event EventHandler Edited { add { box.TextChanged += value; } remove { box.TextChanged -= value; } }
        /// <summary>Raised after Enter has chosen the typed path.</summary>
        public event Action Entered;
        /// <summary>Takes a drop of several files. Without it only the first one is used.</summary>
        public event Action<string[]> DroppedMany;
        public bool Folders, RegistryPaths, ForSaving;
        /// <summary>Makes the browse button offer both files and folders.</summary>
        public bool FilesOrFolders { set { if (value) browse.Menu = delegate { return new Cmd[] { new Cmd("Choose a file…", Browse), new Cmd("Choose a folder…", delegate { Folders = true; try { Browse(); } finally { Folders = false; } }) }; }; } }
        public string Filter = "All files|*.*";
        string shown = "";

        public PathBar(bool withSave, string placeholder)
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = Theme.S(26); box.Font = Theme.Ui; AllowDrop = true; box.AllowDrop = true; box.AccessibleName = placeholder;
            history = new FlatButton("", null, "Recent locations") { Arrow = true };
            browse = new FlatButton("", Icons.FolderOpen, "Browse") { GlyphColor = Theme.Dim };
            Controls.Add(box); Controls.Add(history); Controls.Add(browse);
            if (withSave) { save = new FlatButton("", Icons.Save, "Save") { Enabled = false }; Controls.Add(save); save.Click += delegate { if (SaveClicked != null) SaveClicked(); }; }
            history.Menu = delegate
            {
                List<Cmd> r = new List<Cmd>();
                foreach (string p in Recent == null ? new List<string>() : Recent()) { string path = p; r.Add(new Cmd(p.Replace("&", "&&"), delegate { Choose(path); })); }
                if (r.Count == 0) r.Add(new Cmd("No recent locations", null) { Enabled = delegate { return false; } });
                return r;
            };
            browse.Click += delegate { if (browse.Menu == null) Browse(); };
            box.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Choose(box.Text); if (Entered != null) Entered(); }
                else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; box.Text = shown; }
            };
            Theme.Cue(box, placeholder);
            box.GotFocus += delegate { Invalidate(); }; box.LostFocus += delegate { Invalidate(); };
            DragEventHandler enter = delegate(object s, DragEventArgs e) { e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; };
            DragEventHandler drop = delegate(object s, DragEventArgs e) { string[] f = e.Data.GetData(DataFormats.FileDrop) as string[]; if (f == null || f.Length == 0) return; if (f.Length > 1 && DroppedMany != null) DroppedMany(f); else Choose(f[0]); };
            DragEnter += enter; DragDrop += drop; box.DragEnter += enter; box.DragDrop += drop;
        }

        public string Path { get { return shown; } set { shown = value ?? ""; box.Text = shown; box.Select(box.TextLength, 0); } }
        /// <summary>What is typed in the box, which may not have been loaded yet.</summary>
        public string Typed { get { return Clean(box.Text); } }
        public bool SaveEnabled { set { if (save != null && save.Enabled != value) { save.Enabled = value; save.Invalidate(); } } }
        public void FocusBox() { box.Focus(); box.SelectAll(); }

        static string Clean(string p) { return p.Trim().Trim('"'); }

        void Choose(string p)
        {
            p = Clean(p);
            if (p.Length > 0 && !RegistryPaths)
                try { p = System.IO.Path.GetFullPath(p); }
                catch (ArgumentException) { } catch (NotSupportedException) { } catch (PathTooLongException) { }
            if (PathChosen != null) PathChosen(p);
        }

        void Browse()
        {
            string p = Folders ? Os.PickFolder(FindForm(), Typed) : ForSaving ? Dlg.SaveFile(FindForm(), Filter, SessionInfo.Leaf(Typed)) : Dlg.OpenFile(FindForm(), Filter, Typed);
            if (p != null) Choose(p);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            if (browse == null || browse.Parent == null) return;       // still being constructed
            int b = Theme.S(24), x = Width;
            if (save != null) { x -= b; save.SetBounds(x, 0, b, Height); }
            x -= b; browse.SetBounds(x, 0, b, Height);
            x -= Theme.S(20); history.SetBounds(x, 1, Theme.S(18), Height - 2);
            box.SetBounds(Theme.S(5), (Height - box.PreferredHeight) / 2, Math.Max(10, x - Theme.S(8)), box.PreferredHeight);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            Rectangle r = new Rectangle(0, 0, history.Right + 1, Height);
            Theme.Fill(e.Graphics, Theme.Input, r); Theme.Box(e.Graphics, box.Focused ? Theme.Accent : Theme.Border, r);
        }

    }

    public static class Clip
    {
        public static void Set(string s)
        {
            if (string.IsNullOrEmpty(s)) return;
            try { Clipboard.SetDataObject(s, true, 5, 50); }
            catch (ExternalException) { System.Media.SystemSounds.Beep.Play(); }    // another program is holding the clipboard
        }
        public static string Get()
        {
            try { return Clipboard.ContainsText() ? Clipboard.GetText() : ""; }
            catch (ExternalException) { return ""; }
        }
    }
}
