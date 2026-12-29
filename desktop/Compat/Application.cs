// Application-wide services: start-up, the clipboard, file windows and sounds.
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using SideCompare;

namespace System.Windows.Forms
{
    public enum UnhandledExceptionMode { CatchException }

    public static class Application
    {
        public static event Threading.ThreadExceptionEventHandler ThreadException;
        internal static bool Raise(Exception e) { if (ThreadException == null) return false; ThreadException(null, new Threading.ThreadExceptionEventArgs(e)); return true; }
        public static string ExecutablePath { get { return Environment.ProcessPath; } }
        public static string ProductVersion { get { return typeof(Application).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion.Split('+')[0]; } }
        /// <summary>The first call of the program. Everything that draws needs the screen's scale, so the window system starts here.</summary>
        public static void EnableVisualStyles() { Host.Start(); }
        public static void SetCompatibleTextRenderingDefault(bool b) { }
        public static void SetUnhandledExceptionMode(UnhandledExceptionMode m) { }
        public static void DoEvents() { Host.Pump(); }
        public static void Run(Form f)
        {
            f.FormClosed += delegate { Host.Life.Shutdown(); };
            Host.Life.ShutdownRequested += delegate(object s, Avalonia.Controls.ApplicationLifetimes.ShutdownRequestedEventArgs e) { if (f.Open_) { e.Cancel = true; Host.Post(f.Close); } };
            Host.Post(f.Show); Host.Life.Start();
        }
    }

    public static class Clipboard
    {
        public static bool ContainsText() { return GetText().Length > 0; }
        public static string GetText() { return Host.ClipText; }
        public static void SetDataObject(object o, bool keep, int tries, int wait) { Host.ClipText = (string)o; }
    }

    public sealed class Screen { public Rectangle WorkingArea { get; private set; } public static Screen[] AllScreens { get { return Host.Areas().Select(r => new Screen { WorkingArea = r }).ToArray(); } } }

    public abstract class FileDialog : IDisposable
    {
        public string Filter { get; set; } public string FileName { get; set; } public string Title { get; set; } public string InitialDirectory { get; set; }
        internal abstract string Ask(IWin32Window owner);
        public DialogResult ShowDialog(IWin32Window owner) { string p = Ask(owner); if (p == null) return DialogResult.Cancel; FileName = p; return DialogResult.OK; }
        public void Dispose() { }
    }
    public sealed class OpenFileDialog : FileDialog { internal override string Ask(IWin32Window o) { return Host.OpenFile(o, Filter, InitialDirectory, Title); } }
    public sealed class SaveFileDialog : FileDialog { internal override string Ask(IWin32Window o) { return Host.SaveFile(o, Filter, FileName, Title); } }

    /// <summary>Chooses a fixed-width font and its size.</summary>
    public sealed class FontDialog : IDisposable
    {
        public Font Font { get; set; } public bool FixedPitchOnly { get; set; } public bool ShowEffects { get; set; } public bool AllowScriptChange { get; set; }
        public DialogResult ShowDialog(IWin32Window owner) { using (Box b = new Box(Font)) { DialogResult r = b.ShowDialog(owner); if (r == DialogResult.OK) Font = b.Chosen; return r; } }
        public void Dispose() { }

        internal static List<string> Families()
        {
            SkiaSharp.SKFontManager m = SkiaSharp.SKFontManager.Default; List<string> r = new List<string>();
            foreach (string f in m.FontFamilies.Distinct()) { using (SkiaSharp.SKTypeface t = m.MatchFamily(f)) if (t != null && !f.StartsWith(".") && t.ContainsGlyph('0') && (t.IsFixedPitch || Even(t))) r.Add(f); }
            return r.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        }
        static bool Even(SkiaSharp.SKTypeface t) { using (SkiaSharp.SKFont f = new SkiaSharp.SKFont(t, 100)) return f.MeasureText("iiii") == f.MeasureText("MMMM"); }

        sealed class Box : DialogBase
        {
            readonly ListBox list; readonly TextBox size; public Font Chosen;
            public Box(Font now) : base("Editor font")
            {
                ClientSize = new Size(Theme.S(360), Theme.S(330));
                list = new ListBox { Location = new Point(Theme.S(16), Theme.S(16)), Size = new Size(Theme.S(328), Theme.S(214)), AccessibleName = "Font" }; list.Items.AddRange(Families().ToArray<object>()); list.SelectedIndex = list.Items.IndexOf(now.Name);
                size = new TextBox { Text = now.SizeInPoints.ToString("0.#"), Location = new Point(Theme.S(274), Theme.S(244)), Width = Theme.S(70), AccessibleName = "Size" };
                Controls.Add(list); Controls.Add(new Label { Text = "Size in points (6 to 40)", AutoSize = true, Location = new Point(Theme.S(14), Theme.S(247)) }); Controls.Add(size);
                CancelButton = AddButton("Cancel", DialogResult.Cancel); Button ok = AddButton("OK", DialogResult.None); AcceptButton = ok;
                ok.Click += delegate
                {
                    float s; if (list.SelectedItem == null) { list.Focus(); return; }
                    if (!float.TryParse(size.Text, Globalization.NumberStyles.AllowDecimalPoint, Globalization.CultureInfo.InvariantCulture, out s) || s < 6 || s > 40) { size.Focus(); size.SelectAll(); return; }
                    Chosen = new Font((string)list.SelectedItem, s); DialogResult = DialogResult.OK;
                };
            }
        }
    }
}

namespace System.Media
{
    public static class SystemSounds
    {
        public static readonly Sound Beep = new Sound();
        public sealed class Sound { public void Play() { if (OperatingSystem.IsMacOS()) NSBeep(); } }
        [DllImport("/System/Library/Frameworks/AppKit.framework/AppKit")] static extern void NSBeep();
    }
}
