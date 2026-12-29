using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace SideCompare
{
    public sealed class TableRow
    {
        public string[] Cells;
        /// <summary>The original record text, written back unchanged unless the row is edited.</summary>
        public string Raw;
        public string Cell(int i) { return i >= 0 && i < Cells.Length ? Cells[i] : ""; }
    }

    public sealed class TableData
    {
        public string Path = "";
        public char Delimiter = ',';
        public bool HasHeader = true, ReadOnly, Modified;
        public string[] Header = new string[0];
        public List<TableRow> Rows = new List<TableRow>();
        public string SheetName;
        string headerRaw = "", newline = "\r\n";
        bool finalNewline = true;
        public TextEncoding Encoding = TextEncoding.Utf8;

        public static TableData Load(string path, bool hasHeader, char? delimiter)
        {
            string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            TableData t;
            if (ext == ".xlsx" || ext == ".xlsm") t = LoadXlsx(path, hasHeader);
            else
            {
                byte[] d = FileIO.ReadAll(path);
                TextEncoding enc = TextEncoding.Detect(d);
                t = Parse(enc.Decode(d), hasHeader, delimiter);
                t.Encoding = enc;
            }
            t.Path = path;
            return t;
        }

        public static TableData Parse(string text, bool hasHeader, char? delimiter)
        {
            TableData t = new TableData { HasHeader = hasHeader, Delimiter = delimiter ?? Sniff(text) };
            int p = 0;
            List<string> cells = new List<string>();
            StringBuilder sb = new StringBuilder();
            while (p < text.Length)
            {
                int start = p;
                cells.Clear();
                while (true)
                {
                    sb.Clear();
                    if (p < text.Length && text[p] == '"')
                    {
                        p++;
                        while (p < text.Length)
                        {
                            if (text[p] != '"') { sb.Append(text[p++]); continue; }
                            if (p + 1 < text.Length && text[p + 1] == '"') { sb.Append('"'); p += 2; continue; }
                            p++; break;
                        }
                    }
                    while (p < text.Length && text[p] != t.Delimiter && text[p] != '\r' && text[p] != '\n') sb.Append(text[p++]);
                    cells.Add(sb.ToString());
                    if (p < text.Length && text[p] == t.Delimiter) { p++; continue; }
                    break;
                }
                string raw = text.Substring(start, p - start);
                if (p < text.Length)
                {
                    string nl = text[p] == '\r' && p + 1 < text.Length && text[p + 1] == '\n' ? "\r\n" : text[p].ToString();
                    if (t.Rows.Count == 0 && t.headerRaw.Length == 0) t.newline = nl;
                    p += nl.Length;
                    t.finalNewline = p == text.Length;
                }
                else t.finalNewline = false;
                if (hasHeader && t.Header.Length == 0 && t.Rows.Count == 0) { t.Header = cells.ToArray(); t.headerRaw = raw; }
                else t.Rows.Add(new TableRow { Cells = cells.ToArray(), Raw = raw });
            }
            if (!hasHeader) t.NumberHeader();
            return t;
        }

        void NumberHeader()
        {
            int w = 0;
            foreach (TableRow r in Rows) w = Math.Max(w, r.Cells.Length);
            Header = new string[w];
            for (int i = 0; i < w; i++) Header[i] = "Column " + (i + 1);
        }

        static char Sniff(string text)
        {
            char best = ','; int bestScore = 0;
            foreach (char c in new char[] { ',', '\t', ';', '|' })
            {
                // Count the delimiter outside quotes on the first lines; consistent counts win.
                int lines = 0, n = 0, first = -1, agree = 0; bool q = false;
                for (int i = 0; i < text.Length && lines < 20; i++)
                {
                    if (text[i] == '"') q = !q;
                    else if (!q && text[i] == c) n++;
                    else if (!q && text[i] == '\n') { if (first < 0) first = n; if (n == first && n > 0) agree++; n = 0; lines++; }
                }
                if (lines == 0 || n > 0 && first < 0) { first = n; agree = n > 0 ? 1 : 0; }
                int score = agree * 100 + Math.Min(first, 50);
                if (agree > 0 && score > bestScore) { best = c; bestScore = score; }
            }
            return best;
        }

        public string Quote(string s)
        {
            return s.IndexOf(Delimiter) >= 0 || s.IndexOfAny(new char[] { '"', '\r', '\n' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        }

        public void SetCell(TableRow row, int col, string value)
        {
            if (col >= row.Cells.Length)
            {
                int old = row.Cells.Length;
                Array.Resize(ref row.Cells, col + 1);
                for (int i = old; i < col; i++) row.Cells[i] = "";
            }
            row.Cells[col] = value;
            string[] q = new string[row.Cells.Length];
            for (int i = 0; i < q.Length; i++) q[i] = Quote(row.Cells[i]);
            row.Raw = string.Join(Delimiter.ToString(), q);
            Modified = true;
        }

        public string ToText()
        {
            StringBuilder sb = new StringBuilder();
            List<string> records = new List<string>();
            if (HasHeader && (Header.Length > 0)) records.Add(headerRaw);
            foreach (TableRow r in Rows) records.Add(r.Raw);
            for (int i = 0; i < records.Count; i++)
            {
                sb.Append(records[i]);
                if (i < records.Count - 1 || finalNewline) sb.Append(newline);
            }
            return sb.ToString();
        }

        public void Save(string path, bool backup)
        {
            FileIO.WriteAll(path, Encoding.Encode(ToText()), backup);
            Path = path; Modified = false;
        }

        // ---- Excel workbooks (first sheet, values only) ----

        static readonly XNamespace M = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        static readonly XNamespace Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

        static TableData LoadXlsx(string path, bool hasHeader)
        {
            TableData t = new TableData { ReadOnly = true, HasHeader = hasHeader };
            using (FileStream f = FileIO.OpenRead(path))
            using (ZipArchive z = new ZipArchive(f, ZipArchiveMode.Read))
            {
                List<string> shared = new List<string>();
                XDocument ss = Part(z, "xl/sharedStrings.xml");
                if (ss != null) foreach (XElement si in ss.Root.Elements(M + "si")) shared.Add(RichText(si));

                HashSet<int> dateStyles = DateStyles(Part(z, "xl/styles.xml"));
                XDocument wb = Part(z, "xl/workbook.xml");
                if (wb == null) throw new InvalidDataException("This is not a valid Excel workbook.");
                XElement sheet = null;
                foreach (XElement e in wb.Root.Element(M + "sheets").Elements(M + "sheet")) { sheet = e; break; }
                if (sheet == null) throw new InvalidDataException("This workbook has no sheets.");
                t.SheetName = (string)sheet.Attribute("name");
                string target = "worksheets/sheet1.xml", id = (string)sheet.Attribute(Rel + "id");
                XDocument rels = Part(z, "xl/_rels/workbook.xml.rels");
                if (rels != null) foreach (XElement r in rels.Root.Elements()) if ((string)r.Attribute("Id") == id) target = (string)r.Attribute("Target");
                XDocument ws = Part(z, target.StartsWith("/") ? target.Substring(1) : "xl/" + target);
                if (ws == null) throw new InvalidDataException("The first sheet could not be read.");

                int expected = 1;
                foreach (XElement row in ws.Root.Element(M + "sheetData").Elements(M + "row"))
                {
                    int number = (int?)row.Attribute("r") ?? expected;
                    for (; expected < number && t.Rows.Count > 0; expected++) t.Rows.Add(new TableRow { Cells = new string[0], Raw = "" });
                    expected = number + 1;
                    List<string> cells = new List<string>();
                    foreach (XElement c in row.Elements(M + "c"))
                    {
                        int col = ColumnOf((string)c.Attribute("r"), cells.Count);
                        while (cells.Count < col) cells.Add("");
                        cells.Add(CellText(c, shared, dateStyles));
                    }
                    t.Rows.Add(new TableRow { Cells = cells.ToArray(), Raw = "" });
                }
            }
            if (hasHeader && t.Rows.Count > 0) { t.Header = t.Rows[0].Cells; t.Rows.RemoveAt(0); }
            else t.NumberHeader();
            return t;
        }

        static string RichText(XElement e)
        {
            StringBuilder sb = new StringBuilder();
            foreach (XElement x in e.Elements())
            {
                if (x.Name == M + "t") sb.Append(x.Value);
                else if (x.Name == M + "r") sb.Append((string)x.Element(M + "t"));
            }
            return sb.ToString();
        }

        static string CellText(XElement c, List<string> shared, HashSet<int> dates)
        {
            string type = (string)c.Attribute("t"), v = (string)c.Element(M + "v") ?? "";
            if (type == "inlineStr") { XElement i = c.Element(M + "is"); return i == null ? "" : RichText(i); }
            int n;
            if (type == "s") return int.TryParse(v, out n) && n >= 0 && n < shared.Count ? shared[n] : v;
            if (type == "b") return v == "1" ? "TRUE" : "FALSE";
            double d;
            if ((type == null || type == "n") && dates.Contains((int?)c.Attribute("s") ?? 0)
                && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && d >= 0 && d < 2958466)
            {
                DateTime dt = DateTime.FromOADate(d);
                return dt.ToString(d < 1 ? "HH:mm:ss" : dt.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            }
            return v;
        }

        static HashSet<int> DateStyles(XDocument styles)
        {
            HashSet<int> r = new HashSet<int>();
            if (styles == null) return r;
            HashSet<int> formats = new HashSet<int>();
            for (int i = 14; i <= 22; i++) formats.Add(i);
            for (int i = 45; i <= 47; i++) formats.Add(i);
            XElement custom = styles.Root.Element(M + "numFmts");
            if (custom != null) foreach (XElement f in custom.Elements())
            {
                string code = System.Text.RegularExpressions.Regex.Replace((string)f.Attribute("formatCode") ?? "", "\"[^\"]*\"|\\[[^\\]]*\\]|\\\\.", "").ToLowerInvariant();
                if (code.IndexOfAny(new char[] { 'y', 'd', 'h' }) >= 0) formats.Add((int)f.Attribute("numFmtId"));
            }
            XElement xfs = styles.Root.Element(M + "cellXfs");
            int n = 0;
            if (xfs != null) foreach (XElement x in xfs.Elements()) { if (formats.Contains((int?)x.Attribute("numFmtId") ?? 0)) r.Add(n); n++; }
            return r;
        }

        static int ColumnOf(string reference, int fallback)
        {
            if (reference == null) return fallback;
            int c = 0;
            foreach (char ch in reference) { if (ch < 'A' || ch > 'Z') break; c = c * 26 + ch - 'A' + 1; }
            return c == 0 ? fallback : Math.Max(fallback, c - 1);
        }

        static XDocument Part(ZipArchive z, string name)
        {
            ZipArchiveEntry e = z.GetEntry(name);
            if (e == null) return null;
            using (Stream s = e.Open()) return XDocument.Load(s);
        }
    }

    public struct TablePair { public int L, R; public bool Differs; }

    public sealed class TableCompare
    {
        public string[] Columns;
        public int[] LeftCol, RightCol;     // -1 where a side does not have the column
        public List<TablePair> Rows = new List<TablePair>();
        public int[] Keys;                  // indexes into Columns; empty when rows are aligned by content
        public double Tolerance;
        public bool IgnoreCase;

        /// <param name="keys">Column names that identify a row, or null to choose automatically.</param>
        public static TableCompare Run(TableData l, TableData r, IList<string> keys, double tolerance, bool ignoreCase)
        {
            TableCompare t = new TableCompare { Tolerance = tolerance, IgnoreCase = ignoreCase };
            t.MapColumns(l, r);
            t.Keys = keys == null ? t.GuessKeys(l, r) : t.FindKeys(keys);
            if (t.Keys.Length > 0) t.AlignByKey(l, r); else t.AlignByContent(l, r);
            return t;
        }

        void MapColumns(TableData l, TableData r)
        {
            List<string> names = new List<string>(); List<int> lc = new List<int>(), rc = new List<int>();
            bool[] used = new bool[r.Header.Length];
            for (int i = 0; i < l.Header.Length; i++)
            {
                int j = -1;
                for (int k = 0; k < r.Header.Length; k++)
                    if (!used[k] && string.Equals(l.Header[i].Trim(), r.Header[k].Trim(), StringComparison.OrdinalIgnoreCase)) { j = k; break; }
                if (j >= 0) used[j] = true;
                names.Add(l.Header[i]); lc.Add(i); rc.Add(j);
            }
            for (int k = 0; k < r.Header.Length; k++) if (!used[k]) { names.Add(r.Header[k]); lc.Add(-1); rc.Add(k); }
            Columns = names.ToArray(); LeftCol = lc.ToArray(); RightCol = rc.ToArray();
        }

        int[] FindKeys(IList<string> keys)
        {
            List<int> r = new List<int>();
            for (int i = 0; i < Columns.Length; i++) if (keys.Contains(Columns[i]) && LeftCol[i] >= 0 && RightCol[i] >= 0) r.Add(i);
            return r.ToArray();
        }

        // The first shared column is the key when it is filled in and unique on both sides.
        int[] GuessKeys(TableData l, TableData r)
        {
            if (Columns.Length < 2 || LeftCol[0] < 0 || RightCol[0] < 0 || l.Rows.Count == 0 || r.Rows.Count == 0) return new int[0];
            return Unique(l, LeftCol[0]) && Unique(r, RightCol[0]) ? new int[] { 0 } : new int[0];
        }

        static bool Unique(TableData t, int col)
        {
            HashSet<string> seen = new HashSet<string>();
            foreach (TableRow row in t.Rows) { string v = row.Cell(col).Trim(); if (v.Length == 0 || !seen.Add(v)) return false; }
            return true;
        }

        string Key(TableRow row, int[] map)
        {
            StringBuilder sb = new StringBuilder();
            foreach (int k in Keys) sb.Append(row.Cell(map[k]).Trim()).Append('\u0001');
            return IgnoreCase ? sb.ToString().ToUpperInvariant() : sb.ToString();
        }

        void AlignByKey(TableData l, TableData r)
        {
            Dictionary<string, Queue<int>> right = new Dictionary<string, Queue<int>>();
            for (int j = 0; j < r.Rows.Count; j++)
            {
                string k = Key(r.Rows[j], RightCol); Queue<int> q;
                if (!right.TryGetValue(k, out q)) right.Add(k, q = new Queue<int>());
                q.Enqueue(j);
            }
            int[] match = new int[l.Rows.Count];
            bool[] used = new bool[r.Rows.Count];
            for (int i = 0; i < match.Length; i++)
            {
                Queue<int> q;
                match[i] = right.TryGetValue(Key(l.Rows[i], LeftCol), out q) && q.Count > 0 ? q.Dequeue() : -1;
                if (match[i] >= 0) used[match[i]] = true;
            }
            // Right-only rows appear just after the matched row they follow in their own file.
            Dictionary<int, List<int>> after = new Dictionary<int, List<int>>();
            int anchor = -1;
            for (int j = 0; j < used.Length; j++)
            {
                if (used[j]) { anchor = j; continue; }
                List<int> list;
                if (!after.TryGetValue(anchor, out list)) after.Add(anchor, list = new List<int>());
                list.Add(j);
            }
            AddOrphans(after, -1);
            for (int i = 0; i < match.Length; i++)
            {
                AddPair(l, r, i, match[i]);
                if (match[i] >= 0) AddOrphans(after, match[i]);
            }
        }

        void AddOrphans(Dictionary<int, List<int>> after, int anchor)
        {
            List<int> list;
            if (after.TryGetValue(anchor, out list)) foreach (int j in list) Rows.Add(new TablePair { L = -1, R = j, Differs = true });
        }

        void AlignByContent(TableData l, TableData r)
        {
            CompareRules rules = new CompareRules { IgnoreCase = IgnoreCase };
            foreach (DiffRow d in LineAligner.Align(Lines(l, LeftCol), Lines(r, RightCol), rules)) AddPair(l, r, d.L, d.R);
        }

        List<string> Lines(TableData t, int[] map)
        {
            List<string> r = new List<string>(t.Rows.Count);
            foreach (TableRow row in t.Rows)
            {
                StringBuilder sb = new StringBuilder();
                for (int c = 0; c < map.Length; c++) if (LeftCol[c] >= 0 && RightCol[c] >= 0) sb.Append(row.Cell(map[c]).Trim()).Append('\u0001');
                r.Add(sb.ToString());
            }
            return r;
        }

        void AddPair(TableData l, TableData r, int i, int j)
        {
            bool d = i < 0 || j < 0;
            for (int c = 0; c < Columns.Length && !d; c++) d = CellDiffers(l.Rows[i], r.Rows[j], c);
            Rows.Add(new TablePair { L = i, R = j, Differs = d });
        }

        public bool CellDiffers(TableRow l, TableRow r, int col)
        {
            string a = l.Cell(LeftCol[col]).Trim(), b = r.Cell(RightCol[col]).Trim();
            if (string.Equals(a, b, IgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) return false;
            if (Tolerance <= 0) return true;
            double x, y;
            return !(double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out x)
                && double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out y) && Math.Abs(x - y) <= Tolerance);
        }
    }
}
