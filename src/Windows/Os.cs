using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace SideCompare
{
    /// <summary>Everything that Windows does its own way. The Mac and Linux version of this class is in the desktop folder.</summary>
    public static class Os
    {
        public const string Bin = "Recycle Bin", FileManager = "Explorer", EditorFont = "Consolas", CtrlKey = "Ctrl+", AltKey = "Alt+", ShiftKey = "Shift+";
        public static readonly bool HasRegistry = true;
        public static readonly Encoding Ansi = Encoding.Default;
        /// <summary>How file names are matched.</summary>
        public static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

        // ---- files ----

        /// <summary>Adds the \\?\ prefix to long absolute paths so they work without a system policy.</summary>
        public static string Long(string path)
        {
            if (path.Length < 240 || path.StartsWith(@"\\?\")) return path;
            path = path.Replace('/', '\\');
            if (path.StartsWith(@"\\")) return @"\\?\UNC\" + path.Substring(2);
            return path.Length > 2 && path[1] == ':' ? @"\\?\" + path : path;
        }

        public static List<FileIO.Item> List(string dir)
        {
            List<FileIO.Item> r = new List<FileIO.Item>();
            WIN32_FIND_DATA d;
            IntPtr h = FindFirstFileEx(Long(dir).TrimEnd('\\') + @"\*", 1, out d, 0, IntPtr.Zero, 2);
            if (h == new IntPtr(-1))
            {
                int err = Marshal.GetLastWin32Error();
                if (err == 2) return r;
                throw new IOException(new System.ComponentModel.Win32Exception(err).Message);
            }
            try
            {
                do
                {
                    if (d.cFileName == "." || d.cFileName == "..") continue;
                    FileIO.Item i = new FileIO.Item();
                    i.Name = d.cFileName;
                    i.Attr = (FileAttributes)d.dwFileAttributes;
                    i.IsDir = (i.Attr & FileAttributes.Directory) != 0;
                    i.IsLink = (i.Attr & FileAttributes.ReparsePoint) != 0 && (d.dwReserved0 == TagSymlink || d.dwReserved0 == TagMountPoint);
                    i.CloudOnly = (d.dwFileAttributes & (RecallOnOpen | RecallOnDataAccess)) != 0 || (i.Attr & FileAttributes.Offline) != 0;
                    i.Size = ((long)d.nFileSizeHigh << 32) | d.nFileSizeLow;
                    long t = ((long)d.ftWriteHigh << 32) | d.ftWriteLow;
                    i.TimeUtc = t > 0 ? DateTime.FromFileTimeUtc(t) : DateTime.MinValue;
                    r.Add(i);
                } while (FindNextFile(h, out d));
                int end = Marshal.GetLastWin32Error();
                if (end != 18) throw new IOException(new System.ComponentModel.Win32Exception(end).Message);
            }
            finally { FindClose(h); }
            return r;
        }

        /// <summary>
        /// Moves a file or folder to the Recycle Bin. Fails, rather than deleting permanently, when
        /// the item cannot be recycled.
        /// </summary>
        public static void Recycle(string path)
        {
            if (!File.Exists(Long(path)) && !Directory.Exists(Long(path))) return;
            if (path.Length >= 259) throw new IOException("The path is too long for the Recycle Bin, so it was not deleted: " + path);
            string root = System.IO.Path.GetPathRoot(path);
            if (root.StartsWith(@"\\") || new DriveInfo(root).DriveType != DriveType.Fixed)
                throw new IOException("This drive has no Recycle Bin, so the item was not deleted: " + path);
            SHFILEOPSTRUCT op = new SHFILEOPSTRUCT();
            op.wFunc = 3;
            op.pFrom = path + "\0\0";
            // Undoable, no confirmation, no progress window, no error window, warn before a permanent delete.
            op.fFlags = 0x40 | 0x10 | 0x4 | 0x400 | 0x4000;
            int rc = SHFileOperation(ref op);
            if (rc != 0 || File.Exists(Long(path)) || Directory.Exists(Long(path)))
                throw new IOException("Windows could not move this item to the Recycle Bin: " + path);
        }

        public static int NaturalCompare(string a, string b) { return StrCmpLogicalW(a, b); }

        public static void Explore(string path) { Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = false }); }
        public static void OpenFolder(string path) { Process.Start("explorer.exe", "\"" + path + "\""); }

        const uint TagSymlink = 0xA000000C, TagMountPoint = 0xA0000003;
        const int RecallOnOpen = 0x40000, RecallOnDataAccess = 0x400000;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WIN32_FIND_DATA
        {
            public int dwFileAttributes;
            public uint ftCreationLow, ftCreationHigh, ftAccessLow, ftAccessHigh, ftWriteLow, ftWriteHigh;
            public uint nFileSizeHigh, nFileSizeLow, dwReserved0, dwReserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string cFileName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string cAlternateFileName;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd; public uint wFunc;
            [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
            [MarshalAs(UnmanagedType.LPWStr)] public string pTo;
            public ushort fFlags;
            // Not read, because 32-bit Windows packs these differently. A cancelled delete is noticed because the item is still there.
            public int aborted; public IntPtr hNameMappings, lpszProgressTitle;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr FindFirstFileEx(string name, int level, out WIN32_FIND_DATA data, int search, IntPtr filter, int flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool FindNextFile(IntPtr h, out WIN32_FIND_DATA data);
        [DllImport("kernel32.dll")]
        static extern bool FindClose(IntPtr h);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHFileOperation(ref SHFILEOPSTRUCT op);
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        static extern int StrCmpLogicalW(string a, string b);

        // ---- the look of standard controls ----

        /// <summary>Shows grey hint text while the box is empty.</summary>
        public static void Cue(TextBox t, string hint) { t.HandleCreated += delegate { SendMessage(t.Handle, 0x1501, new IntPtr(1), hint); }; }

        public static void ThemeScrollbars(Control c)
        {
            if (c is ListBox || c is TextBoxBase) SetWindowTheme(c.Handle, Settings.Dark ? "DarkMode_Explorer" : "Explorer", null);
        }

        public static void TitleBar(Form f)
        {
            int on = Settings.Dark ? 1 : 0;
            DwmSetWindowAttribute(f.Handle, 20, ref on, 4);
            // Windows 11 can colour the title bar itself. Windows 10 ignores this.
            int caption = ColorTranslator.ToWin32(Theme.Menu);
            DwmSetWindowAttribute(f.Handle, 35, ref caption, 4);
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string id);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);

        // ---- choosing a folder, with the modern picker that Windows Forms does not expose ----

        public static string PickFolder(IWin32Window owner, string start)
        {
            if (Dlg.AutoAnswer != null) return null;
            IFileOpenDialog d = (IFileOpenDialog)new FileOpenDialogRCW();
            try
            {
                uint o; d.GetOptions(out o); d.SetOptions(o | 0x20 | 0x40);   // folders, file system only
                Guid iid = typeof(IShellItem).GUID; IShellItem item;
                if (start.Length > 0 && Directory.Exists(start) && SHCreateItemFromParsingName(start, IntPtr.Zero, ref iid, out item) == 0) d.SetFolder(item);
                if (d.Show(owner == null ? IntPtr.Zero : owner.Handle) != 0) return null;
                d.GetResult(out item);
                IntPtr p; item.GetDisplayName(0x80058000, out p);
                string path = Marshal.PtrToStringUni(p); Marshal.FreeCoTaskMem(p);
                return path;
            }
            finally { Marshal.ReleaseComObject(d); }
        }

        [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")] class FileOpenDialogRCW { }
        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem { void BindToHandler(); void GetParent(); void GetDisplayName(uint sigdn, out IntPtr name); }
        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOpenDialog
        {
            [PreserveSig] int Show(IntPtr parent);
            void SetFileTypes(); void SetFileTypeIndex(); void GetFileTypeIndex(); void Advise(); void Unadvise();
            void SetOptions(uint o); void GetOptions(out uint o); void SetDefaultFolder(IShellItem i); void SetFolder(IShellItem i);
            void GetFolder(out IShellItem i); void GetCurrentSelection(out IShellItem i); void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string s);
            void GetFileName(out IntPtr s); void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string s); void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string s);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string s); void GetResult(out IShellItem i);
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHCreateItemFromParsingName(string path, IntPtr bc, ref Guid iid, out IShellItem item);

        // ---- media tags ----

        static readonly string[] Skip = { "System.Item", "System.Parsing", "System.Link", "System.Thumbnail", "System.Volume", "System.Storage", "System.FileOwner", "System.ComputerName", "System.Security", "System.NamespaceCLSID", "System.SFGAO", "System.NetworkLocation", "System.Date", "System.ZoneIdentifier", "System.Shell", "System.IsShared", "System.SharedWith", "System.SharingStatus", "System.Kind", "System.PerceivedType", "System.ContentType", "System.FileExtension", "System.FileAttributes", "System.FileName", "System.ApplicationName", "System.OfflineAvailability", "System.OfflineStatus", "System.FilePlaceholder", "System.StorageProvider", "System.Search", "System.NotUserContent", "System.AppZone", "System.LastWriter", "System.Home", "System.ExpandoProperties", "System.Status", "System.FileOffline", "System.IsFolder", "System.Audio.Format" };

        /// <summary>Adds what the Windows property system knows about a media file.</summary>
        public static void MediaTags(string path, List<Prop> r)
        {
            Guid iid = typeof(IPropertyStore).GUID;
            IPropertyStore store;
            if (SHGetPropertyStoreFromParsingName(Path.GetFullPath(path), IntPtr.Zero, 0, ref iid, out store) != 0 || store == null) return;
            try
            {
                uint n; store.GetCount(out n);
                for (uint i = 0; i < n; i++)
                {
                    PROPERTYKEY key; PROPVARIANT v = new PROPVARIANT(); IntPtr namePtr;
                    if (store.GetAt(i, out key) != 0 || PSGetNameFromPropertyKey(ref key, out namePtr) != 0) continue;
                    string name = Marshal.PtrToStringUni(namePtr); Marshal.FreeCoTaskMem(namePtr);
                    if (IsSkipped(name) || store.GetValue(ref key, ref v) != 0) continue;
                    try
                    {
                        IntPtr text;
                        if (v.vt == 0 || PSFormatForDisplayAlloc(ref key, ref v, 0, out text) != 0) continue;
                        string value = Marshal.PtrToStringUni(text).Replace("\u200e", "").Replace("\u200f", ""); Marshal.FreeCoTaskMem(text);
                        if (value.Length == 0) continue;
                        string[] parts = name.Split('.');
                        string group = parts.Length > 2 ? MediaProps.Words(parts[1]) : "Description";
                        r.Add(new Prop(group, MediaProps.Words(parts[parts.Length - 1]), value));
                    }
                    finally { PropVariantClear(ref v); }
                }
            }
            finally { Marshal.ReleaseComObject(store); }
        }

        static bool IsSkipped(string name)
        {
            if (name == "System.Size" || name == "System.ItemNameDisplay") return true;
            foreach (string s in Skip) if (name.StartsWith(s, StringComparison.Ordinal)) return true;
            return false;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        struct PROPERTYKEY { public Guid fmtid; public uint pid; }
        [StructLayout(LayoutKind.Sequential)]
        struct PROPVARIANT { public ushort vt, r1, r2, r3; public IntPtr a, b; }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int GetAt(uint i, out PROPERTYKEY key);
            [PreserveSig] int GetValue(ref PROPERTYKEY key, ref PROPVARIANT v);
            [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT v);
            [PreserveSig] int Commit();
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHGetPropertyStoreFromParsingName(string path, IntPtr bc, int flags, ref Guid iid, out IPropertyStore store);
        [DllImport("propsys.dll")]
        static extern int PSGetNameFromPropertyKey(ref PROPERTYKEY key, out IntPtr name);
        [DllImport("propsys.dll")]
        static extern int PSFormatForDisplayAlloc(ref PROPERTYKEY key, ref PROPVARIANT v, int flags, out IntPtr text);
        [DllImport("ole32.dll")]
        static extern int PropVariantClear(ref PROPVARIANT v);

        // ---- program versions ----

        public static void VersionInfo(string path, List<Prop> r)
        {
            FileVersionInfo v = FileVersionInfo.GetVersionInfo(Path.GetFullPath(path));
            r.Add(new Prop("Version", "File version (numeric)", v.FileMajorPart + "." + v.FileMinorPart + "." + v.FileBuildPart + "." + v.FilePrivatePart));
            r.Add(new Prop("Version", "Product version (numeric)", v.ProductMajorPart + "." + v.ProductMinorPart + "." + v.ProductBuildPart + "." + v.ProductPrivatePart));
            string[,] s =
            {
                { "File version", v.FileVersion }, { "Product version", v.ProductVersion }, { "Description", v.FileDescription },
                { "Product name", v.ProductName }, { "Company", v.CompanyName }, { "Copyright", v.LegalCopyright }, { "Trademarks", v.LegalTrademarks },
                { "Internal name", v.InternalName }, { "Original filename", v.OriginalFilename }, { "Comments", v.Comments },
                { "Private build", v.PrivateBuild }, { "Special build", v.SpecialBuild }, { "Language", v.Language }
            };
            for (int i = 0; i < s.GetLength(0); i++) if (!string.IsNullOrEmpty(s[i, 1])) r.Add(new Prop("Version", s[i, 0], s[i, 1].Trim()));
            r.Add(new Prop("Version", "Debug build", v.IsDebug ? "Yes" : "No"));
            r.Add(new Prop("Version", "Pre-release", v.IsPreRelease ? "Yes" : "No"));
        }

        // ---- pictures ----

        public static Bitmap LoadPicture(byte[] data)
        {
            try
            {
                using (MemoryStream ms = new MemoryStream(data)) using (Image img = Image.FromStream(ms, false, true))
                {
                    if ((long)img.Width * img.Height > PictureDiff.MaxPixels) throw new IOException("This picture is too large to compare.");
                    Rotate(img);
                    Bitmap b = new Bitmap(img.Width, img.Height, PixelFormat.Format32bppArgb);
                    using (Graphics g = Graphics.FromImage(b))
                    {
                        g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                        g.DrawImage(img, new Rectangle(0, 0, b.Width, b.Height), 0, 0, img.Width, img.Height, GraphicsUnit.Pixel);
                    }
                    return b;
                }
            }
            catch (ArgumentException) { return Wic.Load(data); }    // GDI+ does not know the format
        }

        static void Rotate(Image img)
        {
            const int Orientation = 0x112;
            if (Array.IndexOf(img.PropertyIdList, Orientation) < 0) return;
            byte[] v = img.GetPropertyItem(Orientation).Value;
            RotateFlipType[] map = { 0, 0, RotateFlipType.RotateNoneFlipX, RotateFlipType.Rotate180FlipNone, RotateFlipType.Rotate180FlipX,
                RotateFlipType.Rotate90FlipX, RotateFlipType.Rotate90FlipNone, RotateFlipType.Rotate270FlipX, RotateFlipType.Rotate270FlipNone };
            if (v != null && v.Length > 0 && v[0] > 1 && v[0] < map.Length) img.RotateFlip(map[v[0]]);
        }

        // Kept in its own class so the WPF imaging library loads only for formats such as WebP.
        static class Wic
        {
            public static Bitmap Load(byte[] data)
            {
                try
                {
                    System.Windows.Media.Imaging.BitmapFrame f = System.Windows.Media.Imaging.BitmapDecoder.Create(new MemoryStream(data),
                        System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames[0];
                    if ((long)f.PixelWidth * f.PixelHeight > PictureDiff.MaxPixels) throw new IOException("This picture is too large to compare.");
                    System.Windows.Media.Imaging.FormatConvertedBitmap c = new System.Windows.Media.Imaging.FormatConvertedBitmap(f, System.Windows.Media.PixelFormats.Bgra32, null, 0);
                    Bitmap b = new Bitmap(c.PixelWidth, c.PixelHeight, PixelFormat.Format32bppArgb);
                    BitmapData d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                    try { c.CopyPixels(System.Windows.Int32Rect.Empty, d.Scan0, d.Stride * d.Height, d.Stride); }
                    finally { b.UnlockBits(d); }
                    return b;
                }
                catch (NotSupportedException) { throw new IOException("This picture format is not supported on this computer."); }
                catch (FileFormatException) { throw new IOException("This file is damaged or is not a picture."); }
                catch (COMException) { throw new IOException("This picture could not be decoded."); }
            }
        }
    }
}
