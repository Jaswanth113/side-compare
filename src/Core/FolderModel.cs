using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;

namespace SideCompare
{
    public enum FileStatus { Pending, Same, Different, Orphan, Error }

    public sealed class Node
    {
        public string Name, Rel;          // Rel is the path below the compared folders
        public bool IsDir, Mixed;         // Mixed: a file on one side and a folder on another
        public Node Parent;
        public List<Node> Children = new List<Node>();
        public FileIO.Item?[] Sides;
        public volatile FileStatus Status;
        public string Error;
        public bool Exists(int side) { return Sides[side].HasValue; }
        /// <summary>-1 when the left file is newer, 1 when the right file is newer, 0 when equal or missing.</summary>
        public int Newer
        {
            get
            {
                if (IsDir || !Exists(0) || !Exists(1)) return 0;
                double s = (Sides[0].Value.TimeUtc - Sides[1].Value.TimeUtc).TotalSeconds;
                return Math.Abs(s) <= 2 ? 0 : s > 0 ? -1 : 1;
            }
        }
        public IEnumerable<Node> Files()
        {
            if (!IsDir) { yield return this; yield break; }
            foreach (Node c in Children) foreach (Node f in c.Files()) yield return f;
        }
    }

    public enum CompareMode { Contents, SizeAndTime, Size }

    public sealed class NameFilter
    {
        readonly List<Regex> include = new List<Regex>(), exclude = new List<Regex>(), excludeDirs = new List<Regex>();
        public readonly string Text;

        /// <summary>
        /// Parses masks separated by semicolons: "*.cs" includes files, "-*.log" excludes files and
        /// "-node_modules\" excludes folders.
        /// </summary>
        public NameFilter(string text)
        {
            Text = (text ?? "").Trim();
            foreach (string part in Text.Split(';', '\n'))
            {
                string p = part.Trim();
                if (p.Length == 0) continue;
                bool minus = p[0] == '-';
                if (minus) p = p.Substring(1).Trim();
                bool dir = p.EndsWith("\\") || p.EndsWith("/");
                p = p.TrimEnd('\\', '/');
                if (p.Length == 0 || dir && !minus) continue;
                string rx = "^" + Regex.Escape(p).Replace("\\*", ".*").Replace("\\?", ".") + "$";
                (dir ? excludeDirs : minus ? exclude : include).Add(new Regex(rx, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
            }
        }

        public bool Accepts(string name, bool isDir)
        {
            foreach (Regex r in isDir ? excludeDirs : exclude) if (r.IsMatch(name)) return false;
            if (isDir || include.Count == 0) return true;
            foreach (Regex r in include) if (r.IsMatch(name)) return true;
            return false;
        }
    }

    public sealed class FolderScanner
    {
        public readonly string[] Roots;
        public readonly CompareMode Mode;
        public readonly NameFilter Filter;
        readonly CancellationToken cancel;
        readonly ConcurrentDictionary<string, bool> cache;
        public volatile int Scanned, Compared, ToCompare;
        public volatile string Current = "";

        public FolderScanner(string[] roots, CompareMode mode, NameFilter filter, ConcurrentDictionary<string, bool> cache, CancellationToken cancel)
        {
            Roots = roots; Mode = mode; Filter = filter; this.cancel = cancel;
            this.cache = cache ?? new ConcurrentDictionary<string, bool>();
        }

        /// <summary>Lists every folder. File statuses may still be Pending afterwards.</summary>
        public Node Scan()
        {
            Node root = new Node { Name = "", Rel = "", IsDir = true, Sides = new FileIO.Item?[Roots.Length] };
            for (int i = 0; i < Roots.Length; i++)
                if (Roots[i].Length > 0 && Directory.Exists(FileIO.Long(Roots[i])))
                    root.Sides[i] = new FileIO.Item { Name = "", IsDir = true };
            Stack<Node> work = new Stack<Node>();
            work.Push(root);
            while (work.Count > 0)
            {
                cancel.ThrowIfCancellationRequested();
                Node dir = work.Pop();
                Current = dir.Rel;
                Fill(dir);
                foreach (Node c in dir.Children)
                    if (c.IsDir) work.Push(c);
            }
            Aggregate(root);
            return root;
        }

        void Fill(Node dir)
        {
            Dictionary<string, Node> byName = new Dictionary<string, Node>(Os.Names);
            for (int s = 0; s < Roots.Length; s++)
            {
                if (!dir.Exists(s) || !dir.Sides[s].Value.IsDir || dir.Sides[s].Value.IsLink) continue;
                List<FileIO.Item> items;
                try { items = FileIO.List(Path.Combine(Roots[s], dir.Rel)); }
                catch (IOException e) { dir.Error = e.Message; continue; }
                foreach (FileIO.Item it in items)
                {
                    if (!Filter.Accepts(it.Name, it.IsDir)) continue;
                    Scanned++;
                    Node n;
                    if (!byName.TryGetValue(it.Name, out n))
                    {
                        n = new Node { Name = it.Name, Rel = dir.Rel.Length == 0 ? it.Name : Path.Combine(dir.Rel, it.Name), IsDir = it.IsDir, Parent = dir, Sides = new FileIO.Item?[Roots.Length] };
                        byName.Add(it.Name, n);
                        dir.Children.Add(n);
                    }
                    else if (n.IsDir != it.IsDir) { n.Mixed = true; n.IsDir = false; n.Error = "A file on one side has the same name as a folder on the other."; }
                    n.Sides[s] = it;
                }
            }
            dir.Children.Sort(ByName);
            foreach (Node n in dir.Children) if (!n.IsDir) n.Status = QuickStatus(n);
        }

        public static int ByName(Node a, Node b)
        {
            if (a.IsDir != b.IsDir) return a.IsDir ? -1 : 1;
            return NaturalCompare(a.Name, b.Name);
        }

        public static int NaturalCompare(string a, string b) { return Os.NaturalCompare(a, b); }

        FileStatus QuickStatus(Node n)
        {
            if (n.Mixed) return FileStatus.Error;
            FileIO.Item? first = null;
            bool sizeDiff = false, timeDiff = false, cloud = false;
            foreach (FileIO.Item? s in n.Sides)
            {
                if (!s.HasValue) return FileStatus.Orphan;
                cloud |= s.Value.CloudOnly;
                if (!first.HasValue) { first = s; continue; }
                sizeDiff |= s.Value.Size != first.Value.Size;
                timeDiff |= Math.Abs((s.Value.TimeUtc - first.Value.TimeUtc).TotalSeconds) > 2;
            }
            if (Mode == CompareMode.Size) return sizeDiff ? FileStatus.Different : FileStatus.Same;
            // Reading a cloud-only file would download it, so those are judged by size and time.
            if (Mode == CompareMode.SizeAndTime || cloud) return sizeDiff || timeDiff ? FileStatus.Different : FileStatus.Same;
            if (sizeDiff && n.Sides.Length == 2) return FileStatus.Different;
            ToCompare++;
            return FileStatus.Pending;
        }

        /// <summary>Reads the files that listing alone could not decide.</summary>
        public void CompareContents(Node root)
        {
            foreach (Node n in new List<Node>(root.Files()))
            {
                if (n.Status != FileStatus.Pending) continue;
                cancel.ThrowIfCancellationRequested();
                Current = n.Rel;
                bool same = true;
                for (int s = 1; s < Roots.Length && same; s++)
                {
                    try { same = SameFile(n, 0, s); }
                    catch (IOException e) { n.Error = e.Message; }
                    catch (UnauthorizedAccessException e) { n.Error = e.Message; }
                }
                n.Status = n.Error != null ? FileStatus.Error : same ? FileStatus.Same : FileStatus.Different;
                Compared++;
            }
            Aggregate(root);
        }

        /// <summary>Byte comparison of two sides, remembered until either file changes.</summary>
        public bool SameFile(Node n, int a, int b)
        {
            FileIO.Item x = n.Sides[a].Value, y = n.Sides[b].Value;
            if (x.Size != y.Size) return false;
            string p = Path.Combine(Roots[a], n.Rel), q = Path.Combine(Roots[b], n.Rel);
            string key = p + "|" + x.Size + "|" + x.TimeUtc.Ticks + "|" + q + "|" + y.Size + "|" + y.TimeUtc.Ticks;
            bool same;
            if (cache.TryGetValue(key, out same)) return same;
            same = FileIO.SameContents(p, q, delegate { return cancel.IsCancellationRequested; });
            cache[key] = same;
            return same;
        }

        /// <summary>Works out folder statuses from their contents.</summary>
        public static FileStatus Aggregate(Node n)
        {
            if (!n.IsDir) return n.Status;
            bool diff = false, pending = false, error = n.Error != null, missing = false;
            foreach (FileIO.Item? s in n.Sides) missing |= !s.HasValue;
            foreach (Node c in n.Children)
            {
                FileStatus s = Aggregate(c);
                diff |= s == FileStatus.Different || s == FileStatus.Orphan;
                pending |= s == FileStatus.Pending;
                error |= s == FileStatus.Error;
            }
            n.Status = missing ? FileStatus.Orphan : error ? FileStatus.Error : diff ? FileStatus.Different : pending ? FileStatus.Pending : FileStatus.Same;
            return n.Status;
        }
    }

    public enum SyncAction { None, CopyRight, CopyLeft, DeleteLeft, DeleteRight, Conflict }
    public enum SyncMode { UpdateRight, UpdateLeft, UpdateBoth, MirrorRight, MirrorLeft }

    public static class SyncPlan
    {
        public static SyncAction For(Node n, SyncMode mode)
        {
            // A folder that could not be read looks empty, so nothing beneath it may be copied over or deleted.
            for (Node p = n; p != null; p = p.Parent) if (p.Error != null) return SyncAction.Conflict;
            foreach (FileIO.Item? s in n.Sides) if (s.HasValue && s.Value.IsLink) return SyncAction.None;
            if (n.Status == FileStatus.Same || n.IsDir && n.Exists(0) && n.Exists(1)) return SyncAction.None;
            if (n.Status == FileStatus.Error || n.Status == FileStatus.Pending) return SyncAction.Conflict;
            bool l = n.Exists(0), r = n.Exists(1);
            switch (mode)
            {
                case SyncMode.MirrorRight: return l ? SyncAction.CopyRight : SyncAction.DeleteRight;
                case SyncMode.MirrorLeft: return r ? SyncAction.CopyLeft : SyncAction.DeleteLeft;
                case SyncMode.UpdateRight:
                    if (!r) return SyncAction.CopyRight;
                    if (!l) return SyncAction.None;
                    return n.Newer < 0 ? SyncAction.CopyRight : n.Newer == 0 ? SyncAction.Conflict : SyncAction.None;
                case SyncMode.UpdateLeft:
                    if (!l) return SyncAction.CopyLeft;
                    if (!r) return SyncAction.None;
                    return n.Newer > 0 ? SyncAction.CopyLeft : n.Newer == 0 ? SyncAction.Conflict : SyncAction.None;
                default:
                    if (!r) return SyncAction.CopyRight;
                    if (!l) return SyncAction.CopyLeft;
                    return n.Newer < 0 ? SyncAction.CopyRight : n.Newer > 0 ? SyncAction.CopyLeft : SyncAction.Conflict;
            }
        }
    }

    public enum MergeAction { Unchanged, TakeLeft, TakeRight, Combine, Conflict, Delete }

    public static class FolderMergePlan
    {
        /// <summary>Sides are left, base, right. equal(a, b) compares the contents of two sides.</summary>
        public static MergeAction For(Node n, bool hasBase, Func<int, int, bool> equal)
        {
            for (Node p = n; p != null; p = p.Parent) if (p.Error != null) return MergeAction.Conflict;
            bool l = n.Exists(0), b = n.Exists(1), r = n.Exists(2);
            if (!hasBase)
            {
                if (l && r) return equal(0, 2) ? MergeAction.Unchanged : MergeAction.Conflict;
                return l ? MergeAction.TakeLeft : MergeAction.TakeRight;
            }
            if (l && r)
            {
                if (equal(0, 2)) return MergeAction.Unchanged;
                if (!b) return MergeAction.Conflict;
                if (equal(1, 0)) return MergeAction.TakeRight;
                if (equal(1, 2)) return MergeAction.TakeLeft;
                return MergeAction.Combine;
            }
            if (!l && !r) return MergeAction.Delete;
            int side = l ? 0 : 2;
            if (!b) return l ? MergeAction.TakeLeft : MergeAction.TakeRight;
            // Deleted on one side: safe only if the other side left the file alone.
            return equal(1, side) ? MergeAction.Delete : MergeAction.Conflict;
        }
    }
}
