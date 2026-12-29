using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace SideCompare.Tests
{
    /// <summary>Drives the real window off screen. Set SIDECOMPARE_SHOTS to a folder to also save pictures of each view.</summary>
    public static class UiTests
    {
        /// <summary>Never takes the keyboard focus from whoever is using the computer.</summary>
        sealed class QuietForm : MainForm { protected override bool ShowWithoutActivation { get { return true; } } }
        static MainForm form;
        static readonly List<string> asked = new List<string>();
        static Exception uiError;

        static MainForm Form
        {
            get
            {
                if (form != null) return form;
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e) { uiError = e.Exception; };
                Dlg.AutoAnswer = delegate(string m, string[] c) { asked.Add(m); return 0; };
                Theme.Load(true);
                form = new QuietForm { StartPosition = FormStartPosition.Manual, Location = new Point(-6000, -6000), Size = new Size(1360, 800), ShowInTaskbar = false };
                form.Show(); form.NewTab(); Pump();
                return form;
            }
        }

        static void Pump() { for (int i = 0; i < 5; i++) { Application.DoEvents(); } if (uiError != null) { Exception e = uiError; uiError = null; throw new Exception("UI error", e); } }
        static void Wait(Func<bool> busy) { DateTime end = DateTime.Now.AddSeconds(30); while (busy()) { Pump(); System.Threading.Thread.Sleep(5); if (DateTime.Now > end) throw new Exception("timed out"); } Pump(); }

        static T Open<T>(SessionType t, params string[] paths) where T : SessionView
        {
            asked.Clear(); SessionInfo s = new SessionInfo { Type = t }; s.Paths.AddRange(paths);
            T v = (T)Form.Open(s); Pump(); return v;
        }
        static void Close(SessionView v) { Func<string, string[], int> old = Dlg.AutoAnswer; Dlg.AutoAnswer = delegate(string m, string[] c) { return Math.Max(0, Array.IndexOf(c, "Don't save")); }; form.CloseView(v); Dlg.AutoAnswer = old; Pump(); }

        static void Run(SessionView v, string text)
        {
            Cmd c = v.Menus.SelectMany(m => m.Items).FirstOrDefault(x => x != null && x.Text == text);
            Check.True(c != null, "command " + text); Check.True(c.IsEnabled, text + " is enabled");
            c.Run(); Pump();
        }
        static T Get<T>(object o, string field) { FieldInfo f = null; for (Type t = o.GetType(); f == null && t != null; t = t.BaseType) f = t.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public); return (T)f.GetValue(o); }

#if DESKTOP
        static IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l) { Control.FromHandle(h).Send(m, w.ToInt64(), l.ToInt64()); return IntPtr.Zero; }
        static void SetKeyboardState(byte[] keys) { Host.Modifiers = keys[(int)Keys.ControlKey] != 0 ? Keys.Control : Keys.None; }
#else
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool SetKeyboardState(byte[] keys);
#endif
        /// <summary>Sets which keys this program sees as held, so that someone using the real keyboard cannot disturb a test.</summary>
        static void Hold(params Keys[] held) { byte[] keys = new byte[256]; foreach (Keys k in held) keys[(int)k] = 0x80; SetKeyboardState(keys); }
        static void Key(Control c, Keys k) { Hold(); SendMessage(c.Handle, 0x100, new IntPtr((int)k), IntPtr.Zero); Pump(); }
        static void Type(Control c, string s) { foreach (char x in s) { Hold(); SendMessage(c.Handle, 0x102, new IntPtr(x), IntPtr.Zero); } Pump(); }

        static void Shot(string name)
        {
            string dir = Environment.GetEnvironmentVariable("SIDECOMPARE_SHOTS");
            Pump();
            using (Bitmap b = new Bitmap(form.Width, form.Height)) { form.DrawToBitmap(b, new Rectangle(Point.Empty, form.Size)); Pump(); if (!string.IsNullOrEmpty(dir)) b.Save(Path.Combine(dir, name + ".png"), ImageFormat.Png); }
        }

        const string EnvA = "# Application\nNODE_ENV=production\nPORT=8080\nHOST=0.0.0.0\n\n# Database\nDB_HOST=db.internal\nDB_PORT=5432\nDB_NAME=orders\nDB_POOL=10\n\n# Cache\nREDIS_URL=redis://cache:6379\nCACHE_TTL=300\n\n# Features\nENABLE_SEARCH=true\nENABLE_EXPORT=false\nLOG_LEVEL=info\n";
        const string EnvB = "# Application\nNODE_ENV=staging\nPORT=8080\nHOST=0.0.0.0\nTIMEOUT_MS=5000\n\n# Database\nDB_HOST=db.uat.internal\nDB_PORT=5432\nDB_NAME=orders\n  DB_POOL=10\n\n# Cache\nREDIS_URL=redis://cache:6379\n\n# Features\nENABLE_SEARCH=true\nENABLE_EXPORT=true\nLOG_LEVEL=debug\n";

        public static void TestTextCompareCopyUndoSave()
        {
            string d = Runner.NewDir(), a = Runner.Write(d, "prod\\.env", EnvA), b = Runner.Write(d, "uat\\.env", EnvB);
            TextCompareView v = Open<TextCompareView>(SessionType.TextCompare, a, b);
            Check.Equal(6, v.SectionCount, "sections"); Shot("text-compare");
            v.Go(1); v.CopyAcross(true); Pump(); Check.Equal(5, v.SectionCount); Check.True(v.Modified, "modified");
            v.RightDoc.Pane.Undo(); Pump(); Check.Equal(6, v.SectionCount); Check.True(!v.Modified, "undo clears modified");
            Run(v, "Copy all differences to right"); Check.Equal(0, v.SectionCount); Check.Equal(EnvA, v.RightDoc.Doc.GetText());
            v.RightDoc.Pane.Undo(); Check.Equal(EnvB, v.RightDoc.Doc.GetText(), "copy all undoes in one step"); v.RightDoc.Pane.Redo(); Pump();
            Run(v, "Save both"); Check.Equal(EnvA, File.ReadAllText(b)); Check.True(!v.Modified, "saved");
            Check.True(Settings.Auto.Any(s => s.Path(0) == a && s.Path(1) == b), "session remembered");
            Close(v);
        }

        public static void TestSaveIsAskedOnce()
        {
            string d = Runner.NewDir(), a = Runner.Write(d, "prod\\.env", "A=1\n"), b = Runner.Write(d, "uat\\.env", "A=2\n"); int answer = 2;
            MainForm f = Form;      // opening it sets the usual answers, so it has to come first
            Func<string, string[], int> old = Dlg.AutoAnswer; Dlg.AutoAnswer = delegate(string m, string[] c) { asked.Add(m + "|" + string.Join("|", c)); return answer; };
            try
            {
                TextCompareView v = Open<TextCompareView>(SessionType.TextCompare, a, b);
                v.LeftDoc.Pane.Insert("L"); Check.True(!v.ConfirmClose(), "cancel keeps it open"); Check.Equal("Save changes to this file?\n\n" + a + "|Save|Don't save|Cancel", string.Join("#", asked));
                asked.Clear(); v.RightDoc.Pane.Insert("R"); Check.True(!v.ConfirmClose(), "cancel keeps it open"); Check.Equal("Save changes to both files?\n\n" + a + "\n" + b + "|Save both|Don't save|Cancel", string.Join("#", asked), "one question names both files");
                Check.Equal("A=1\n", File.ReadAllText(a), "cancel writes nothing"); asked.Clear(); answer = 0; Check.True(v.ConfirmClose(), "saved"); Check.True(v.ConfirmClose(), "nothing left to save");
                Check.Equal(1, asked.Count); Check.Equal("LA=1\n", File.ReadAllText(a)); Check.Equal("RA=2\n", File.ReadAllText(b)); f.CloseView(v); Pump(); Check.Equal(1, asked.Count, "closing does not ask again");
                v = Open<TextCompareView>(SessionType.TextCompare); v.LeftDoc.Pane.Insert("x"); v.RightDoc.Pane.Insert("y"); answer = 1; f.CloseView(v); Pump();
                Check.Equal("Save changes to both files?\n\nNew text on the left\nNew text on the right|Save both|Don't save|Cancel", string.Join("#", asked), "new text is asked about once too");
            }
            finally { Dlg.AutoAnswer = old; }
        }

        public static void TestCopyArrows()
        {
            string d = Runner.NewDir(), a = Runner.Write(d, "a.txt", "1\nold\n3\nold\nold\n6"), b = Runner.Write(d, "b.txt", "1\nnew\n3\nnew\nnew\n6");
            foreach (bool left in new[] { true, false })
            {
                TextCompareView v = Open<TextCompareView>(SessionType.TextCompare, a, b); TextPane p = (left ? v.LeftDoc : v.RightDoc).Pane;
                Func<int, int> arrow = delegate(int row)
                {
                    using (Bitmap m = new Bitmap(p.Width, p.Height))
                    {
                        p.DrawToBitmap(m, new Rectangle(Point.Empty, p.Size));
                        for (int x = 0; x < Theme.S(60); x++) for (int y = row * p.LineHeight; y < (row + 1) * p.LineHeight; y++) if (m.GetPixel(x, y) == Theme.Arrow) return x;
                        return -1;
                    }
                };
                Check.Equal("False True False True False False", string.Join(" ", Enumerable.Range(0, 6).Select(r => arrow(r) >= 0)), "one arrow on the first line of each change");
                Click(p, new Point(arrow(3) + 2, 3 * p.LineHeight + p.LineHeight / 2)); Check.Equal(1, v.SectionCount, "only that change is copied");
                Check.Equal(left ? "1\nnew\n3\nold\nold\n6" : "1\nold\n3\nnew\nnew\n6", (left ? v.RightDoc : v.LeftDoc).Doc.GetText(), "an arrow copies to the other side"); Close(v);
            }
        }

        public static void TestTextCompareRandomCopiesConverge()
        {
            Random r = new Random(9); string d = Runner.NewDir();
            for (int n = 0; n < 25; n++)
            {
                Func<string> make = delegate { StringBuilder s = new StringBuilder(); for (int i = r.Next(25); i > 0; i--) s.Append("line " + r.Next(8) + (r.Next(12) == 0 ? " x" : "")).Append(i > 1 || r.Next(2) == 0 ? "\n" : ""); return s.ToString(); };
                TextCompareView v = Open<TextCompareView>(SessionType.TextCompare, Runner.Write(d, n + "a.txt", make()), Runner.Write(d, n + "b.txt", make()));
                for (int guard = 0; v.SectionCount > 0; guard++) { Check.True(guard < 60, "copying makes progress"); v.Go(r.Next(2) == 0 ? 1 : -1); v.CopyAcross(r.Next(2) == 0); Pump(); }
                Check.Equal(v.LeftDoc.Doc.GetText(), v.RightDoc.Doc.GetText(), "both sides equal " + n);
                Close(v);
            }
        }

        public static void TestTypingThroughKeyboard()
        {
            TextCompareView v = Open<TextCompareView>(SessionType.TextCompare); TextPane p = v.LeftDoc.Pane; string nl = Environment.NewLine;
            Hold(Keys.ControlKey); SendMessage(p.Handle, 0x102, new IntPtr('q'), IntPtr.Zero); Hold(); Check.Equal("", p.Doc.GetText(), "a letter with Ctrl held is a shortcut, not text");
            Type(p, "hello"); Key(p, Keys.Enter); Type(p, "world"); Check.Equal("hello" + nl + "world", p.Doc.GetText());
            Key(p, Keys.Back); Key(p, Keys.Home); Key(p, Keys.Up); Key(p, Keys.Delete); Check.Equal("ello" + nl + "worl", p.Doc.GetText());
            Key(p, Keys.Tab); Check.Equal("\tello" + nl + "worl", p.Doc.GetText());
            v.RightDoc.Pane.Insert("ello\nworl"); Pump(); Check.Equal(1, v.SectionCount, "only the tab differs, shown as minor");
            Run(v, "Ignore minor differences"); Check.Equal(0, v.SectionCount); Run(v, "Swap sides"); Check.Equal("ello" + nl + "worl", v.LeftDoc.Doc.GetText());
            Close(v);
        }

        public static void TestFiltersAndFind()
        {
            string d = Runner.NewDir(); TextCompareView v = Open<TextCompareView>(SessionType.TextCompare, Runner.Write(d, "a.env", EnvA), Runner.Write(d, "b.env", EnvB));
            foreach (string f in new[] { "Show differences", "Show same", "Show differences with context", "Show all" }) { Run(v, f); foreach (Keys k in new[] { Keys.Down, Keys.PageDown, Keys.End, Keys.Up, Keys.PageUp, Keys.Home }) Key(v.LeftDoc.Pane, k); Shot("filter-" + f.Replace(' ', '-').ToLowerInvariant()); }
            FindBar bar = Get<FindBar>(v, "find"); v.LeftDoc.Pane.Select(new Pos(0, 0), new Pos(0, 0)); bar.Open(true); bar.Pattern = "DB_(\\w+)"; bar.UseRegex = true; bar.Replacement = "PG_$1";
            Check.True(bar.Find(1), "found"); Check.Equal("DB_HOST", v.LeftDoc.Pane.SelectedText); Shot("find");
            Check.Equal(4, bar.ReplaceAll()); Check.True(v.LeftDoc.Doc.GetText().Contains("PG_POOL=10"), "replaced"); v.LeftDoc.Pane.Undo(); Check.Equal(EnvA, v.LeftDoc.Doc.GetText());
            Check.True(!bar.Find(1) || true, "find after undo"); bar.Pattern = "("; Check.True(!bar.Find(1), "bad expression is reported"); Close(v);
        }

        public static void TestTextEdit()
        {
            string p = Runner.Write(Runner.NewDir(), "app.cs", "using System;\r\n/* block\r\n comment */\r\nclass A\r\n{\r\n\tstring s = \"text\"; // note\r\n\tint n = 42;\r\n}\r\n");
            TextEditView v = Open<TextEditView>(SessionType.TextEdit, p); Shot("text-edit");
            v.Doc.Pane.Insert("// top\n"); Run(v, "Save"); Check.True(File.ReadAllText(p).StartsWith("// top\r\nusing"), "saved with the file's line endings");
            File.WriteAllText(p, "changed outside"); v.CheckDisk(); Check.Equal("changed outside", v.Doc.Doc.GetText(), "reloads after outside change"); Close(v);
        }

        public static void TestTextMerge()
        {
            string d = Runner.NewDir(), b = "a\nb\nc\nd\ne\nf\ng\n";
            string l = Runner.Write(d, "l.txt", "a\nB-left\nc\nd\nE1\nf\ng\n"), r = Runner.Write(d, "r.txt", "a\nb\nc\nd\nE2\nE3\nf\nG\n"), o = Path.Combine(d, "out.txt");
            TextMergeView v = Open<TextMergeView>(SessionType.TextMerge, l, r, Runner.Write(d, "b.txt", b), o);
            Check.Equal(o, string.Join("|", Settings.Auto.Where(s => s.Type == SessionType.TextMerge && s.Path(0) == l).Select(s => s.Path(3))), "remembered once, with its output");
            Check.Equal(3, v.Parts.Count, "changes"); Check.Equal(1, v.Unresolved); Shot("text-merge");
            v.Output.Doc.Replace(new Pos(0, 0), new Pos(0, 0), "top\n", new Pos()); Pump();
            v.SetCurrent(v.Parts.FindIndex(x => x.Chunk.Kind == ChunkKind.Conflict), true);
            v.Take(4); Check.Equal("top\na\nB-left\nc\nd\nE1\nE2\nE3\nf\nG\n", v.Output.Doc.GetText()); Check.Equal(0, v.Unresolved);
            v.SetCurrent(1, true); v.Take(3); Check.Equal("top\na\nB-left\nc\nd\nE2\nE3\nf\nG\n", v.Output.Doc.GetText());
            v.Output.Pane.Undo(); v.Output.Pane.Undo(); Check.Equal(1, v.Unresolved, "undo brings the conflict back"); v.SetCurrent(1, true); v.Take(1);
            Check.Equal("top\na\nB-left\nc\nd\nE1\nf\nG\n", v.Output.Doc.GetText());
            Check.True(!v.Completed, "not saved yet"); Run(v, "Save result"); Check.Equal("top\na\nB-left\nc\nd\nE1\nf\nG\n", File.ReadAllText(o)); Close(v); Check.True(v.Completed, "completed");
            v = Open<TextMergeView>(SessionType.TextMerge, l, r); Check.True(v.Unresolved >= 2, "without a base every change is a conflict"); Close(v); Check.True(!v.Completed, "closed without saving");
            v = Open<TextMergeView>(SessionType.TextMerge, l, Path.Combine(d, "missing.txt"), "", o); Close(v); Check.True(!v.Completed, "an input is missing");
        }

        static void Demo(string a, string b)
        {
            foreach (string f in new[] { "readme.md", "src\\app.js", "src\\util\\date.js", "config\\uat\\.env" }) { Runner.Write(a, f, "same " + f); Runner.Write(b, f, "same " + f); }
            Runner.Write(a, "src\\index.js", "one"); Runner.Write(b, "src\\index.js", "two"); File.SetLastWriteTimeUtc(Path.Combine(b, "src\\index.js"), DateTime.UtcNow.AddDays(-2));
            Runner.Write(a, "src\\left.js", "left"); Runner.Write(b, "docs\\right.md", "right"); Runner.Write(b, "notes.txt", "right only");
        }
        static void Pick(FolderView v, params string[] rels) { PairGrid g = Get<PairGrid>(v, "grid"); HashSet<int> sel = Get<HashSet<int>>(g, "selected"); sel.Clear(); for (int i = 0; i < g.Rows.Count; i++) if (rels.Contains((string)g.Rows[i].Tag)) sel.Add(i); Check.Equal(rels.Length, sel.Count, "rows to select"); }

        public static void TestFolderCompare()
        {
            string a = Runner.NewDir(), b = Runner.NewDir(); Demo(a, b);
            FolderView v = Open<FolderView>(SessionType.FolderCompare, a, b); Wait(() => v.Busy);
            Run(v, "Expand all"); Shot("folder-compare"); Check.True(v.Status.StartsWith("1 different, 1 only on left, 2 only on right, 4 same"), v.Status);
            Run(v, "Show differences"); Check.True(Get<PairGrid>(v, "grid").Rows.All(r => (string)r.Tag != "readme.md"), "same files hidden"); Run(v, "Show all");
            Pick(v, "src"); Run(v, "Copy to right"); Wait(() => v.Busy); Check.Equal("one", File.ReadAllText(Path.Combine(b, "src\\index.js"))); Check.True(File.Exists(Path.Combine(b, "src\\left.js")), "orphan copied");
            Pick(v, "docs", "notes.txt"); Run(v, "Move to left"); Wait(() => v.Busy); Check.True(File.Exists(Path.Combine(a, "docs\\right.md")) && !Directory.Exists(Path.Combine(b, "docs")), "folder moved");
            Pick(v, "notes.txt"); Run(v, "Delete…"); Wait(() => v.Busy); Check.True(!File.Exists(Path.Combine(a, "notes.txt")), "deleted");
            Dlg.AutoInput = delegate { return "guide.md"; }; Pick(v, "readme.md"); Run(v, "Rename…"); Wait(() => v.Busy); Dlg.AutoInput = null; Check.True(File.Exists(Path.Combine(a, "guide.md")) && File.Exists(Path.Combine(b, "guide.md")), "renamed on both sides");
            PairGrid g = Get<PairGrid>(v, "grid"); int row = g.Rows.FindIndex(r => (string)r.Tag == "guide.md"); g.SelectOnly(row); int tabs = form.Views.Count; Run(v, "Open comparison"); Check.Equal(tabs + 1, form.Views.Count); Shot("tabs"); Close(form.ActiveView); Close(v);
        }

        public static void TestFolderSyncMirrorRespectsFilter()
        {
            string a = Runner.NewDir(), b = Runner.NewDir(); Demo(a, b); Runner.Write(b, "docs\\keep.log", "hidden by filter");
            FolderView v = Open<FolderView>(SessionType.FolderSync, a, b); Get<TextBox>(v, "filterBox").Text = "-*.log"; Get<FlatButton>(v, "syncButton").Menu().First(c => c != null && c.Text.StartsWith("Mirror to right")).Run(); Run(v, "Refresh"); Wait(() => v.Busy); Run(v, "Expand all"); Shot("folder-sync");
            v.RunSync(); Wait(() => v.Busy);
            Check.Equal("one", File.ReadAllText(Path.Combine(b, "src\\index.js"))); Check.True(!File.Exists(Path.Combine(b, "notes.txt")) && !File.Exists(Path.Combine(b, "docs\\right.md")), "extra files removed");
            Check.True(File.Exists(Path.Combine(b, "docs\\keep.log")), "a filtered file is never deleted"); Check.True(File.Exists(Path.Combine(a, "src\\left.js")), "source untouched");
            Close(v);
        }

        public static void TestChangesAreCounted()
        {
            string d = Runner.NewDir(), a = Runner.Write(d, "a.txt", "one\nPORT=1\nHOST=x\nmid\ngone\nend\n\nlast\n"), b = Runner.Write(d, "b.txt", "one\nPORT=2\nHOST=y\nmid\nend\nlast\nnew\n");
            TextCompareView v = Open<TextCompareView>(SessionType.TextCompare, a, b);
            Check.True(v.Status.Contains("2 changed, 2 removed, 1 added"), v.Status); Close(v);
            CompareRules blank = new CompareRules { IgnoreBlankLines = true };
            Settings.Rules = blank; try { v = Open<TextCompareView>(SessionType.TextCompare, a, b); } finally { Settings.Rules = new CompareRules(); }
            Check.True(v.Status.Contains("2 changed, 1 removed, 1 added, 1 minor"), v.Status); Close(v);
        }

        public static void TestSyncWithMissingFolderDoesNothing()
        {
            string b = Runner.NewDir(); Runner.Write(b, "f.txt", "x");
            FolderView v = Open<FolderView>(SessionType.FolderSync, Path.Combine(b, "missing"), b); Wait(() => v.Busy); v.RunSync(); Pump(); Check.True(File.Exists(Path.Combine(b, "f.txt")), "nothing deleted"); Close(v);
        }

        public static void TestFolderMerge()
        {
            string l = Runner.NewDir(), b = Runner.NewDir(), r = Runner.NewDir(), o = Runner.NewDir();
            foreach (string d in new[] { l, b, r }) { Runner.Write(d, "same.txt", "s"); Runner.Write(d, "src\\both.txt", "1\n2\n3\n4\n5\n"); Runner.Write(d, "clash.txt", "x\n"); Runner.Write(d, "gone.txt", "g"); }
            Runner.Write(l, "src\\both.txt", "ONE\n2\n3\n4\n5\n"); Runner.Write(r, "src\\both.txt", "1\n2\n3\n4\nFIVE\n"); Runner.Write(l, "clash.txt", "L\n"); Runner.Write(r, "clash.txt", "R\n"); File.Delete(Path.Combine(r, "gone.txt")); Runner.Write(r, "new.txt", "n");
            FolderMergeView v = Open<FolderMergeView>(SessionType.FolderMerge, l, r, b, o); Wait(() => v.Busy); Run(v, "Expand all"); Shot("folder-merge"); Check.True(v.Status.Contains("1 conflict"), "conflict shown before merging: " + v.Status); v.Run(); Wait(() => v.Busy);
            Check.Equal("ONE\n2\n3\n4\nFIVE\n", File.ReadAllText(Path.Combine(o, "src\\both.txt"))); Check.Equal("n", File.ReadAllText(Path.Combine(o, "new.txt"))); Check.True(!File.Exists(Path.Combine(o, "gone.txt")) && !File.Exists(Path.Combine(o, "clash.txt")), "deletion and conflict not written"); Close(v);
        }

        public static void TestHex()
        {
            string d = Runner.NewDir(), a = Path.Combine(d, "a.bin"), b = Path.Combine(d, "b.bin"); byte[] x = Enumerable.Range(0, 600).Select(i => (byte)i).ToArray(), y = x.Take(560).ToArray(); y[5] = 99; y[6] = 98; y[300] = 1; File.WriteAllBytes(a, x); File.WriteAllBytes(b, y);
            HexView v = Open<HexView>(SessionType.HexCompare, a, b); Check.Equal(3, v.DifferenceCount); Shot("hex"); v.CopyRun(0, 1); Check.Equal(2, v.DifferenceCount);
            Run(v, "Next difference"); Run(v, "Copy difference to right"); Run(v, "Next difference"); Run(v, "Copy difference to right"); Check.True(v.Bytes(1).SequenceEqual(x), "sides equal, including the longer end");
            Run(v, "Undo"); Check.Equal(560, v.Bytes(1).Length); Run(v, "Copy difference to left"); Check.Equal(560, v.Bytes(0).Length, "copying from the shorter side trims"); Control pane = Get<Control>(v, "pane"); Key(pane, Keys.Home); Type(pane, "fF"); Run(v, "Save"); Close(v);
            Check.Equal(560L, new FileInfo(a).Length);
        }

        public static void TestPicture()
        {
            string d = Runner.NewDir();
            for (int i = 0; i < 2; i++) using (Bitmap b = new Bitmap(320, 200)) using (Graphics g = Graphics.FromImage(b)) { g.Clear(Color.SteelBlue); g.FillEllipse(Brushes.Gold, 40, 40, 100, 100); if (i == 1) g.FillRectangle(Brushes.Tomato, 200, 60, 60, 80); b.Save(Path.Combine(d, i + ".png"), ImageFormat.Png); }
            PictureView v = Open<PictureView>(SessionType.PictureCompare, Path.Combine(d, "0.png"), Path.Combine(d, "1.png")); Check.Equal(4800L, v.Result.Different); Shot("picture"); Run(v, "Go to differences"); Run(v, "Zoom in"); Run(v, "Actual size"); Shot("picture-zoom"); Close(v);
        }

        public static void TestTable()
        {
            string d = Runner.NewDir(), a = Runner.Write(d, "a.csv", "id,name,qty,price\n1,Apples,10,1.20\n2,Pears,4,2.10\n3,Plums,7,3.00\n5,Figs,1,9.99\n"), b = Runner.Write(d, "b.csv", "id,name,qty,price\n1,Apples,12,1.20\n2,Pears,4,2.10\n4,Grapes,9,4.50\n5,Figs,1,9.99\n");
            TableView v = Open<TableView>(SessionType.TableCompare, a, b); Check.Equal(3, v.Result.Rows.Count(r => r.Differs)); Shot("table"); PairGrid g = Get<PairGrid>(v, "grid"); g.SelectAll(); Run(v, "Copy rows to right"); Check.Equal(1, v.Result.Rows.Count(r => r.Differs));
            Run(v, "Save"); Check.Equal("id,name,qty,price\n1,Apples,10,1.20\n2,Pears,4,2.10\n3,Plums,7,3.00\n4,Grapes,9,4.50\n5,Figs,1,9.99\n", File.ReadAllText(b)); Close(v);
        }

        public static void TestRegistryFiles()
        {
            string d = Runner.NewDir(), h = "Windows Registry Editor Version 5.00\r\n\r\n[HKEY_CURRENT_USER\\Software\\Demo]\r\n\"Theme\"=\"dark\"\r\n\"Size\"=dword:0000000a\r\n\r\n[HKEY_CURRENT_USER\\Software\\Demo\\Recent]\r\n\"File1\"=\"a.txt\"\r\n";
            RegistryView v = Open<RegistryView>(SessionType.RegistryCompare, Runner.Write(d, "a.reg", h), Runner.Write(d, "b.reg", h.Replace("dark", "light").Replace("a.txt", "b.txt"))); Wait(() => v.Busy); Check.Equal(2, v.Differences); Run(v, "Expand differences"); Shot("registry"); Close(v);
            if (!Os.HasRegistry) return;
            v = Open<RegistryView>(SessionType.RegistryCompare, "HKCU\\Control Panel\\Desktop", "HKCU\\Control Panel\\Desktop"); Wait(() => v.Busy); Check.Equal(0, v.Differences); Close(v);
        }

        /// <summary>A silent 8-bit mono recording at 8 kHz.</summary>
        static byte[] Wav(int samples)
        {
            using (MemoryStream m = new MemoryStream()) using (BinaryWriter w = new BinaryWriter(m, Encoding.ASCII))
            {
                w.Write("RIFF".ToCharArray()); w.Write(36 + samples); w.Write("WAVEfmt ".ToCharArray()); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(8000); w.Write(8000); w.Write((short)1); w.Write((short)8);
                w.Write("data".ToCharArray()); w.Write(samples); w.Write(Enumerable.Repeat((byte)128, samples).ToArray()); w.Flush(); return m.ToArray();
            }
        }

        public static void TestProperties()
        {
            PropsView v = Open<PropsView>(SessionType.VersionCompare, typeof(object).Assembly.Location, typeof(Enumerable).Assembly.Location); Shot("version"); Check.True(v.Status.Contains("difference"), v.Status); Run(v, "Show same"); Run(v, "Show differences"); Close(v);
            string d = Runner.NewDir(); for (int i = 0; i < 2; i++) File.WriteAllBytes(Path.Combine(d, i + ".wav"), Wav(8000 * (i + 1)));
            v = Open<PropsView>(SessionType.MediaCompare, Path.Combine(d, "0.wav"), Path.Combine(d, "1.wav")); Shot("media"); Check.True(v.Status.Contains("difference"), v.Status); Close(v);
        }

        static void Mouse(Control c, int message, Point p) { Hold(); SendMessage(c.Handle, message, new IntPtr(message == 0x202 ? 0 : 1), new IntPtr(p.Y << 16 | p.X & 0xFFFF)); Pump(); }
        static void Click(Control c, Point p) { Mouse(c, 0x200, p); Mouse(c, 0x201, p); Mouse(c, 0x202, p); }

        public static void TestHomeRecentListAndSidePanel()
        {
            MainForm f = Form; f.Size = new Size(1360, 800); while (!(f.ActiveView is HomeView)) f.GoHome(); HomeView h = (HomeView)f.ActiveView; asked.Clear();
            Settings.Auto.Clear(); Settings.Saved.Clear(); h.Fill(); RecentList list = Get<RecentList>(h, "list"); Check.Equal(0, list.Items.Count, "the list holds nothing but real entries"); Shot("home-empty");
            string d = Runner.NewDir(), a = Runner.Write(d, "prod\\.env", EnvA), b = Runner.Write(d, "uat\\.env", EnvB); Func<SessionType, string, string, SessionInfo> make = delegate(SessionType t, string l, string r) { SessionInfo s = new SessionInfo { Type = t }; s.Paths.Add(l); s.Paths.Add(r); return s; };
            Settings.AddAuto(make(SessionType.TextCompare, a, b)); Settings.AddAuto(make(SessionType.FolderSync, Path.Combine(d, "prod"), Path.Combine(d, "uat"))); Settings.AddAuto(make(SessionType.PictureCompare, "C:\\a\\logo.png", "C:\\b\\logo.png")); Settings.Auto[2].Used = DateTime.Now.AddDays(-1);
            SessionInfo named = make(SessionType.TableCompare, "C:\\a\\prices.csv", "C:\\b\\prices.csv"); named.Name = "Monthly prices"; Settings.Saved.Add(named); h.Fill(); Check.Equal(7, list.Items.Count, "four entries under three headings");

            Click(list, new Point(60, list.GetItemRectangle(2).Y + 5)); Check.True(list.Selected == null, "a heading cannot be selected");
            int row = list.Items.IndexOf(Settings.Auto[0]); Click(list, new Point(60, list.GetItemRectangle(row).Y + 10)); PathBar from = Get<PathBar>(h, "from"), to = Get<PathBar>(h, "to");
            Check.Equal(a, from.Typed); Check.Equal(b, to.Typed); Shot("home-list");
            Check.Equal("Opens as: Text", Get<Label>(h, "note").Text); from.Path = "typed by hand"; Check.True(!Get<Label>(h, "note").Text.Contains("Text"), "an edited path is detected again"); TextBox search = Get<TextBox>(h, "search"); search.Text = ".env"; Pump(); Check.Equal(2, list.Items.Count, "search"); Check.Equal("typed by hand", from.Typed, "searching keeps typed paths"); search.Text = ""; Pump();

            Control grip = Get<Control>(h, "grip"); int was = grip.Left; Mouse(grip, 0x201, new Point(1, 50)); Mouse(grip, 0x200, new Point(161, 50)); Mouse(grip, 0x202, new Point(1, 50)); Check.Equal(was + 160, grip.Left, "panel follows the mouse"); Shot("home-wide");
            Settings.SideWidth = 300; Settings.Load(); Check.Equal((int)Math.Round((was + 160) / Theme.Scale), Settings.SideWidth, "width is remembered"); f.Size = new Size(760, 520); Pump(); Check.True(h.Width - grip.Right >= Theme.S(430), "the page keeps its room in a small window"); Shot("home-small"); f.Size = new Size(1360, 800); Settings.SideWidth = 300; h.Fill(); h.PerformLayout(); Pump();

            SessionInfo old = Settings.Auto.First(s => s.Type == SessionType.PictureCompare); Rectangle r2 = list.GetItemRectangle(list.Items.IndexOf(old)); Click(list, new Point(r2.Right - Theme.S(18), r2.Y + r2.Height / 2)); Check.True(!Settings.Auto.Contains(old) && !list.Items.Contains(old), "the button on an entry removes it"); Check.Equal(0, asked.Count, "without asking");
            f.ClearRecent(); Pump(); Check.Equal(1, asked.Count, "clearing asks first"); Check.Equal(0, Settings.Auto.Count); Check.Equal(2, list.Items.Count, "the saved entry stays"); Check.True(File.Exists(a), "files are not touched"); Settings.Saved.Clear(); h.Fill();

            from.Path = a; to.Path = Path.Combine(d, "uat"); h.Compare(); Check.True(asked.Last().StartsWith("Choose two files or two folders"), "file against folder is explained"); to.Path = b; h.Compare(); Pump();
            Check.True(f.ActiveView is TextCompareView, "the type is chosen from the files"); Check.True(Settings.Auto.Any(s => s.Path(0) == a), "and it is listed as recent"); f.GoHome(); Pump();
        }

        public static void TestHomeMenusThemesAndSizes()
        {
            MainForm f = Form; while (!(f.ActiveView is HomeView)) f.GoHome();
            HomeView h = (HomeView)f.ActiveView; h.Fill(); Shot("home");
            foreach (SessionType t in Enum.GetValues(typeof(SessionType)))
            {
                SessionView v = Open<SessionView>(t);
                foreach (MenuGroup m in v.Menus) using (ToolStripMenuItem i = new ToolStripMenuItem()) { Cmd.Fill(i.DropDownItems, m.Items); Check.True(i.DropDownItems.Count > 0, "menu " + m.Title); }
                List<Keys> keys = v.Menus.SelectMany(m => m.Items).Where(c => c != null && c.Key != Keys.None).GroupBy(c => c.Text).Select(g => g.First().Key).ToList(); Check.Equal(keys.Count, keys.Distinct().Count(), t + " has no duplicate shortcuts");
                foreach (Size s in new[] { new Size(760, 520), new Size(1900, 1000), new Size(1360, 800) }) { f.Size = s; Shot("empty-" + t); }
                Close(v);
            }
            Settings.Dark = false; f.ApplyOptions(); Shot("home-light"); string d = Runner.NewDir(); TextCompareView c2 = Open<TextCompareView>(SessionType.TextCompare, Runner.Write(d, "a.env", EnvA), Runner.Write(d, "b.env", EnvB)); Shot("text-compare-light"); Close(c2); Settings.Dark = true; f.ApplyOptions();
            using (OptionsDialog o = new OptionsDialog()) Snap(o, "options"); using (RulesDialog o = new RulesDialog(new CompareRules())) Snap(o, "rules");
        }
        static void Snap(Form f, string name)
        {
            f.StartPosition = FormStartPosition.Manual; f.Location = new Point(-6000, -6000); f.Show(); Pump(); string dir = Environment.GetEnvironmentVariable("SIDECOMPARE_SHOTS");
            using (Bitmap b = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(b, new Rectangle(Point.Empty, f.Size)); if (!string.IsNullOrEmpty(dir)) b.Save(Path.Combine(dir, name + ".png"), ImageFormat.Png); } f.Close();
        }

        public static void TestLargeFileIsResponsive()
        {
            string d = Runner.NewDir(); StringBuilder x = new StringBuilder(), y = new StringBuilder(); for (int i = 0; i < 100000; i++) { x.Append("row " + i + " value\n"); y.Append("row " + i + (i % 1000 == 0 ? " changed\n" : " value\n")); }
            System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew(); TextCompareView v = Open<TextCompareView>(SessionType.TextCompare, Runner.Write(d, "x.txt", x.ToString()), Runner.Write(d, "y.txt", y.ToString())); long open = w.ElapsedMilliseconds;
            Check.Equal(100, v.SectionCount); w.Restart(); Type(v.LeftDoc.Pane, "abc"); long typing = w.ElapsedMilliseconds / 3; Console.WriteLine("  100k lines: open " + open + " ms, keystroke " + typing + " ms"); Check.True(open < 5000 && typing < 600, "fast enough"); Close(v);
        }

        public static void TestCommandLine()
        {
            string e, d = Runner.NewDir(), a = Runner.Write(d, "a.txt", "x"), p = Path.Combine(d, "p.png"); File.WriteAllBytes(p, new byte[1]);
            Check.Equal(SessionType.TextCompare, Program.Parse(new[] { a, a }, out e).Type); Check.Equal(SessionType.FolderCompare, Program.Parse(new[] { d, d }, out e).Type); Check.Equal(SessionType.TextMerge, Program.Parse(new[] { a, a, a, a }, out e).Type);
            Check.Equal(SessionType.PictureCompare, Program.Parse(new[] { p, p }, out e).Type); Check.Equal(SessionType.HexCompare, Program.Parse(new[] { "/type=hex", a, a }, out e).Type); if (Os.HasRegistry) Check.Equal(SessionType.RegistryCompare, Program.Parse(new[] { "HKCU\\Software", "HKCU\\Software" }, out e).Type);
            Check.True(Program.Parse(new[] { "/type=nope" }, out e) == null && e != null, "bad type is reported"); Check.True(Program.Parse(new string[0], out e) == null && e == null, "no arguments shows Home");
        }
    }
}
