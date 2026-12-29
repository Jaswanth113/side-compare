// Windows, input and the message loop, on top of Avalonia.
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SkiaSharp;
using Bitmap = System.Drawing.Bitmap;
using Control = System.Windows.Forms.Control;
using Point = System.Drawing.Point;
using Size = System.Drawing.Size;
using Timer = System.Windows.Forms.Timer;
using Cursor = System.Windows.Forms.Cursor;
using DragDropEffects = System.Windows.Forms.DragDropEffects;
using DragEventArgs = System.Windows.Forms.DragEventArgs;
using Application = Avalonia.Application;

namespace SideCompare
{
    /// <summary>Connects forms to real windows. Without a screen, as in the tests, forms live only in memory and DoEvents runs what is waiting.</summary>
    static class Host
    {
        public interface IWindow { string Title { set; } FormWindowState State { set; } bool Dark { set; } void Resize(Size s); void Schedule(); void ShowCursor(); void Shut(); }

        public static bool Headless = true;
        public static float Scale = Fixed(1);
        public static readonly bool Mac = OperatingSystem.IsMacOS();
        public static readonly HashSet<Timer> Timers = new HashSet<Timer>();
        static readonly Queue<Action> waiting = new Queue<Action>();
        static readonly List<Form> open = new List<Form>();
        public static ClassicDesktopStyleApplicationLifetime Life;

        static float Fixed(float normal) { float f; return float.TryParse(Environment.GetEnvironmentVariable("SIDECOMPARE_SCALE"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f) && f >= 1 && f <= 4 ? f : normal; }

        public static void Start()
        {
            Life = new ClassicDesktopStyleApplicationLifetime { ShutdownMode = Avalonia.Controls.ShutdownMode.OnExplicitShutdown };
            AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().With(new Avalonia.Media.FontManagerOptions { DefaultFamilyName = "fonts:Inter#Inter" })
                .With(new X11PlatformOptions { WmClass = "side-compare" }).SetupWithLifetime(Life);
            Headless = false;
            Avalonia.Controls.Screens s = new Avalonia.Controls.Window().Screens; Avalonia.Platform.Screen main = s.Primary ?? s.All.FirstOrDefault();
            Scale = Fixed(main == null ? 1 : (float)main.Scaling);
        }

        // ---- the message loop ----

        public static void Guard(Action a) { try { a(); } catch (Exception e) { if (!System.Windows.Forms.Application.Raise(e)) throw; } }
        public static void Post(Action a) { if (Headless) lock (waiting) waiting.Enqueue(a); else Dispatcher.UIThread.Post(delegate { Guard(a); }); }
        public static void Pump()
        {
            if (!Headless) { Dispatcher.UIThread.RunJobs(); return; }
            int n; lock (waiting) n = waiting.Count;
            for (; n > 0; n--) { Action a; lock (waiting) a = waiting.Dequeue(); Guard(a); }
            foreach (Timer t in Timers.Where(x => x.Due <= DateTime.UtcNow).ToList()) Guard(t.Fire);
        }
        public static T Wait<T>(System.Threading.Tasks.Task<T> t)
        {
            if (!t.IsCompleted) { DispatcherFrame f = new DispatcherFrame(); t.ContinueWith(x => Dispatcher.UIThread.Post(delegate { f.Continue = false; })); Dispatcher.UIThread.PushFrame(f); }
            return t.GetAwaiter().GetResult();
        }

        // ---- forms ----

        public static Form Active;
        public static void Show(Form f, Form owner)
        {
            open.Add(f);
            if (Headless) { Activate(f, true); return; }
            Win w = new Win(f); f.Window = w; Win o = owner == null ? null : owner.Window as Win;
            if (f.Modal_ && o != null) { w.WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterOwner; w.ShowDialog(o); return; }
            // A question asked before the main window is there stands on its own.
            if (f.Modal_) w.ShowInTaskbar = true;
            w.Show(); w.Activate();
        }
        public static void Close(Form f)
        {
            open.Remove(f); if (hot != null && hot.FindForm() == f) hot = null; if (down != null && down.FindForm() == f) down = null;
            if (f.Window != null) { f.Window.Shut(); f.Window = null; }
            if (Active == f) { Activate(f, false); if (Headless && open.Count > 0) Activate(open[open.Count - 1], true); }
        }
        public static void Activate(Form f, bool on)
        {
            if (on == (Active == f)) return;
            if (!on) { Control c = f.Focus_; Active = null; if (!f.IsDisposed) f.Activate_(false); return; }
            if (Active != null) Activate(Active, false);
            Active = f; f.Activate_(true);
        }
        public static void RunUntilClosed(Form f)
        {
            if (Headless) { while (f.Open_) { Pump(); System.Threading.Thread.Sleep(1); } return; }
            DispatcherFrame frame = new DispatcherFrame(); f.FormClosed += delegate { frame.Continue = false; };
            if (f.Open_) Dispatcher.UIThread.PushFrame(frame);
        }

        // ---- mouse ----

        public static Keys Modifiers; public static MouseButtons Buttons; public static Point Mouse; public static bool ByKey;
        public static ToolStripDropDownItem JustClosed; public static void Closing(ToolStripDropDownItem i) { JustClosed = i; }
        static Control hot, down; static Form tipForm; static Control tip; static readonly Timer tipTimer = MakeTip(); static float wheel;

        public static void Forget(Control c) { if (hot != null && (hot == c || c.Contains(hot))) hot = null; if (down != null && (down == c || c.Contains(down))) down = null; }
        public static void CursorChanged(Form f) { if (f != null && f.Window != null) f.Window.ShowCursor(); }
        public static Cursor CursorNow(Form f) { Control c = down ?? hot; return c != null && c.FindForm() == f ? c.Cursor : f.Cursor; }

        static Control At(Form f, Point p)
        {
            for (int i = f.Overlays.Count - 1; i >= 0; i--) if (!(f.Overlays[i] is TipBox) && f.Overlays[i].Bounds.Contains(p)) return Deep(f.Overlays[i], new Point(p.X - f.Overlays[i].Left, p.Y - f.Overlays[i].Top));
            return Deep(f, p);
        }
        static Control Deep(Control c, Point p)
        {
            foreach (Control k in c.Controls.Items) if (k.OwnVisible && k.Bounds.Contains(p)) return k.Enabled ? Deep(k, new Point(p.X - k.Left, p.Y - k.Top)) : c;
            return c;
        }
        static long Held { get { return (Buttons & MouseButtons.Left) != 0 ? 1 : (Buttons & MouseButtons.Right) != 0 ? 2 : 0; } }
        static void SetHot(Control c) { if (c == hot) return; Control old = hot; hot = c; if (old != null) old.Hover(false); if (hot == c && c != null) c.Hover(true); HideTip(); tipTimer.Stop(); if (c != null) tipTimer.Start(); }

        public static void MoveTo(Form f, Point p)
        {
            Mouse = p; Control c = down ?? At(f, p); if (down == null) SetHot(c);
            c.SendMouse(0x200, Held, c.PointToClient(p)); CursorChanged(f);
        }
        public static void Left() { if (down == null) SetHot(null); }
        public static void Press(Form f, Point p, MouseButtons b, int clicks)
        {
            Mouse = p; Buttons |= b; HideTip(); tipTimer.Stop(); JustClosed = null; ByKey = false;
            Control c = At(f, p); ToolStripDropDown menu = f.OpenMenu;
            if (menu != null && !(c is ToolStripDropDown))
            {
                ContextMenuStrip m = f.Overlays.OfType<ContextMenuStrip>().FirstOrDefault(); f.CloseMenus();
                if (m != null && m.Source == c && c is FlatButton) return;     // a second click on the button only closes its menu
            }
            down = c; SetHot(c);
            c.SendMouse(b == MouseButtons.Left ? clicks % 2 == 0 ? 0x203 : 0x201 : b == MouseButtons.Right ? 0x204 : 0x207, Held, c.PointToClient(p));
        }
        public static void Release(Form f, Point p, MouseButtons b)
        {
            Mouse = p; Buttons &= ~b; Control c = down; down = null; if (c == null) return;
            c.SendMouse(b == MouseButtons.Left ? 0x202 : b == MouseButtons.Right ? 0x205 : 0x208, Held, c.PointToClient(p));
            if (b == MouseButtons.Right && !c.IsDisposed && f.OpenMenu == null) ShowMenu(c, p);
            if (f.Open_) MoveTo(f, p);
        }
        static void ShowMenu(Control c, Point p) { Control on = c; while (c != null && c.ContextMenuStrip == null) c = c.Parent; if (c != null) c.ContextMenuStrip.Show(on, on.PointToClient(p)); }

        /// <summary>Turns wheel steps and small touchpad movements into the units controls expect: 120 for one step, 40 for one line.</summary>
        public static void Turn(Form f, Point p, double x, double y)
        {
            Mouse = p; bool side = Math.Abs(x) > Math.Abs(y); float add = (float)(side ? x : y) * 120; if (Math.Sign(add) != Math.Sign(wheel)) wheel = 0;
            wheel += add; Control c = At(f, p); int unit = (Modifiers & Keys.Control) != 0 || c.Parent is PictureView ? 120 : 40, send = (int)(wheel / unit) * unit;
            if (send == 0) return;
            wheel -= send; HideTip(); if (f.OpenMenu != null && !(c is ToolStripDropDown)) return;
            Keys keep = Modifiers; if (side) Modifiers |= Keys.Shift;
            try { for (; c != null; c = c.Parent) { Point q = c.PointToClient(p); HandledMouseEventArgs e = new HandledMouseEventArgs(MouseButtons.None, 0, q.X, q.Y, send); c.Wheel(e); if (e.Handled) break; } }
            finally { Modifiers = keep; }
        }

        static Timer MakeTip() { Timer t = new Timer { Interval = 600 }; t.Tick += delegate { t.Stop(); ShowTip(); }; return t; }
        public static void TipChanged(Control c) { if (c != hot) return; HideTip(); tipTimer.Stop(); if (!Headless) tipTimer.Start(); }
        static void HideTip() { if (tip == null) return; tipForm.RemoveOverlay(tip); tip = null; }
        static void ShowTip()
        {
            string s = ToolTip.For(hot); Form f = hot == null ? null : hot.FindForm(); if (string.IsNullOrEmpty(s) || f == null || f.OpenMenu != null && !(hot is ToolStripDropDown) || down != null) return;
            tip = new TipBox(s, f.Width - Theme.S(20)); tipForm = f; int y = Mouse.Y + Theme.S(20); if (y + tip.Height > f.Height) y = Mouse.Y - tip.Height - Theme.S(4);
            tip.Location = new Point(Math.Max(0, Math.Min(Mouse.X, f.Width - tip.Width)), Math.Max(0, y)); f.AddOverlay(tip);
        }

        // ---- files dragged from other programs ----

        static Control over;
        static Control Target(Form f, Point p) { Control c = At(f, p); while (c != null && !c.AllowDrop) c = c.Parent; return c; }
        public static DragDropEffects Dragged(Form f, Point p, string[] files, bool drop)
        {
            Mouse = p; Control c = Target(f, p); DragEventArgs e = new DragEventArgs(new FileDrop(files), p.X, p.Y);
            if (c != over) { if (over != null) over.Drag(2, null); over = c; if (c != null) c.Drag(0, e); }
            if (c == null) return DragDropEffects.None;
            if (!drop) { e.Effect = files.Length > 0 ? DragDropEffects.Copy : DragDropEffects.None; c.Drag(1, e); return e.Effect; }
            over = null; c.Drag(2, null); c.Drag(3, e); return DragDropEffects.Copy;
        }
        public static void DragOut() { if (over != null) over.Drag(2, null); over = null; }

        // ---- keys ----

        public static Keys EditingKey(Keys k, bool text) { return Mac ? MacKey(k, text, Cmd) : k; }
        public static bool Cmd;
        /// <summary>The Mac moves by words with Option and to the ends with Command.</summary>
        internal static Keys MacKey(Keys k, bool text, bool command)
        {
            Keys c = k & Keys.KeyCode, shift = k & Keys.Shift;
            if (c == Keys.Back && command) return text ? Keys.Back | Keys.Control : Keys.Delete | shift;
            if (command && c == Keys.Left) return Keys.Home | shift; if (command && c == Keys.Right) return Keys.End | shift;
            if (command && c == Keys.Up) return Keys.Home | Keys.Control | shift; if (command && c == Keys.Down) return Keys.End | Keys.Control | shift;
            if ((k & Keys.Alt) != 0 && (c == Keys.Left || c == Keys.Right || c == Keys.Back || c == Keys.Delete)) return c | Keys.Control | shift;
            return k;
        }

        public static Keys Mods(KeyModifiers m)
        {
            Cmd = Mac && (m & KeyModifiers.Meta) != 0;
            return ((m & KeyModifiers.Control) != 0 || Cmd ? Keys.Control : 0) | ((m & KeyModifiers.Shift) != 0 ? Keys.Shift : 0) | ((m & KeyModifiers.Alt) != 0 ? Keys.Alt : 0);
        }
        public static Keys Code(Key k)
        {
            if (k >= Key.A && k <= Key.Z) return Keys.A + (k - Key.A);
            if (k >= Key.D0 && k <= Key.D9) return Keys.D0 + (k - Key.D0);
            if (k >= Key.NumPad0 && k <= Key.NumPad9) return Keys.D0 + (k - Key.NumPad0);
            if (k >= Key.F1 && k <= Key.F12) return Keys.F1 + (k - Key.F1);
            switch (k)
            {
                case Key.Back: return Keys.Back; case Key.Tab: return Keys.Tab; case Key.Enter: return Keys.Enter; case Key.Escape: return Keys.Escape; case Key.Space: return Keys.Space; case Key.PageUp: return Keys.PageUp; case Key.PageDown: return Keys.PageDown;
                case Key.End: return Keys.End; case Key.Home: return Keys.Home; case Key.Left: return Keys.Left; case Key.Up: return Keys.Up; case Key.Right: return Keys.Right; case Key.Down: return Keys.Down; case Key.Insert: return Keys.Insert; case Key.Delete: return Keys.Delete;
                case Key.OemPlus: case Key.Add: return Keys.Oemplus; case Key.OemMinus: case Key.Subtract: return Keys.OemMinus; case Key.Apps: return Keys.Apps;
                default: return Keys.None;
            }
        }
        public static bool KeyPress(Form f, Keys k)
        {
            ByKey = true; HideTip();
            if (k == Keys.Apps || k == (Keys.F10 | Keys.Shift)) { Control c = f.Focus_; if (c != null) ShowMenu(c, c.PointToScreen(new Point(Theme.S(20), Math.Min(c.Height / 2, Theme.S(40))))); return true; }
            return f.Press(k);
        }
        public static void Type(Form f, string s) { if (f.OpenMenu != null) return; foreach (char ch in s) { Control c = f.Focus_; if (c != null) c.Send(0x102, ch, 0); } }

        // ---- the clipboard and file windows ----

        static string clip = "";
        static IClipboard Board { get { Win w = (Active ?? open.LastOrDefault(f => f.Window != null))?.Window as Win; return w == null ? null : w.Clipboard; } }
        static async System.Threading.Tasks.Task<string> Soon(System.Threading.Tasks.Task<string> t) { return await System.Threading.Tasks.Task.WhenAny(t, System.Threading.Tasks.Task.Delay(2000)) == t ? await t : null; }
        public static string ClipText
        {
            get { return Headless || Board == null ? clip : Wait(Soon(Board.TryGetTextAsync())) ?? ""; }
            set { clip = value; if (!Headless && Board != null) Board.SetTextAsync(value); }
        }
        public static void KeepClip() { if (Headless || Board == null) return; System.Threading.Tasks.Task t = Board.FlushAsync(); Wait(Soon(t.ContinueWith(x => ""))); }

        static List<FilePickerFileType> Types(string filter)
        {
            List<FilePickerFileType> r = new List<FilePickerFileType>(); string[] p = (filter ?? "All files|*.*").Split('|');
            for (int i = 0; i + 1 < p.Length; i += 2) r.Add(new FilePickerFileType(p[i]) { Patterns = p[i + 1].Split(';').Select(x => x == "*.*" ? "*" : x).ToList() });
            return r;
        }
        static IStorageProvider Picker(IWin32Window owner) { Control c = owner as Control; Form f = c == null ? Active : c.FindForm(); Win w = f == null ? null : f.Window as Win; return w == null ? null : w.StorageProvider; }
        static IStorageFolder Folder(IStorageProvider s, string dir) { return string.IsNullOrEmpty(dir) || !System.IO.Directory.Exists(dir) ? null : Wait(s.TryGetFolderFromPathAsync(dir)); }
        static string First(IEnumerable<IStorageItem> r) { IStorageItem i = r.FirstOrDefault(); return i == null ? null : i.TryGetLocalPath(); }
        public static string OpenFile(IWin32Window owner, string filter, string dir, string title) { IStorageProvider s = Picker(owner); return s == null ? null : First(Wait(s.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, FileTypeFilter = Types(filter), SuggestedStartLocation = Folder(s, dir) }))); }
        public static string PickFolder(IWin32Window owner, string dir) { IStorageProvider s = Picker(owner); return s == null ? null : First(Wait(s.OpenFolderPickerAsync(new FolderPickerOpenOptions { SuggestedStartLocation = Folder(s, dir) }))); }
        public static string SaveFile(IWin32Window owner, string filter, string name, string title)
        {
            IStorageProvider s = Picker(owner); if (s == null) return null;
            string dir = string.IsNullOrEmpty(name) ? null : System.IO.Path.GetDirectoryName(name); IStorageFile f = Wait(s.SaveFilePickerAsync(new FilePickerSaveOptions { Title = title, SuggestedFileName = System.IO.Path.GetFileName(name ?? ""), FileTypeChoices = Types(filter), SuggestedStartLocation = Folder(s, dir), DefaultExtension = System.IO.Path.GetExtension(name ?? "").TrimStart('.') }));
            return f == null ? null : f.TryGetLocalPath();
        }

        public static IEnumerable<Rectangle> Areas()
        {
            if (Headless) return new[] { new Rectangle(0, 0, 1920, 1080) };
            Avalonia.Controls.Screens s = new Avalonia.Controls.Window().Screens; return s.All.Select(x => new Rectangle(x.WorkingArea.X, x.WorkingArea.Y, x.WorkingArea.Width, x.WorkingArea.Height)).ToList();
        }

        // ---- the real window ----

        sealed class App : Application
        {
            public override void Initialize()
            {
                Name = "Side-Compare"; if (!Mac) return;
                Avalonia.Controls.NativeMenuItem about = new Avalonia.Controls.NativeMenuItem("About Side-Compare"); about.Click += delegate { Post(delegate { MainForm.About(Active); }); };
                Avalonia.Controls.NativeMenu m = new Avalonia.Controls.NativeMenu(); m.Items.Add(about); Avalonia.Controls.NativeMenu.SetMenu(this, m);
            }
        }

        sealed class Win : Avalonia.Controls.Window, IWindow
        {
            readonly Form form; readonly Surface surface; bool shut, scheduled; public WriteableBitmap Buffer; bool resizing;

            public Win(Form f)
            {
                form = f; Template = new Avalonia.Controls.Templates.FuncControlTemplate<Win>((w, s) => new Avalonia.Controls.Presenters.ContentPresenter { Name = "PART_ContentPresenter", [!Avalonia.Controls.Presenters.ContentPresenter.ContentProperty] = w[!ContentProperty] });
                Content = surface = new Surface(this, f); Title = f.Text; Dark = Settings.Dark;
                Background = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(SideCompare.Theme.Window.R, SideCompare.Theme.Window.G, SideCompare.Theme.Window.B));
                bool dialog = f.FormBorderStyle == FormBorderStyle.FixedDialog; CanResize = !dialog; CanMinimize = !dialog; CanMaximize = !dialog; ShowInTaskbar = f.ShowInTaskbar;
                MinWidth = f.MinimumSize.Width / Scale; MinHeight = f.MinimumSize.Height / Scale; Width = f.Width / Scale; Height = f.Height / Scale;
                if (f.Icon != null) using (System.IO.MemoryStream m = new System.IO.MemoryStream()) { using (SKData d = f.Icon.Image.Pixels.Encode(SKEncodedImageFormat.Png, 100)) d.SaveTo(m); m.Position = 0; Icon = new Avalonia.Controls.WindowIcon(m); }
                if (f.StartPosition == FormStartPosition.Manual) { Position = new PixelPoint(f.Left, f.Top); WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.Manual; } else WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterScreen;
                if (f.WindowState == FormWindowState.Maximized) WindowState = Avalonia.Controls.WindowState.Maximized;
                Opened += delegate { surface.Focus(); };
                Activated += delegate { Guard(delegate { Host.Activate(form, true); }); }; Deactivated += delegate { Guard(delegate { Modifiers = 0; Buttons = 0; Host.Activate(form, false); }); };
                PositionChanged += delegate { Placed(); };
                Closing += delegate(object s, Avalonia.Controls.WindowClosingEventArgs e) { if (shut) return; e.Cancel = true; Post(form.Close); };
            }
            protected override Type StyleKeyOverride { get { return typeof(Avalonia.Controls.Window); } }
            void Placed() { if (WindowState == Avalonia.Controls.WindowState.Normal) form.Location = new Point(Position.X, Position.Y); }

            public bool Dark { set { RequestedThemeVariant = value ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light; } }
            public FormWindowState State { set { WindowState = value == FormWindowState.Maximized ? Avalonia.Controls.WindowState.Maximized : value == FormWindowState.Minimized ? Avalonia.Controls.WindowState.Minimized : Avalonia.Controls.WindowState.Normal; } }
            public void Shut() { shut = true; Close(); if (Buffer != null) { Buffer.Dispose(); Buffer = null; } }
            public void Resize(Size s) { if (resizing) return; Width = s.Width / Scale; Height = s.Height / Scale; }
            public void Schedule() { if (scheduled || shut) return; scheduled = true; Dispatcher.UIThread.Post(delegate { scheduled = false; Guard(Draw); }, DispatcherPriority.Render); }
            public void ShowCursor() { Avalonia.Input.StandardCursorType t = CursorNow(form).Type; if (surface.Shape != t) { surface.Shape = t; surface.Cursor = new Avalonia.Input.Cursor(t); } }

            protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e)
            {
                base.OnPropertyChanged(e);
                if (e.Property == WindowStateProperty && form != null) form.StateIs(WindowState == Avalonia.Controls.WindowState.Maximized || WindowState == Avalonia.Controls.WindowState.FullScreen ? FormWindowState.Maximized : WindowState == Avalonia.Controls.WindowState.Minimized ? FormWindowState.Minimized : FormWindowState.Normal, form.Bounds);
            }
            public void Sized(Avalonia.Size s)
            {
                resizing = true;
                try { form.Size = new Size((int)Math.Round(s.Width * Scale), (int)Math.Round(s.Height * Scale)); } finally { resizing = false; }
                form.Damage(form.ClientRectangle); Guard(Draw);
            }

            void Draw()
            {
                if (shut || form.Width == 0 || form.Height == 0) return;
                double real = RenderScaling; int w = Math.Max(1, (int)Math.Round(form.Width * real / Scale)), h = Math.Max(1, (int)Math.Round(form.Height * real / Scale)); Rectangle dirty = form.Dirty; form.Dirty = Rectangle.Empty;
                if (Buffer == null || Buffer.PixelSize != new PixelSize(w, h))
                {
                    if (Buffer != null) Buffer.Dispose();
                    Buffer = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul); dirty = form.ClientRectangle;
                }
                if (dirty.IsEmpty) return;
                using (Avalonia.Platform.ILockedFramebuffer b = Buffer.Lock()) using (SKSurface s = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul), b.Address, b.RowBytes))
                { s.Canvas.Scale((float)w / form.Width, (float)h / form.Height); form.PaintTree(s.Canvas, dirty); s.Canvas.Flush(); }
                surface.InvalidateVisual();
            }
            public void Rescaled() { form.Damage(form.ClientRectangle); Schedule(); }
        }

        /// <summary>Shows the picture of a form and passes input to it.</summary>
        sealed class Surface : Avalonia.Controls.Control
        {
            readonly Win win; readonly Form form; public Avalonia.Input.StandardCursorType Shape = Avalonia.Input.StandardCursorType.Arrow; readonly Ime ime;
            public Surface(Win w, Form f)
            {
                win = w; form = f; Focusable = true; ime = new Ime(this, f); DragDrop.SetAllowDrop(this, true);
                EventHandler<Avalonia.Input.DragEventArgs> move = delegate(object s, Avalonia.Input.DragEventArgs e) { e.DragEffects = Avalonia.Input.DragDropEffects.None; Guard(delegate { if (Dragged(form, At(e.GetPosition(this)), Files(e), false) != 0) e.DragEffects = Avalonia.Input.DragDropEffects.Copy; }); };
                DragDrop.AddDragEnterHandler(this, move); DragDrop.AddDragOverHandler(this, move); DragDrop.AddDragLeaveHandler(this, delegate { Guard(DragOut); });
                DragDrop.AddDropHandler(this, delegate(object s, Avalonia.Input.DragEventArgs e) { string[] files = Files(e); Point p = At(e.GetPosition(this)); Post(delegate { Dragged(form, p, files, true); }); });
                TextInputMethodClientRequested += delegate(object s, Avalonia.Input.TextInput.TextInputMethodClientRequestedEventArgs e) { e.Client = ime; };
                w.ScalingChanged += delegate { win.Rescaled(); };
            }
            static string[] Files(Avalonia.Input.DragEventArgs e) { IStorageItem[] f = e.DataTransfer.TryGetFiles(); return f == null ? new string[0] : f.Select(x => x.TryGetLocalPath()).Where(x => x != null).Select(x => x.Length > 1 ? x.TrimEnd('/') : x).ToArray(); }
            static Point At(Avalonia.Point p) { return new Point((int)Math.Floor(p.X * Scale), (int)Math.Floor(p.Y * Scale)); }

            public override void Render(Avalonia.Media.DrawingContext c)
            {
                if (win.Buffer == null) return;
                using (c.PushRenderOptions(new Avalonia.Media.RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None })) c.DrawImage(win.Buffer, new Rect(0, 0, win.Buffer.PixelSize.Width, win.Buffer.PixelSize.Height), new Rect(Bounds.Size));
            }
            protected override void OnSizeChanged(Avalonia.Controls.SizeChangedEventArgs e) { base.OnSizeChanged(e); Guard(delegate { win.Sized(e.NewSize); }); }

            static MouseButtons Button(PointerUpdateKind k)
            {
                switch (k) { case PointerUpdateKind.LeftButtonPressed: case PointerUpdateKind.LeftButtonReleased: return MouseButtons.Left; case PointerUpdateKind.RightButtonPressed: case PointerUpdateKind.RightButtonReleased: return MouseButtons.Right; case PointerUpdateKind.MiddleButtonPressed: case PointerUpdateKind.MiddleButtonReleased: return MouseButtons.Middle; default: return MouseButtons.None; }
            }
            protected override void OnPointerMoved(PointerEventArgs e) { Modifiers = Mods(e.KeyModifiers); Guard(delegate { MoveTo(form, At(e.GetPosition(this))); }); }
            protected override void OnPointerExited(PointerEventArgs e) { Guard(Left); }
            protected override void OnPointerPressed(PointerPressedEventArgs e)
            {
                Focus(); Modifiers = Mods(e.KeyModifiers); MouseButtons b = Button(e.GetCurrentPoint(this).Properties.PointerUpdateKind);
                if (Mac && b == MouseButtons.Left && (e.KeyModifiers & KeyModifiers.Control) != 0) b = MouseButtons.Right;     // Control-click
                if (b != 0) { pressed = b; int n = e.ClickCount; Point p = At(e.GetPosition(this)); Guard(delegate { Host.Press(form, p, b, n); }); }
                e.Handled = true;
            }
            MouseButtons pressed;
            protected override void OnPointerReleased(PointerReleasedEventArgs e)
            {
                Modifiers = Mods(e.KeyModifiers); MouseButtons b = Button(e.GetCurrentPoint(this).Properties.PointerUpdateKind); if (b == MouseButtons.Left && pressed == MouseButtons.Right && Mac) b = pressed;
                if (b != 0) Guard(delegate { Release(form, At(e.GetPosition(this)), b); });
                e.Handled = true;
            }
            protected override void OnPointerWheelChanged(PointerWheelEventArgs e) { Modifiers = Mods(e.KeyModifiers); Guard(delegate { Turn(form, At(e.GetPosition(this)), e.Delta.X, e.Delta.Y); }); e.Handled = true; }

            protected override void OnKeyDown(Avalonia.Input.KeyEventArgs e)
            {
                Keys m = Modifiers = Mods(e.KeyModifiers), k = Code(e.Key); if (k == Keys.None || !Mac && (e.KeyModifiers & KeyModifiers.Meta) != 0) return;
                if (Mac && (m & Keys.Alt) != 0 && (m & Keys.Control) == 0 && k >= Keys.D0 && k <= Keys.Z) return;     // Option types symbols
                Guard(delegate { e.Handled = KeyPress(form, k | m); }); Modifiers = m;
            }
            protected override void OnKeyUp(Avalonia.Input.KeyEventArgs e) { Modifiers = Mods(e.KeyModifiers); }
            protected override void OnTextInput(TextInputEventArgs e) { if (string.IsNullOrEmpty(e.Text)) return; string s = e.Text; Guard(delegate { Type(form, s); }); e.Handled = true; }
        }

        /// <summary>Tells the system where the caret is, so that input methods open next to it.</summary>
        sealed class Ime : Avalonia.Input.TextInput.TextInputMethodClient
        {
            readonly Surface surface; readonly Form form; public Ime(Surface s, Form f) { surface = s; form = f; }
            public override Visual TextViewVisual { get { return surface; } } public override bool SupportsPreedit { get { return false; } } public override bool SupportsSurroundingText { get { return false; } } public override string SurroundingText { get { return ""; } }
            public override Avalonia.Input.TextInput.TextSelection Selection { get { return default(Avalonia.Input.TextInput.TextSelection); } set { } }
            public override Rect CursorRectangle
            {
                get
                {
                    Control c = form.Focus_; TextBox t = c as TextBox; TextPane e = c as TextPane; if (c == null) return default(Rect);
                    Rectangle r = t != null ? t.CaretBox : e != null ? e.CaretBox : new Rectangle(0, 0, 1, c.Height); r.Offset(c.PointToScreen(Point.Empty)); return new Rect(r.X / Scale, r.Y / Scale, Math.Max(1, r.Width / Scale), r.Height / Scale);
                }
            }
        }
    }

}
