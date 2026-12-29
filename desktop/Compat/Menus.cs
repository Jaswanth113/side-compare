// Menus and toolbars. A menu opens inside its window, on top of the other controls.
using System.Collections;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using SideCompare;

namespace System.Windows.Forms
{
    public enum TextImageRelation { ImageBeforeText, ImageAboveText }
    public enum ToolStripGripStyle { Hidden, Visible }

    public abstract class ToolStripItem : IDisposable
    {
        string text; bool enabled = true; Image image; Size size;
        internal ToolStrip Owner; internal Rectangle Bounds;
        protected ToolStripItem(string s) { text = s ?? ""; AutoSize = true; }
        public event EventHandler Click;
        public string Text { get { return text; } set { text = value; Redraw(); } }
        public string ToolTipText { get; set; } public bool AutoSize { get; set; } public Padding Margin { get; set; } public TextImageRelation TextImageRelation { get; set; } public object Tag { get; set; }
        public Image Image { get { return image; } set { image = value; Redraw(); } }
        public bool Enabled { get { return enabled; } set { if (enabled == value) return; enabled = value; Redraw(); } }
        public Size Size { get { return AutoSize ? Bounds.Size : size; } set { size = value; } }
        public int Width { get { return Size.Width; } } public int Height { get { return Size.Height; } }
        public bool IsOnDropDown { get { return Owner is ToolStripDropDown; } }
        public bool Selected { get { return Owner != null && Owner.Hot == this; } }
        public bool Pressed { get { ToolStripDropDownItem d = this as ToolStripDropDownItem; return d != null && d.IsOpen || Owner != null && Owner.Down == this && Selected; } }
        internal void Redraw() { if (Owner != null) Owner.Invalidate(); }
        internal void RaiseClick() { if (enabled) OnClick(EventArgs.Empty); }
        protected virtual void OnClick(EventArgs e) { if (Click != null) Click(this, e); }
        public void Dispose() { if (Owner != null) Owner.Items.Remove(this); }
    }
    public class ToolStripSeparator : ToolStripItem { public ToolStripSeparator() : base("") { } }
    public class ToolStripButton : ToolStripItem { bool on; public ToolStripButton(string s) : base(s) { } public bool Checked { get { return on; } set { if (on == value) return; on = value; Redraw(); } } }
    public class ToolStripDropDownItem : ToolStripItem
    {
        ToolStripDropDown drop; public event EventHandler DropDownOpening;
        protected ToolStripDropDownItem(string s) : base(s) { }
        public ToolStripDropDown DropDown { get { return drop ?? (drop = new ToolStripDropDown { From = this, Font = Theme.Ui }); } }
        public ToolStripItemCollection DropDownItems { get { return DropDown.Items; } }
        public bool HasDropDownItems { get { return drop != null && drop.Items.Count > 0; } }
        internal bool IsOpen { get { return drop != null && drop.IsOpen; } }
        internal void Fill() { if (DropDownOpening != null) DropDownOpening(this, EventArgs.Empty); }
        internal void OpenDrop(bool first)
        {
            if (!Enabled || !HasDropDownItems && DropDownOpening == null) return;
            Fill();
            if (!HasDropDownItems) return;
            Point p = Owner.PointToScreen(IsOnDropDown ? new Point(Bounds.Right - Theme.S(2), Bounds.Y - 1) : new Point(Bounds.X, Bounds.Bottom));
            DropDown.Open(Owner.FindForm(), p, IsOnDropDown ? Owner.Left : -1); if (first) DropDown.Step(1);
        }
    }
    public class ToolStripDropDownButton : ToolStripDropDownItem { public ToolStripDropDownButton(string s) : base(s) { } }
    public class ToolStripMenuItem : ToolStripDropDownItem { public ToolStripMenuItem() : this("") { } public ToolStripMenuItem(string s) : base(s) { } public bool Checked { get; set; } public string ShortcutKeyDisplayString { get; set; } }

    public sealed class ToolStripItemCollection : IEnumerable
    {
        internal readonly List<ToolStripItem> List = new List<ToolStripItem>(); readonly ToolStrip owner; internal ToolStripItemCollection(ToolStrip o) { owner = o; }
        public int Count { get { return List.Count; } } public ToolStripItem this[int i] { get { return List[i]; } }
        public int Add(ToolStripItem i) { i.Owner = owner; List.Add(i); owner.PerformLayout(); owner.Invalidate(); return List.Count - 1; }
        public ToolStripItem Add(string s) { ToolStripMenuItem m = new ToolStripMenuItem(s); Add(m); return m; }
        public void Remove(ToolStripItem i) { if (List.Remove(i)) { i.Owner = null; owner.PerformLayout(); owner.Invalidate(); } }
        public void Clear() { foreach (ToolStripItem i in List) i.Owner = null; List.Clear(); owner.PerformLayout(); owner.Invalidate(); }
        public IEnumerator GetEnumerator() { return List.GetEnumerator(); }
    }

    public class ToolStrip : Control
    {
        internal ToolStripItem Hot, Down; readonly Overflow more; int shown;
        public ToolStrip() { Items = new ToolStripItemCollection(this); SetStyle(ControlStyles.Selectable, false); if (!(this is ToolStripDropDown)) { more = new Overflow(this) { Owner = this }; Dock = DockStyle.Top; } }
        public ToolStripItemCollection Items { get; private set; } public ToolStripGripStyle GripStyle { get; set; } public Size ImageScalingSize { get; set; }
        protected ToolStripRenderer Renderer { get { return ToolStripManager.Renderer; } }
        internal string HotTip { get { return Hot == null ? null : Hot.ToolTipText; } }

        /// <summary>The button at the end that lists what does not fit.</summary>
        sealed class Overflow : ToolStripDropDownItem
        {
            public Overflow(ToolStrip t) : base("")
            {
                ToolTipText = "More"; AutoSize = false;
                DropDownOpening += delegate
                {
                    DropDownItems.Clear();
                    foreach (ToolStripItem i in t.Items.List.Skip(t.shown))
                    {
                        ToolStripItem x = i; if (x is ToolStripSeparator) { if (DropDownItems.Count > 0) DropDownItems.Add(new ToolStripSeparator()); continue; }
                        ToolStripMenuItem m = new ToolStripMenuItem(x.Text) { Enabled = x.Enabled, Checked = x is ToolStripButton && ((ToolStripButton)x).Checked }; m.Click += delegate { x.RaiseClick(); };
                        ToolStripDropDownItem d = x as ToolStripDropDownItem;
                        if (d != null) { m.DropDownOpening += delegate { m.DropDownItems.Clear(); d.Fill(); foreach (ToolStripItem k in d.DropDownItems.List.ToArray()) { d.DropDownItems.Remove(k); m.DropDownItems.Add(k); } }; m.DropDownItems.Add(""); }
                        DropDownItems.Add(m);
                    }
                };
            }
        }

        protected virtual Size Measure(ToolStripItem i) { return i.AutoSize ? new Size(TextRenderer.MeasureText(i.Text, Font).Width + Theme.S(8), Math.Max(0, Height - Padding.Top - Padding.Bottom)) : i.Size; }
        protected override void OnLayout(LayoutEventArgs e)
        {
            if (Items == null) return;
            if (this is MenuStrip) Height = Font.Height + Theme.S(6) + Padding.Top + Padding.Bottom;
            int x = Padding.Left, room = Width; shown = Items.Count;
            for (int pass = 0; pass < 2; pass++)
            {
                x = Padding.Left; int n = 0;
                foreach (ToolStripItem i in Items) { Size s = Measure(i); x += i.Margin.Left; if (x + s.Width > room) break; i.Bounds = new Rectangle(x, Padding.Top + i.Margin.Top, s.Width, s.Height); x += s.Width + i.Margin.Right; n++; }
                shown = n; if (n == Items.Count || pass == 1) break;
                room = Width - Theme.S(18);
            }
            more.Bounds = shown < Items.Count ? new Rectangle(Width - Theme.S(17), Padding.Top, Theme.S(16), Height - Padding.Top - Padding.Bottom) : Rectangle.Empty; more.Size = more.Bounds.Size;
        }
        internal IEnumerable<ToolStripItem> OnShow { get { return more != null && !more.Bounds.IsEmpty ? Items.List.Take(shown).Concat(new[] { more }) : Items.List.Take(more == null ? Items.Count : shown); } }
        internal ToolStripItem At(Point p) { return OnShow.FirstOrDefault(i => i.Bounds.Contains(p)); }
        internal void SetHot(ToolStripItem i) { if (i is ToolStripSeparator) i = null; if (Hot == i) return; Hot = i; Invalidate(); Host.TipChanged(this); }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            ToolStripItem i = At(e.Location); if (this is ToolStripDropDown && i == null) return;
            SetHot(i); ToolStripDropDownItem d = i as ToolStripDropDownItem;
            // Once one menu of the bar is open, moving along the bar opens the others.
            if (this is MenuStrip && d != null && !d.IsOpen && OnShow.Any(x => x is ToolStripDropDownItem && ((ToolStripDropDownItem)x).IsOpen)) { FindForm().CloseMenus(); d.OpenDrop(false); }
        }
        protected override void OnMouseLeave(EventArgs e) { ToolStripDropDownItem d = Hot as ToolStripDropDownItem; if (d == null || !d.IsOpen) SetHot(null); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            Down = At(e.Location); ToolStripDropDownItem d = Down as ToolStripDropDownItem; Invalidate();
            if (d != null && d.Enabled && Host.JustClosed != d) d.OpenDrop(false);
        }
        protected override void OnMouseUp(MouseEventArgs e) { ToolStripItem i = At(e.Location); bool same = i != null && i == Down; Down = null; Invalidate(); if (same && e.Button == MouseButtons.Left) Chosen(i); }
        internal virtual void Chosen(ToolStripItem i) { if (!(i is ToolStripDropDownItem)) i.RaiseClick(); }

        protected override void OnPaintBackground(PaintEventArgs e) { Renderer.DoBackground(new ToolStripRenderEventArgs(e.Graphics, this, ClientRectangle)); }
        protected override void OnPaint(PaintEventArgs e)
        {
            foreach (ToolStripItem i in OnShow)
            {
                int n = e.Graphics.Canvas.Save(); e.Graphics.Canvas.Translate(i.Bounds.X, i.Bounds.Y);
                using (Graphics g = new Graphics(e.Graphics.Canvas)) PaintItem(g, i);
                e.Graphics.Canvas.RestoreToCount(n);
            }
            Renderer.DoBorder(new ToolStripRenderEventArgs(e.Graphics, this, ClientRectangle));
        }
        internal virtual void PaintItem(Graphics g, ToolStripItem i)
        {
            ToolStripItemRenderEventArgs a = new ToolStripItemRenderEventArgs(g, i); int w = i.Bounds.Width, h = i.Bounds.Height;
            if (i is ToolStripSeparator) { Renderer.DoSeparator(new ToolStripSeparatorRenderEventArgs(g, i, true)); return; }
            if (i == more) { Renderer.DoOverflowButton(a); return; }
            if (i is ToolStripButton) Renderer.DoButtonBack(a); else if (i is ToolStripDropDownButton) Renderer.DoDropButtonBack(a); else Renderer.DoMenuBack(a);
            int arrow = i is ToolStripDropDownButton ? Theme.S(12) : 0; Rectangle text = new Rectangle(0, 0, w - arrow, h);
            if (i.Image != null)
            {
                int s = i.Image.Height, y = Theme.S(4); Bitmap b = (Bitmap)i.Image;
                using (SkiaSharp.SKPaint p = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(255, 255, 255, i.Enabled ? (byte)255 : (byte)90) }) g.Canvas.DrawBitmap(b.Pixels, (w - arrow - i.Image.Width) / 2, y, p);
                text = new Rectangle(0, y + s, w - arrow, h - y - s);
            }
            Renderer.DoItemText(new ToolStripItemTextRenderEventArgs(g, i, i.Text, text, Font, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine));
            if (arrow > 0) Renderer.DoArrow(new ToolStripArrowRenderEventArgs(g, i, new Rectangle(w - arrow - Theme.S(1), 0, arrow, h), false));
        }
    }

    public class MenuStrip : ToolStrip
    {
        internal bool Mnemonic(char c)
        {
            ToolStripDropDownItem d = Items.List.OfType<ToolStripDropDownItem>().FirstOrDefault(i => { int at = i.Text.IndexOf('&'); return at >= 0 && at + 1 < i.Text.Length && char.ToUpperInvariant(i.Text[at + 1]) == char.ToUpperInvariant(c); });
            if (d == null) return false;
            FindForm().CloseMenus(); SetHot(d); d.OpenDrop(true); return true;
        }
        internal void OpenFirst() { ToolStripDropDownItem d = Items.List.OfType<ToolStripDropDownItem>().FirstOrDefault(); if (d != null) { SetHot(d); d.OpenDrop(true); } }
        internal void Beside(ToolStripDropDownItem from, int step)
        {
            List<ToolStripItem> all = Items.List; int at = all.IndexOf(from); ToolStripDropDownItem d = all[(at + step + all.Count) % all.Count] as ToolStripDropDownItem;
            FindForm().CloseMenus(); if (d != null) { SetHot(d); d.OpenDrop(true); }
        }
    }

    public class ToolStripDropDown : ToolStrip
    {
        internal ToolStripDropDownItem From; Form form; int scroll, tall;
        public event EventHandler Closed;
        internal bool IsOpen { get { return form != null; } }
        protected virtual bool Opening_() { return true; }

        internal void Open(Form f, Point p, int leftOf)
        {
            Close(); if (f == null || !Opening_() || Items.Count == 0) return;
            Hot = Down = null; scroll = 0; form = f; Font text = Font; int w = 0, h = Theme.S(2);
            foreach (ToolStripItem i in Items)
            {
                ToolStripMenuItem m = i as ToolStripMenuItem; if (i is ToolStripSeparator) { h += Theme.S(7); continue; }
                w = Math.Max(w, TextRenderer.MeasureText(i.Text, text).Width + (m != null && m.ShortcutKeyDisplayString != null ? TextRenderer.MeasureText(m.ShortcutKeyDisplayString, text).Width + Theme.S(16) : 0)); h += RowH;
            }
            w = Math.Min(w + Theme.S(28 + 22), f.Width); tall = h + Theme.S(2); h = Math.Min(tall, f.Height);
            int x = p.X + w > f.Width ? leftOf >= 0 ? leftOf - w + Theme.S(3) : f.Width - w : p.X; Rows(w);
            SetBounds(Math.Max(0, x), Math.Max(0, Math.Min(p.Y, f.Height - h)), w, h);
            f.AddOverlay(this);
        }
        int RowH { get { return Font.Height + Theme.S(6); } }
        void Rows(int w) { int y = Theme.S(2) - scroll; foreach (ToolStripItem i in Items) { int h = i is ToolStripSeparator ? Theme.S(7) : RowH; i.Bounds = new Rectangle(1, y, w - 2, h); y += h; } }
        protected override void OnLayout(LayoutEventArgs e) { if (Items != null && form != null) Rows(Width); }
        protected override void OnMouseWheel(MouseEventArgs e) { ((HandledMouseEventArgs)e).Handled = true; Scroll(scroll - e.Delta * RowH * 3 / 120); }
        void Scroll(int to) { scroll = Math.Max(0, Math.Min(to, tall - Height)); Rows(Width); Invalidate(); }

        public void Close()
        {
            if (form == null) return;
            Form f = form; CloseChild(); form = null; Hot = Down = null; Host.Closing(From); f.RemoveOverlay(this); if (From != null) From.Redraw();
            if (Closed != null) Closed(this, EventArgs.Empty);
        }
        void CloseChild() { foreach (ToolStripItem i in Items) { ToolStripDropDownItem d = i as ToolStripDropDownItem; if (d != null && d.IsOpen) d.DropDown.Close(); } }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            ToolStripItem was = Hot; base.OnMouseMove(e);
            if (Hot == was) return;
            CloseChild(); ToolStripDropDownItem d = Hot as ToolStripDropDownItem; if (d != null) d.OpenDrop(false);
        }
        protected override void OnMouseDown(MouseEventArgs e) { Down = At(e.Location); }
        // A menu opened by holding the button down can also be chosen from by letting go.
        protected override void OnMouseUp(MouseEventArgs e) { Down = null; ToolStripItem i = At(e.Location); if (i != null) Chosen(i); }
        internal override void Chosen(ToolStripItem i)
        {
            ToolStripDropDownItem d = i as ToolStripDropDownItem; if (i is ToolStripSeparator || !i.Enabled) return;
            if (d != null && d.HasDropDownItems) { if (!d.IsOpen) d.OpenDrop(true); return; }
            Form f = form; f.CloseMenus(); i.RaiseClick();
        }

        internal void Step(int by)
        {
            List<ToolStripItem> all = Items.List; int at = Hot == null ? by > 0 ? -1 : all.Count : all.IndexOf(Hot);
            for (int n = 0; n < all.Count; n++)
            {
                at = (at + by + all.Count) % all.Count; if (all[at] is ToolStripSeparator) continue;
                SetHot(all[at]); Rectangle r = all[at].Bounds; if (r.Y < 0) Scroll(scroll + r.Y); else if (r.Bottom > Height) Scroll(scroll + r.Bottom - Height + Theme.S(2)); return;
            }
        }
        internal bool Press(Keys k)
        {
            ToolStripDropDownItem hot = Hot as ToolStripDropDownItem;
            switch (k)
            {
                case Keys.Down: Step(1); return true; case Keys.Up: Step(-1); return true; case Keys.Escape: Close(); return true;
                case Keys.Enter: if (Hot != null) Chosen(Hot); return true;
                case Keys.Right: if (hot != null && hot.HasDropDownItems) hot.OpenDrop(true); else Along(1); return true;
                case Keys.Left: if (From != null && From.IsOnDropDown) Close(); else Along(-1); return true;
            }
            Keys c = k & Keys.KeyCode; if (c >= Keys.A && c <= Keys.Z && (k & Keys.Control) == 0) { ToolStripItem i = Items.List.FirstOrDefault(x => x.Enabled && x.Text.StartsWith(((char)c).ToString(), StringComparison.OrdinalIgnoreCase)); if (i != null) SetHot(i); }
            return c != Keys.ShiftKey && c != Keys.ControlKey && c != Keys.Menu;
        }
        void Along(int by) { ToolStripDropDownItem i = From; while (i != null && i.Owner is ToolStripDropDown) i = ((ToolStripDropDown)i.Owner).From; MenuStrip m = i == null ? null : i.Owner as MenuStrip; if (m != null) m.Beside(i, by); }

        internal override void PaintItem(Graphics g, ToolStripItem i)
        {
            int w = i.Bounds.Width, h = i.Bounds.Height; ToolStripMenuItem m = i as ToolStripMenuItem;
            if (m == null) { Renderer.DoSeparator(new ToolStripSeparatorRenderEventArgs(g, i, false)); return; }
            Renderer.DoMenuBack(new ToolStripItemRenderEventArgs(g, i));
            if (m.Checked) Renderer.DoCheck(new ToolStripItemImageRenderEventArgs(g, i, new Rectangle(Theme.S(5), 0, Theme.S(16), h)));
            Rectangle r = new Rectangle(Theme.S(28), 0, w - Theme.S(28 + 18), h); const TextFormatFlags f = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
            Renderer.DoItemText(new ToolStripItemTextRenderEventArgs(g, i, i.Text, r, Font, f | TextFormatFlags.EndEllipsis));
            if (m.ShortcutKeyDisplayString != null) Renderer.DoItemText(new ToolStripItemTextRenderEventArgs(g, i, m.ShortcutKeyDisplayString, r, Font, f | TextFormatFlags.Right | TextFormatFlags.NoPrefix));
            if (m.HasDropDownItems) Renderer.DoArrow(new ToolStripArrowRenderEventArgs(g, i, new Rectangle(w - Theme.S(17), 0, Theme.S(12), h), true));
        }
    }

    public class ContextMenuStrip : ToolStripDropDown
    {
        public event CancelEventHandler Opening; public bool ShowImageMargin { get; set; }
        protected override bool Opening_() { CancelEventArgs e = new CancelEventArgs(); if (Opening != null) Opening(this, e); return !e.Cancel; }
        internal Control Source;
        public void Show(Control c, int x, int y) { Source = c; Open(c.FindForm(), c.PointToScreen(new Point(x, y)), -1); }
        public void Show(Control c, Point p) { Show(c, p.X, p.Y); }
    }

    public static class ToolStripManager { public static ToolStripRenderer Renderer; }
    public class ToolStripRenderEventArgs : EventArgs { public readonly Graphics Graphics; public readonly ToolStrip ToolStrip; public readonly Rectangle AffectedBounds; public ToolStripRenderEventArgs(Graphics g, ToolStrip t, Rectangle r) { Graphics = g; ToolStrip = t; AffectedBounds = r; } }
    public class ToolStripItemRenderEventArgs : EventArgs { public readonly Graphics Graphics; public readonly ToolStripItem Item; public ToolStripItemRenderEventArgs(Graphics g, ToolStripItem i) { Graphics = g; Item = i; } }
    public class ToolStripSeparatorRenderEventArgs : ToolStripItemRenderEventArgs { public readonly bool Vertical; public ToolStripSeparatorRenderEventArgs(Graphics g, ToolStripItem i, bool v) : base(g, i) { Vertical = v; } }
    public class ToolStripItemImageRenderEventArgs : ToolStripItemRenderEventArgs { public readonly Rectangle ImageRectangle; public ToolStripItemImageRenderEventArgs(Graphics g, ToolStripItem i, Rectangle r) : base(g, i) { ImageRectangle = r; } }
    public class ToolStripArrowRenderEventArgs : ToolStripItemRenderEventArgs { public readonly Rectangle ArrowRectangle; public readonly bool Right; public Color ArrowColor; public ToolStripArrowRenderEventArgs(Graphics g, ToolStripItem i, Rectangle r, bool right) : base(g, i) { ArrowRectangle = r; Right = right; } }
    public class ToolStripItemTextRenderEventArgs : ToolStripItemRenderEventArgs
    {
        public readonly string Text; public readonly Rectangle TextRectangle; public readonly Font TextFont; public readonly TextFormatFlags TextFormat; public Color TextColor;
        public ToolStripItemTextRenderEventArgs(Graphics g, ToolStripItem i, string s, Rectangle r, Font f, TextFormatFlags t) : base(g, i) { Text = s; TextRectangle = r; TextFont = f; TextFormat = t; }
    }

    public abstract class ToolStripRenderer
    {
        internal void DoBackground(ToolStripRenderEventArgs e) { OnRenderToolStripBackground(e); } internal void DoBorder(ToolStripRenderEventArgs e) { OnRenderToolStripBorder(e); }
        internal void DoMenuBack(ToolStripItemRenderEventArgs e) { OnRenderMenuItemBackground(e); } internal void DoButtonBack(ToolStripItemRenderEventArgs e) { OnRenderButtonBackground(e); }
        internal void DoDropButtonBack(ToolStripItemRenderEventArgs e) { OnRenderDropDownButtonBackground(e); } internal void DoOverflowButton(ToolStripItemRenderEventArgs e) { OnRenderOverflowButtonBackground(e); }
        internal void DoSeparator(ToolStripSeparatorRenderEventArgs e) { OnRenderSeparator(e); } internal void DoArrow(ToolStripArrowRenderEventArgs e) { OnRenderArrow(e); }
        internal void DoItemText(ToolStripItemTextRenderEventArgs e) { OnRenderItemText(e); } internal void DoCheck(ToolStripItemImageRenderEventArgs e) { OnRenderItemCheck(e); }

        protected virtual void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { } protected virtual void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { } protected virtual void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
        protected virtual void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e) { } protected virtual void OnRenderButtonBackground(ToolStripItemRenderEventArgs e) { }
        protected virtual void OnRenderDropDownButtonBackground(ToolStripItemRenderEventArgs e) { } protected virtual void OnRenderOverflowButtonBackground(ToolStripItemRenderEventArgs e) { }
        protected virtual void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e) { } protected virtual void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) { }
        protected virtual void OnRenderItemText(ToolStripItemTextRenderEventArgs e) { TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, e.TextRectangle, e.TextColor, e.TextFormat); }
        protected virtual void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            Rectangle r = e.ArrowRectangle; float x = r.X + r.Width / 2f, y = r.Y + r.Height / 2f, s = 3 * Theme.Scale; e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (SolidBrush b = new SolidBrush(e.ArrowColor)) e.Graphics.FillPolygon(b, e.Right ? new[] { new PointF(x - s / 2, y - s), new PointF(x + s / 2, y), new PointF(x - s / 2, y + s) } : new[] { new PointF(x - s, y - s / 2), new PointF(x + s, y - s / 2), new PointF(x, y + s / 2) });
        }
    }
    public class ToolStripProfessionalRenderer : ToolStripRenderer { public bool RoundedEdges { get; set; } }
}
