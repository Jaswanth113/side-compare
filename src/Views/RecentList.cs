using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace SideCompare
{
    /// <summary>Saved and recent comparisons under date headings. Each entry has a button that removes it.</summary>
    public sealed class RecentList : ListBox, IThemed
    {
        /// <summary>Raised by a double-click or Enter.</summary>
        public event Action<SessionInfo> Opened;
        /// <summary>Raised by the button on an entry or the Delete key.</summary>
        public event Action<SessionInfo> Removed;
        readonly ToolTip tip = new ToolTip { InitialDelay = 600 };
        int hot = -1, last = -1;
        bool hotClose;

        public RecentList()
        {
            BorderStyle = BorderStyle.None; DrawMode = DrawMode.OwnerDrawVariable; IntegralHeight = false; Font = Theme.Ui; AccessibleName = "Saved and recent comparisons";
        }

        public SessionInfo Selected { get { return SelectedItem as SessionInfo; } }
        public void ThemeChanged() { BackColor = Theme.Side; ForeColor = Theme.Text; }

        /// <summary>Shows entries that contain the search text, keeping the selection when it is still there.</summary>
        public void Fill(string search)
        {
            SessionInfo keep = Selected;
            Func<SessionInfo, bool> match = s => search.Length == 0 || s.Title.IndexOf(search, StringComparison.CurrentCultureIgnoreCase) >= 0 || s.Paths.Any(p => p.IndexOf(search, StringComparison.CurrentCultureIgnoreCase) >= 0);
            List<object> rows = new List<object>();
            List<SessionInfo> saved = Settings.Saved.Where(match).OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            if (saved.Count > 0) { rows.Add("Saved"); rows.AddRange(saved); }
            foreach (IGrouping<string, SessionInfo> g in Settings.Auto.Where(match).OrderByDescending(s => s.Used).GroupBy(s => Age(s.Used))) { rows.Add(g.Key); rows.AddRange(g); }
            hot = last = -1;
            BeginUpdate(); Items.Clear(); Items.AddRange(rows.ToArray()); EndUpdate();
            SelectedIndex = keep == null ? -1 : rows.IndexOf(keep);
        }

        static string Age(DateTime d)
        {
            int days = (DateTime.Today - d.Date).Days;
            return days <= 0 ? "Today" : days == 1 ? "Yesterday" : days < 7 ? "This week" : days < 31 ? "This month" : "Older";
        }

        SessionInfo At(int i) { return i >= 0 && i < Items.Count ? Items[i] as SessionInfo : null; }
        int IndexAt(Point p) { int i = IndexFromPoint(p); return i >= 0 && i < Items.Count && GetItemRectangle(i).Contains(p) ? i : -1; }
        static Rectangle CloseBox(Rectangle r) { return new Rectangle(r.Right - Theme.S(28), r.Y + (r.Height - Theme.S(20)) / 2, Theme.S(20), Theme.S(20)); }

        protected override void OnSelectedIndexChanged(EventArgs e)
        {
            int i = SelectedIndex;
            if (i >= 0 && At(i) == null)
            {
                // The arrow keys step over headings.
                int next = i >= last ? i + 1 : i > 0 ? i - 1 : last;
                SelectedIndex = next < Items.Count ? next : last;
                return;
            }
            last = i;
            base.OnSelectedIndexChanged(e);
        }

        protected override void WndProc(ref Message m)
        {
            // A click on a heading leaves the selection alone. 0x201 and 0x203 are a left button press and double-click.
            if (m.Msg == 0x201 || m.Msg == 0x203)
            {
                int i = IndexAt(new Point((short)(m.LParam.ToInt64() & 0xFFFF), (short)(m.LParam.ToInt64() >> 16 & 0xFFFF)));
                if (i >= 0 && At(i) == null) { Focus(); return; }
            }
            base.WndProc(ref m);
        }

        protected override void OnMeasureItem(MeasureItemEventArgs e) { e.ItemHeight = Theme.S(e.Index >= 0 && At(e.Index) == null ? 28 : 44); }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count || e.Bounds.Width <= 0 || e.Bounds.Height <= 0) return;
            // Drawn off screen first, so that hovering does not flicker.
            using (BufferedGraphics b = BufferedGraphicsManager.Current.Allocate(e.Graphics, e.Bounds)) { Draw(b.Graphics, e.Bounds, e.Index, (e.State & DrawItemState.Selected) != 0); b.Render(); }
        }

        void Draw(Graphics g, Rectangle r, int index, bool selected)
        {
            Theme.Fill(g, Theme.Side, r);
            SessionInfo s = At(index);
            if (s == null) { Theme.Write(g, (string)Items[index], Theme.UiBold, Theme.Dim, new Rectangle(r.X + Theme.S(12), r.Y + Theme.S(4), r.Width - Theme.S(16), r.Height - Theme.S(4))); return; }
            if (selected || index == hot) Theme.Fill(g, !selected ? Theme.Hover : Focused ? Theme.Select : Theme.SelectDim, new Rectangle(r.X + Theme.S(4), r.Y + 1, r.Width - Theme.S(8), r.Height - 2));
            int icon = Theme.S(18), x = r.X + Theme.S(14); g.DrawImageUnscaled(Icons.Session(s.Type, icon), x, r.Y + (r.Height - icon) / 2);
            Rectangle c = CloseBox(r); int left = x + icon + Theme.S(10), width = (index == hot ? c.X : r.Right - Theme.S(10)) - left;
            Theme.Write(g, s.Title, Theme.Ui, Theme.Text, new Rectangle(left, r.Y + Theme.S(4), width, Theme.S(18)));
            Theme.Write(g, SessionInfo.TypeName(s.Type) + "  \u00B7  " + Where(s), Theme.Ui, Theme.Dim, new Rectangle(left, r.Y + Theme.S(22), width, Theme.S(18)));
            if (index != hot) return;
            if (hotClose) Theme.Fill(g, Theme.Pressed, c);
            Theme.Write(g, "\u00D7", Theme.UiLarge, Theme.Text, c, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
        }

        static string Where(SessionInfo s) { string p = s.Paths.FirstOrDefault(x => x.Length > 0) ?? "", leaf = SessionInfo.Leaf(p); return p.Length > leaf.Length ? p.Substring(0, p.TrimEnd('\\', '/').Length - leaf.Length).TrimEnd('\\', '/') : p; }

        void SetHot(int i, bool close)
        {
            if (i == hot && close == hotClose) return;
            int old = hot; hot = i; hotClose = close;
            if (old >= 0 && old < Items.Count) Invalidate(GetItemRectangle(old));
            if (hot >= 0) Invalidate(GetItemRectangle(hot));
            if (old != hot || close) tip.SetToolTip(this, close ? "Remove from this list" : hot < 0 ? "" : string.Join("\n", At(hot).Paths.Where(p => p.Length > 0)));
        }

        bool OnClose(Point p, out SessionInfo s) { int i = IndexAt(p); s = At(i); return s != null && CloseBox(GetItemRectangle(i)).Contains(p); }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int i = IndexAt(e.Location); SessionInfo s; bool close = OnClose(e.Location, out s); SetHot(s == null ? -1 : i, close); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); SetHot(-1, false); }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e); SessionInfo s;
            if (e.Button == MouseButtons.Left && OnClose(e.Location, out s)) { if (Removed != null) Removed(s); }
            else if (e.Button == MouseButtons.Right && At(IndexAt(e.Location)) != null) SelectedIndex = IndexAt(e.Location);
        }
        protected override void OnMouseDoubleClick(MouseEventArgs e) { base.OnMouseDoubleClick(e); SessionInfo s; if (e.Button == MouseButtons.Left && !OnClose(e.Location, out s) && s != null && Opened != null) Opened(s); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (Selected != null && e.KeyCode == Keys.Enter && Opened != null) { e.SuppressKeyPress = true; Opened(Selected); }
            else if (Selected != null && e.KeyCode == Keys.Delete && Removed != null) { e.SuppressKeyPress = true; Removed(Selected); }
            base.OnKeyDown(e);
        }
        protected override bool IsInputKey(Keys k) { return k == Keys.Enter || base.IsInputKey(k); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Invalidate(); }
        protected override void Dispose(bool disposing) { if (disposing) tip.Dispose(); base.Dispose(disposing); }
    }
}
