using System;
using System.Collections.Generic;
using System.IO;

namespace SideCompare
{
    public static class FileIO
    {
        public static string Long(string path) { return Os.Long(path); }
        public static List<Item> List(string dir) { return Os.List(dir); }
        public static void Recycle(string path) { Os.Recycle(path); }

        public static byte[] ReadAll(string path)
        {
            using (FileStream f = OpenRead(path))
            {
                bool small = IntPtr.Size == 4;      // A 32-bit program has room for much less.
                if (f.Length > (small ? 200L << 20 : 1L << 30)) throw new IOException("This file is larger than " + (small ? "200 MB" : "1 GB") + " and is too big to open.");
                byte[] d = new byte[f.Length];
                int n = 0, r;
                while (n < d.Length && (r = f.Read(d, n, d.Length - n)) > 0) n += r;
                if (n < d.Length) Array.Resize(ref d, n);
                return d;
            }
        }

        public static FileStream OpenRead(string path)
        {
            return new FileStream(Long(path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536, FileOptions.SequentialScan);
        }

        /// <summary>
        /// Writes in place, which keeps permissions, attributes and links. If the write fails part
        /// way, the original contents are put back before the error is reported.
        /// </summary>
        public static void WriteAll(string path, byte[] data, bool backup)
        {
            string lp = Long(path);
            byte[] original = File.Exists(lp) ? ReadAll(path) : null;
            if (backup && original != null) File.Copy(lp, Long(path + ".bak"), true);
            try { WriteBytes(lp, data); }
            catch (IOException)
            {
                if (original != null) try { WriteBytes(lp, original); } catch (IOException) { }
                throw;
            }
        }

        // OpenOrCreate rather than Create, because Create is refused on hidden files such as .env.
        static void WriteBytes(string path, byte[] data)
        {
            using (FileStream f = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read))
            {
                f.Write(data, 0, data.Length);
                f.SetLength(data.Length);
                f.Flush(true);
            }
        }

        public static bool SameContents(string a, string b, Func<bool> cancelled)
        {
            byte[] x = new byte[131072], y = new byte[131072];
            using (FileStream f = OpenRead(a)) using (FileStream g = OpenRead(b))
            {
                if (f.Length != g.Length) return false;
                while (true)
                {
                    if (cancelled != null && cancelled()) throw new OperationCanceledException();
                    int n = Fill(f, x), m = Fill(g, y);
                    if (n != m) return false;
                    if (n == 0) return true;
                    for (int i = 0; i < n; i++) if (x[i] != y[i]) return false;
                }
            }
        }

        static int Fill(Stream s, byte[] buffer)
        {
            int n = 0, r;
            while (n < buffer.Length && (r = s.Read(buffer, n, buffer.Length - n)) > 0) n += r;
            return n;
        }

        public struct Item
        {
            public string Name; public bool IsDir, IsLink, CloudOnly; public long Size; public DateTime TimeUtc; public FileAttributes Attr;
        }

        // ---- operations ----

        public static void CopyFile(string from, string to)
        {
            Directory.CreateDirectory(Long(System.IO.Path.GetDirectoryName(to)));
            string lt = Long(to);
            if (Directory.Exists(lt)) throw new IOException("A folder with the same name is in the way: " + to);
            if (File.Exists(lt))
            {
                FileAttributes a = File.GetAttributes(lt);
                if ((a & (FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System)) != 0)
                    File.SetAttributes(lt, FileAttributes.Normal);
            }
            File.Copy(Long(from), lt, true);
        }
    }
}
