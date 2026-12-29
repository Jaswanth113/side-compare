using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using SkiaSharp;

namespace SideCompare.Tests
{
    /// <summary>What only the Mac and Linux build has: its own controls and its own versions of Windows functions.</summary>
    public static class DesktopTests
    {
        static Form Window(params Control[] all) { Theme.Load(true); Form f = new Form { Size = new Size(400, 300) }; f.Controls.AddRange(all); f.Show(); return f; }
        static void Press(Form f, params Keys[] keys) { foreach (Keys k in keys) { Host.Modifiers = k & (Keys.Control | Keys.Shift | Keys.Alt); f.Press(k); } Host.Modifiers = 0; Host.Pump(); }
        static void Click(Form f, int x, int y, MouseButtons b = MouseButtons.Left) { Host.MoveTo(f, new Point(x, y)); Host.Press(f, new Point(x, y), b, 1); Host.Release(f, new Point(x, y), b); Host.Pump(); }

        public static void TestTextBoxEditing()
        {
            TextBox t = new TextBox { Location = new Point(10, 10), Width = 200 }; Form f = Window(t); t.Focus();
            Host.Type(f, "one two"); Check.Equal("one two", t.Text); Press(f, Keys.Left | Keys.Control | Keys.Shift); Check.Equal("two", t.SelectedText); Host.Type(f, "2"); Check.Equal("one 2", t.Text);
            Press(f, Keys.Z | Keys.Control); Check.Equal("one two", t.Text); Press(f, Keys.Y | Keys.Control); Check.Equal("one 2", t.Text); Press(f, Keys.Home, Keys.Delete, Keys.End, Keys.Back); Check.Equal("ne ", t.Text);
            t.Text = "a😀b"; t.Select(3, 0); Press(f, Keys.Back); Check.Equal("ab", t.Text, "a character made of two parts goes at once"); Press(f, Keys.A | Keys.Control, Keys.C | Keys.Control, Keys.End, Keys.V | Keys.Control); Check.Equal("abab", t.Text); f.Close();
        }

        public static void TestPathsAreCompleted()
        {
            string d = Runner.NewDir(); Runner.Write(d, "report.txt", ""); TextBox t = new TextBox { AutoCompleteSource = AutoCompleteSource.FileSystem, Width = 300 }; Form f = Window(t); t.Focus();
            t.Text = d + Path.DirectorySeparatorChar; t.Select(t.TextLength, 0); Host.Type(f, "re"); Check.Equal(Path.Combine(d, "report.txt"), t.Text); Check.Equal("port.txt", t.SelectedText); Host.Type(f, "x"); Check.Equal(Path.Combine(d, "rex"), t.Text, "typing on replaces the suggestion"); f.Close();
        }

        public static void TestMenusWithMouseAndKeys()
        {
            string log = ""; MenuStrip m = new MenuStrip { Dock = DockStyle.Top }; Form f = Window(m); f.MainMenuStrip = m;
            foreach (string name in new[] { "&File", "&Edit" }) { string n = name; ToolStripMenuItem top = new ToolStripMenuItem(n); top.DropDownItems.Add(""); top.DropDownOpening += delegate { Cmd.Fill(top.DropDownItems, new[] { new Cmd("One", delegate { log += n + "1 "; }), null, new Cmd("Off", delegate { log += "off "; }) { Enabled = () => false }, new Cmd("More", null) { Items = () => new[] { new Cmd("Deep", delegate { log += n + "deep "; }) } } }); }; m.Items.Add(top); }
            Click(f, 10, 10); Check.True(f.OpenMenu != null, "a click opens a menu"); Click(f, 40, 32); Check.Equal("&File1 ", log); Check.True(f.OpenMenu == null, "choosing closes it");
            Click(f, 10, 10); Click(f, 10, 10); Check.True(f.OpenMenu == null, "a second click closes it"); Click(f, 10, 10); Click(f, 300, 250); Check.True(f.OpenMenu == null, "so does a click elsewhere");
            Press(f, Keys.Alt | Keys.E, Keys.Down, Keys.Down, Keys.Right, Keys.Enter); Check.Equal("&File1 &Editdeep ", log, "keys reach a nested menu"); Press(f, Keys.F10, Keys.Right, Keys.Enter); Check.True(log.EndsWith("&Edit1 "), "the arrow keys move along the bar: " + log);
            Press(f, Keys.F10, Keys.Down, Keys.Enter); Check.True(f.OpenMenu != null && !log.Contains("off"), "a disabled entry does nothing"); Press(f, Keys.Escape); Check.True(f.OpenMenu == null, "Esc closes it"); f.Close();
        }

        public static void TestToolbarThatDoesNotFit()
        {
            string log = ""; Theme.Load(true); Toolbar b = new Toolbar(Enumerable.Range(0, 12).Select(i => i == 6 ? new Cmd("List", null) { Items = () => new[] { new Cmd("Inside", delegate { log += "inside "; }) } } : new Cmd("Button " + i, delegate { log += i + " "; }))); Form f = Window(b);
            Click(f, 20, 20); Check.Equal("0 ", log); Click(f, 392, 20); Check.True(f.OpenMenu != null, "the button at the end lists the rest"); using (Bitmap p = new Bitmap(400, 300)) f.DrawToBitmap(p, new Rectangle(0, 0, 400, 300));
            int row = f.OpenMenu.Items[0].Bounds.Height, first = 0; while (f.OpenMenu.Items[first].Text != "Button 11") first++; Click(f, f.OpenMenu.Left + 30, f.OpenMenu.Top + 4 + row * first); Check.Equal("0 11 ", log); f.Close();
        }

        public static void TestDialogKeys()
        {
            TextBox t = new TextBox(); Button ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Top = 50 }, no = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Top = 90 }; Theme.Load(true);
            foreach (Keys k in new[] { Keys.Enter, Keys.Escape }) { Form f = new Form { Size = new Size(200, 200), AcceptButton = ok, CancelButton = no }; f.Controls.AddRange(new Control[] { t, ok, no }); f.Shown += delegate { Check.True(t.Focused, "the first field has the focus"); Host.Post(delegate { f.Press(k); }); }; Check.Equal(k == Keys.Enter ? DialogResult.OK : DialogResult.Cancel, f.ShowDialog()); f.Controls.Remove(t); f.Controls.Remove(ok); f.Controls.Remove(no); }
        }

        public static void TestMacKeys()
        {
            Check.Equal(Keys.Home, Host.MacKey(Keys.Left | Keys.Control, true, true)); Check.Equal(Keys.End | Keys.Control | Keys.Shift, Host.MacKey(Keys.Down | Keys.Control | Keys.Shift, true, true)); Check.Equal(Keys.Right | Keys.Control, Host.MacKey(Keys.Right | Keys.Alt, true, false));
            Check.Equal(Keys.Delete, Host.MacKey(Keys.Back | Keys.Control, false, true), "Command-Delete deletes files"); Check.Equal(Keys.C | Keys.Control, Host.MacKey(Keys.C | Keys.Control, true, true));
        }

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int StrCmpLogicalW(string a, string b);
        public static void TestNaturalOrder()
        {
            Check.Equal("a1 a2 a10 A10b b", string.Join(" ", new[] { "b", "a10", "A10b", "a2", "a1" }.OrderBy(x => x, Comparer<string>.Create(Os.NaturalCompare)))); if (!OperatingSystem.IsWindows()) return;
            Random r = new Random(4); Func<string> make = () => new string(Enumerable.Range(0, r.Next(1, 6)).Select(i => "ab019"[r.Next(5)]).ToArray());
            for (int i = 0; i < 20000; i++) { string a = make(), b = make(); Check.Equal(Math.Sign(StrCmpLogicalW(a, b)), Math.Sign(Os.NaturalCompare(a, b)), a + " " + b); }
        }

        /// <summary>On Windows the version reader is checked against the system's own.</summary>
        public static void TestVersionResources()
        {
            List<Prop> own = new List<Prop>(); Os.VersionInfo(typeof(object).Assembly.Location, own); Check.True(own.Any(p => p.Name == "Product name" && p.Value.Contains(".NET")), "reads a library"); if (!OperatingSystem.IsWindows()) return;
            int n = 0;
            foreach (string f in Directory.GetFiles(Environment.SystemDirectory, "*.exe").Concat(Directory.GetFiles(Environment.SystemDirectory, "ms*.dll")).Take(1500))
            {
                if (File.Exists(Path.Combine(Environment.SystemDirectory, "en-US", Path.GetFileName(f) + ".mui"))) continue;     // Windows answers from the language file
                FileVersionInfo v; List<Prop> r = new List<Prop>(); try { v = FileVersionInfo.GetVersionInfo(f); Os.VersionInfo(f, r); } catch (IOException) { continue; } catch (UnauthorizedAccessException) { continue; }
                Func<string, string> get = x => r.Where(p => p.Name == x).Select(p => p.Value).FirstOrDefault() ?? ""; if (get("Description").Length == 0) continue;
                Check.Equal(v.FileMajorPart + "." + v.FileMinorPart + "." + v.FileBuildPart + "." + v.FilePrivatePart, get("File version (numeric)"), f); Check.Equal((v.CompanyName ?? "").Trim(), get("Company"), f); Check.Equal((v.ProductVersion ?? "").Trim(), get("Product version"), f); n++;
            }
            Check.True(n > 30, n + " programs read");
        }

        public static void TestPictureFormats()
        {
            using (Bitmap b = new Bitmap(3, 2))
            {
                b.SetPixel(0, 0, Color.Red); b.SetPixel(2, 1, Color.Blue);
                foreach (SKEncodedImageFormat f in new[] { SKEncodedImageFormat.Png, SKEncodedImageFormat.Webp }) using (SKData d = b.Pixels.Encode(f, 100)) using (Bitmap c = Os.LoadPicture(d.ToArray())) { Check.Equal(3, c.Width); if (f == SKEncodedImageFormat.Png) { Check.Equal(Color.Red.ToArgb(), c.GetPixel(0, 0).ToArgb()); c.RotateFlip(RotateFlipType.Rotate90FlipNone); Check.Equal(2, c.Width); Check.Equal(Color.Red.ToArgb(), c.GetPixel(1, 0).ToArgb()); } }
            }
            // The smallest TIFF: one red pixel, with its tags after it.
            using (MemoryStream m = new MemoryStream()) using (BinaryWriter w = new BinaryWriter(m))
            {
                w.Write(new byte[] { 73, 73, 42, 0, 12, 0, 0, 0, 255, 0, 0, 0 }); int[,] tags = { { 256, 3, 1, 1 }, { 257, 3, 1, 1 }, { 258, 3, 1, 8 }, { 259, 3, 1, 1 }, { 262, 3, 1, 2 }, { 273, 4, 1, 8 }, { 277, 3, 1, 3 }, { 278, 3, 1, 1 }, { 279, 4, 1, 3 } };
                w.Write((short)9); for (int i = 0; i < 9; i++) { w.Write((short)tags[i, 0]); w.Write((short)tags[i, 1]); w.Write(tags[i, 2]); w.Write(tags[i, 3]); } w.Write(0); w.Flush(); using (Bitmap b = Os.LoadPicture(m.ToArray())) Check.Equal(Color.Red.ToArgb(), b.GetPixel(0, 0).ToArgb());
            }
            try { Os.LoadPicture(new byte[] { 1, 2, 3, 4, 5, 6 }); Check.True(false, "a file that is not a picture is refused"); } catch (IOException) { }
        }

        public static void TestTrash()
        {
            if (!OperatingSystem.IsLinux()) return;
            string d = Runner.NewDir(), a = Runner.Write(d, "a b.txt", "1"), t = Runner.NewDir(); Environment.SetEnvironmentVariable("SIDECOMPARE_TRASH", t);
            try { FileIO.Recycle(a); Runner.Write(d, "a b.txt", "2"); FileIO.Recycle(a); Runner.Write(d, "dir/x", "3"); FileIO.Recycle(Path.Combine(d, "dir")); } finally { Environment.SetEnvironmentVariable("SIDECOMPARE_TRASH", null); }
            Check.True(!File.Exists(a) && !Directory.Exists(Path.Combine(d, "dir")), "moved away"); Check.Equal("1", File.ReadAllText(Path.Combine(t, "Trash/files/a b.txt"))); Check.Equal("2", File.ReadAllText(Path.Combine(t, "Trash/files/a b.2.txt"))); Check.True(File.Exists(Path.Combine(t, "Trash/files/dir/x")), "with its contents");
            Check.True(File.ReadAllText(Path.Combine(t, "Trash/info/a b.txt.trashinfo")).Contains("Path=" + d + "/a%20b.txt"), "can be put back");
        }
    }
}
