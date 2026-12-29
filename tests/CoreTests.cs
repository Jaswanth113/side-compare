using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace SideCompare.Tests
{
    public static class CoreTests
    {
        static int Lcs(int[] a, int[] b)
        {
            int[,] t = new int[a.Length + 1, b.Length + 1];
            for (int i = a.Length - 1; i >= 0; i--) for (int j = b.Length - 1; j >= 0; j--)
                t[i, j] = a[i] == b[j] ? t[i + 1, j + 1] + 1 : Math.Max(t[i + 1, j], t[i, j + 1]);
            return t[0, 0];
        }

        static int CheckValid(int[] a, int[] b, bool[] ca, bool[] cb)
        {
            List<int> x = new List<int>(), y = new List<int>();
            for (int i = 0; i < a.Length; i++) if (!ca[i]) x.Add(a[i]);
            for (int i = 0; i < b.Length; i++) if (!cb[i]) y.Add(b[i]);
            Check.True(x.SequenceEqual(y), "matched items are equal");
            return x.Count;
        }

        public static void TestSessionTitles()
        {
            Func<string, string, string> title = delegate(string l, string r) { SessionInfo x = new SessionInfo { Type = SessionType.TextCompare }; x.Paths.Add(l); x.Paths.Add(r); return x.Title; };
            Check.Equal("prod\\.env \u2194 uat\\.env", title("C:\\app\\prod\\.env", "C:\\app\\uat\\.env"));
            Check.Equal("prod\\\u2026\\.env \u2194 uat\\\u2026\\.env", title("C:\\prod\\cfg\\.env", "C:\\uat\\cfg\\.env"));
            Check.Equal("a.txt \u2194 b.txt", title("C:\\x\\a.txt", "C:\\y\\b.txt")); Check.Equal("a.txt", title("C:\\x\\a.txt", "C:\\x\\a.txt")); Check.Equal("a.txt", title("C:\\x\\a.txt", "")); Check.Equal("Text", title("", ""));
        }

        public static void TestDiffIsMinimalAgainstBruteForce()
        {
            Random r = new Random(1);
            for (int n = 0; n < 20000; n++)
            {
                int k = r.Next(1, 7);
                int[] a = new int[r.Next(0, 14)], b = new int[r.Next(0, 14)];
                for (int i = 0; i < a.Length; i++) a[i] = r.Next(k);
                for (int i = 0; i < b.Length; i++) b[i] = r.Next(k);
                bool[] ca, cb; Diff.Compute(a, b, out ca, out cb);
                Check.Equal(Lcs(a, b), CheckValid(a, b, ca, cb), "LCS length");
            }
        }

        public static void TestDiffLargeWorstCaseIsFastAndValid()
        {
            Random r = new Random(2);
            int[] a = new int[60000], b = new int[60000];
            for (int i = 0; i < a.Length; i++) { a[i] = r.Next(500); b[i] = r.Next(500); }
            System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
            bool[] ca, cb; Diff.Compute(a, b, out ca, out cb);
            CheckValid(a, b, ca, cb);
            Check.True(w.ElapsedMilliseconds < 8000, "random 60k lines in under 8 s, took " + w.ElapsedMilliseconds + " ms");
        }

        public static void TestAlignCoversEveryLineOnceInOrder()
        {
            Random r = new Random(3);
            string[] words = { "alpha=1", "alpha=2", "beta=1", "", "  beta=1", "gamma: x", "delta" };
            for (int n = 0; n < 3000; n++)
            {
                List<string> a = new List<string>(), b = new List<string>();
                for (int i = r.Next(12); i > 0; i--) a.Add(words[r.Next(words.Length)]);
                for (int i = r.Next(12); i > 0; i--) b.Add(words[r.Next(words.Length)]);
                int l = 0, q = 0;
                foreach (DiffRow d in LineAligner.Align(a, b, new CompareRules()))
                {
                    if (d.L >= 0) Check.Equal(l++, d.L); if (d.R >= 0) Check.Equal(q++, d.R);
                    if (d.Kind == RowKind.Same) Check.Equal(a[d.L], b[d.R]);
                    Check.True(d.L >= 0 || d.R >= 0, "row has a side");
                }
                Check.Equal(a.Count, l); Check.Equal(b.Count, q);
            }
        }

        public static void TestEnvKeysAlign()
        {
            string[] a = { "HOST=a", "PORT=1", "TOKEN=xyz" }, b = { "HOST=b", "DEBUG=true", "PORT=2", "TOKEN=qqq" };
            List<DiffRow> rows = LineAligner.Align(a, b, new CompareRules());
            Check.True(rows.Any(d => d.L == 1 && d.R == 2), "PORT aligned");
            Check.True(rows.Any(d => d.L == 2 && d.R == 3), "TOKEN aligned");
            Check.True(rows.Any(d => d.L == -1 && d.R == 1 && d.Kind == RowKind.RightOnly), "DEBUG is right only");
        }

        public static void TestRules()
        {
            CompareRules r = new CompareRules();
            Check.Equal("a  b", r.Normalize("  a  b "));
            r.IgnoreInner = true; Check.Equal("ab", r.Normalize(" a  b "));
            r.IgnoreLeading = false; r.IgnoreTrailing = false; Check.Equal(" ab ", r.Normalize(" a  b "));
            r.IgnoreCase = true; r.Pattern = "#.*$"; Check.Equal("X", r.Normalize("x#note"));
            CompareRules p = CompareRules.Parse(r.Serialize());
            Check.Equal(r.Serialize(), p.Serialize());
            bool threw = false; try { r.Pattern = "("; } catch (ArgumentException) { threw = true; }
            Check.True(threw && r.Pattern == "#.*$", "invalid pattern rejected and the old one kept");
        }

        public static void TestInlineDiff()
        {
            List<Span> a, b;
            InlineDiff.Compute("PORT=8080", "PORT=9090", false, out a, out b);
            Check.True(a.Count >= 1 && a[0].Start == 5 && b[0].Start == 5, "difference starts after the name");
            InlineDiff.Compute("same", "same", false, out a, out b); Check.Equal(0, a.Count + b.Count);
            InlineDiff.Compute("ab", "aXb", false, out a, out b); Check.True(a.Count == 0 && b.Count == 1 && b[0].Length == 1, "insertion only");
        }

        public static void TestDocRoundTripKeepsMixedEndings()
        {
            foreach (string s in new[] { "", "a", "a\n", "a\r\nb\nc\rd", "\r\n\r\n", "x\n\n" })
            {
                TextDoc d = new TextDoc(); d.SetText(s);
                Check.Equal(s, d.GetText());
            }
        }

        public static void TestDocRandomEditsUndoRedo()
        {
            Random r = new Random(4);
            string[] bits = { "x", "hello", "\n", "a\nb", "", "\r\nq\r\n", "é漢😀" };
            for (int n = 0; n < 400; n++)
            {
                TextDoc d = new TextDoc(); d.SetText("one\ntwo\r\nthree\nfour");
                List<string> states = new List<string> { d.GetText() };
                for (int i = 0; i < 15; i++)
                {
                    int l1 = r.Next(d.Count), l2 = r.Next(d.Count);
                    Pos a = new Pos(l1, r.Next(d[l1].Length + 1)), b = new Pos(l2, r.Next(d[l2].Length + 1));
                    if (r.Next(4) == 0)
                    {
                        int at = r.Next(d.Count), cnt = r.Next(d.Count - at + 1);
                        d.ReplaceLines(at, cnt, new[] { new Line("ins", Eol.Lf) }.Take(r.Next(2)).ToList(), a, a);
                    }
                    else d.Replace(a, b, bits[r.Next(bits.Length)], a);
                    states.Add(d.GetText());
                    for (int k = 0; k < d.Count; k++) Check.Equal(k == d.Count - 1, d.GetLine(k).End == Eol.None, "only the last line has no ending");
                }
                for (int i = states.Count - 2; i >= 0; i--) { d.Undo(); Check.Equal(states[i], d.GetText(), "undo"); }
                Check.True(!d.Modified && !d.CanUndo, "unmodified after undoing everything");
                for (int i = 1; i < states.Count; i++) { d.Redo(); Check.Equal(states[i], d.GetText(), "redo"); }
            }
        }

        public static void TestTypingMergesIntoOneUndo()
        {
            TextDoc d = new TextDoc(); d.SetText("ab");
            Pos p = new Pos(0, 1);
            foreach (char c in "xyz") p = d.Replace(p, p, c.ToString(), p, true);
            Check.Equal("axyzb", d.GetText()); d.Undo(); Check.Equal("ab", d.GetText());
        }

        public static void TestEncodingsRoundTripBytes()
        {
            string dir = Runner.NewDir(), p = Path.Combine(dir, "f.txt");
            List<byte[]> samples = new List<byte[]>
            {
                Encoding.UTF8.GetBytes("héllo\n"), new byte[] { 0xEF, 0xBB, 0xBF, 65, 10 }, new byte[] { 0xFF, 0xFE, 65, 0, 10, 0 },
                new byte[] { 0xFE, 0xFF, 0, 65, 0, 10 }, new byte[] { 0x63, 0x61, 0x66, 0xE9, 0x81, 0x8D, 10 }, new byte[0]
            };
            foreach (byte[] s in samples)
            {
                File.WriteAllBytes(p, s);
                TextDoc d = new TextDoc(); d.Load(p); d.Save(p, false);
                Check.True(File.ReadAllBytes(p).SequenceEqual(s), "bytes unchanged for " + d.Encoding.Name);
            }
        }

        public static void TestSaveHiddenFileAndBackup()
        {
            string p = Runner.Write(Runner.NewDir(), ".env", "A=1\nB=2\n");
            File.SetAttributes(p, FileAttributes.Hidden);
            TextDoc d = new TextDoc(); d.Load(p);
            d.Replace(new Pos(1, 0), new Pos(1, 3), "", new Pos());
            Check.True(d.Modified, "modified"); d.Save(p, true);
            Check.True(!d.Modified, "clean after saving");
            Check.Equal("A=1\n\n", File.ReadAllText(p)); Check.Equal("A=1\nB=2\n", File.ReadAllText(p + ".bak"));
            Check.True((File.GetAttributes(p) & FileAttributes.Hidden) != 0, "still hidden");
        }

        static string Resolve(List<Chunk> plan, string[] l, string[] r)
        {
            List<string> o = new List<string>();
            foreach (Chunk c in plan)
            {
                if (c.Kind == ChunkKind.Conflict) o.Add("!");
                else if (c.Kind == ChunkKind.Right) o.AddRange(r.Skip(c.R0).Take(c.R1 - c.R0));
                else o.AddRange(l.Skip(c.L0).Take(c.L1 - c.L0));
            }
            return string.Join(",", o);
        }

        public static void TestMerge3()
        {
            string[] b = { "1", "2", "3", "4", "5" };
            Check.Equal("1,X,3,4,Y", Resolve(Merge3.Plan(new[] { "1", "X", "3", "4", "5" }, b, new[] { "1", "2", "3", "4", "Y" }), new[] { "1", "X", "3", "4", "5" }, new[] { "1", "2", "3", "4", "Y" }));
            string[] l = { "1", "L", "3", "4", "5" }, r = { "1", "R", "3", "5" };
            Check.Equal("1,!,3,5", Resolve(Merge3.Plan(l, b, r), l, r));
            string[] same = { "1", "Z", "3", "4", "5" };
            Check.Equal("1,Z,3,4,5", Resolve(Merge3.Plan(same, b, same), same, same));
            Check.Equal("1,!,3,!,5", Resolve(Merge3.Plan(l, null, r), l, r).Replace("4,", ""), "no base");
        }

        public static void TestMerge3RandomCoversAllSides()
        {
            Random rnd = new Random(5);
            for (int n = 0; n < 5000; n++)
            {
                string[][] s = new string[3][];
                for (int k = 0; k < 3; k++) { s[k] = new string[rnd.Next(9)]; for (int i = 0; i < s[k].Length; i++) s[k][i] = ((char)('a' + rnd.Next(4))).ToString(); }
                int l = 0, b = 0, r = 0;
                foreach (Chunk c in Merge3.Plan(s[0], n % 3 == 0 ? null : s[1], s[2]))
                {
                    Check.Equal(l, c.L0); Check.Equal(r, c.R0); if (n % 3 != 0) Check.Equal(b, c.B0);
                    l = c.L1; b = c.B1; r = c.R1;
                    if (c.Kind == ChunkKind.Same || c.Kind == ChunkKind.Both) Check.True(s[0].Skip(c.L0).Take(c.L1 - c.L0).SequenceEqual(s[2].Skip(c.R0).Take(c.R1 - c.R0)), "same text");
                }
                Check.Equal(s[0].Length, l); Check.Equal(s[2].Length, r); if (n % 3 != 0) Check.Equal(s[1].Length, b);
            }
        }

        static Node ScanDirs(CompareMode mode, string filter, params string[] roots)
        {
            FolderScanner s = new FolderScanner(roots, mode, new NameFilter(filter), null, CancellationToken.None);
            Node n = s.Scan(); s.CompareContents(n); return n;
        }
        static Node Find(Node n, string rel) { foreach (Node f in n.Files()) if (f.Rel == rel.Replace('\\', Path.DirectorySeparatorChar)) return f; return null; }

        public static void TestFolderScan()
        {
            string a = Runner.NewDir(), b = Runner.NewDir();
            Runner.Write(a, "same.txt", "x"); Runner.Write(b, "same.txt", "x");
            Runner.Write(a, "diff.txt", "x"); Runner.Write(b, "diff.txt", "y");
            Runner.Write(a, "sub\\only.txt", "1"); Runner.Write(b, "node_modules\\z.js", "1");
            Runner.Write(a, "clash", "f"); Directory.CreateDirectory(Path.Combine(b, "clash"));
            Node n = ScanDirs(CompareMode.Contents, "-node_modules\\", a, b);
            Check.Equal(FileStatus.Same, Find(n, "same.txt").Status); Check.Equal(FileStatus.Different, Find(n, "diff.txt").Status);
            Check.Equal(FileStatus.Orphan, Find(n, "sub\\only.txt").Status); Check.Equal(FileStatus.Error, Find(n, "clash").Status);
            Check.True(n.Children.All(c => c.Name != "node_modules"), "excluded folder");
            Check.Equal(FileStatus.Error, n.Status);
        }

        public static void TestLongPaths()
        {
            string a = Runner.NewDir(), rel = string.Join("\\", Enumerable.Repeat(new string('d', 60), 5));
            Directory.CreateDirectory(FileIO.Long(Path.Combine(a, rel)));
            File.WriteAllText(FileIO.Long(Path.Combine(a, rel, "f.txt")), "deep");
            Node n = ScanDirs(CompareMode.Contents, "", a, a);
            Check.Equal(FileStatus.Same, n.Files().Single(f => !f.IsDir).Status);
            Directory.Delete((Path.DirectorySeparatorChar == '\\' ? @"\\?\" : "") + Path.Combine(a, new string('d', 60)), true);
        }

        public static void TestJunctionsAreNotFollowed()
        {
            string a = Runner.NewDir(); Runner.Write(a, "f.txt", "1");
#if DESKTOP
            if (OperatingSystem.IsWindows()) return;       // needs an administrator there
            Directory.CreateSymbolicLink(Path.Combine(a, "loop"), a);
#else
            System.Diagnostics.Process p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c mklink /J \"" + a + "\\loop\" \"" + a + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
            p.WaitForExit();
#endif
            Node n = ScanDirs(CompareMode.Contents, "", a, a);
            Node loop = n.Children.Single(c => c.Name == "loop");
            Check.True(loop.Sides[0].Value.IsLink && loop.Children.Count == 0, "junction listed but not entered");
            Directory.Delete(Path.Combine(a, "loop"));
        }

        public static void TestSyncPlan()
        {
            string a = Runner.NewDir(), b = Runner.NewDir();
            string p = Runner.Write(a, "new.txt", "1"), q = Runner.Write(b, "new.txt", "22");
            File.SetLastWriteTimeUtc(q, DateTime.UtcNow.AddHours(-1));
            Runner.Write(a, "l.txt", "1"); Runner.Write(b, "r.txt", "1");
            Node n = ScanDirs(CompareMode.Contents, "", a, b);
            Check.Equal(SyncAction.CopyRight, SyncPlan.For(Find(n, "new.txt"), SyncMode.UpdateBoth));
            Check.Equal(SyncAction.None, SyncPlan.For(Find(n, "new.txt"), SyncMode.UpdateLeft));
            Check.Equal(SyncAction.DeleteRight, SyncPlan.For(Find(n, "r.txt"), SyncMode.MirrorRight));
            Check.Equal(SyncAction.CopyLeft, SyncPlan.For(Find(n, "r.txt"), SyncMode.UpdateBoth));
            Check.Equal(SyncAction.DeleteLeft, SyncPlan.For(Find(n, "l.txt"), SyncMode.MirrorLeft));
            n.Error = "unreadable";
            Check.Equal(SyncAction.Conflict, SyncPlan.For(Find(n, "r.txt"), SyncMode.MirrorRight), "unreadable folder never causes deletes");
        }

        public static void TestFolderMergePlan()
        {
            string l = Runner.NewDir(), b = Runner.NewDir(), r = Runner.NewDir();
            Action<string, string, string, string> w = delegate(string f, string x, string y, string z) { if (x != null) Runner.Write(l, f, x); if (y != null) Runner.Write(b, f, y); if (z != null) Runner.Write(r, f, z); };
            w("left", "2", "1", "1"); w("right", "1", "1", "2"); w("both", "2", "1", "3"); w("same", "1", "1", "1");
            w("dell", null, "1", "1"); w("delmod", null, "1", "2"); w("addl", "1", null, null); w("gone", null, "1", null);
            FolderScanner s = new FolderScanner(new[] { l, b, r }, CompareMode.Contents, new NameFilter(""), null, CancellationToken.None);
            Node n = s.Scan();
            Func<string, MergeAction> f2 = delegate(string f) { Node x = Find(n, f); return FolderMergePlan.For(x, true, (i, j) => s.SameFile(x, i, j)); };
            Check.Equal(MergeAction.TakeLeft, f2("left")); Check.Equal(MergeAction.TakeRight, f2("right")); Check.Equal(MergeAction.Combine, f2("both"));
            Check.Equal(MergeAction.Unchanged, f2("same")); Check.Equal(MergeAction.Delete, f2("dell")); Check.Equal(MergeAction.Conflict, f2("delmod"));
            Check.Equal(MergeAction.TakeLeft, f2("addl")); Check.Equal(MergeAction.Delete, f2("gone"));
        }

        public static void TestCopyOverReadOnlyKeepsTime()
        {
            string d = Runner.NewDir(), a = Runner.Write(d, "a", "new"), b = Runner.Write(d, "x\\b", "old");
            File.SetLastWriteTimeUtc(a, new DateTime(2020, 1, 2, 3, 4, 6, DateTimeKind.Utc)); File.SetAttributes(b, FileAttributes.ReadOnly);
            FileIO.CopyFile(a, b);
            Check.Equal("new", File.ReadAllText(b)); Check.Equal(File.GetLastWriteTimeUtc(a), File.GetLastWriteTimeUtc(b));
        }

        public static void TestCsvRoundTripAndEdit()
        {
            string s = "id,name\r\n1,\"a \"\"q\"\", b\"\r\n2,\"multi\nline\"\r\n";
            TableData t = TableData.Parse(s, true, null);
            Check.Equal(2, t.Rows.Count); Check.Equal("a \"q\", b", t.Rows[0].Cells[1]); Check.Equal("multi\nline", t.Rows[1].Cells[1]);
            Check.Equal(s, t.ToText());
            t.SetCell(t.Rows[1], 1, "x,y"); Check.Equal("id,name\r\n1,\"a \"\"q\"\", b\"\r\n2,\"x,y\"\r\n", t.ToText());
            Check.Equal('\t', TableData.Parse("a\tb\n1\t2", true, null).Delimiter); Check.Equal(';', TableData.Parse("a;b\n1,5;2\n", true, null).Delimiter);
            Check.Equal("a\n1", TableData.Parse("a\n1", true, null).ToText(), "no final newline added");
        }

        public static void TestTableCompare()
        {
            TableData l = TableData.Parse("id,v,w\n1,1.00,a\n2,5,b\n3,7,c\n", true, null), r = TableData.Parse("id,w,v\n3,c,7\n1,a,1.001\n4,d,9\n", true, null);
            TableCompare t = TableCompare.Run(l, r, null, 0.01, false);
            Check.Equal(1, t.Keys.Length); Check.Equal(4, t.Rows.Count); Check.Equal(2, t.Rows.Count(x => x.Differs), "differing rows");
            Check.Equal(3, TableCompare.Run(l, r, null, 0, false).Rows.Count(x => x.Differs));
            t = TableCompare.Run(TableData.Parse("k,v\na,1\na,2\n", true, null), TableData.Parse("k,v\na,2\n", true, null), null, 0, false);
            Check.Equal(0, t.Keys.Length); Check.True(t.Rows.Any(x => x.L == 1 && x.R == 0 && !x.Differs), "aligned by content");
        }

        public static void TestXlsx()
        {
            string p = Path.Combine(Runner.NewDir(), "a.xlsx");
            using (ZipArchive z = new ZipArchive(File.Create(p), ZipArchiveMode.Create))
            {
                Action<string, string> add = delegate(string n, string x) { using (StreamWriter w = new StreamWriter(z.CreateEntry(n).Open())) w.Write(x); };
                string m = "xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"";
                add("xl/workbook.xml", "<workbook " + m + " xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"S\" sheetId=\"1\" r:id=\"r1\"/></sheets></workbook>");
                add("xl/_rels/workbook.xml.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"r1\" Target=\"worksheets/sheet1.xml\"/></Relationships>");
                add("xl/sharedStrings.xml", "<sst " + m + "><si><t>name</t></si><si><r><t>ri</t></r><r><t>ch</t></r></si></sst>");
                add("xl/styles.xml", "<styleSheet " + m + "><cellXfs><xf numFmtId=\"0\"/><xf numFmtId=\"14\"/></cellXfs></styleSheet>");
                add("xl/worksheets/sheet1.xml", "<worksheet " + m + "><sheetData><row r=\"1\"><c r=\"A1\" t=\"s\"><v>0</v></c><c r=\"C1\" t=\"inlineStr\"><is><t>d</t></is></c></row><row r=\"2\"><c r=\"A2\" t=\"s\"><v>1</v></c><c r=\"C2\" s=\"1\"><v>44562</v></c></row></sheetData></worksheet>");
            }
            TableData t = TableData.Load(p, true, null);
            Check.Equal("name", t.Header[0]); Check.Equal("d", t.Header[2]); Check.Equal("rich", t.Rows[0].Cells[0]); Check.Equal("2022-01-01", t.Rows[0].Cells[2]);
        }

        public static void TestRegFileRoundTrip()
        {
            RegKeyData k = new RegKeyData { Name = "T" };
            k.Values[""] = new RegValue { Kind = RegistryValueKind.String, Data = "def" };
            k.Values["s\"x\\"] = new RegValue { Kind = RegistryValueKind.String, Data = "C:\\p \"q\"" };
            k.Values["d"] = new RegValue { Kind = RegistryValueKind.DWord, Data = -1 };
            k.Values["q"] = new RegValue { Kind = RegistryValueKind.QWord, Data = 5L };
            k.Values["e"] = new RegValue { Kind = RegistryValueKind.ExpandString, Data = "%PATH%" };
            k.Values["m"] = new RegValue { Kind = RegistryValueKind.MultiString, Data = new[] { "a", "b" } };
            k.Values["b"] = new RegValue { Kind = RegistryValueKind.Binary, Data = new byte[] { 1, 255 } };
            k.Keys["sub"] = new RegKeyData { Name = "sub" }; k.Keys["sub"].Values["v"] = new RegValue { Kind = RegistryValueKind.String, Data = "1" };
            RegSource s = new RegSource(); s.ParseFile(RegSource.Export(k, "HKEY_CURRENT_USER\\Software\\T"));
            Check.Equal("HKEY_CURRENT_USER\\Software\\T", s.RootName);
            foreach (KeyValuePair<string, RegValue> v in k.Values) Check.True(v.Value.SameAs(s.Root.Values[v.Key]), "value " + v.Key);
            Check.True(s.Root.Keys["sub"].Values.ContainsKey("v"), "subkey");
            s.ParseFile("Windows Registry Editor Version 5.00\n\n[HKEY_CURRENT_USER\\A]\n\"h\"=hex:01,\\\n  02,03\n");
            Check.Equal(3, ((byte[])s.Root.Values["h"].Data).Length, "continued hex");
        }

        public static void TestRegistryLive()
        {
            if (!Os.HasRegistry) return;
            string key = "HKCU\\Software\\Side-CompareTest-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            try
            {
                RegSource.WriteValue(key + "\\sub", "n", new RegValue { Kind = RegistryValueKind.DWord, Data = 7 });
                RegSource s = RegSource.Load(key, CancellationToken.None);
                Check.Equal(7, (int)s.Root.Keys["sub"].Values["n"].Data);
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(key.Substring(5), false); }
        }

        public static void TestVersionAndMediaProps()
        {
            List<Prop> v = VersionProps.Read(typeof(object).Assembly.Location);
            Check.True(v.Any(p => p.Name == "Machine") && v.Any(p => p.Name == "Company"), "PE details");
            Check.True(VersionProps.Read(typeof(CoreTests).Assembly.Location).Any(p => p.Group == ".NET"), ".NET details");
            byte[] wav = new byte[44 + 8000];
            Encoding.ASCII.GetBytes("RIFF").CopyTo(wav, 0); BitConverter.GetBytes(wav.Length - 8).CopyTo(wav, 4); Encoding.ASCII.GetBytes("WAVEfmt ").CopyTo(wav, 8);
            BitConverter.GetBytes(16).CopyTo(wav, 16); wav[20] = 1; wav[22] = 1; BitConverter.GetBytes(8000).CopyTo(wav, 24); BitConverter.GetBytes(8000).CopyTo(wav, 28); wav[32] = 1; wav[34] = 8;
            Encoding.ASCII.GetBytes("data").CopyTo(wav, 36); BitConverter.GetBytes(8000).CopyTo(wav, 40);
            string d = Runner.NewDir(), a = Path.Combine(d, "a.wav"); File.WriteAllBytes(a, wav);
            List<Prop> m = MediaProps.Read(a);
            Check.True(m.Any(p => p.Group == "Audio"), "audio details: " + string.Join(", ", m.Select(p => p.Group + "/" + p.Name + "=" + p.Value)));
            byte[] audio = Enumerable.Range(0, 500).Select(i => (byte)i).ToArray(), tag = new byte[] { 73, 68, 51, 3, 0, 0, 0, 0, 0, 5, 1, 2, 3, 4, 5 };
            File.WriteAllBytes(Path.Combine(d, "1.mp3"), audio); File.WriteAllBytes(Path.Combine(d, "2.mp3"), tag.Concat(audio).ToArray());
            Check.Equal(MediaProps.MediaHash(Path.Combine(d, "1.mp3")), MediaProps.MediaHash(Path.Combine(d, "2.mp3")), "tags are excluded");
        }

        public static void TestPictureDiff()
        {
            using (Bitmap a = new Bitmap(10, 10, System.Drawing.Imaging.PixelFormat.Format32bppArgb)) using (Bitmap b = new Bitmap(12, 10, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(a)) g.Clear(Color.White); using (Graphics g = Graphics.FromImage(b)) g.Clear(Color.White);
                b.SetPixel(3, 4, Color.FromArgb(250, 255, 255)); b.SetPixel(5, 5, Color.Black);
                PictureDiff.Result r = PictureDiff.Compare(a, b, 10);
                Check.Equal(21L, r.Different, "one pixel plus the 2 extra columns"); Check.Equal(120L, r.Total); r.Image.Dispose();
                r = PictureDiff.Compare(a, a, 0); Check.Equal(0L, r.Different); r.Image.Dispose();
            }
        }

        public static void TestUnifiedPatchAppliesWithGit()
        {
            Random rnd = new Random(6);
            string d = Runner.NewDir();
            for (int n = 0; n < 12; n++)
            {
                List<string> a = new List<string>(); for (int i = 0; i < 60; i++) a.Add("line " + rnd.Next(20));
                List<string> b = new List<string>(a); for (int i = 0; i < 6; i++) { if (rnd.Next(2) == 0) b.RemoveAt(rnd.Next(b.Count)); else b.Insert(rnd.Next(b.Count), "new " + i); }
                string eol = n % 2 == 0 ? "\n" : "\r\n", x = string.Join(eol, a) + (n % 3 == 0 ? "" : eol), y = string.Join(eol, b) + (n % 4 == 0 ? "" : eol);
                TextDoc l = new TextDoc(), r = new TextDoc(); l.SetText(x); r.SetText(y);
                File.WriteAllText(Path.Combine(d, "f"), x); File.WriteAllText(Path.Combine(d, "p"), Report.Unified(l, r, "a/f", "b/f", 3));
                System.Diagnostics.Process p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("git", "-c core.autocrlf=false apply --whitespace=nowarn p") { WorkingDirectory = d, UseShellExecute = false, RedirectStandardError = true });
                string err = p.StandardError.ReadToEnd(); p.WaitForExit();
                Check.Equal(0, p.ExitCode, err); Check.Equal(y, File.ReadAllText(Path.Combine(d, "f")), "patched text " + n);
            }
        }

        public static void TestSettingsRoundTrip()
        {
            Settings.Saved.Clear(); Settings.Auto.Clear();
            SessionInfo s = new SessionInfo { Type = SessionType.TextCompare, Name = "mine" }; s.Paths.Add("a"); s.Paths.Add("b"); s.Options["k"] = "v";
            Settings.Saved.Add(s); Settings.AddAuto(s); Settings.AddAuto(s);
            Check.Equal(1, Settings.Auto.Count, "same target is stored once");
            Check.Equal<string>(null, Settings.Save()); Settings.Saved.Clear(); Settings.Auto.Clear(); Settings.Load();
            Check.Equal("mine", Settings.Saved[0].Name); Check.Equal("v", Settings.Saved[0].Get("k", "")); Check.Equal("a \u2194 b", Settings.Auto[0].Title);
            Settings.Remove(Settings.Saved[0]); Settings.Save(); Settings.Load(); Check.Equal(0, Settings.Saved.Count);
            Settings.Auto.Clear();
        }

        public static void TestClearedRecentStaysCleared()
        {
            Settings.Saved.Clear(); Settings.Auto.Clear(); string file = Path.Combine(Settings.Folder, "settings.xml");
            Func<string, SessionInfo> make = delegate(string p) { SessionInfo x = new SessionInfo { Type = SessionType.TextCompare }; x.Paths.Add(p); return x; };
            SessionInfo kept = make("kept"); kept.Name = "kept"; Settings.Saved.Add(kept); Settings.AddAuto(make("old")); Settings.Save(); string before = File.ReadAllText(file);
            Check.Equal<string>(null, Settings.ClearRecent()); Check.Equal(0, Settings.Auto.Count); Check.Equal(1, Settings.Saved.Count, "saved entries stay");
            // Another open window still has the old list and writes it back.
            File.WriteAllText(file, before); File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(5));
            Settings.AddAuto(make("new")); Settings.Save(); Settings.Auto.Clear(); Settings.Load();
            Check.True(!Settings.Auto.Any(s => s.Path(0) == "old"), "cleared entry does not return"); Check.Equal(1, Settings.Saved.Count);
            Settings.Saved.Clear(); Settings.Auto.Clear(); Settings.Save();
        }

        public static void TestRecycleRemovesFile()
        {
            string p = Runner.Write(Runner.NewDir(), "recycle-me.txt", "x");
            FileIO.Recycle(p); Check.True(!File.Exists(p), "file is gone");
        }
    }
}
