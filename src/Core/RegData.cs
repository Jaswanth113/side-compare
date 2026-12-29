using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace SideCompare
{
    public sealed class RegValue
    {
        public RegistryValueKind Kind; public object Data;

        public string KindName
        {
            get
            {
                switch (Kind)
                {
                    case RegistryValueKind.String: return "REG_SZ";
                    case RegistryValueKind.ExpandString: return "REG_EXPAND_SZ";
                    case RegistryValueKind.MultiString: return "REG_MULTI_SZ";
                    case RegistryValueKind.DWord: return "REG_DWORD";
                    case RegistryValueKind.QWord: return "REG_QWORD";
                    case RegistryValueKind.Binary: return "REG_BINARY";
                    default: return "REG_NONE";
                }
            }
        }

        public string Text
        {
            get
            {
                if (Data is int) return "0x" + ((int)Data).ToString("x8") + " (" + (uint)(int)Data + ")";
                if (Data is long) return "0x" + ((long)Data).ToString("x16") + " (" + (ulong)(long)Data + ")";
                string[] m = Data as string[];
                if (m != null) return string.Join(" | ", m);
                byte[] b = Data as byte[];
                if (b != null) return b.Length > 256 ? BitConverter.ToString(b, 0, 256).Replace('-', ' ').ToLowerInvariant() + " … (" + b.Length + " bytes)" : BitConverter.ToString(b).Replace('-', ' ').ToLowerInvariant();
                return Convert.ToString(Data, CultureInfo.InvariantCulture);
            }
        }

        public bool SameAs(RegValue o)
        {
            if (o == null || Kind != o.Kind) return false;
            byte[] a = Data as byte[], b = o.Data as byte[];
            if (a != null && b != null)
            {
                if (a.Length != b.Length) return false;
                for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
                return true;
            }
            string[] m = Data as string[], n = o.Data as string[];
            if (m != null && n != null) return string.Join("\0", m) == string.Join("\0", n) && m.Length == n.Length;
            return Equals(Data, o.Data);
        }
    }

    public sealed class RegKeyData
    {
        public string Name = "";
        public string Error;
        public SortedDictionary<string, RegValue> Values = new SortedDictionary<string, RegValue>(StringComparer.OrdinalIgnoreCase);
        public SortedDictionary<string, RegKeyData> Keys = new SortedDictionary<string, RegKeyData>(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class RegSource
    {
        public string Path;
        public string RootName;             // full key name that the tree is relative to
        public bool IsFile;
        public bool Truncated;
        public RegKeyData Root;
        const int Limit = 400000;

        static readonly string[,] Hives =
        {
            { "HKEY_LOCAL_MACHINE", "HKLM" }, { "HKEY_CURRENT_USER", "HKCU" }, { "HKEY_CLASSES_ROOT", "HKCR" },
            { "HKEY_USERS", "HKU" }, { "HKEY_CURRENT_CONFIG", "HKCC" }
        };

        /// <summary>Splits "HKCU\Software\X" into an opened hive and a subkey. Returns null when it is not a registry path.</summary>
        public static RegistryKey Hive(string path, out string full, out string sub)
        {
            full = sub = "";
            string p = path.Trim().TrimEnd('\\');
            if (p.StartsWith("Computer\\", StringComparison.OrdinalIgnoreCase)) p = p.Substring(9);
            int s = p.IndexOf('\\');
            string head = s < 0 ? p : p.Substring(0, s);
            sub = s < 0 ? "" : p.Substring(s + 1);
            for (int i = 0; i < Hives.GetLength(0); i++)
            {
                if (!head.Equals(Hives[i, 0], StringComparison.OrdinalIgnoreCase) && !head.Equals(Hives[i, 1], StringComparison.OrdinalIgnoreCase)) continue;
                full = Hives[i, 0] + (sub.Length > 0 ? "\\" + sub : "");
                if (!Os.HasRegistry) return null;
                RegistryHive h = i == 0 ? RegistryHive.LocalMachine : i == 1 ? RegistryHive.CurrentUser : i == 2 ? RegistryHive.ClassesRoot : i == 3 ? RegistryHive.Users : RegistryHive.CurrentConfig;
                return RegistryKey.OpenBaseKey(h, Microsoft.Win32.RegistryView.Default);
            }
            return null;
        }

        public static RegSource Load(string path, CancellationToken cancel)
        {
            RegSource r = new RegSource { Path = path };
            string full, sub;
            RegistryKey hive = Hive(path, out full, out sub);
            if (hive == null)
            {
                if (full.Length > 0) throw new IOException("Only Windows has a live registry. Choose exported .reg files instead.");
                r.IsFile = true;
                byte[] d = FileIO.ReadAll(path);
                r.ParseFile(TextEncoding.Detect(d).Decode(d));
                return r;
            }
            using (hive) using (RegistryKey k = sub.Length == 0 ? hive : hive.OpenSubKey(sub))
            {
                if (k == null) throw new IOException("The registry key was not found: " + path);
                r.RootName = full;
                int count = 0;
                r.Root = r.Read(k, "", cancel, ref count);
            }
            return r;
        }

        RegKeyData Read(RegistryKey k, string name, CancellationToken cancel, ref int count)
        {
            cancel.ThrowIfCancellationRequested();
            RegKeyData d = new RegKeyData { Name = name };
            foreach (string v in k.GetValueNames())
            {
                if (++count > Limit) { Truncated = true; return d; }
                try { d.Values[v] = new RegValue { Kind = k.GetValueKind(v), Data = k.GetValue(v, null, RegistryValueOptions.DoNotExpandEnvironmentNames) }; }
                catch (IOException) { }                    // removed while reading
            }
            foreach (string s in k.GetSubKeyNames())
            {
                if (++count > Limit) { Truncated = true; return d; }
                try
                {
                    using (RegistryKey c = k.OpenSubKey(s)) if (c != null) d.Keys[s] = Read(c, s, cancel, ref count);
                }
                catch (SecurityException) { d.Keys[s] = new RegKeyData { Name = s, Error = "Access denied" }; }
                catch (UnauthorizedAccessException) { d.Keys[s] = new RegKeyData { Name = s, Error = "Access denied" }; }
                catch (IOException e) { d.Keys[s] = new RegKeyData { Name = s, Error = e.Message }; }
            }
            return d;
        }

        // ---- .reg files ----

        public void ParseFile(string text)
        {
            List<Line> lines = TextDoc.Split(text);
            int i = 0;
            while (i < lines.Count && lines[i].Text.Trim().Length == 0) i++;
            string sig = i < lines.Count ? lines[i].Text.Trim() : "";
            bool v5 = sig.StartsWith("Windows Registry Editor", StringComparison.OrdinalIgnoreCase);
            if (!v5 && !sig.StartsWith("REGEDIT", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("This is not a registry (.reg) file.");

            RegKeyData all = new RegKeyData(), cur = null;
            for (i++; i < lines.Count; i++)
            {
                string s = lines[i].Text.Trim();
                if (s.Length == 0 || s[0] == ';') continue;
                if (s[0] == '[')
                {
                    int e = s.LastIndexOf(']');
                    cur = null;
                    if (e < 1 || s[1] == '-') continue;    // "[-key]" removes a key and has nothing to compare
                    cur = all;
                    foreach (string part in s.Substring(1, e - 1).Split('\\'))
                    {
                        RegKeyData next;
                        if (!cur.Keys.TryGetValue(part, out next)) cur.Keys.Add(part, next = new RegKeyData { Name = part });
                        cur = next;
                    }
                    continue;
                }
                if (cur == null) continue;
                while (s.EndsWith("\\") && s[0] != ';' && i + 1 < lines.Count && !EndsInString(s)) s = s.Substring(0, s.Length - 1) + lines[++i].Text.Trim();
                // A quoted string may contain line breaks.
                while (EndsInString(s) && i + 1 < lines.Count) s += "\r\n" + lines[++i].Text;
                ParseValue(cur, s, v5);
            }

            // Show the tree from the deepest key that every entry shares.
            RootName = "";
            Root = all;
            while (Root.Keys.Count == 1 && Root.Values.Count == 0)
            {
                foreach (RegKeyData only in Root.Keys.Values) { Root = only; break; }
                RootName = RootName.Length == 0 ? Root.Name : RootName + "\\" + Root.Name;
            }
        }

        static bool EndsInString(string s)
        {
            bool q = false;
            for (int i = 0; i < s.Length; i++) { if (q && s[i] == '\\') i++; else if (s[i] == '"') q = !q; }
            return q;
        }

        static void ParseValue(RegKeyData key, string s, bool v5)
        {
            string name; int p;
            if (s[0] == '@') { name = ""; p = 1; }
            else if (s[0] == '"') name = Unquote(s, 0, out p);
            else return;
            while (p < s.Length && s[p] == ' ') p++;
            if (p >= s.Length || s[p] != '=') return;
            string v = s.Substring(p + 1).Trim();
            if (v == "-" || v.Length == 0) return;
            RegValue r = new RegValue();
            if (v[0] == '"') { int e; r.Kind = RegistryValueKind.String; r.Data = Unquote(v, 0, out e); }
            else if (v.StartsWith("dword:", StringComparison.OrdinalIgnoreCase))
            {
                uint n;
                if (!uint.TryParse(v.Substring(6).Trim(), NumberStyles.HexNumber, null, out n)) return;
                r.Kind = RegistryValueKind.DWord; r.Data = unchecked((int)n);
            }
            else if (v.StartsWith("hex", StringComparison.OrdinalIgnoreCase))
            {
                int colon = v.IndexOf(':'), type = 3;
                if (colon < 0) return;
                if (v.Length > 4 && v[3] == '(') int.TryParse(v.Substring(4, v.IndexOf(')') - 4), NumberStyles.HexNumber, null, out type);
                List<byte> b = new List<byte>();
                foreach (string h in v.Substring(colon + 1).Split(','))
                {
                    byte x; string t = h.Trim();
                    if (t.Length > 0) { if (!byte.TryParse(t, NumberStyles.HexNumber, null, out x)) return; b.Add(x); }
                }
                byte[] d = b.ToArray();
                Encoding enc = v5 ? Encoding.Unicode : Os.Ansi;
                switch (type)
                {
                    case 1: r.Kind = RegistryValueKind.String; r.Data = enc.GetString(d).TrimEnd('\0'); break;
                    case 2: r.Kind = RegistryValueKind.ExpandString; r.Data = enc.GetString(d).TrimEnd('\0'); break;
                    case 4: if (d.Length != 4) return; r.Kind = RegistryValueKind.DWord; r.Data = BitConverter.ToInt32(d, 0); break;
                    case 7:
                        string m = enc.GetString(d);
                        if (m.EndsWith("\0")) m = m.Substring(0, m.Length - 1);
                        if (m.EndsWith("\0")) m = m.Substring(0, m.Length - 1);
                        r.Kind = RegistryValueKind.MultiString; r.Data = m.Length == 0 ? new string[0] : m.Split('\0'); break;
                    case 11: if (d.Length != 8) return; r.Kind = RegistryValueKind.QWord; r.Data = BitConverter.ToInt64(d, 0); break;
                    case 3: r.Kind = RegistryValueKind.Binary; r.Data = d; break;
                    default: r.Kind = RegistryValueKind.None; r.Data = d; break;
                }
            }
            else return;
            key.Values[name] = r;
        }

        static string Unquote(string s, int start, out int end)
        {
            StringBuilder sb = new StringBuilder();
            int i = start + 1;
            for (; i < s.Length && s[i] != '"'; i++) { if (s[i] == '\\' && i + 1 < s.Length) i++; sb.Append(s[i]); }
            end = Math.Min(s.Length, i + 1);
            return sb.ToString();
        }

        public static string Export(RegKeyData key, string fullName)
        {
            StringBuilder sb = new StringBuilder("Windows Registry Editor Version 5.00\r\n");
            Export(sb, key, fullName);
            return sb.Append("\r\n").ToString();
        }

        static void Export(StringBuilder sb, RegKeyData key, string full)
        {
            sb.Append("\r\n[").Append(full).Append("]\r\n");
            foreach (KeyValuePair<string, RegValue> v in key.Values)
            {
                sb.Append(v.Key.Length == 0 ? "@" : "\"" + Escape(v.Key) + "\"").Append('=');
                RegValue r = v.Value;
                switch (r.Kind)
                {
                    case RegistryValueKind.String: sb.Append('"').Append(Escape((string)r.Data)).Append('"'); break;
                    case RegistryValueKind.DWord: sb.Append("dword:").Append(((int)r.Data).ToString("x8")); break;
                    case RegistryValueKind.ExpandString: sb.Append("hex(2):").Append(Hex(Encoding.Unicode.GetBytes((string)r.Data + "\0"))); break;
                    case RegistryValueKind.MultiString:
                        StringBuilder m = new StringBuilder();
                        foreach (string s in (string[])r.Data) m.Append(s).Append('\0');
                        sb.Append("hex(7):").Append(Hex(Encoding.Unicode.GetBytes(m.Append('\0').ToString()))); break;
                    case RegistryValueKind.QWord: sb.Append("hex(b):").Append(Hex(BitConverter.GetBytes((long)r.Data))); break;
                    case RegistryValueKind.Binary: sb.Append("hex:").Append(Hex((byte[])r.Data)); break;
                    default: sb.Append("hex(0):").Append(Hex(r.Data as byte[] ?? new byte[0])); break;
                }
                sb.Append("\r\n");
            }
            foreach (RegKeyData k in key.Keys.Values) Export(sb, k, full + "\\" + k.Name);
        }

        static string Escape(string s) { return s.Replace("\\", "\\\\").Replace("\"", "\\\""); }
        static string Hex(byte[] b) { return BitConverter.ToString(b).Replace('-', ',').ToLowerInvariant(); }

        /// <summary>Writes one value to the live registry.</summary>
        public static void WriteValue(string keyPath, string name, RegValue v)
        {
            string full, sub;
            using (RegistryKey hive = Hive(keyPath, out full, out sub))
            {
                if (hive == null || sub.Length == 0) throw new IOException("Values can only be written below a registry hive.");
                using (RegistryKey k = hive.CreateSubKey(sub)) k.SetValue(name, v.Data, v.Kind);
            }
        }
    }
}
