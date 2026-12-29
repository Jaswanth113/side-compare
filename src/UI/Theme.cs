using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SideCompare
{
    public static class Theme
    {
        public static Color Window, Panel, Side, Menu, Gutter, Editor, Input, Text, Dim, Border, Accent, Hover, Pressed, Select, SelectDim,
            DiffBack, DiffMark, DiffText, Tab, MinorBack, MinorMark, MinorText, OrphanText, GapBack, GapLine, Arrow, Ok, Warn, Added,
            SynKeyword, SynString, SynComment, SynNumber, Link;
        public static readonly float Scale = GetScale();
        public static readonly Font Ui = new Font("Segoe UI", 9f), UiBold = new Font("Segoe UI Semibold", 9f), UiLarge = new Font("Segoe UI", 11f), UiTitle = new Font("Segoe UI Semibold", 14f);

        static float GetScale() { using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96f; }
        public static int S(int px) { return (int)Math.Round(px * Scale); }

        static Color C(int rgb) { return Color.FromArgb(255, Color.FromArgb(rgb)); }

        public static void Load(bool dark)
        {
            if (dark)
            {
                // GitHub dark pages. A difference is red on both sides, and a minor one is blue.
                Window = C(0x0D1117); Panel = C(0x161B22); Side = C(0x010409); Menu = C(0x010409); Gutter = C(0x0D1117); Editor = C(0x0D1117);
                Input = C(0x0D1117); Text = C(0xE6EDF3); Dim = C(0x8B949E); Border = C(0x30363D); Accent = C(0x388BFD); Hover = C(0x30363D); Pressed = C(0x21262D); Tab = C(0xF78166);
                Select = C(0x164081); SelectDim = C(0x2D333B); GapBack = C(0x161B22); GapLine = C(0x3D444D);
                DiffBack = C(0x410000); DiffMark = C(0x640C0C); DiffText = C(0xFF5555);
                MinorBack = C(0x181A53); MinorMark = C(0x2B2F86); MinorText = C(0x9AA5FF);
                Arrow = C(0xF7D36A); Ok = C(0x3FB950); Warn = C(0xD29922); Added = C(0x58A6FF); OrphanText = C(0xA9A2FF);
                SynKeyword = C(0x7FB6E6); SynString = C(0xD9A47E); SynComment = C(0x86B57A); SynNumber = C(0xBCD6A8); Link = C(0x58A6FF);
            }
            else
            {
                Window = C(0xFFFFFF); Panel = C(0xF6F8FA); Side = C(0xF6F8FA); Menu = C(0xF6F8FA); Gutter = C(0xFFFFFF); Editor = C(0xFFFFFF);
                Input = C(0xFFFFFF); Text = C(0x1F2328); Dim = C(0x59636E); Border = C(0xD1D9E0); Accent = C(0x0969DA); Hover = C(0xE6EAEF); Pressed = C(0xDDE3E9); Tab = C(0xFD8C73);
                Select = C(0xB6DBFF); SelectDim = C(0xDFE4EA); GapBack = C(0xF6F8FA); GapLine = C(0xE4E8EC);
                DiffBack = C(0xFFECEC); DiffMark = C(0xFFC4C4); DiffText = C(0xB3121D);
                MinorBack = C(0xE8F0FC); MinorMark = C(0xBCD3F7); MinorText = C(0x1B55B0);
                Arrow = C(0xB97700); Ok = C(0x1A7F37); Warn = C(0x9A6700); Added = C(0x0969DA); OrphanText = C(0x5747C7);
                SynKeyword = C(0x0B4FA8); SynString = C(0x9A4A12); SynComment = C(0x3C7A34); SynNumber = C(0x2B6B62); Link = C(0x0969DA);
            }
            ToolStripManager.Renderer = new Renderer();
        }

        /// <summary>Shows grey hint text while the box is empty.</summary>
        public static void Cue(TextBox t, string hint) { Os.Cue(t, hint); }
        public static void Fill(Graphics g, Color c, Rectangle r) { using (SolidBrush b = new SolidBrush(c)) g.FillRectangle(b, r); }
        public static void Box(Graphics g, Color c, Rectangle r) { using (Pen p = new Pen(c)) g.DrawRectangle(p, r.X, r.Y, r.Width - 1, r.Height - 1); }
        /// <summary>The solid arrow that shows which way a change goes.</summary>
        public static void DrawArrow(Graphics g, int x, int y, int s, bool right, Color c)
        {
            int d = right ? 1 : -1;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (SolidBrush b = new SolidBrush(c)) g.FillPolygon(b, new Point[] { new Point(x + d * s, y), new Point(x, y - s), new Point(x, y - s / 2), new Point(x - d * s, y - s / 2), new Point(x - d * s, y + s / 2), new Point(x, y + s / 2), new Point(x, y + s) });
            g.SmoothingMode = SmoothingMode.Default;
        }
        public static void FillGap(Graphics g, Rectangle r) { using (HatchBrush b = new HatchBrush(HatchStyle.BackwardDiagonal, GapLine, GapBack)) g.FillRectangle(b, r); }
        public static void Write(Graphics g, string s, Font f, Color c, Rectangle r, TextFormatFlags flags = TextFormatFlags.Left)
        {
            TextRenderer.DrawText(g, s, f, r, c, flags | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform);
        }
        public static Color Mix(Color a, Color b, float t) { return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }

        /// <summary>Colours standard controls. Custom controls read the theme when they paint.</summary>
        public static void Apply(Control c)
        {
            Form form = c as Form;
            if (form != null)
            {
                form.BackColor = Window; form.ForeColor = Text;
                if (form.IsHandleCreated) Os.TitleBar(form);
            }
            else if (c is TextBoxBase) { c.BackColor = Input; c.ForeColor = Text; }
            else if (c is Button)
            {
                Button b = (Button)c;
                b.FlatStyle = FlatStyle.Flat; b.BackColor = Pressed; b.ForeColor = Text; b.UseVisualStyleBackColor = false;
                if (!Settings.Dark) b.BackColor = Input;
                b.FlatAppearance.BorderColor = Border; b.FlatAppearance.MouseOverBackColor = Hover; b.FlatAppearance.MouseDownBackColor = Pressed;
            }
            else if (c is ToolStrip) { c.BackColor = c is MenuStrip ? Menu : Panel; c.ForeColor = Text; }
            else if (c is Label || c is CheckBox || c is RadioButton) { c.ForeColor = c.Tag as string == "dim" ? Dim : Text; c.BackColor = Color.Transparent; }
            else { c.BackColor = Window; c.ForeColor = Text; }
            if (c.IsHandleCreated) Os.ThemeScrollbars(c); else c.HandleCreated += delegate { Os.ThemeScrollbars(c); };
            IThemed t = c as IThemed;
            if (t != null) t.ThemeChanged();
            foreach (Control k in c.Controls) Apply(k);
            c.Invalidate();
        }

        sealed class Renderer : ToolStripProfessionalRenderer
        {
            public Renderer() { RoundedEdges = false; }
            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
            {
                Fill(e.Graphics, e.ToolStrip is MenuStrip || e.ToolStrip is ToolStripDropDown ? Menu : Panel, e.AffectedBounds);
            }
            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
            {
                if (e.ToolStrip is ToolStripDropDown) Box(e.Graphics, Border, new Rectangle(Point.Empty, e.ToolStrip.Size));
            }
            protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                Rectangle r = new Rectangle(Point.Empty, e.Item.Size);
                if (e.Item.IsOnDropDown) r = new Rectangle(2, 0, e.Item.Width - 3, e.Item.Height);
                if (e.Item.Pressed && !e.Item.IsOnDropDown || e.Item.Selected && e.Item.Enabled) Fill(e.Graphics, Select, r);
            }
            protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e) { ButtonBack(e.Graphics, e.Item, ((ToolStripButton)e.Item).Checked); }
            protected override void OnRenderDropDownButtonBackground(ToolStripItemRenderEventArgs e) { ButtonBack(e.Graphics, e.Item, false); }
            protected override void OnRenderOverflowButtonBackground(ToolStripItemRenderEventArgs e)
            {
                ButtonBack(e.Graphics, e.Item, false);
                Write(e.Graphics, "\u00BB", UiLarge, Theme.Text, new Rectangle(Point.Empty, e.Item.Size), TextFormatFlags.HorizontalCenter);
            }
            static void ButtonBack(Graphics g, ToolStripItem i, bool on)
            {
                Rectangle r = new Rectangle(Point.Empty, i.Size);
                if (i.Pressed || on) Fill(g, Theme.Pressed, r);
                if (on) Fill(g, Accent, new Rectangle(0, r.Height - S(2), r.Width, S(2)));
                if (!i.Pressed && !on && i.Selected && i.Enabled) Fill(g, Hover, r);
            }
            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
            {
                using (Pen p = new Pen(Border))
                {
                    if (e.Vertical) e.Graphics.DrawLine(p, e.Item.Width / 2, S(6), e.Item.Width / 2, e.Item.Height - S(6));
                    else e.Graphics.DrawLine(p, S(28), e.Item.Height / 2, e.Item.Width - S(6), e.Item.Height / 2);
                }
            }
            protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) { e.ArrowColor = e.Item != null && e.Item.Enabled ? Theme.Text : Dim; base.OnRenderArrow(e); }
            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) { e.TextColor = e.Item.Enabled ? Theme.Text : Mix(Dim, Menu, .35f); base.OnRenderItemText(e); }
            protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
            {
                Write(e.Graphics, "\u2713", UiBold, Theme.Text, new Rectangle(e.ImageRectangle.X - 2, 0, S(22), e.Item.Height), TextFormatFlags.HorizontalCenter);
            }
        }
    }

    public interface IThemed { void ThemeChanged(); }
}
