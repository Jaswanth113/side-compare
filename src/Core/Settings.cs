using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace SideCompare
{
    public enum SessionType
    {
        FolderCompare, FolderMerge, FolderSync, TextCompare, TextMerge, TextEdit,
        HexCompare, MediaCompare, PictureCompare, RegistryCompare, TableCompare, VersionCompare
    }

    public sealed class SessionInfo
    {
        public string Id = Guid.NewGuid().ToString("N");
        public SessionType Type;
        public string Name = "";            // empty for recent, unnamed sessions
        public List<string> Paths = new List<string>();
        public Dictionary<string, string> Options = new Dictionary<string, string>();
        public DateTime Used = DateTime.Now;

        public string Get(string key, string fallback) { string v; return Options.TryGetValue(key, out v) ? v : fallback; }
        public string Path(int i) { return i < Paths.Count ? Paths[i] : ""; }

        public string Title
        {
            get
            {
                if (Name.Length > 0) return Name;
                string apart = SameNameTitle(Path(0), Path(1));
                if (apart != null) return apart;
                List<string> names = new List<string>();
                foreach (string p in Paths)
                {
                    string n = Leaf(p);
                    if (n.Length > 0 && !names.Contains(n)) names.Add(n);
                }
                return names.Count == 0 ? TypeName(Type) : string.Join(" \u2194 ", names.Take(2));
            }
        }

        /// <summary>For two files with one name, adds the nearest folders that differ: "prod\.env ↔ uat\.env".</summary>
        static string SameNameTitle(string left, string right)
        {
            string[] a = left.Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries), b = right.Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (a.Length == 0 || b.Length == 0 || !a[a.Length - 1].Equals(b[b.Length - 1], StringComparison.OrdinalIgnoreCase)) return null;
            for (int up = 2; up <= a.Length && up <= b.Length; up++)
            {
                string x = a[a.Length - up], y = b[b.Length - up];
                if (x.Equals(y, StringComparison.OrdinalIgnoreCase)) continue;
                string cut = left.IndexOf('\\') < 0 ? "/" : "\\", rest = (up > 2 ? cut + "\u2026" + cut : cut) + a[a.Length - 1];
                return x + rest + " \u2194 " + y + rest;
            }
            return null;
        }

        public static string Leaf(string path)
        {
            string p = path.TrimEnd('\\', '/');
            int i = p.LastIndexOfAny(new char[] { '\\', '/' });
            return i < 0 ? p : p.Substring(i + 1);
        }

        public static string TypeName(SessionType t)
        {
            switch (t)
            {
                case SessionType.FolderCompare: return "Folders";
                case SessionType.FolderMerge: return "Merge folders";
                case SessionType.FolderSync: return "Sync folders";
                case SessionType.TextCompare: return "Text";
                case SessionType.TextMerge: return "Merge text";
                case SessionType.TextEdit: return "Edit text";
                case SessionType.HexCompare: return "Hex";
                case SessionType.MediaCompare: return "Media";
                case SessionType.PictureCompare: return "Pictures";
                case SessionType.RegistryCompare: return "Registry";
                case SessionType.TableCompare: return "Tables";
                default: return "Versions";
            }
        }

        public bool SameTarget(SessionInfo o)
        {
            return Type == o.Type && Paths.SequenceEqual(o.Paths, Os.Names);
        }

        public SessionInfo Clone()
        {
            SessionInfo s = (SessionInfo)MemberwiseClone();
            s.Id = Guid.NewGuid().ToString("N");
            s.Paths = new List<string>(Paths);
            s.Options = new Dictionary<string, string>(Options);
            return s;
        }
    }

    /// <summary>User settings and sessions, kept in one XML file. File contents are never stored.</summary>
    public static class Settings
    {
        public static bool Dark = true, Backup, ShowWhitespace, ShowLineNumbers = true;
        public static string EditorFont = Os.EditorFont;
        public static float EditorSize = 10f;
        public static int TabWidth = 4, ContextLines = 3, KeepAutoSaved = 100, SideWidth = 300;
        public static CompareRules Rules = new CompareRules();
        public static string WindowBounds = "";
        public static List<SessionInfo> Saved = new List<SessionInfo>();
        public static List<SessionInfo> Auto = new List<SessionInfo>();
        static readonly HashSet<string> removed = new HashSet<string>();
        static DateTime loadedAt, cleared;

        public static string Folder
        {
            get
            {
                string custom = Environment.GetEnvironmentVariable("SIDECOMPARE_DATA");
                return string.IsNullOrEmpty(custom) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create), "Side-Compare") : custom;
            }
        }
        static string FileName { get { return Path.Combine(Folder, "settings.xml"); } }

        public static void Load()
        {
            XElement root = ReadFile();
            if (root == null) return;
            XElement o = root.Element("Options") ?? new XElement("Options");
            Dark = Bool(o, "Dark", Dark); Backup = Bool(o, "Backup", Backup);
            ShowWhitespace = Bool(o, "ShowWhitespace", ShowWhitespace);
            ShowLineNumbers = Bool(o, "ShowLineNumbers", ShowLineNumbers);
            EditorFont = (string)o.Attribute("EditorFont") ?? EditorFont;
            float size;
            if (float.TryParse((string)o.Attribute("EditorSize"), NumberStyles.Float, CultureInfo.InvariantCulture, out size)) EditorSize = Math.Max(6, Math.Min(40, size));
            TabWidth = Int(o, "TabWidth", TabWidth, 1, 16);
            ContextLines = Int(o, "ContextLines", ContextLines, 0, 100);
            KeepAutoSaved = Int(o, "KeepAutoSaved", KeepAutoSaved, 0, 1000);
            SideWidth = Int(o, "SideWidth", SideWidth, 100, 2000);
            WindowBounds = (string)o.Attribute("Window") ?? "";
            Rules = CompareRules.Parse((string)o.Attribute("Rules"));
            Saved = ReadSessions(root.Element("Saved"));
            Auto = ReadSessions(root.Element("Auto"));
            DropCleared(root);
        }

        /// <summary>Forgets recent entries from before the list was last cleared, in this window or another one.</summary>
        static void DropCleared(XElement root)
        {
            DateTime d;
            if (DateTime.TryParse((string)root.Attribute("Cleared"), CultureInfo.InvariantCulture, DateTimeStyles.None, out d) && d > cleared) cleared = d;
            Auto.RemoveAll(s => s.Used <= cleared);
        }

        /// <summary>Empties the recent list. Saved comparisons stay.</summary>
        public static string ClearRecent() { cleared = DateTime.Now; Auto.Clear(); return Save(); }

        static XElement ReadFile()
        {
            try
            {
                if (!File.Exists(FileName)) return null;
                loadedAt = File.GetLastWriteTimeUtc(FileName);
                return XDocument.Load(FileName).Root;
            }
            catch (XmlException)
            {
                // Keep the damaged file for inspection and start fresh.
                try { File.Copy(FileName, FileName + ".damaged", true); } catch (IOException) { }
                return null;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        static bool Bool(XElement e, string n, bool d) { bool v; return bool.TryParse((string)e.Attribute(n), out v) ? v : d; }
        static int Int(XElement e, string n, int d, int min, int max) { int v; return int.TryParse((string)e.Attribute(n), out v) ? Math.Max(min, Math.Min(max, v)) : d; }

        static List<SessionInfo> ReadSessions(XElement parent)
        {
            List<SessionInfo> r = new List<SessionInfo>();
            if (parent == null) return r;
            foreach (XElement e in parent.Elements("Session"))
            {
                SessionInfo s = new SessionInfo(); SessionType t; DateTime d;
                if (!Enum.TryParse((string)e.Attribute("Type"), out t)) continue;
                s.Type = t; s.Id = (string)e.Attribute("Id") ?? s.Id; s.Name = (string)e.Attribute("Name") ?? "";
                if (DateTime.TryParse((string)e.Attribute("Used"), CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) s.Used = d;
                foreach (XElement p in e.Elements("Path")) s.Paths.Add(p.Value);
                foreach (XElement p in e.Elements("Option")) s.Options[(string)p.Attribute("Name") ?? ""] = p.Value;
                r.Add(s);
            }
            return r;
        }

        /// <summary>Saves everything. Returns an error message, or null on success.</summary>
        public static string Save()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                // Another window may have saved since: keep the sessions it added.
                if (File.Exists(FileName) && File.GetLastWriteTimeUtc(FileName) != loadedAt)
                {
                    XElement disk = ReadFile();
                    if (disk != null) { Merge(Saved, ReadSessions(disk.Element("Saved"))); Merge(Auto, ReadSessions(disk.Element("Auto"))); DropCleared(disk); }
                }
                Auto = Auto.OrderByDescending(s => s.Used).Take(KeepAutoSaved).ToList();
                XElement root = new XElement("SideCompare", new XAttribute("Cleared", cleared.ToString("s", CultureInfo.InvariantCulture)),
                    new XElement("Options",
                        new XAttribute("Dark", Dark), new XAttribute("Backup", Backup), new XAttribute("ShowWhitespace", ShowWhitespace),
                        new XAttribute("ShowLineNumbers", ShowLineNumbers), new XAttribute("EditorFont", EditorFont), new XAttribute("EditorSize", EditorSize),
                        new XAttribute("TabWidth", TabWidth), new XAttribute("ContextLines", ContextLines), new XAttribute("KeepAutoSaved", KeepAutoSaved),
                        new XAttribute("SideWidth", SideWidth), new XAttribute("Window", WindowBounds), new XAttribute("Rules", Rules.Serialize())),
                    new XElement("Saved", Saved.Select(ToXml)), new XElement("Auto", Auto.Select(ToXml)));
                string tmp = FileName + "." + System.Diagnostics.Process.GetCurrentProcess().Id + ".tmp";
                new XDocument(root).Save(tmp);
                if (File.Exists(FileName)) File.Replace(tmp, FileName, null); else File.Move(tmp, FileName);
                loadedAt = File.GetLastWriteTimeUtc(FileName);
                return null;
            }
            catch (IOException e) { return e.Message; }
            catch (UnauthorizedAccessException e) { return e.Message; }
        }

        static void Merge(List<SessionInfo> mine, List<SessionInfo> disk)
        {
            foreach (SessionInfo d in disk)
                if (!removed.Contains(d.Id) && !mine.Any(m => m.Id == d.Id || m.Name == d.Name && m.SameTarget(d))) mine.Add(d);
        }

        static XElement ToXml(SessionInfo s)
        {
            return new XElement("Session", new XAttribute("Id", s.Id), new XAttribute("Type", s.Type), new XAttribute("Name", Clean(s.Name)),
                new XAttribute("Used", s.Used.ToString("s", CultureInfo.InvariantCulture)),
                s.Paths.Select(p => new XElement("Path", Clean(p))),
                s.Options.Select(o => new XElement("Option", new XAttribute("Name", o.Key), Clean(o.Value))));
        }

        static string Clean(string s) { return new string(s.Where(c => XmlConvert.IsXmlChar(c)).ToArray()); }

        public static void AddAuto(SessionInfo s)
        {
            SessionInfo old = Auto.FirstOrDefault(a => a.SameTarget(s));
            if (old != null) { old.Used = DateTime.Now; old.Options = new Dictionary<string, string>(s.Options); return; }
            SessionInfo c = s.Clone();
            c.Name = ""; c.Used = DateTime.Now;
            Auto.Add(c);
        }

        public static void Remove(SessionInfo s)
        {
            removed.Add(s.Id); Saved.Remove(s); Auto.Remove(s);
        }

        /// <summary>Recently used paths for one side, newest first. No type means every type.</summary>
        public static List<string> RecentPaths(int side, SessionType? type)
        {
            return Auto.Concat(Saved).Where(s => type == null || s.Type == type).OrderByDescending(s => s.Used).Select(s => s.Path(side))
                .Where(p => p.Length > 0).Distinct(Os.Names).Take(15).ToList();
        }
    }
}
