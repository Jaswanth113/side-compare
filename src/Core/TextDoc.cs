using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SideCompare
{
    public enum Eol : byte { None, Lf, CrLf, Cr }

    public sealed class Line
    {
        public readonly string Text;
        public readonly Eol End;
        public Line(string text, Eol end) { Text = text; End = end; }
        public Line With(Eol end) { return end == End ? this : new Line(Text, end); }
    }

    public struct Pos : IComparable<Pos>
    {
        public int Line, Col;
        public Pos(int line, int col) { Line = line; Col = col; }
        public int CompareTo(Pos o) { return Line != o.Line ? Line.CompareTo(o.Line) : Col.CompareTo(o.Col); }
        public static bool operator <(Pos a, Pos b) { return a.CompareTo(b) < 0; }
        public static bool operator >(Pos a, Pos b) { return a.CompareTo(b) > 0; }
        public static bool operator ==(Pos a, Pos b) { return a.CompareTo(b) == 0; }
        public static bool operator !=(Pos a, Pos b) { return a.CompareTo(b) != 0; }
        public override bool Equals(object o) { return o is Pos && (Pos)o == this; }
        public override int GetHashCode() { return Line * 397 ^ Col; }
    }

    /// <summary>A file's text encoding, including whether it starts with a byte order mark.</summary>
    public sealed class TextEncoding
    {
        public readonly string Name;
        public readonly Encoding Codec;
        public readonly byte[] Bom;
        TextEncoding(string name, Encoding codec, params byte[] bom) { Name = name; Codec = codec; Bom = bom; }

        public static readonly TextEncoding Utf8 = new TextEncoding("UTF-8", new UTF8Encoding(false, false));
        public static readonly TextEncoding Utf8Bom = new TextEncoding("UTF-8 BOM", new UTF8Encoding(false, false), 0xEF, 0xBB, 0xBF);
        public static readonly TextEncoding Utf16Le = new TextEncoding("UTF-16 LE", new UnicodeEncoding(false, false), 0xFF, 0xFE);
        public static readonly TextEncoding Utf16Be = new TextEncoding("UTF-16 BE", new UnicodeEncoding(true, false), 0xFE, 0xFF);
        public static readonly TextEncoding Ansi = new TextEncoding("ANSI", Os.Ansi);
        public static readonly TextEncoding Latin1 = new TextEncoding("Latin-1", Encoding.GetEncoding(28591));
        public static readonly TextEncoding[] All = { Utf8, Utf8Bom, Utf16Le, Utf16Be, Ansi, Latin1 };

        public static TextEncoding Detect(byte[] d)
        {
            if (Starts(d, Utf8Bom.Bom)) return Utf8Bom;
            if (Starts(d, Utf16Le.Bom)) return Utf16Le;
            if (Starts(d, Utf16Be.Bom)) return Utf16Be;
            try { new UTF8Encoding(false, true).GetCharCount(d); return Utf8; }
            catch (ArgumentException) { }
            // Prefer the system code page, but only if it can write the same bytes back.
            byte[] again = Ansi.Codec.GetBytes(Ansi.Codec.GetChars(d));
            return Same(again, d) ? Ansi : Latin1;
        }

        public string Decode(byte[] d)
        {
            int skip = Bom.Length > 0 && Starts(d, Bom) ? Bom.Length : 0;
            return Codec.GetString(d, skip, d.Length - skip);
        }

        public byte[] Encode(string s)
        {
            byte[] body = Codec.GetBytes(s);
            if (Bom.Length == 0) return body;
            byte[] all = new byte[Bom.Length + body.Length];
            Buffer.BlockCopy(Bom, 0, all, 0, Bom.Length);
            Buffer.BlockCopy(body, 0, all, Bom.Length, body.Length);
            return all;
        }

        public bool CanWrite(string s) { return Codec.GetString(Codec.GetBytes(s)) == s; }

        static bool Starts(byte[] d, byte[] p)
        {
            if (d.Length < p.Length) return false;
            for (int i = 0; i < p.Length; i++) if (d[i] != p[i]) return false;
            return true;
        }

        static bool Same(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }
    }

    /// <summary>
    /// Editable text. Each line keeps its own line ending, so saving never rewrites endings the
    /// user did not touch. Every change goes through ReplaceLines, which makes undo exact.
    /// </summary>
    public sealed class TextDoc
    {
        sealed class Edit
        {
            public int At; public Line[] Old, New; public Pos Before, After; public bool Typing; public int Group;
        }

        List<Line> lines = new List<Line>();
        readonly Stack<Edit> undo = new Stack<Edit>();
        readonly Stack<Edit> redo = new Stack<Edit>();
        int group, groupDepth;
        Edit savedAt;

        public string Path = "";
        public TextEncoding Encoding = TextEncoding.Utf8;
        /// <summary>What this system ends new lines with.</summary>
        public static readonly Eol Native = Environment.NewLine == "\n" ? Eol.Lf : Eol.CrLf;
        public Eol DefaultEol = Native;
        public DateTime FileTime;
        public long FileSize = -1;
        /// <summary>Raised with the first line, the number of lines removed and the number added.</summary>
        public event Action<int, int, int> Changed;

        public TextDoc() { lines.Add(new Line("", Eol.None)); Texts = new TextList(this); }

        public int Count { get { return lines.Count; } }
        public string this[int i] { get { return lines[i].Text; } }
        public Line GetLine(int i) { return lines[i]; }
        public readonly IList<string> Texts;
        public bool CanUndo { get { return undo.Count > 0; } }
        public bool CanRedo { get { return redo.Count > 0; } }
        public bool IsEmpty { get { return lines.Count == 1 && lines[0].Text.Length == 0; } }
        bool unsaved;
        public bool Modified { get { return unsaved || (undo.Count == 0 ? null : undo.Peek()) != savedAt; } }
        public Pos End { get { return new Pos(lines.Count - 1, lines[lines.Count - 1].Text.Length); } }

        public static List<Line> Split(string s)
        {
            List<Line> r = new List<Line>();
            int start = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c != '\n' && c != '\r') continue;
                Eol e = c == '\n' ? Eol.Lf : i + 1 < s.Length && s[i + 1] == '\n' ? Eol.CrLf : Eol.Cr;
                r.Add(new Line(s.Substring(start, i - start), e));
                if (e == Eol.CrLf) i++;
                start = i + 1;
            }
            r.Add(new Line(s.Substring(start), Eol.None));
            return r;
        }

        /// <summary>Joins lines into text. Lines before the last that have no ending get the given one.</summary>
        public static string Join(IList<Line> lines, Eol missing)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < lines.Count; i++)
            {
                sb.Append(lines[i].Text);
                if (i < lines.Count - 1) sb.Append(EolText(lines[i].End == Eol.None ? missing : lines[i].End));
            }
            return sb.ToString();
        }

        public static string EolText(Eol e)
        {
            return e == Eol.CrLf ? "\r\n" : e == Eol.Lf ? "\n" : e == Eol.Cr ? "\r" : "";
        }

        public void SetText(string text)
        {
            int old = lines.Count;
            lines = Split(text);
            DefaultEol = CommonEol();
            undo.Clear(); redo.Clear(); savedAt = null; unsaved = false;
            if (Changed != null) Changed(0, old, lines.Count);
        }

        Eol CommonEol()
        {
            int[] n = new int[4];
            foreach (Line l in lines) n[(int)l.End]++;
            if (n[1] + n[2] + n[3] == 0) return Native;
            return n[2] >= n[1] && n[2] >= n[3] ? Eol.CrLf : n[1] >= n[3] ? Eol.Lf : Eol.Cr;
        }

        public string EolName
        {
            get
            {
                bool lf = false, crlf = false, cr = false;
                foreach (Line l in lines) { lf |= l.End == Eol.Lf; crlf |= l.End == Eol.CrLf; cr |= l.End == Eol.Cr; }
                if ((lf ? 1 : 0) + (crlf ? 1 : 0) + (cr ? 1 : 0) > 1) return "Mixed";
                return lf ? "LF" : cr ? "CR" : crlf || DefaultEol == Eol.CrLf ? "CRLF" : DefaultEol == Eol.Lf ? "LF" : "CR";
            }
        }

        public string GetText()
        {
            StringBuilder sb = new StringBuilder();
            foreach (Line l in lines) sb.Append(l.Text).Append(EolText(l.End));
            return sb.ToString();
        }

        public string GetText(Pos a, Pos b)
        {
            if (b < a) { Pos t = a; a = b; b = t; }
            if (a.Line == b.Line) return lines[a.Line].Text.Substring(a.Col, b.Col - a.Col);
            StringBuilder sb = new StringBuilder();
            sb.Append(lines[a.Line].Text, a.Col, lines[a.Line].Text.Length - a.Col).Append(EolText(lines[a.Line].End));
            for (int i = a.Line + 1; i < b.Line; i++) sb.Append(lines[i].Text).Append(EolText(lines[i].End));
            return sb.Append(lines[b.Line].Text, 0, b.Col).ToString();
        }

        public Line[] GetLines(int at, int count) { return lines.GetRange(at, count).ToArray(); }

        // ---- editing ----

        /// <summary>Edits made between BeginGroup and EndGroup undo as one step.</summary>
        public void BeginGroup() { if (groupDepth++ == 0) group++; }
        public void EndGroup() { groupDepth--; }

        public void ReplaceLines(int at, int remove, IList<Line> add, Pos before, Pos after, bool typing = false)
        {
            List<Line> neu = new List<Line>(add);
            // Only the final line may lack a line ending, so the line before the edit joins in when needed.
            bool atEnd = at + remove == lines.Count;
            if (at > 0 && (atEnd && neu.Count == 0 || lines[at - 1].End == Eol.None))
            {
                at--; remove++;
                neu.Insert(0, lines[at]);
            }
            if (atEnd && neu.Count == 0) neu.Add(new Line("", Eol.None));
            for (int i = 0; i < neu.Count; i++)
            {
                bool last = atEnd && i == neu.Count - 1;
                if (last) neu[i] = neu[i].With(Eol.None);
                else if (neu[i].End == Eol.None) neu[i] = neu[i].With(DefaultEol);
            }

            Edit e = new Edit { At = at, Old = lines.GetRange(at, remove).ToArray(), New = neu.ToArray(), Before = before, After = after, Typing = typing };
            if (groupDepth == 0) group++;
            e.Group = group;
            redo.Clear();

            Edit top = undo.Count > 0 ? undo.Peek() : null;
            bool merge = typing && top != null && top != savedAt && top.Typing && groupDepth == 0
                && top.At == at && top.New.Length == 1 && e.Old.Length == 1 && e.New.Length == 1
                && ReferenceEquals(top.New[0], e.Old[0]) && top.After == before;
            Apply(at, e.Old.Length, e.New);
            if (merge) { top.New = e.New; top.After = after; }
            else undo.Push(e);
            Raise(at, e.Old.Length, e.New.Length);
        }

        void Apply(int at, int remove, Line[] add)
        {
            if (remove == add.Length) { for (int i = 0; i < remove; i++) lines[at + i] = add[i]; return; }
            lines.RemoveRange(at, remove);
            lines.InsertRange(at, add);
        }

        void Raise(int at, int removed, int added) { if (Changed != null) Changed(at, removed, added); }

        /// <summary>Replaces the text between two positions and returns the position after the new text.</summary>
        public Pos Replace(Pos a, Pos b, string text, Pos caret, bool typing = false)
        {
            if (b < a) { Pos t = a; a = b; b = t; }
            List<Line> add = Split(text);
            for (int i = 0; i < add.Count - 1; i++) add[i] = add[i].With(DefaultEol);
            string head = lines[a.Line].Text.Substring(0, a.Col), tail = lines[b.Line].Text.Substring(b.Col);
            Pos after = add.Count == 1
                ? new Pos(a.Line, a.Col + text.Length)
                : new Pos(a.Line + add.Count - 1, add[add.Count - 1].Text.Length);
            Eol end = lines[b.Line].End;
            add[0] = new Line(head + add[0].Text, add[0].End);
            int z = add.Count - 1;
            add[z] = new Line(add[z].Text + tail, end);
            ReplaceLines(a.Line, b.Line - a.Line + 1, add, caret, after, typing);
            return after;
        }

        public Pos? Undo()
        {
            if (undo.Count == 0) return null;
            int g = undo.Peek().Group; Pos p = new Pos();
            while (undo.Count > 0 && undo.Peek().Group == g)
            {
                Edit e = undo.Pop();
                redo.Push(e); p = e.Before;
                Apply(e.At, e.New.Length, e.Old);
                Raise(e.At, e.New.Length, e.Old.Length);
            }
            return Clamp(p);
        }

        public Pos? Redo()
        {
            if (redo.Count == 0) return null;
            int g = redo.Peek().Group; Pos p = new Pos();
            while (redo.Count > 0 && redo.Peek().Group == g)
            {
                Edit e = redo.Pop();
                undo.Push(e); p = e.After;
                Apply(e.At, e.Old.Length, e.New);
                Raise(e.At, e.Old.Length, e.New.Length);
            }
            return Clamp(p);
        }

        public Pos Clamp(Pos p)
        {
            int l = Math.Max(0, Math.Min(p.Line, lines.Count - 1));
            return new Pos(l, Math.Max(0, Math.Min(p.Col, lines[l].Text.Length)));
        }

        public void ConvertEol(Eol eol)
        {
            DefaultEol = eol;
            List<Line> all = new List<Line>(lines.Count);
            bool any = false;
            foreach (Line l in lines)
            {
                Line c = l.End == Eol.None ? l : l.With(eol);
                any |= c != l; all.Add(c);
            }
            if (any) ReplaceLines(0, lines.Count, all, new Pos(), new Pos());
        }

        // ---- files ----

        public static bool LooksBinary(byte[] d)
        {
            if (d.Length >= 2 && (d[0] == 0xFF && d[1] == 0xFE || d[0] == 0xFE && d[1] == 0xFF)) return false;
            int n = Math.Min(d.Length, 8192);
            for (int i = 0; i < n; i++) if (d[i] == 0) return true;
            return false;
        }

        public void Load(string path, TextEncoding encoding = null)
        {
            byte[] data = FileIO.ReadAll(path);
            FileInfo fi = new FileInfo(FileIO.Long(path));
            Encoding = encoding ?? TextEncoding.Detect(data);
            Path = path; FileTime = fi.LastWriteTimeUtc; FileSize = fi.Length;
            SetText(Encoding.Decode(data));
        }

        public void SetEncodingForSave(TextEncoding e)
        {
            if (e == Encoding) return;
            Encoding = e; unsaved = true;
        }

        /// <summary>Marks generated text, such as a merge result, as not yet saved.</summary>
        public void MarkUnsaved() { unsaved = true; }

        public void Save(string path, bool backup)
        {
            FileIO.WriteAll(path, Encoding.Encode(GetText()), backup);
            Path = path;
            FileInfo fi = new FileInfo(FileIO.Long(path));
            FileTime = fi.LastWriteTimeUtc; FileSize = fi.Length;
            savedAt = undo.Count == 0 ? null : undo.Peek();
            unsaved = false;
        }

        public bool ChangedOnDisk()
        {
            if (Path.Length == 0 || FileSize < 0) return false;
            FileInfo fi = new FileInfo(FileIO.Long(Path));
            return fi.Exists && (fi.LastWriteTimeUtc != FileTime || fi.Length != FileSize);
        }

        /// <summary>Accepts the current disk state without reloading, so the user is asked only once.</summary>
        public void AcceptDiskState()
        {
            FileInfo fi = new FileInfo(FileIO.Long(Path));
            if (fi.Exists) { FileTime = fi.LastWriteTimeUtc; FileSize = fi.Length; }
        }

        sealed class TextList : IList<string>
        {
            readonly TextDoc doc;
            public TextList(TextDoc d) { doc = d; }
            public string this[int i] { get { return doc.lines[i].Text; } set { throw new NotSupportedException(); } }
            public int Count { get { return doc.lines.Count; } }
            public bool IsReadOnly { get { return true; } }
            public IEnumerator<string> GetEnumerator() { foreach (Line l in doc.lines) yield return l.Text; }
            IEnumerator IEnumerable.GetEnumerator() { return GetEnumerator(); }
            public int IndexOf(string s) { throw new NotSupportedException(); }
            public void Insert(int i, string s) { throw new NotSupportedException(); }
            public void RemoveAt(int i) { throw new NotSupportedException(); }
            public void Add(string s) { throw new NotSupportedException(); }
            public void Clear() { throw new NotSupportedException(); }
            public bool Contains(string s) { throw new NotSupportedException(); }
            public void CopyTo(string[] a, int i) { throw new NotSupportedException(); }
            public bool Remove(string s) { throw new NotSupportedException(); }
        }
    }
}
