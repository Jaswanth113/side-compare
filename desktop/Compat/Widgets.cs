// Standard controls, drawn in the app's own colours.
using System.Collections;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using SideCompare;

namespace System.Windows.Forms
{
    [Flags]
    public enum TextFormatFlags
    {
        Default = 0, Left = 0, HorizontalCenter = 1, Right = 2, VerticalCenter = 4, WordBreak = 16, SingleLine = 32, NoPrefix = 2048, EndEllipsis = 32768,
        PreserveGraphicsClipping = 0x1000000, PreserveGraphicsTranslateTransform = 0x2000000, NoPadding = 0x10000000
    }

    public static class TextRenderer
    {
        static int Pad(Font f, TextFormatFlags t) { return (t & TextFormatFlags.NoPadding) != 0 ? 0 : (int)Math.Ceiling(f.Height / 6f); }
        static string Plain(string s, TextFormatFlags t) { return (t & TextFormatFlags.NoPrefix) != 0 || s.IndexOf('&') < 0 ? s : s.Replace("&&", "\u0001").Replace("&", "").Replace('\u0001', '&'); }

        static List<string> Lines(string s, Font f, float width, TextFormatFlags t)
        {
            if ((t & TextFormatFlags.SingleLine) != 0) return new List<string> { s.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ') };
            List<string> r = new List<string>();
            foreach (string line in s.Replace("\r\n", "\n").Split('\n'))
            {
                string left = line;
                while ((t & TextFormatFlags.WordBreak) != 0 && left.Length > 1 && f.Measure(left) > width)
                {
                    // The longest start that fits, cut at a space when there is one.
                    int low = 1, high = left.Length - 1;
                    while (low < high) { int mid = (low + high + 1) / 2; if (f.Measure(left.Substring(0, mid)) <= width) low = mid; else high = mid - 1; }
                    int cut = left.LastIndexOf(' ', Math.Min(low, left.Length - 1)); if (cut <= 0) cut = char.IsHighSurrogate(left[low - 1]) && low > 1 ? low - 1 : low;
                    r.Add(left.Substring(0, cut).TrimEnd()); left = left.Substring(cut).TrimStart(' ');
                }
                r.Add(left);
            }
            return r;
        }

        public static Size MeasureText(string s, Font f) { return MeasureText(s, f, Size.Empty, TextFormatFlags.Default); }
        public static Size MeasureText(string s, Font f, Size room, TextFormatFlags t)
        {
            if (string.IsNullOrEmpty(s)) return Size.Empty;
            int pad = Pad(f, t); float width = room.Width > 0 && room.Width < int.MaxValue ? room.Width - pad * 2 : float.MaxValue;
            List<string> lines = Lines(Plain(s, t), f, width, t);
            return new Size((int)Math.Ceiling(lines.Max(x => f.Measure(x))) + pad * 2, lines.Count * f.Height);
        }
        public static void DrawText(Graphics g, string s, Font f, Point p, Color c) { DrawText(g, s, f, new Rectangle(p, MeasureText(s, f)), c, TextFormatFlags.Default); }
        public static void DrawText(Graphics g, string s, Font f, Rectangle r, Color c, TextFormatFlags t)
        {
            if (string.IsNullOrEmpty(s) || r.Width <= 0 || r.Height <= 0) return;
            int pad = Pad(f, t); float room = r.Width - pad * 2; List<string> lines = Lines(Plain(s, t), f, room, t);
            float y = (t & TextFormatFlags.VerticalCenter) != 0 ? r.Y + (float)Math.Floor((r.Height - lines.Count * f.Height) / 2f) : r.Y;
            int n = g.Canvas.Save(); g.Canvas.ClipRect(Sk.Of(r));
            using (SkiaSharp.SKPaint p = new SkiaSharp.SKPaint { Color = Sk.Of(c), IsAntialias = true })
                foreach (string line in lines)
                {
                    string text = line; float w = f.Measure(text);
                    if (w > room && (t & TextFormatFlags.EndEllipsis) != 0)
                    {
                        int low = 0, high = text.Length;
                        while (low < high) { int mid = (low + high + 1) / 2; if (f.Measure(text.Substring(0, mid) + "…") <= room) low = mid; else high = mid - 1; }
                        if (low > 0 && char.IsHighSurrogate(text[low - 1])) low--;
                        text = text.Substring(0, low) + "…"; w = f.Measure(text);
                    }
                    float x = (t & TextFormatFlags.HorizontalCenter) != 0 ? r.X + (r.Width - w) / 2 : (t & TextFormatFlags.Right) != 0 ? r.Right - pad - w : r.X + pad;
                    f.Draw(g.Canvas, text, x, (float)Math.Round(y + f.Ascent), p); y += f.Height;
                }
            g.Canvas.RestoreToCount(n);
        }
    }

    public static class SystemInformation { public const int DoubleClickTime = 500, MouseWheelScrollLines = 3; }

    public class Label : Control
    {
        public Label() { SetStyle(ControlStyles.Selectable, false); UseMnemonic = true; Size = new Size(Theme.S(100), Theme.S(23)); TextAlign = ContentAlignment.TopLeft; }
        public ContentAlignment TextAlign { get; set; } public bool AutoEllipsis { get; set; } public bool UseMnemonic { get; set; }
        TextFormatFlags Flags { get { return (UseMnemonic ? 0 : TextFormatFlags.NoPrefix) | (AutoEllipsis ? TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine : TextFormatFlags.WordBreak); } }
        public override Size GetPreferredSize(Size room) { if (MaximumSize.Width > 0) room.Width = MaximumSize.Width; return TextRenderer.MeasureText(Text, Font, room, Flags); }
        protected override void OnPaint(PaintEventArgs e)
        {
            int a = (int)TextAlign; TextFormatFlags f = Flags;
            if ((a & 0x222) != 0) f |= TextFormatFlags.HorizontalCenter; else if ((a & 0x444) != 0) f |= TextFormatFlags.Right;
            if ((a & 0x70) != 0) f |= TextFormatFlags.VerticalCenter;
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Enabled ? ForeColor : Theme.Dim, f);
        }
    }

    public enum FlatStyle { Standard, Flat }
    public sealed class FlatButtonAppearance { public Color BorderColor = Color.Gray, MouseOverBackColor, MouseDownBackColor; public int BorderSize = 1; }

    public class ButtonBase : Control
    {
        protected bool Hot;
        protected override void OnMouseEnter(EventArgs e) { Hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { Hot = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { Focus(); Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { Invalidate(); }
        protected override void OnClick(EventArgs e) { MouseEventArgs m = e as MouseEventArgs; if (m == null || m.Button == MouseButtons.Left) base.OnClick(e); }
        protected override void OnDoubleClick(EventArgs e) { OnClick(e); }      // two quick clicks count as two
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyData == Keys.Space) { e.Handled = true; OnClick(EventArgs.Empty); } }
    }

    public class Button : ButtonBase
    {
        public Button() { Size = new Size(Theme.S(75), Theme.S(23)); FlatAppearance = new FlatButtonAppearance(); }
        public FlatStyle FlatStyle { get; set; } public bool UseVisualStyleBackColor { get; set; } public FlatButtonAppearance FlatAppearance { get; private set; } public DialogResult DialogResult { get; set; }
        public override Size GetPreferredSize(Size room) { Size s = TextRenderer.MeasureText(Text, Font); return new Size(s.Width + Theme.S(14), s.Height + Theme.S(10)); }
        public void PerformClick() { if (Visible && Enabled) OnClick(EventArgs.Empty); }
        protected override void OnClick(EventArgs e)
        {
            MouseEventArgs m = e as MouseEventArgs; if (m != null && m.Button != MouseButtons.Left) return;
            Form f = FindForm(); if (f != null && DialogResult != DialogResult.None) f.DialogResult = DialogResult;
            base.OnClick(e);
        }
        protected override void OnPaintBackground(PaintEventArgs e) { }
        protected override void OnPaint(PaintEventArgs e)
        {
            Form f = FindForm(); bool main = Enabled && f != null && f.AcceptButton == this;
            Theme.Fill(e.Graphics, !Enabled ? BackColor : Pressed_ && Hot ? FlatAppearance.MouseDownBackColor : Hot ? FlatAppearance.MouseOverBackColor : BackColor, ClientRectangle);
            Theme.Box(e.Graphics, Focused || main ? Theme.Accent : FlatAppearance.BorderColor, ClientRectangle);
            if (Focused) Theme.Box(e.Graphics, Theme.Accent, Rectangle.Inflate(ClientRectangle, -1, -1));
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Enabled ? ForeColor : Theme.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }
    }

    public class CheckBox : ButtonBase
    {
        bool on; public event EventHandler CheckedChanged;
        public bool Checked { get { return on; } set { if (on == value) return; on = value; if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty); Invalidate(); } }
        public override Size GetPreferredSize(Size room) { Size s = TextRenderer.MeasureText(Text, Font); return new Size(s.Width + Theme.S(18), Math.Max(s.Height, Theme.S(15)) + Theme.S(3)); }
        protected override void OnClick(EventArgs e) { MouseEventArgs m = e as MouseEventArgs; if (m != null && m.Button != MouseButtons.Left) return; Checked = !Checked; base.OnClick(e); }
        internal static void Tick(Graphics g, Rectangle r, bool on, bool lit)
        {
            Theme.Fill(g, on ? Theme.Accent : Theme.Input, r); Theme.Box(g, on || lit ? Theme.Accent : Theme.Dim, r);
            if (!on) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (Pen p = new Pen(Color.White, 1.6f * Theme.Scale)) g.DrawLines(p, new PointF[] { new PointF(r.X + r.Width * .2f, r.Y + r.Height * .48f), new PointF(r.X + r.Width * .4f, r.Y + r.Height * .68f), new PointF(r.X + r.Width * .75f, r.Y + r.Height * .25f) });
            g.SmoothingMode = SmoothingMode.Default;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            int s = Theme.S(13); Tick(e.Graphics, new Rectangle(0, (Height - s) / 2, s, s), on, Focused || Hot);
            TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(s + Theme.S(3), 0, Width - s - Theme.S(3), Height), Enabled ? ForeColor : Theme.Dim, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
    }
    public class RadioButton : CheckBox { }

    public class Timer : IDisposable
    {
        Avalonia.Threading.DispatcherTimer real; internal DateTime Due; bool on; int interval = 100;
        public event EventHandler Tick;
        public int Interval { get { return interval; } set { interval = value; if (real != null) real.Interval = TimeSpan.FromMilliseconds(value); } }
        public bool Enabled { get { return on; } set { if (value) Start(); else Stop(); } }
        public void Start()
        {
            if (on) return; on = true;
            if (Host.Headless) { Due = DateTime.UtcNow.AddMilliseconds(interval); Host.Timers.Add(this); return; }
            if (real == null) { real = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(interval) }; real.Tick += delegate { Host.Guard(Fire); }; }
            real.Start();
        }
        public void Stop() { on = false; Host.Timers.Remove(this); if (real != null) real.Stop(); }
        internal void Fire() { Due = DateTime.UtcNow.AddMilliseconds(interval); if (on && Tick != null) Tick(this, EventArgs.Empty); }
        public void Dispose() { Stop(); }
    }

    /// <summary>Help text shown when the pointer rests on a control.</summary>
    public class ToolTip : IDisposable
    {
        internal static readonly Runtime.CompilerServices.ConditionalWeakTable<Control, string[]> Texts = new Runtime.CompilerServices.ConditionalWeakTable<Control, string[]>();
        public int InitialDelay { get; set; }
        public void SetToolTip(Control c, string s) { Texts.Remove(c); if (!string.IsNullOrEmpty(s)) Texts.Add(c, new string[] { s }); Host.TipChanged(c); }
        internal static string For(Control c) { string[] s; ToolStrip t = c as ToolStrip; return t != null ? t.HotTip : c != null && Texts.TryGetValue(c, out s) ? s[0] : null; }
        public void Dispose() { }
    }
    sealed class TipBox : Control
    {
        public TipBox(string s, int room) { Text = s; Font = Theme.Ui; Size m = TextRenderer.MeasureText(s, Font, new Size(Math.Min(room, Theme.S(420)), 0), Flags); Size = new Size(m.Width + Theme.S(8), m.Height + Theme.S(8)); }
        const TextFormatFlags Flags = TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak;
        protected override void OnPaint(PaintEventArgs e) { Theme.Fill(e.Graphics, Theme.Panel, ClientRectangle); Theme.Box(e.Graphics, Theme.Border, ClientRectangle); TextRenderer.DrawText(e.Graphics, Text, Font, Rectangle.Inflate(ClientRectangle, -Theme.S(4), -Theme.S(4)), Theme.Text, Flags); }
    }

    public enum AutoCompleteMode { None, SuggestAppend }
    public enum AutoCompleteSource { None, FileSystem }
    public class TextBoxBase : Control { }

    /// <summary>A one-line text box.</summary>
    public class TextBox : TextBoxBase
    {
        int caret, anchor; float scroll; bool caretOn, dragging, typing; int clicks; DateTime lastClick; Point lastPoint; BorderStyle border = BorderStyle.FixedSingle;
        readonly Timer blink = new Timer { Interval = 530 }; readonly List<string> undo = new List<string>(), redo = new List<string>();
        public string Hint = "";
        public TextBox() { Cursor = Cursors.IBeam; AccessibleRole = AccessibleRole.Text; Size = new Size(Theme.S(100), PreferredHeight); blink.Tick += delegate { caretOn = !caretOn; Invalidate(); }; }
        public BorderStyle BorderStyle { get { return border; } set { border = value; Height = PreferredHeight; } }
        public AutoCompleteMode AutoCompleteMode { get; set; } public AutoCompleteSource AutoCompleteSource { get; set; }
        public int PreferredHeight { get { return Font.Height + (border == BorderStyle.None ? 0 : Theme.S(6)); } }
        public int TextLength { get { return Text.Length; } }
        int Inset { get { return border == BorderStyle.None ? 0 : Theme.S(4); } }

        public override string Text { get { return base.Text; } set { base.Text = (value ?? "").Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' '); if (!typing) { undo.Clear(); redo.Clear(); } Move(Math.Min(caret, TextLength), false); } }
        public void Select(int start, int length) { anchor = Math.Max(0, Math.Min(start, TextLength)); Move(anchor + length, true); }
        public void SelectAll() { Select(0, TextLength); }
        int From { get { return Math.Min(caret, anchor); } } int To { get { return Math.Max(caret, anchor); } }
        public string SelectedText { get { return Text.Substring(From, To - From); } }
        float X(int i) { return Font.Measure(Text.Substring(0, i)); }

        void Move(int to, bool extend)
        {
            caret = Math.Max(0, Math.Min(to, TextLength)); if (!extend) anchor = caret; else anchor = Math.Min(anchor, TextLength);
            float x = X(caret), room = Math.Max(1, Width - 2 * Inset - Theme.S(2));
            scroll = Math.Max(0, Math.Min(Math.Max(x - room, Math.Min(scroll, x)), Math.Max(0, X(TextLength) - room)));
            caretOn = Focused; if (Focused) { blink.Stop(); blink.Start(); }
            Invalidate();
        }
        void Put(string s, int from, int to)
        {
            string before = Text; undo.Add(caret + "\n" + anchor + "\n" + before); redo.Clear(); Set(before.Remove(from, to - from).Insert(from, s), from + s.Replace("\r\n", " ").Length, -1);
        }
        void Set(string s, int c, int a) { typing = true; try { Text = s; } finally { typing = false; } anchor = Math.Min(a < 0 ? c : a, TextLength); Move(c, true); }
        void Step(List<string> from, List<string> to) { if (from.Count == 0) return; string[] s = from[from.Count - 1].Split(new[] { '\n' }, 3); from.RemoveAt(from.Count - 1); to.Add(caret + "\n" + anchor + "\n" + Text); int c = int.Parse(s[0]), a = int.Parse(s[1]); Set(s[2], c, a); }
        public void Copy() { if (From < To) Clip.Set(SelectedText); }
        public void Cut() { if (From < To) { Copy(); Put("", From, To); } }
        public void Paste() { string s = Clip.Get().Trim('\r', '\n'); if (s.Length > 0) Put(s, From, To); }

        int Back(int i) { return i > 1 && char.IsLowSurrogate(Text[i - 1]) ? i - 2 : Math.Max(0, i - 1); }
        int Ahead(int i) { return i + 1 < TextLength && char.IsHighSurrogate(Text[i]) ? i + 2 : Math.Min(TextLength, i + 1); }
        static bool Part(char c) { return char.IsLetterOrDigit(c) || c == '_' || char.IsSurrogate(c); }
        int WordBack(int i) { while (i > 0 && !Part(Text[i - 1])) i--; while (i > 0 && Part(Text[i - 1])) i--; return i; }
        int WordAhead(int i) { while (i < TextLength && Part(Text[i])) i++; while (i < TextLength && !Part(Text[i])) i++; return i; }

        protected override bool IsInputKey(Keys k) { Keys c = k & Keys.KeyCode; return c == Keys.Left || c == Keys.Right || c == Keys.Home || c == Keys.End || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e); if (e.Handled || e.Alt) return;
            bool ct = e.Control, sh = e.Shift; e.Handled = true;
            switch (e.KeyCode)
            {
                case Keys.Left: Move(From < To && !sh ? From : ct ? WordBack(caret) : Back(caret), sh); break;
                case Keys.Right: Move(From < To && !sh ? To : ct ? WordAhead(caret) : Ahead(caret), sh); break;
                case Keys.Home: case Keys.Up: Move(0, sh); break;
                case Keys.End: case Keys.Down: Move(TextLength, sh); break;
                case Keys.Back: if (From < To) Put("", From, To); else if (caret > 0) Put("", ct ? WordBack(caret) : Back(caret), caret); break;
                case Keys.Delete: if (sh) Cut(); else if (From < To) Put("", From, To); else if (caret < TextLength) Put("", caret, ct ? WordAhead(caret) : Ahead(caret)); break;
                case Keys.Insert: if (sh) Paste(); else if (ct) Copy(); break;
                default:
                    if (ct && e.KeyCode == Keys.A) SelectAll(); else if (ct && e.KeyCode == Keys.C) Copy(); else if (ct && e.KeyCode == Keys.X) Cut(); else if (ct && e.KeyCode == Keys.V) Paste();
                    else if (ct && e.KeyCode == Keys.Z && !sh) Step(undo, redo); else if (ct && (e.KeyCode == Keys.Y || e.KeyCode == Keys.Z)) Step(redo, undo); else e.Handled = false;
                    break;
            }
        }
        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            if (e.KeyChar < ' ' || e.KeyChar == 127 || (ModifierKeys & (Keys.Control | Keys.Alt)) == Keys.Control) return;
            Put(e.KeyChar.ToString(), From, To); e.Handled = true;
            if (AutoCompleteSource == AutoCompleteSource.FileSystem && caret == TextLength) Complete();
        }

        /// <summary>Adds the rest of the first matching file or folder name, selected so that typing on replaces it.</summary>
        void Complete()
        {
            int cut = Text.LastIndexOfAny(new[] { '/', IO.Path.DirectorySeparatorChar }); if (cut < 0 || cut == TextLength - 1) return;
            string dir = Text.Substring(0, cut + 1), start = Text.Substring(cut + 1), hit = null;
            if (!IO.Path.IsPathRooted(dir)) return;
            try { foreach (string p in IO.Directory.EnumerateFileSystemEntries(dir, start + "*").Take(200)) { string n = IO.Path.GetFileName(p); if (n.StartsWith(start, StringComparison.Ordinal) && (hit == null || string.CompareOrdinal(n, hit) < 0)) hit = n; } }
            catch (IO.IOException) { } catch (UnauthorizedAccessException) { } catch (ArgumentException) { }
            if (hit == null || hit.Length == start.Length) return;
            int at = TextLength; Set(dir + hit, dir.Length + hit.Length, at);
        }

        int Hit(int x)
        {
            float at = x - Inset + scroll; int i = 0;
            while (i < TextLength) { int n = Ahead(i); if (at < (X(i) + X(n)) / 2) break; i = n; }
            return i;
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus(); int at = Hit(e.X);
            if (e.Button == MouseButtons.Right)
            {
                if (at < From || at > To) Move(at, false);
                ContextMenuStrip m = new ContextMenuStrip { Font = Theme.Ui }; Func<bool> some = () => From < To;
                Cmd.Fill(m.Items, new[] { new Cmd("Cut", Cut, Keys.Control | Keys.X) { Enabled = some }, new Cmd("Copy", Copy, Keys.Control | Keys.C) { Enabled = some }, new Cmd("Paste", Paste, Keys.Control | Keys.V), null, new Cmd("Select all", SelectAll, Keys.Control | Keys.A) });
                m.Show(this, e.X, e.Y); return;
            }
            bool again = (DateTime.UtcNow - lastClick).TotalMilliseconds < SystemInformation.DoubleClickTime && Math.Abs(e.X - lastPoint.X) < 4;
            clicks = again ? clicks % 3 + 1 : 1; lastClick = DateTime.UtcNow; lastPoint = e.Location;
            if (clicks == 2) { int a = at, b = at; while (a > 0 && Part(Text[a - 1])) a--; while (b < TextLength && Part(Text[b])) b++; Select(a, b - a); }
            else if (clicks == 3) SelectAll(); else { Move(at, (ModifierKeys & Keys.Shift) != 0); dragging = true; }
        }
        protected override void OnMouseMove(MouseEventArgs e) { if (dragging) Move(Hit(e.X), true); }
        protected override void OnMouseUp(MouseEventArgs e) { dragging = false; }
        protected override void OnGotFocus(EventArgs e) { caretOn = true; blink.Start(); if (Host.ByKey) SelectAll(); base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { caretOn = dragging = false; blink.Stop(); base.OnLostFocus(e); Invalidate(); }
        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Move(caret, true); }
        protected override void Dispose(bool d) { blink.Dispose(); base.Dispose(d); }
        internal Rectangle CaretBox { get { return new Rectangle(Inset + (int)(X(caret) - scroll), (Height - Font.Height) / 2, Math.Max(1, Theme.S(1)), Font.Height); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; int y = (Height - Font.Height) / 2;
            if (border != BorderStyle.None) Theme.Box(g, Focused ? Theme.Accent : Theme.Border, ClientRectangle);
            g.SetClip(new Rectangle(Inset, 0, Math.Max(0, Width - 2 * Inset), Height), CombineMode.Intersect);
            if (TextLength == 0) TextRenderer.DrawText(g, Hint, Font, new Rectangle(Inset, y, Width - 2 * Inset, Font.Height), Theme.Dim, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            float left = Inset - scroll;
            if (From < To) using (SolidBrush b = new SolidBrush(Focused ? Theme.Select : Theme.SelectDim)) g.FillRectangle(b, left + X(From), y, X(To) - X(From), Font.Height);
            using (SkiaSharp.SKPaint p = new SkiaSharp.SKPaint { Color = Sk.Of(Enabled ? ForeColor : Theme.Dim), IsAntialias = true }) Font.Draw(g.Canvas, Text, left, (float)Math.Round(y + Font.Ascent), p);
            if (caretOn && Focused) Theme.Fill(g, Theme.Text, CaretBox);
        }
    }

    public enum DrawMode { Normal, OwnerDrawVariable }
    [Flags] public enum DrawItemState { None = 0, Selected = 1 }
    public class MeasureItemEventArgs : EventArgs { public int Index, ItemHeight; public readonly Graphics Graphics; public MeasureItemEventArgs(int i) { Index = i; } }
    public class DrawItemEventArgs : EventArgs { public readonly Graphics Graphics; public readonly Rectangle Bounds; public readonly int Index; public readonly DrawItemState State; public DrawItemEventArgs(Graphics g, Rectangle r, int i, DrawItemState s) { Graphics = g; Bounds = r; Index = i; State = s; } }

    public class ListBox : Control
    {
        readonly ScrollStrip bar = new ScrollStrip(true); int selected = -1, top; int[] tops = new int[1]; bool updating;
        public event EventHandler SelectedIndexChanged;
        public ListBox() { Items = new ObjectCollection(this); BorderStyle = BorderStyle.FixedSingle; Controls.Add(bar); bar.Scrolled += delegate { top = bar.Value; Invalidate(); }; }
        public ObjectCollection Items { get; private set; } public BorderStyle BorderStyle { get; set; } public DrawMode DrawMode { get; set; } public bool IntegralHeight { get; set; }
        internal override bool IsContainer { get { return false; } }
        int Edge { get { return BorderStyle == BorderStyle.None ? 0 : 1; } }
        int Inner { get { return Math.Max(1, Height - 2 * Edge); } }

        public int SelectedIndex { get { return selected; } set { value = value < 0 || value >= Items.Count ? -1 : value; if (selected == value) return; selected = value; Reveal(); OnSelectedIndexChanged(EventArgs.Empty); Invalidate(); } }
        public object SelectedItem { get { return selected >= 0 && selected < Items.Count ? Items[selected] : null; } }
        protected virtual void OnSelectedIndexChanged(EventArgs e) { if (SelectedIndexChanged != null) SelectedIndexChanged(this, e); }
        void Reveal() { if (selected < 0) return; if (tops[selected] < top) top = tops[selected]; else if (tops[selected + 1] > top + Inner) top = tops[selected + 1] - Inner; PerformLayout(); }

        public void BeginUpdate() { updating = true; }
        public void EndUpdate() { updating = false; Changed(); }
        internal void Changed()
        {
            if (selected >= Items.Count) selected = -1;
            if (updating) return;
            tops = new int[Items.Count + 1];
            for (int i = 0; i < Items.Count; i++) { MeasureItemEventArgs e = new MeasureItemEventArgs(i) { ItemHeight = Font.Height + Theme.S(4) }; if (DrawMode == DrawMode.OwnerDrawVariable) OnMeasureItem(e); tops[i + 1] = tops[i] + e.ItemHeight; }
            PerformLayout(); Invalidate();
        }
        protected virtual void OnMeasureItem(MeasureItemEventArgs e) { }
        protected override void OnLayout(LayoutEventArgs e)
        {
            if (Items == null) return;
            int all = tops[tops.Length - 1]; bar.Visible = all > Inner;
            bar.SetBounds(Width - Edge - ScrollStrip.Thick, Edge, ScrollStrip.Thick, Inner); bar.Set(top, all, Inner); top = bar.Value;
        }
        int RowWidth { get { return Math.Max(0, Width - 2 * Edge - (bar.Visible ? ScrollStrip.Thick : 0)); } }
        public Rectangle GetItemRectangle(int i) { return new Rectangle(Edge, Edge + tops[i] - top, RowWidth, tops[i + 1] - tops[i]); }
        public int IndexFromPoint(Point p) { for (int i = 0; i < Items.Count; i++) if (GetItemRectangle(i).Contains(p)) return i; return -1; }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Edge > 0) Theme.Box(e.Graphics, Focused ? Theme.Accent : Theme.Border, ClientRectangle);
            e.Graphics.SetClip(new Rectangle(Edge, Edge, RowWidth, Inner), CombineMode.Intersect);
            for (int i = 0; i < Items.Count; i++) { Rectangle r = GetItemRectangle(i); if (r.IntersectsWith(e.ClipRectangle)) OnDrawItem(new DrawItemEventArgs(e.Graphics, r, i, i == selected ? DrawItemState.Selected : DrawItemState.None)); }
        }
        protected virtual void OnDrawItem(DrawItemEventArgs e)
        {
            if ((e.State & DrawItemState.Selected) != 0) Theme.Fill(e.Graphics, Focused ? Theme.Select : Theme.SelectDim, e.Bounds);
            Theme.Write(e.Graphics, Items[e.Index].ToString(), Font, Theme.Text, new Rectangle(e.Bounds.X + Theme.S(2), e.Bounds.Y, e.Bounds.Width - Theme.S(4), e.Bounds.Height));
        }
        protected override void OnMouseDown(MouseEventArgs e) { Focus(); if (e.Button == MouseButtons.Left) { int i = IndexFromPoint(e.Location); if (i >= 0) SelectedIndex = i; } }
        protected override void OnMouseWheel(MouseEventArgs e) { ((HandledMouseEventArgs)e).Handled = true; top -= e.Delta * Theme.S(60) / 120; PerformLayout(); Invalidate(); }
        protected override bool IsInputKey(Keys k) { Keys c = k & Keys.KeyCode; return c == Keys.Up || c == Keys.Down || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e); if (e.Handled || Items.Count == 0) return;
            int page = Math.Max(1, Inner / Math.Max(1, tops[Items.Count] / Items.Count)), to = e.KeyCode == Keys.Up ? selected - 1 : e.KeyCode == Keys.Down ? selected + 1 : e.KeyCode == Keys.PageUp ? selected - page : e.KeyCode == Keys.PageDown ? selected + page : e.KeyCode == Keys.Home ? 0 : e.KeyCode == Keys.End ? Items.Count - 1 : int.MinValue;
            if (to == int.MinValue) return;
            e.Handled = true; SelectedIndex = Math.Max(0, Math.Min(Items.Count - 1, to));
        }

        public sealed class ObjectCollection : IEnumerable
        {
            readonly List<object> list = new List<object>(); readonly ListBox owner; internal ObjectCollection(ListBox o) { owner = o; }
            public int Count { get { return list.Count; } } public object this[int i] { get { return list[i]; } }
            public int Add(object o) { list.Add(o); owner.Changed(); return list.Count - 1; }
            public int Add(object o, bool on) { if (on) ((CheckedListBox)owner).Ticked.Add(list.Count); return Add(o); }
            public void AddRange(object[] o) { list.AddRange(o); owner.Changed(); }
            public void Clear() { list.Clear(); owner.selected = -1; owner.Changed(); }
            public bool Contains(object o) { return list.Contains(o); } public int IndexOf(object o) { return list.IndexOf(o); }
            public IEnumerator GetEnumerator() { return list.GetEnumerator(); }
        }
    }

    public class CheckedListBox : ListBox
    {
        internal readonly SortedSet<int> Ticked = new SortedSet<int>();
        public bool CheckOnClick { get; set; }
        public IEnumerable CheckedItems { get { return Ticked.Select(i => Items[i]); } }
        void Flip(int i) { if (i < 0) return; if (!Ticked.Remove(i)) Ticked.Add(i); Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) Flip(IndexFromPoint(e.Location)); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyData == Keys.Space) { e.Handled = true; Flip(SelectedIndex); return; } base.OnKeyDown(e); }
        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            int s = Theme.S(13); Rectangle r = e.Bounds;
            if ((e.State & DrawItemState.Selected) != 0) Theme.Fill(e.Graphics, Focused ? Theme.Select : Theme.SelectDim, r);
            CheckBox.Tick(e.Graphics, new Rectangle(r.X + Theme.S(3), r.Y + (r.Height - s) / 2, s, s), Ticked.Contains(e.Index), false);
            Theme.Write(e.Graphics, Items[e.Index].ToString(), Font, Theme.Text, new Rectangle(r.X + s + Theme.S(6), r.Y, r.Width - s - Theme.S(8), r.Height));
        }
    }
}
