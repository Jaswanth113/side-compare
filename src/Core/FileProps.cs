using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;

namespace SideCompare
{
    public sealed class Prop
    {
        public string Group, Name, Value;
        public Prop(string group, string name, string value) { Group = group; Name = name; Value = value ?? ""; }
    }

    /// <summary>Tags and technical details of media files.</summary>
    public static class MediaProps
    {
        public static List<Prop> Read(string path)
        {
            List<Prop> r = new List<Prop>();
            FileInfo fi = new FileInfo(FileIO.Long(path));
            if (!fi.Exists) throw new FileNotFoundException("The file was not found: " + path);
            r.Add(new Prop("File", "Name", fi.Name));
            r.Add(new Prop("File", "Size", fi.Length.ToString("N0") + " bytes"));
            r.Add(new Prop("File", "Modified", fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss")));
            r.Add(new Prop("Content", "Media data (tags excluded)", MediaHash(path)));
            Os.MediaTags(path, r);
            r.Sort(1, r.Count - 1, Comparer<Prop>.Create(delegate(Prop a, Prop b)
            {
                int c = Rank(a.Group).CompareTo(Rank(b.Group));
                if (c == 0) c = string.CompareOrdinal(a.Group, b.Group);
                return c != 0 ? c : string.CompareOrdinal(a.Name, b.Name);
            }));
            return r;
        }

        static int Rank(string g) { return g == "File" ? 0 : g == "Content" ? 1 : g == "Description" ? 2 : g == "Music" ? 3 : g == "Audio" ? 4 : g == "Video" ? 5 : 6; }

        /// <summary>Turns a name such as "AlbumTitle" into "Album title".</summary>
        public static string Words(string s)
        {
            System.Text.StringBuilder b = new System.Text.StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (i > 0 && char.IsUpper(s[i]) && (char.IsLower(s[i - 1]) || i + 1 < s.Length && char.IsLower(s[i + 1]))) b.Append(' ');
                b.Append(i > 0 && char.IsUpper(s[i]) && i + 1 < s.Length && char.IsLower(s[i + 1]) ? char.ToLowerInvariant(s[i]) : s[i]);
            }
            return b.ToString();
        }

        /// <summary>Hash of the media stream, so files that differ only in their tags can be recognised.</summary>
        public static string MediaHash(string path)
        {
            using (FileStream f = FileIO.OpenRead(path))
            {
                long start = 0, end = f.Length;
                byte[] h = new byte[12];
                int n = f.Read(h, 0, 12);
                if (n >= 10 && h[0] == 'I' && h[1] == 'D' && h[2] == '3')
                    start = Math.Min(end, 10 + ((h[6] & 127) << 21 | (h[7] & 127) << 14 | (h[8] & 127) << 7 | h[9] & 127) + ((h[5] & 16) != 0 ? 10 : 0));
                else if (n >= 8 && h[0] == 'f' && h[1] == 'L' && h[2] == 'a' && h[3] == 'C')
                {
                    long p = 4; byte[] b = new byte[4];
                    while (true)
                    {
                        f.Position = p;
                        if (f.Read(b, 0, 4) < 4) { p = 0; break; }
                        p += 4 + (b[1] << 16 | b[2] << 8 | b[3]);
                        if ((b[0] & 128) != 0) break;
                    }
                    start = Math.Min(p, end);
                }
                else if (n >= 12 && h[0] == 'R' && h[1] == 'I' && h[2] == 'F' && h[3] == 'F' && h[8] == 'W')
                {
                    long p = 12; byte[] b = new byte[8];
                    while (true)
                    {
                        f.Position = p;
                        if (f.Read(b, 0, 8) < 8) break;
                        long size = BitConverter.ToUInt32(b, 4);
                        if (b[0] == 'd' && b[1] == 'a' && b[2] == 't' && b[3] == 'a') { start = p + 8; end = Math.Min(f.Length, start + size); break; }
                        p += 8 + size + (size & 1);
                    }
                }
                if (end - start >= 128)
                {
                    byte[] t = new byte[3];
                    f.Position = end - 128; f.Read(t, 0, 3);
                    if (t[0] == 'T' && t[1] == 'A' && t[2] == 'G') end -= 128;
                }
                f.Position = start;
                using (SHA1 sha = SHA1.Create())
                {
                    byte[] buf = new byte[131072]; long left = end - start; int r;
                    while (left > 0 && (r = f.Read(buf, 0, (int)Math.Min(buf.Length, left))) > 0) { sha.TransformBlock(buf, 0, r, null, 0); left -= r; }
                    sha.TransformFinalBlock(buf, 0, 0);
                    return "SHA-1 " + BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
                }
            }
        }
    }

    /// <summary>Version resources, PE header fields and .NET references of executables.</summary>
    public static class VersionProps
    {
        public static List<Prop> Read(string path)
        {
            List<Prop> r = new List<Prop>();
            FileInfo fi = new FileInfo(FileIO.Long(path));
            if (!fi.Exists) throw new FileNotFoundException("The file was not found: " + path);
            r.Add(new Prop("File", "Name", fi.Name));
            r.Add(new Prop("File", "Size", fi.Length.ToString("N0") + " bytes"));
            r.Add(new Prop("File", "Modified", fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss")));

            Os.VersionInfo(path, r);
            if (ReadHeader(path, r)) ReadAssembly(path, r);
            return r;
        }

        // Returns true when the file is a .NET assembly.
        static bool ReadHeader(string path, List<Prop> r)
        {
            using (FileStream f = FileIO.OpenRead(path)) using (BinaryReader b = new BinaryReader(f))
            {
                try
                {
                    if (b.ReadUInt16() != 0x5A4D) return false;
                    f.Position = 0x3C; f.Position = b.ReadUInt32();
                    if (b.ReadUInt32() != 0x4550) return false;
                    ushort machine = b.ReadUInt16(), sections = b.ReadUInt16();
                    uint stamp = b.ReadUInt32();
                    f.Position += 8;
                    ushort optSize = b.ReadUInt16(), flags = b.ReadUInt16();
                    long opt = f.Position;
                    bool plus = b.ReadUInt16() == 0x20B;
                    string linker = b.ReadByte() + "." + b.ReadByte();
                    f.Position = opt + 16; uint entry = b.ReadUInt32();
                    f.Position = opt + 64; uint checksum = b.ReadUInt32(); ushort sub = b.ReadUInt16(), dll = b.ReadUInt16();
                    f.Position = opt + (plus ? 108 : 92); uint dirs = b.ReadUInt32();
                    bool net = false;
                    if (dirs > 14) { f.Position += 14 * 8; net = b.ReadUInt32() != 0; }

                    r.Add(new Prop("PE header", "Machine", machine == 0x8664 ? "x64" : machine == 0x14C ? "x86" : machine == 0xAA64 ? "ARM64" : "0x" + machine.ToString("X4")));
                    r.Add(new Prop("PE header", "Type", (flags & 0x2000) != 0 ? "DLL" : "Executable"));
                    r.Add(new Prop("PE header", "Subsystem", sub == 2 ? "Windows GUI" : sub == 3 ? "Windows console" : sub == 1 ? "Native" : sub.ToString()));
                    r.Add(new Prop("PE header", "Link timestamp", "0x" + stamp.ToString("X8")));
                    r.Add(new Prop("PE header", "Linker version", linker));
                    r.Add(new Prop("PE header", "Entry point", "0x" + entry.ToString("X8")));
                    r.Add(new Prop("PE header", "Checksum", "0x" + checksum.ToString("X8")));
                    r.Add(new Prop("PE header", "ASLR", (dll & 0x40) != 0 ? "Yes" : "No"));
                    r.Add(new Prop("PE header", "DEP", (dll & 0x100) != 0 ? "Yes" : "No"));
                    f.Position = opt + optSize;
                    for (int i = 0; i < sections; i++)
                    {
                        string name = System.Text.Encoding.ASCII.GetString(b.ReadBytes(8)).TrimEnd('\0');
                        uint vsize = b.ReadUInt32(); f.Position += 28;
                        r.Add(new Prop("Sections", name, vsize.ToString("N0") + " bytes"));
                    }
                    return net;
                }
                catch (EndOfStreamException) { return false; }
            }
        }

        static void ReadAssembly(string path, List<Prop> r)
        {
            try
            {
                AssemblyName n = AssemblyName.GetAssemblyName(Path.GetFullPath(path));
                r.Add(new Prop(".NET", "Assembly name", n.Name));
                r.Add(new Prop(".NET", "Assembly version", n.Version.ToString()));
                r.Add(new Prop(".NET", "Architecture", n.ProcessorArchitecture.ToString()));
                byte[] t = n.GetPublicKeyToken();
                r.Add(new Prop(".NET", "Public key token", t == null || t.Length == 0 ? "none" : BitConverter.ToString(t).Replace("-", "").ToLowerInvariant()));
            }
            catch (BadImageFormatException) { }
            catch (FileLoadException) { }
        }
    }
}
