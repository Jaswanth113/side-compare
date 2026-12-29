using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using SkiaSharp;

namespace SideCompare
{
    /// <summary>Everything that the Mac and Linux do their own way. The Windows version of this class is in src/Windows.</summary>
    public static class Os
    {
        static readonly bool Mac = OperatingSystem.IsMacOS(), Unix = !OperatingSystem.IsWindows();
        public static readonly string Bin = Mac || Unix ? "Trash" : "Recycle Bin", FileManager = Mac ? "Finder" : Unix ? "file manager" : "Explorer";
        public static readonly string CtrlKey = Mac ? "⌘" : "Ctrl+", AltKey = Mac ? "⌥" : "Alt+", ShiftKey = Mac ? "⇧" : "Shift+";
        public static readonly bool HasRegistry = false;
        public static readonly Encoding Ansi = GetAnsi();
        static Encoding GetAnsi() { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); return Encoding.GetEncoding(1252); }
        /// <summary>How file names are matched. Upper and lower case are different names on Linux.</summary>
        public static readonly StringComparer Names = OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

        internal static readonly string[] MonoFonts = { "Menlo", "Consolas", "Cascadia Mono", "JetBrains Mono", "Ubuntu Mono", "DejaVu Sans Mono", "Liberation Mono", "Noto Sans Mono", "Courier New" };
        public static readonly string EditorFont = MonoFonts.FirstOrDefault(f => { using (SKTypeface t = SKFontManager.Default.MatchFamily(f)) return t != null && t.FamilyName == f; }) ?? "Monospace";

        // ---- files ----

        public static string Long(string path) { return path; }

        public static List<FileIO.Item> List(string dir)
        {
            List<FileIO.Item> r = new List<FileIO.Item>();
            foreach (FileSystemInfo f in new DirectoryInfo(dir).EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }))
            {
                FileIO.Item i = new FileIO.Item { Name = f.Name, Attr = f.Attributes, TimeUtc = f.LastWriteTimeUtc };
                i.IsDir = (i.Attr & FileAttributes.Directory) != 0; i.IsLink = (i.Attr & FileAttributes.ReparsePoint) != 0 && f.LinkTarget != null;
                i.CloudOnly = (i.Attr & FileAttributes.Offline) != 0;
                FileInfo file = f as FileInfo; if (file != null && file.Exists) i.Size = file.Length;
                r.Add(i);
            }
            return r;
        }

        /// <summary>Moves a file or folder to the Trash. Fails, rather than deleting permanently, when that is not possible.</summary>
        public static void Recycle(string path)
        {
            path = Path.GetFullPath(path); if (!File.Exists(path) && !Directory.Exists(path)) return;
            if (Mac) MacTrash.Move(path); else LinuxTrash(path);
            if (File.Exists(path) || Directory.Exists(path)) throw new IOException("This item could not be moved to the Trash: " + path);
        }

        static void LinuxTrash(string path)
        {
            string output;
            if (Environment.GetEnvironmentVariable("SIDECOMPARE_TRASH") == null && Run("gio", out output, "trash", "--", path)) return;
            // Without gio, follow the freedesktop.org trash specification for the home folder.
            string data = Environment.GetEnvironmentVariable("SIDECOMPARE_TRASH") ?? Environment.GetEnvironmentVariable("XDG_DATA_HOME"); if (string.IsNullOrEmpty(data)) data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/share");
            string files = Path.Combine(data, "Trash/files"), info = Path.Combine(data, "Trash/info"); Directory.CreateDirectory(files); Directory.CreateDirectory(info);
            string name = Path.GetFileName(path), stem = Path.GetFileNameWithoutExtension(name), ext = Path.GetExtension(name);
            for (int n = 1; ; n++)
            {
                string to = n == 1 ? name : stem + "." + n + ext, note = Path.Combine(info, to + ".trashinfo");
                if (File.Exists(note) || File.Exists(Path.Combine(files, to)) || Directory.Exists(Path.Combine(files, to))) continue;
                using (StreamWriter w = new StreamWriter(new FileStream(note, FileMode.CreateNew))) w.Write("[Trash Info]\nPath=" + string.Join("/", path.Split('/').Select(Uri.EscapeDataString)) + "\nDeletionDate=" + DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss") + "\n");
                try { if (Directory.Exists(path)) Directory.Move(path, Path.Combine(files, to)); else File.Move(path, Path.Combine(files, to)); } catch { File.Delete(note); throw; }
                return;
            }
        }

        static class MacTrash
        {
            public static void Move(string path)
            {
                IntPtr pool = objc_autoreleasePoolPush();
                try
                {
                    IntPtr text = Send(objc_getClass("NSString"), sel_registerName("stringWithUTF8String:"), path), url = Send(objc_getClass("NSURL"), sel_registerName("fileURLWithPath:"), text), result, error;
                    if (Send(Send(objc_getClass("NSFileManager"), sel_registerName("defaultManager")), sel_registerName("trashItemAtURL:resultingItemURL:error:"), url, out result, out error) != 0) return;
                    string why = error == IntPtr.Zero ? "" : " " + Marshal.PtrToStringUTF8(Send(Send(error, sel_registerName("localizedDescription")), sel_registerName("UTF8String")));
                    throw new IOException("This item could not be moved to the Trash: " + path + why);
                }
                finally { objc_autoreleasePoolPop(pool); }
            }
            const string Lib = "/usr/lib/libobjc.A.dylib";
            [DllImport(Lib)] static extern IntPtr objc_getClass(string name);
            [DllImport(Lib)] static extern IntPtr sel_registerName(string name);
            [DllImport(Lib)] static extern IntPtr objc_autoreleasePoolPush();
            [DllImport(Lib)] static extern void objc_autoreleasePoolPop(IntPtr pool);
            [DllImport(Lib, EntryPoint = "objc_msgSend")] static extern IntPtr Send(IntPtr self, IntPtr sel);
            [DllImport(Lib, EntryPoint = "objc_msgSend")] static extern IntPtr Send(IntPtr self, IntPtr sel, IntPtr a);
            [DllImport(Lib, EntryPoint = "objc_msgSend")] static extern IntPtr Send(IntPtr self, IntPtr sel, [MarshalAs(UnmanagedType.LPUTF8Str)] string a);
            [DllImport(Lib, EntryPoint = "objc_msgSend")] static extern byte Send(IntPtr self, IntPtr sel, IntPtr url, out IntPtr result, out IntPtr error);
        }

        /// <summary>Runs a system command. Returns false when it is missing or fails.</summary>
        static bool Run(string program, out string output, params string[] args)
        {
            output = ""; ProcessStartInfo s = new ProcessStartInfo(program) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true }; foreach (string a in args) s.ArgumentList.Add(a);
            try { using (Process p = Process.Start(s)) { p.ErrorDataReceived += delegate { }; p.BeginErrorReadLine(); output = p.StandardOutput.ReadToEnd(); p.WaitForExit(); return p.ExitCode == 0; } }
            catch (System.ComponentModel.Win32Exception) { return false; }
        }
        static void Later(Action a) { System.Threading.Tasks.Task.Run(a); }

        public static void Explore(string path)
        {
            string o; path = Path.GetFullPath(path);
            if (Mac) Later(delegate { Run("open", out o, "-R", path); });
            else if (Unix) Later(delegate { if (!Run("dbus-send", out o, "--session", "--print-reply", "--dest=org.freedesktop.FileManager1", "/org/freedesktop/FileManager1", "org.freedesktop.FileManager1.ShowItems", "array:string:" + new Uri(path).AbsoluteUri.Replace(",", "%2C"), "string:")) Run("xdg-open", out o, Path.GetDirectoryName(path)); });
            else Later(delegate { Run("explorer.exe", out o, "/select," + path); });
        }
        public static void OpenFolder(string path) { string o; Later(delegate { Run(Mac ? "open" : Unix ? "xdg-open" : "explorer.exe", out o, path); }); }

        /// <summary>Orders names so that "file 9" comes before "file 10".</summary>
        public static int NaturalCompare(string a, string b)
        {
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (char.IsAsciiDigit(a[i]) && char.IsAsciiDigit(b[j]))
                {
                    int x = i, y = j; while (x < a.Length && a[x] == '0') x++; while (y < b.Length && b[y] == '0') y++;
                    int p = x, q = y; while (p < a.Length && char.IsAsciiDigit(a[p])) p++; while (q < b.Length && char.IsAsciiDigit(b[q])) q++;
                    int c = p - x != q - y ? p - x - (q - y) : string.CompareOrdinal(a, x, b, y, p - x); if (c != 0) return c;
                    if (x - i != y - j) return y - j - (x - i);
                    i = p; j = q; continue;
                }
                int d = char.ToUpperInvariant(a[i]).CompareTo(char.ToUpperInvariant(b[j])); if (d != 0) return d;
                i++; j++;
            }
            return (a.Length - i).CompareTo(b.Length - j);
        }

        // ---- the look of standard controls ----

        public static void Cue(TextBox t, string hint) { t.Hint = hint; }
        public static void ThemeScrollbars(Control c) { }
        public static void TitleBar(Form f) { if (f.Window != null) f.Window.Dark = Settings.Dark; }
        public static string PickFolder(IWin32Window owner, string start) { return Dlg.AutoAnswer != null ? null : Host.PickFolder(owner, start); }

        // ---- media tags ----

        public static void MediaTags(string path, List<Prop> r)
        {
            ATL.Track t; try { t = new ATL.Track(path); } catch (Exception e) when (!(e is IOException || e is UnauthorizedAccessException)) { return; }    // not a media file that the library knows
            Action<string, string, object> add = delegate(string g, string n, object v) { string s = Convert.ToString(v, CultureInfo.InvariantCulture); if (!string.IsNullOrWhiteSpace(s) && s != "0") r.Add(new Prop(g, n, s.Trim())); };
            add("Description", "Title", t.Title); add("Description", "Comment", t.Comment); add("Description", "Copyright", t.Copyright); add("Description", "Language", t.Language); add("Description", "Rating", t.Popularity);
            add("Music", "Artist", t.Artist); add("Music", "Album title", t.Album); add("Music", "Album artist", t.AlbumArtist); add("Music", "Composer", t.Composer); add("Music", "Conductor", t.Conductor); add("Music", "Genre", t.Genre); add("Music", "Publisher", t.Publisher);
            add("Music", "Track number", t.TrackNumber); add("Music", "Disc number", t.DiscNumber); add("Music", "Year", t.Year); add("Music", "Beats per minute", t.BPM); add("Music", "Pictures", t.EmbeddedPictures.Count); add("Music", "Lyrics", t.Lyrics.Count > 0 ? "Yes" : "");
            if (t.DurationMs > 0) add("Audio", "Duration", TimeSpan.FromSeconds(Math.Floor(t.DurationMs / 1000)).ToString("hh\\:mm\\:ss"));
            add("Audio", "Format", t.AudioFormat.Name == "Unknown" ? "" : t.AudioFormat.Name); add("Audio", "Bit rate", t.Bitrate > 0 ? t.Bitrate + " kbps" : ""); add("Audio", "Sample rate", t.SampleRate > 0 ? t.SampleRate + " Hz" : ""); add("Audio", "Sample size", t.BitDepth > 0 ? t.BitDepth + " bit" : "");
            add("Audio", "Channels", t.ChannelsArrangement == null ? 0 : t.ChannelsArrangement.NbChannels); add("Audio", "Variable bit rate", t.IsVBR ? "Yes" : "");
            foreach (KeyValuePair<string, string> k in t.AdditionalFields) add("Other", k.Key, k.Value);
        }

        // ---- program versions ----

        /// <summary>Reads the version resource of a Windows program, which only Windows has a function for.</summary>
        public static void VersionInfo(string path, List<Prop> r)
        {
            byte[] d = null;
            try { using (FileStream f = FileIO.OpenRead(path)) using (PEReader pe = new PEReader(f)) d = Resource(pe); }
            catch (BadImageFormatException) { } catch (ArgumentOutOfRangeException) { } catch (IndexOutOfRangeException) { } catch (OverflowException) { } catch (InvalidOperationException) { }
            ushort[] v = new ushort[8]; uint flags = 0; Dictionary<string, string> s = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); int language = -1;
            if (d != null) try { Parse(d, v, ref flags, s, ref language); } catch (ArgumentException) { } catch (IndexOutOfRangeException) { }
            r.Add(new Prop("Version", "File version (numeric)", string.Join(".", v.Take(4)))); r.Add(new Prop("Version", "Product version (numeric)", string.Join(".", v.Skip(4))));
            string[,] names = { { "File version", "FileVersion" }, { "Product version", "ProductVersion" }, { "Description", "FileDescription" }, { "Product name", "ProductName" }, { "Company", "CompanyName" }, { "Copyright", "LegalCopyright" }, { "Trademarks", "LegalTrademarks" },
                { "Internal name", "InternalName" }, { "Original filename", "OriginalFilename" }, { "Comments", "Comments" }, { "Private build", "PrivateBuild" }, { "Special build", "SpecialBuild" } };
            for (int i = 0; i < names.GetLength(0); i++) { string x; if (s.TryGetValue(names[i, 1], out x) && x.Trim().Length > 0) r.Add(new Prop("Version", names[i, 0], x.Trim())); }
            if (language >= 0) r.Add(new Prop("Version", "Language", language == 0 ? "Language Neutral" : language == 0x409 ? "English (United States)" : "0x" + language.ToString("X4")));
            r.Add(new Prop("Version", "Debug build", (flags & 1) != 0 ? "Yes" : "No")); r.Add(new Prop("Version", "Pre-release", (flags & 2) != 0 ? "Yes" : "No"));
        }

        static byte[] Resource(PEReader pe)
        {
            if (pe.PEHeaders.PEHeader == null || pe.PEHeaders.PEHeader.ResourceTableDirectory.Size == 0) return null;
            byte[] d = pe.GetSectionData(pe.PEHeaders.PEHeader.ResourceTableDirectory.RelativeVirtualAddress).GetContent().ToArray(); int at = 0;
            for (int level = 0; level < 3; level++)
            {
                int named = BitConverter.ToUInt16(d, at + 12), count = named + BitConverter.ToUInt16(d, at + 14), next = -1;
                for (int i = 0; i < count && next < 0; i++) { int e = at + 16 + i * 8; if (level > 0 || BitConverter.ToUInt32(d, e) == 16) next = (int)(BitConverter.ToUInt32(d, e + 4) & 0x7FFFFFFF); }
                if (next < 0) return null; at = next;
            }
            return pe.GetSectionData((int)BitConverter.ToUInt32(d, at)).GetContent(0, (int)BitConverter.ToUInt32(d, at + 4)).ToArray();
        }

        /// <summary>One block of a version resource: a length, a value length, a type, a name, a value and then further blocks.</summary>
        static void Parse(byte[] d, ushort[] v, ref uint flags, Dictionary<string, string> s, ref int language)
        {
            Func<int, int> align = x => x + 3 & ~3; int fix = align(6 + ("VS_VERSION_INFO".Length + 1) * 2), size = BitConverter.ToUInt16(d, 2), end = Math.Min(d.Length, BitConverter.ToUInt16(d, 0));
            if (size >= 52 && BitConverter.ToUInt32(d, fix) == 0xFEEF04BD) { int[] order = { 10, 8, 14, 12, 18, 16, 22, 20 }; for (int i = 0; i < 8; i++) v[i] = BitConverter.ToUInt16(d, fix + order[i]); flags = BitConverter.ToUInt32(d, fix + 24) & BitConverter.ToUInt32(d, fix + 28); }
            List<Dictionary<string, string>> tables = new List<Dictionary<string, string>>(); List<string> codes = new List<string>(); uint want = 0;
            Func<int, KeyValuePair<string, int>> name = delegate(int p) { int q = p + 6; while (BitConverter.ToUInt16(d, q) != 0) q += 2; return new KeyValuePair<string, int>(Encoding.Unicode.GetString(d, p + 6, q - p - 6), align(q + 2)); };
            for (int p = align(fix + size); p + 6 < end; )
            {
                int len = BitConverter.ToUInt16(d, p); if (len == 0) break; KeyValuePair<string, int> n = name(p);
                for (int t = n.Value; t + 6 < p + len; )
                {
                    int tl = BitConverter.ToUInt16(d, t); if (tl == 0) break; KeyValuePair<string, int> tn = name(t);
                    if (n.Key == "VarFileInfo") { if (want == 0 && tn.Value + 4 <= d.Length) want = BitConverter.ToUInt32(d, tn.Value); }
                    else
                    {
                        Dictionary<string, string> table = new Dictionary<string, string>(); tables.Add(table); codes.Add(tn.Key);
                        for (int x = tn.Value; x + 6 < t + tl; ) { int xl = BitConverter.ToUInt16(d, x), chars = BitConverter.ToUInt16(d, x + 2); if (xl == 0) break; KeyValuePair<string, int> xn = name(x); int room = Math.Max(0, Math.Min(chars * 2, Math.Min(x + xl, d.Length) - xn.Value)); string value = Encoding.Unicode.GetString(d, xn.Value, room & ~1); int zero = value.IndexOf('\0'); table[xn.Key] = zero < 0 ? value : value.Substring(0, zero); x = align(x + xl); }
                    }
                    t = align(t + tl);
                }
                p = align(p + len);
            }
            if (tables.Count == 0) return;
            string code = (want & 0xFFFF).ToString("X4") + (want >> 16).ToString("X4"); int pick = Math.Max(0, codes.FindIndex(c => c.Equals(code, StringComparison.OrdinalIgnoreCase)));
            language = (int)(want & 0xFFFF); foreach (KeyValuePair<string, string> k in tables[pick]) s[k.Key] = k.Value;
        }

        // ---- pictures ----

        public static Bitmap LoadPicture(byte[] data)
        {
            bool tiff = data.Length > 4 && (data[0] == 'I' && data[1] == 'I' && data[2] == 42 || data[0] == 'M' && data[1] == 'M' && data[3] == 42);
            if (tiff) return LoadTiff(data);
            using (SKData d = SKData.CreateCopy(data)) using (SKCodec c = SKCodec.Create(d))
            {
                if (c == null) throw new IOException("This file is damaged or is not a picture that can be shown here.");
                if ((long)c.Info.Width * c.Info.Height > PictureDiff.MaxPixels) throw new IOException("This picture is too large to compare.");
                Bitmap b = new Bitmap(Bitmap.Make(c.Info.Width, c.Info.Height, SKAlphaType.Unpremul)); SKCodecResult r = c.GetPixels(b.Pixels.Info, b.Pixels.GetPixels());
                if (r != SKCodecResult.Success && r != SKCodecResult.IncompleteInput) { b.Dispose(); throw new IOException("This picture could not be decoded."); }
                RotateFlipType[] map = { 0, 0, RotateFlipType.RotateNoneFlipX, RotateFlipType.Rotate180FlipNone, RotateFlipType.Rotate180FlipX, RotateFlipType.Rotate90FlipX, RotateFlipType.Rotate90FlipNone, RotateFlipType.Rotate270FlipX, RotateFlipType.Rotate270FlipNone };
                b.RotateFlip(map[(int)c.EncodedOrigin]); return b;
            }
        }

        static Bitmap LoadTiff(byte[] data)
        {
            BitMiracle.LibTiff.Classic.Tiff.SetErrorHandler(new Quiet());
            using (MemoryStream m = new MemoryStream(data)) using (BitMiracle.LibTiff.Classic.Tiff t = BitMiracle.LibTiff.Classic.Tiff.ClientOpen("picture", "r", m, new BitMiracle.LibTiff.Classic.TiffStream()))
            {
                if (t == null) throw new IOException("This file is damaged or is not a picture.");
                int w = t.GetField(BitMiracle.LibTiff.Classic.TiffTag.IMAGEWIDTH)[0].ToInt(), h = t.GetField(BitMiracle.LibTiff.Classic.TiffTag.IMAGELENGTH)[0].ToInt();
                if ((long)w * h > PictureDiff.MaxPixels) throw new IOException("This picture is too large to compare.");
                int[] p = new int[w * h];
                if (!t.ReadRGBAImageOriented(w, h, p, BitMiracle.LibTiff.Classic.Orientation.TOPLEFT)) throw new IOException("This picture could not be decoded.");
                for (int i = 0; i < p.Length; i++) { int x = p[i]; p[i] = x & unchecked((int)0xFF00FF00) | (x & 0xFF) << 16 | x >> 16 & 0xFF; }     // ABGR to ARGB
                Bitmap b = new Bitmap(Bitmap.Make(w, h, SKAlphaType.Premul)); Marshal.Copy(p, 0, b.Pixels.GetPixels(), p.Length); b.Pixels.NotifyPixelsChanged(); return b;
            }
        }
        sealed class Quiet : BitMiracle.LibTiff.Classic.TiffErrorHandler { public override void WarningHandler(BitMiracle.LibTiff.Classic.Tiff t, string m, string f, params object[] a) { } public override void ErrorHandler(BitMiracle.LibTiff.Classic.Tiff t, string m, string f, params object[] a) { } }
    }
}
