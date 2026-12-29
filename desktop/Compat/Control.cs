// The parts of System.Windows.Forms that Side-Compare uses. A form draws all its controls into one picture.
using System.Collections;
using System.ComponentModel;
using System.Drawing;

namespace System.Windows.Forms
{
    [Flags]
    public enum Keys
    {
        None = 0, Back = 8, Tab = 9, Enter = 13, ShiftKey = 16, ControlKey = 17, Menu = 18, Escape = 27, Space = 32, PageUp = 33, PageDown = 34, End = 35, Home = 36, Left = 37, Up = 38, Right = 39, Down = 40, Insert = 45, Delete = 46,
        D0 = 48, D1, D2, D3, D4, D5, D6, D7, D8, D9, A = 65, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P, Q, R, S, T, U, V, W, X, Y, Z, Apps = 93,
        F1 = 112, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12, Oemplus = 187, OemMinus = 189, KeyCode = 0xFFFF, Shift = 0x10000, Control = 0x20000, Alt = 0x40000
    }
    [Flags] public enum MouseButtons { None = 0, Left = 0x100000, Right = 0x200000, Middle = 0x400000 }
    [Flags] public enum ControlStyles { UserPaint = 2, Opaque = 4, ResizeRedraw = 16, Selectable = 512, AllPaintingInWmPaint = 8192, OptimizedDoubleBuffer = 131072 }
    public enum DockStyle { None, Top, Bottom, Left, Right, Fill }
    public enum BorderStyle { None, FixedSingle }
    public enum AutoScaleMode { None }
    public enum AccessibleRole { Default, PushButton, Text, Table, List, Grip, PageTabList }
    public enum AccessibleEvents { NameChange }
    [Flags] public enum DragDropEffects { None = 0, Copy = 1 }

    public struct Message { public IntPtr HWnd, WParam, LParam, Result; public int Msg; }
    public interface IWin32Window { IntPtr Handle { get; } }
    public struct Padding { public int Left, Top, Right, Bottom; public Padding(int l, int t, int r, int b) { Left = l; Top = t; Right = r; Bottom = b; } }

    public class PaintEventArgs : EventArgs { public readonly Graphics Graphics; public readonly Rectangle ClipRectangle; public PaintEventArgs(Graphics g, Rectangle r) { Graphics = g; ClipRectangle = r; } }
    public class LayoutEventArgs : EventArgs { }
    public class MouseEventArgs : EventArgs
    {
        public readonly MouseButtons Button; public readonly int Clicks, X, Y, Delta; public Point Location { get { return new Point(X, Y); } }
        public MouseEventArgs(MouseButtons b, int clicks, int x, int y, int delta) { Button = b; Clicks = clicks; X = x; Y = y; Delta = delta; }
    }
    public class HandledMouseEventArgs : MouseEventArgs { public bool Handled; public HandledMouseEventArgs(MouseButtons b, int clicks, int x, int y, int delta) : base(b, clicks, x, y, delta) { } }
    public class KeyEventArgs : EventArgs
    {
        public readonly Keys KeyData; bool suppress; public bool Handled;
        public KeyEventArgs(Keys k) { KeyData = k; }
        public Keys KeyCode { get { return KeyData & Keys.KeyCode; } }
        public bool Shift { get { return (KeyData & Keys.Shift) != 0; } } public bool Control { get { return (KeyData & Keys.Control) != 0; } } public bool Alt { get { return (KeyData & Keys.Alt) != 0; } }
        public bool SuppressKeyPress { get { return suppress; } set { suppress = Handled = value; } }
    }
    public class KeyPressEventArgs : EventArgs { public char KeyChar; public bool Handled; public KeyPressEventArgs(char c) { KeyChar = c; } }
    public delegate void KeyEventHandler(object sender, KeyEventArgs e);
    public delegate void MouseEventHandler(object sender, MouseEventArgs e);
    public delegate void LayoutEventHandler(object sender, LayoutEventArgs e);
    public delegate void DragEventHandler(object sender, DragEventArgs e);

    public static class DataFormats { public const string FileDrop = "FileDrop"; }
    public interface IDataObject { bool GetDataPresent(string format); object GetData(string format); }
    sealed class FileDrop : IDataObject { readonly string[] files; public FileDrop(string[] f) { files = f; } public bool GetDataPresent(string f) { return f == DataFormats.FileDrop && files.Length > 0; } public object GetData(string f) { return GetDataPresent(f) ? files : null; } }
    public class DragEventArgs : EventArgs { public readonly IDataObject Data; public readonly int X, Y; public DragDropEffects Effect; public DragEventArgs(IDataObject d, int x, int y) { Data = d; X = x; Y = y; } }

    public sealed class Cursor { internal readonly Avalonia.Input.StandardCursorType Type; internal Cursor(Avalonia.Input.StandardCursorType t) { Type = t; } }
    public static class Cursors
    {
        public static readonly Cursor Default = new Cursor(Avalonia.Input.StandardCursorType.Arrow), IBeam = new Cursor(Avalonia.Input.StandardCursorType.Ibeam), Hand = new Cursor(Avalonia.Input.StandardCursorType.Hand),
            WaitCursor = new Cursor(Avalonia.Input.StandardCursorType.Wait), VSplit = new Cursor(Avalonia.Input.StandardCursorType.SizeWestEast), HSplit = new Cursor(Avalonia.Input.StandardCursorType.SizeNorthSouth), SizeAll = new Cursor(Avalonia.Input.StandardCursorType.SizeAll);
    }

    public class Control : IWin32Window, IDisposable
    {
        static readonly Dictionary<IntPtr, Control> handles = new Dictionary<IntPtr, Control>(); static long nextHandle = 1;

        Control parent; Form overlayOn; Rectangle bounds; bool visible = true, enabled = true; string text = ""; Font font; Color back, fore; Cursor cursor; DockStyle dock; Size min, max; Padding padding;
        ControlStyles styles = ControlStyles.Selectable; int suspended, nextTab; bool pending, autoSize; IntPtr handle;
        internal bool Created_, Pressed_; int pressClicks;

        public Control() { Controls = new ControlCollection(this); TabStop = true; Margin = new Padding(3, 3, 3, 3); }

        public ControlCollection Controls { get; private set; }
        public object Tag { get; set; } public bool TabStop { get; set; } public int TabIndex { get; set; } public string Name { get; set; }
        public bool AllowDrop { get; set; } public Padding Margin { get; set; } public ContextMenuStrip ContextMenuStrip { get; set; }
        public string AccessibleName { get; set; } public AccessibleRole AccessibleRole { get; set; }
        public bool IsDisposed { get; private set; }

        public event EventHandler Click, DoubleClick, TextChanged, GotFocus, LostFocus, HandleCreated, Disposed, SizeChanged, VisibleChanged;
        public event LayoutEventHandler Layout; public event KeyEventHandler KeyDown; public event MouseEventHandler MouseDown, MouseUp, MouseMove;
        public event DragEventHandler DragEnter, DragDrop;

        // ---- tree ----

        public Control Parent { get { return parent; } }
        public Form FindForm() { Control c = this; while (c.parent != null) c = c.parent; return c as Form ?? c.overlayOn; }
        internal void SetForm(Form f) { overlayOn = f; Create(); }
        public bool Contains(Control c) { for (; c != null; c = c.parent) if (c.parent == this) return true; return false; }
        public bool IsHandleCreated { get { return Created_; } }
        public IntPtr Handle { get { if (handle == IntPtr.Zero) { handle = new IntPtr(nextHandle++); handles[handle] = this; } return handle; } }
        public static Control FromHandle(IntPtr h) { Control c; return handles.TryGetValue(h, out c) ? c : null; }
        public void BringToFront() { if (parent == null || parent.Controls.Items[0] == this) return; parent.Controls.Items.Remove(this); parent.Controls.Items.Insert(0, this); parent.PerformLayout(); Invalidate(); }

        internal void Create()
        {
            if (Created_) return;
            Created_ = true; OnHandleCreated(EventArgs.Empty);
            foreach (Control c in Controls.Items.ToArray()) c.Create();
        }
        protected virtual void OnHandleCreated(EventArgs e) { if (HandleCreated != null) HandleCreated(this, e); }

        public void Dispose() { if (!IsDisposed) Dispose(true); }
        protected virtual void Dispose(bool disposing)
        {
            if (IsDisposed) return;
            foreach (Control c in Controls.Items.ToArray()) c.Dispose();
            if (parent != null) parent.Controls.Remove(this);
            IsDisposed = true; Created_ = false; handles.Remove(handle);
            if (Disposed != null) Disposed(this, EventArgs.Empty);
        }

        internal bool OwnVisible { get { return visible; } }
        public virtual bool Visible
        {
            get { return visible && (parent == null || parent.Visible); }
            set
            {
                if (visible == value) return;
                if (!value) { Invalidate(); LeaveFocus(); }
                visible = value; OnVisibleChanged(EventArgs.Empty);
                if (parent != null) parent.PerformLayout();
                if (value) { PerformLayout(); Invalidate(); }
            }
        }
        protected virtual void OnVisibleChanged(EventArgs e) { if (VisibleChanged != null) VisibleChanged(this, e); }
        public bool Enabled
        {
            get { return enabled && (parent == null || parent.Enabled); }
            set { if (enabled == value) return; if (!value) LeaveFocus(); enabled = value; OnEnabledChanged(EventArgs.Empty); Invalidate(); }
        }
        protected virtual void OnEnabledChanged(EventArgs e) { }

        // ---- look ----

        public virtual string Text { get { return text; } set { value = value ?? ""; if (text == value) return; text = value; Fit(); OnTextChanged(EventArgs.Empty); Invalidate(); } }
        protected virtual void OnTextChanged(EventArgs e) { if (TextChanged != null) TextChanged(this, e); }
        public Font Font { get { return font ?? (parent != null ? parent.Font : SideCompare.Theme.Ui); } set { font = value; Fit(); Invalidate(); } }
        public Color BackColor { get { return !back.IsEmpty ? back : parent != null ? parent.BackColor : SideCompare.Theme.Window; } set { back = value; Invalidate(); } }
        public Color ForeColor { get { return !fore.IsEmpty ? fore : parent != null ? parent.ForeColor : SideCompare.Theme.Text; } set { fore = value; Invalidate(); } }
        public Cursor Cursor { get { return cursor ?? (parent != null ? parent.Cursor : Cursors.Default); } set { if (cursor == value) return; cursor = value; SideCompare.Host.CursorChanged(FindForm()); } }

        protected void SetStyle(ControlStyles s, bool on) { styles = on ? styles | s : styles & ~s; }
        protected bool GetStyle(ControlStyles s) { return (styles & s) != 0; }
        protected bool DoubleBuffered { get; set; }

        // ---- place ----

        public Rectangle Bounds { get { return bounds; } set { SetBounds(value.X, value.Y, value.Width, value.Height); } }
        public Size Size { get { return bounds.Size; } set { SetBounds(bounds.X, bounds.Y, value.Width, value.Height); } }
        public Point Location { get { return bounds.Location; } set { SetBounds(value.X, value.Y, bounds.Width, bounds.Height); } }
        public int Left { get { return bounds.X; } set { SetBounds(value, bounds.Y, bounds.Width, bounds.Height); } }
        public int Top { get { return bounds.Y; } set { SetBounds(bounds.X, value, bounds.Width, bounds.Height); } }
        public int Width { get { return bounds.Width; } set { SetBounds(bounds.X, bounds.Y, value, bounds.Height); } }
        public int Height { get { return bounds.Height; } set { SetBounds(bounds.X, bounds.Y, bounds.Width, value); } }
        public int Right { get { return bounds.Right; } } public int Bottom { get { return bounds.Bottom; } }
        public Rectangle ClientRectangle { get { return new Rectangle(Point.Empty, bounds.Size); } }
        public virtual Size ClientSize { get { return Size; } set { Size = value; } }
        public Size MinimumSize { get { return min; } set { min = value; Fit(); } }
        public Size MaximumSize { get { return max; } set { max = value; Fit(); } }
        public Padding Padding { get { return padding; } set { padding = value; PerformLayout(); } }
        public DockStyle Dock { get { return dock; } set { if (dock == value) return; dock = value; if (parent != null) parent.PerformLayout(); } }
        public virtual bool AutoSize { get { return autoSize; } set { autoSize = value; Fit(); } }
        void Fit() { if (autoSize) Size = PreferredSize; }
        public Size PreferredSize { get { return GetPreferredSize(Size.Empty); } }
        public virtual Size GetPreferredSize(Size room) { return Size; }

        public void SetBounds(int x, int y, int w, int h)
        {
            w = Math.Max(0, Math.Max(w, min.Width)); h = Math.Max(0, Math.Max(h, min.Height));
            Rectangle old = bounds, now = new Rectangle(x, y, w, h);
            if (old == now) return;
            Invalidate(); bounds = now; Invalidate();
            if (old.Size != now.Size) { PerformLayout(); OnResize(EventArgs.Empty); }
            if (parent != null) parent.PerformLayout();
        }
        protected virtual void OnResize(EventArgs e) { OnSizeChanged(e); }
        protected virtual void OnSizeChanged(EventArgs e) { if (SizeChanged != null) SizeChanged(this, e); }

        public void SuspendLayout() { suspended++; }
        public void ResumeLayout() { if (suspended > 0 && --suspended == 0 && pending) PerformLayout(); }
        public void ResumeLayout(bool now) { ResumeLayout(); }
        public void PerformLayout()
        {
            if (suspended > 0) { pending = true; return; }
            suspended = 1; pending = false;
            try { OnLayout(new LayoutEventArgs()); } finally { suspended = 0; }
        }

        /// <summary>Places docked controls, the last one first.</summary>
        protected virtual void OnLayout(LayoutEventArgs e)
        {
            if (Controls == null) return;
            if (Layout != null) Layout(this, e);
            Rectangle r = new Rectangle(padding.Left, padding.Top, bounds.Width - padding.Left - padding.Right, bounds.Height - padding.Top - padding.Bottom);
            for (int i = Controls.Items.Count - 1; i >= 0; i--)
            {
                Control c = Controls.Items[i];
                if (!c.visible || c.dock == DockStyle.None) continue;
                switch (c.dock)
                {
                    case DockStyle.Top: c.SetBounds(r.X, r.Y, r.Width, c.Height); r.Y += c.Height; r.Height -= c.Height; break;
                    case DockStyle.Bottom: c.SetBounds(r.X, r.Bottom - c.Height, r.Width, c.Height); r.Height -= c.Height; break;
                    case DockStyle.Left: c.SetBounds(r.X, r.Y, c.Width, r.Height); r.X += c.Width; r.Width -= c.Width; break;
                    case DockStyle.Right: c.SetBounds(r.Right - c.Width, r.Y, c.Width, r.Height); r.Width -= c.Width; break;
                    default: c.SetBounds(r.X, r.Y, r.Width, r.Height); break;
                }
            }
        }

        internal Point Origin { get { int x = 0, y = 0; for (Control c = this; c != null && !(c is Form); c = c.parent) { x += c.bounds.X; y += c.bounds.Y; } return new Point(x, y); } }
        public Point PointToClient(Point p) { Point o = Origin; return new Point(p.X - o.X, p.Y - o.Y); }
        public Point PointToScreen(Point p) { Point o = Origin; return new Point(p.X + o.X, p.Y + o.Y); }

        // ---- drawing ----

        public void Invalidate() { Invalidate(ClientRectangle); }
        public void Invalidate(Rectangle r)
        {
            for (Control c = this; c != null; c = c.parent)
            {
                r.Intersect(c.ClientRectangle);
                if (!c.visible || r.IsEmpty) return;
                Form f = c as Form; if (f != null) { f.Damage(r); return; }
                r.Offset(c.bounds.Location);
                if (c.parent == null && c.overlayOn != null && c.overlayOn.Overlays.Contains(c)) { c.overlayOn.Damage(r); return; }
            }
        }
        public void Update() { }
        public void Refresh() { Invalidate(); }
        public Graphics CreateGraphics() { return Graphics.FromHwnd(IntPtr.Zero); }
        public void DrawToBitmap(Bitmap b, Rectangle r) { using (Graphics g = Graphics.FromImage(b)) { g.TranslateTransform(r.X, r.Y); PaintTree(g.Canvas, new Rectangle(Point.Empty, Size)); } }

        internal virtual void PaintTree(SkiaSharp.SKCanvas canvas, Rectangle clip)
        {
            clip.Intersect(ClientRectangle);
            if (clip.IsEmpty) return;
            int n = canvas.Save(); canvas.ClipRect(Sk.Of(clip));
            if (!GetStyle(ControlStyles.Opaque)) using (Graphics g = new Graphics(canvas)) OnPaintBackground(new PaintEventArgs(g, clip));
            using (Graphics g = new Graphics(canvas)) OnPaint(new PaintEventArgs(g, clip));
            for (int i = Controls.Items.Count - 1; i >= 0; i--)
            {
                Control c = Controls.Items[i]; if (!c.visible || !c.bounds.IntersectsWith(clip)) continue;
                int m = canvas.Save(); canvas.Translate(c.bounds.X, c.bounds.Y);
                Rectangle part = clip; part.Offset(-c.bounds.X, -c.bounds.Y); c.PaintTree(canvas, part);
                canvas.RestoreToCount(m);
            }
            canvas.RestoreToCount(n);
        }
        protected virtual void OnPaint(PaintEventArgs e) { }
        protected virtual void OnPaintBackground(PaintEventArgs e) { Color c = BackColor; if (c.A > 0) using (SolidBrush b = new SolidBrush(c)) e.Graphics.FillRectangle(b, ClientRectangle); }

        // ---- focus ----

        public static Keys ModifierKeys { get { return SideCompare.Host.Modifiers; } }
        public static MouseButtons MouseButtons { get { return SideCompare.Host.Buttons; } }
        public static Point MousePosition { get { return SideCompare.Host.Mouse; } }

        public bool CanFocus { get { return Created_ && Visible && Enabled; } }
        internal bool CanSelect { get { return GetStyle(ControlStyles.Selectable) && Visible && Enabled; } }
        public bool Focused { get { Form f = FindForm(); return f != null && f.IsActive && f.Focus_ == this; } }
        public bool ContainsFocus { get { Form f = FindForm(); return f != null && f.IsActive && f.Focus_ != null && (f.Focus_ == this || Contains(f.Focus_)); } }
        public bool Focus()
        {
            Form f = FindForm(); if (f == null || !CanFocus) return false;
            if (!(this is Form)) f.SetFocus(this);
            return Focused;
        }
        internal void LeaveFocus()
        {
            Form f = FindForm(); if (f == null || f.Focus_ == null || f == this || f.Focus_ != this && !Contains(f.Focus_)) return;
            Control was = f.Focus_; f.SetFocus(null);
            if (!f.IsDisposed) { List<Control> all = f.TabOrder(true); int at = all.IndexOf(was); Control next = all.Skip(at + 1).Concat(all.Take(Math.Max(0, at))).FirstOrDefault(c => c != this && !Contains(c)); if (next != null) f.SetFocus(next); }
        }
        /// <summary>Every control inside this one that can take the focus, in tab order.</summary>
        internal List<Control> TabOrder(bool stopsOnly)
        {
            List<Control> r = new List<Control>();
            foreach (Control c in Controls.Items.OrderBy(x => x.TabIndex)) { if (!c.visible || !c.enabled) continue; if (c.GetStyle(ControlStyles.Selectable) && !c.IsContainer && (c.TabStop || !stopsOnly)) r.Add(c); r.AddRange(c.TabOrder(stopsOnly)); }
            return r;
        }
        internal virtual bool IsContainer { get { return false; } }
        public bool SelectNextControl(Control from, bool forward, bool tabStopOnly, bool nested, bool wrap)
        {
            List<Control> all = TabOrder(tabStopOnly); if (all.Count == 0) return false;
            int at = from == null ? -1 : all.IndexOf(from), next = forward ? at + 1 : at < 0 ? all.Count - 1 : at - 1;
            if (next < 0 || next >= all.Count) { if (!wrap && from != null) return false; next = (next + all.Count) % all.Count; }
            return all[next].Focus() || true;
        }
        internal void RaiseFocus(bool on) { if (on) OnGotFocus(EventArgs.Empty); else OnLostFocus(EventArgs.Empty); }
        protected virtual void OnGotFocus(EventArgs e) { if (GotFocus != null) GotFocus(this, e); }
        protected virtual void OnLostFocus(EventArgs e) { if (LostFocus != null) LostFocus(this, e); }

        // ---- keys ----

        internal bool CmdKey(ref Message m, Keys k) { return ProcessCmdKey(ref m, k); }
        internal bool WantsKey(Keys k) { return IsInputKey(k); }
        internal bool DialogKey(Keys k) { return ProcessDialogKey(k); }
        protected virtual bool ProcessCmdKey(ref Message m, Keys k) { return parent != null && parent.ProcessCmdKey(ref m, k); }
        protected virtual bool IsInputKey(Keys k) { return false; }
        protected virtual bool ProcessDialogKey(Keys k) { return parent != null && parent.ProcessDialogKey(k); }
        protected virtual void OnKeyDown(KeyEventArgs e) { if (KeyDown != null) KeyDown(this, e); }
        protected virtual void OnKeyPress(KeyPressEventArgs e) { }

        /// <summary>Set when a key press was used, so the character it types is dropped.</summary>
        internal static bool KeyUsed;
        internal void Send(int msg, long w, long l) { Message m = new Message { HWnd = Handle, Msg = msg, WParam = new IntPtr(w), LParam = new IntPtr(l) }; WndProc(ref m); }
        static long Pack(Point p) { return p.Y << 16 | p.X & 0xFFFF; }
        internal void SendMouse(int msg, long buttons, Point p) { Send(msg, buttons, Pack(p)); }

        /// <summary>Input arrives with the numbers Windows uses, so a control can treat it the same way on every system.</summary>
        protected virtual void WndProc(ref Message m)
        {
            Point p = new Point((short)(m.LParam.ToInt64() & 0xFFFF), (short)(m.LParam.ToInt64() >> 16 & 0xFFFF)); long w = m.WParam.ToInt64();
            switch (m.Msg)
            {
                case 0x100: { KeyEventArgs e = new KeyEventArgs((Keys)(int)w | ModifierKeys); OnKeyDown(e); KeyUsed = e.Handled; break; }
                case 0x102: OnKeyPress(new KeyPressEventArgs((char)w)); break;
                case 0x200: { MouseEventArgs e = new MouseEventArgs((w & 1) != 0 ? MouseButtons.Left : (w & 2) != 0 ? MouseButtons.Right : MouseButtons.None, 0, p.X, p.Y, 0); if (MouseMove != null) MouseMove(this, e); OnMouseMove(e); break; }
                case 0x201: Down(MouseButtons.Left, 1, p); break; case 0x203: Down(MouseButtons.Left, 2, p); break;
                case 0x204: Down(MouseButtons.Right, 1, p); break; case 0x207: Down(MouseButtons.Middle, 1, p); break;
                case 0x202: Up(MouseButtons.Left, p); break; case 0x205: Up(MouseButtons.Right, p); break; case 0x208: Up(MouseButtons.Middle, p); break;
            }
        }
        void Down(MouseButtons b, int clicks, Point p) { Pressed_ = true; pressClicks = clicks; MouseEventArgs e = new MouseEventArgs(b, clicks, p.X, p.Y, 0); if (MouseDown != null) MouseDown(this, e); OnMouseDown(e); }
        void Up(MouseButtons b, Point p)
        {
            bool click = Pressed_ && ClientRectangle.Contains(p) && b != MouseButtons.Middle; Pressed_ = false;
            MouseEventArgs e = new MouseEventArgs(b, pressClicks, p.X, p.Y, 0);
            if (click && pressClicks == 2) { OnDoubleClick(e); if (!IsDisposed) OnMouseDoubleClick(e); }
            else if (click) { OnClick(e); if (!IsDisposed) OnMouseClick(e); }
            if (IsDisposed) return;
            if (MouseUp != null) MouseUp(this, e);
            OnMouseUp(e);
        }

        internal void Hover(bool on) { if (on) OnMouseEnter(EventArgs.Empty); else OnMouseLeave(EventArgs.Empty); }
        internal void Wheel(HandledMouseEventArgs e) { OnMouseWheel(e); }
        protected virtual void OnMouseEnter(EventArgs e) { }
        protected virtual void OnMouseLeave(EventArgs e) { }
        protected virtual void OnMouseDown(MouseEventArgs e) { }
        protected virtual void OnMouseUp(MouseEventArgs e) { }
        protected virtual void OnMouseMove(MouseEventArgs e) { }
        protected virtual void OnMouseWheel(MouseEventArgs e) { }
        protected virtual void OnMouseClick(MouseEventArgs e) { }
        protected virtual void OnMouseDoubleClick(MouseEventArgs e) { }
        protected virtual void OnClick(EventArgs e) { if (Click != null) Click(this, e); }
        protected virtual void OnDoubleClick(EventArgs e) { if (DoubleClick != null) DoubleClick(this, e); }

        internal void Drag(int step, DragEventArgs e) { if (step == 0) OnDragEnter(e); else if (step == 1) OnDragOver(e); else if (step == 2) OnDragLeave(EventArgs.Empty); else OnDragDrop(e); }
        protected virtual void OnDragEnter(DragEventArgs e) { if (DragEnter != null) DragEnter(this, e); }
        protected virtual void OnDragOver(DragEventArgs e) { }
        protected virtual void OnDragLeave(EventArgs e) { }
        protected virtual void OnDragDrop(DragEventArgs e) { if (DragDrop != null) DragDrop(this, e); }
        protected void AccessibilityNotifyClients(AccessibleEvents e, int child) { }

        public object BeginInvoke(Delegate d) { if (!Created_) throw new InvalidOperationException("The window is not open."); SideCompare.Host.Post((Action)d); return null; }

        public sealed class ControlCollection : IEnumerable<Control>
        {
            internal readonly List<Control> Items = new List<Control>(); readonly Control owner;
            internal ControlCollection(Control o) { owner = o; }
            public int Count { get { return Items.Count; } } public Control this[int i] { get { return Items[i]; } }
            public void Add(Control c)
            {
                if (c.parent != null) c.parent.Controls.Remove(c);
                Items.Add(c); c.parent = owner; c.TabIndex = owner.nextTab++; c.Fit();
                if (owner.Created_) c.Create();
                owner.PerformLayout(); c.Invalidate();
            }
            public void AddRange(Control[] all) { owner.SuspendLayout(); foreach (Control c in all) Add(c); owner.ResumeLayout(); }
            public void Remove(Control c)
            {
                if (c.parent != owner) return;
                c.Invalidate(); c.LeaveFocus(); Items.Remove(c); c.parent = null; SideCompare.Host.Forget(c); owner.PerformLayout();
            }
            public bool Contains(Control c) { return Items.Contains(c); }
            public IEnumerator<Control> GetEnumerator() { return Items.ToList().GetEnumerator(); }
            IEnumerator IEnumerable.GetEnumerator() { return GetEnumerator(); }
        }
    }

    public class ContainerControl : Control { public AutoScaleMode AutoScaleMode { get; set; } internal override bool IsContainer { get { return true; } } }
    public class UserControl : ContainerControl { }
    public class Panel : Control { public BorderStyle BorderStyle { get; set; } internal override bool IsContainer { get { return true; } } }

    public enum FlowDirection { LeftToRight, RightToLeft }
    /// <summary>One row of controls.</summary>
    public class FlowLayoutPanel : Panel
    {
        public FlowDirection FlowDirection { get; set; } public bool WrapContents { get; set; }
        protected override void OnLayout(LayoutEventArgs e)
        {
            int x = FlowDirection == FlowDirection.RightToLeft ? Width - Padding.Right : Padding.Left;
            foreach (Control c in Controls.Items.ToArray())
            {
                if (!c.OwnVisible) continue;
                if (FlowDirection == FlowDirection.RightToLeft) { x -= c.Margin.Right + c.Width; c.Location = new Point(x, Padding.Top + c.Margin.Top); x -= c.Margin.Left; }
                else { x += c.Margin.Left; c.Location = new Point(x, Padding.Top + c.Margin.Top); x += c.Width + c.Margin.Right; }
            }
        }
        public override Size GetPreferredSize(Size room) { int w = Padding.Left + Padding.Right, h = 0; foreach (Control c in Controls) { w += c.Margin.Left + c.Width + c.Margin.Right; h = Math.Max(h, c.Height); } return new Size(w, h + Padding.Top + Padding.Bottom); }
    }

    public enum FormStartPosition { WindowsDefaultLocation, Manual, CenterScreen, CenterParent }
    public enum FormBorderStyle { Sizable, FixedDialog }
    public enum FormWindowState { Normal, Minimized, Maximized }
    public enum DialogResult { None, OK, Cancel }
    public class FormClosingEventArgs : CancelEventArgs { }
    public class FormClosedEventArgs : EventArgs { }

    public class Form : ContainerControl
    {
        public event EventHandler Load, Shown, Activated; public event EventHandler<FormClosingEventArgs> FormClosing; public event EventHandler<FormClosedEventArgs> FormClosed;
        public FormStartPosition StartPosition { get; set; } public FormBorderStyle FormBorderStyle { get; set; }
        public bool KeyPreview { get; set; } public bool ShowIcon { get; set; } public bool ShowInTaskbar { get; set; } public bool MaximizeBox { get; set; } public bool MinimizeBox { get; set; }
        public Icon Icon { get; set; } public MenuStrip MainMenuStrip { get; set; }
        public Button AcceptButton { get; set; } public Button CancelButton { get; set; }
        DialogResult result; bool closing, loaded; internal bool Modal_, Open_;
        internal SideCompare.Host.IWindow Window; internal Control Focus_; internal Rectangle Dirty;
        internal readonly List<Control> Overlays = new List<Control>();

        public Form() { visible_ = false; MaximizeBox = MinimizeBox = ShowInTaskbar = ShowIcon = true; }
        bool visible_;
        public override bool Visible { get { return visible_; } set { if (value) Show(); } }
        protected virtual bool ShowWithoutActivation { get { return false; } }
        public static Form ActiveForm { get { return SideCompare.Host.Active; } }
        internal bool IsActive { get { return SideCompare.Host.Active == this; } }

        FormWindowState state; Rectangle restore;
        public FormWindowState WindowState { get { return state; } set { if (state == FormWindowState.Normal && value != state) restore = Bounds; state = value; if (Window != null) Window.State = value; } }
        internal void StateIs(FormWindowState s, Rectangle normal) { if (s != FormWindowState.Normal && state == FormWindowState.Normal) restore = normal; state = s; }
        public Rectangle RestoreBounds { get { return state == FormWindowState.Normal ? Bounds : restore; } }

        public DialogResult DialogResult { get { return result; } set { result = value; if (Modal_ && value != DialogResult.None) SideCompare.Host.Post(Close); } }

        void Open(Form owner)
        {
            if (Open_) return;
            Open_ = visible_ = true; Create(); PerformLayout();
            if (!loaded) { loaded = true; OnLoad(EventArgs.Empty); if (IsDisposed || !Open_) return; }
            SideCompare.Host.Show(this, owner);
            if (Focus_ == null && !(this is SideCompare.MainForm)) SelectNextControl(null, true, true, true, false);
            OnShown(EventArgs.Empty); Invalidate();
        }
        public void Show() { Open(null); }
        public DialogResult ShowDialog(IWin32Window owner = null)
        {
            Control c = owner as Control; result = DialogResult.None; Modal_ = true;
            Open(c == null ? ActiveForm : c.FindForm()); SideCompare.Host.RunUntilClosed(this); Modal_ = false;
            return result == DialogResult.None ? DialogResult.Cancel : result;
        }
        public void Close()
        {
            if (!Open_ || closing) return;
            closing = true;
            try
            {
                FormClosingEventArgs e = new FormClosingEventArgs(); OnFormClosing(e);
                if (e.Cancel) { result = DialogResult.None; return; }
                Open_ = visible_ = false; SideCompare.Host.Close(this);
                if (FormClosed != null) FormClosed(this, new FormClosedEventArgs());
                if (!Modal_) Dispose();
            }
            finally { closing = false; }
        }
        protected override void Dispose(bool d) { if (Open_) { Open_ = visible_ = false; SideCompare.Host.Close(this); } base.Dispose(d); }

        protected virtual void OnLoad(EventArgs e) { if (Load != null) Load(this, e); }
        protected virtual void OnShown(EventArgs e) { if (Shown != null) Shown(this, e); }
        protected virtual void OnActivated(EventArgs e) { if (Activated != null) Activated(this, e); }
        protected virtual void OnFormClosing(FormClosingEventArgs e) { if (FormClosing != null) FormClosing(this, e); }
        internal void Activate_(bool on) { if (Focus_ != null) Focus_.RaiseFocus(on); if (on) OnActivated(EventArgs.Empty); else CloseMenus(); }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); if (Window != null) Window.Title = Text; }
        protected override void OnResize(EventArgs e) { base.OnResize(e); if (Window != null) Window.Resize(Size); CloseMenus(); }

        internal void SetFocus(Control c)
        {
            if (Focus_ == c) return;
            Control old = Focus_; Focus_ = c;
            if (!IsActive) return;
            if (old != null) old.RaiseFocus(false);
            if (c != null && Focus_ == c) c.RaiseFocus(true);
        }

        internal void Damage(Rectangle r) { bool first = Dirty.IsEmpty; Dirty = first ? r : Rectangle.Union(Dirty, r); if (first && Window != null) Window.Schedule(); }
        internal override void PaintTree(SkiaSharp.SKCanvas canvas, Rectangle clip)
        {
            base.PaintTree(canvas, clip);
            foreach (Control c in Overlays) { int n = canvas.Save(); canvas.Translate(c.Left, c.Top); Rectangle part = clip; part.Offset(-c.Left, -c.Top); c.PaintTree(canvas, part); canvas.RestoreToCount(n); }
        }

        internal void AddOverlay(Control c) { c.SetForm(this); Overlays.Add(c); Damage(Rectangle.Intersect(ClientRectangle, c.Bounds)); }
        internal void RemoveOverlay(Control c) { if (Overlays.Remove(c)) { SideCompare.Host.Forget(c); Damage(ClientRectangle); } }
        internal void CloseMenus() { foreach (Control c in Overlays.ToArray()) { ToolStripDropDown d = c as ToolStripDropDown; if (d != null) d.Close(); } }
        internal ToolStripDropDown OpenMenu { get { return Overlays.OfType<ToolStripDropDown>().LastOrDefault(); } }

        // ---- keys ----

        /// <summary>Handles a key press. Returns true when it was used.</summary>
        internal bool Press(Keys k)
        {
            ToolStripDropDown open = OpenMenu;
            if (open != null) return open.Press(k);
            Control c = Focus_ ?? this; Message m = new Message { HWnd = c.Handle, Msg = 0x100, WParam = new IntPtr((int)(k & Keys.KeyCode)) };
            if (c.CmdKey(ref m, k)) return true;
            Keys native = SideCompare.Host.EditingKey(k, c is TextBoxBase || c is SideCompare.TextPane);
            if (native != k) { SideCompare.Host.Modifiers = native & (Keys.Control | Keys.Shift | Keys.Alt); k = native; }
            if (!c.WantsKey(k) && c.DialogKey(k)) return true;
            KeyUsed = false; c.Send(0x100, (int)(k & Keys.KeyCode), 0);
            return KeyUsed;
        }

        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            if (MainMenuStrip != null && (k & Keys.Alt) != 0 && (k & Keys.Control) == 0 && MainMenuStrip.Mnemonic((char)(k & Keys.KeyCode))) return true;
            if (MainMenuStrip != null && k == Keys.F10) { MainMenuStrip.OpenFirst(); return true; }
            return base.ProcessCmdKey(ref m, k);
        }
        protected override bool ProcessDialogKey(Keys k)
        {
            Button b = Focus_ as Button;
            if (k == Keys.Enter && (b != null || AcceptButton != null)) { (b ?? AcceptButton).PerformClick(); return true; }
            if (k == Keys.Escape && CancelButton != null) { CancelButton.PerformClick(); return true; }
            if ((k & ~Keys.Shift) == Keys.Tab) { SelectNextControl(Focus_, (k & Keys.Shift) == 0, true, true, true); return true; }
            return false;
        }
    }
}
