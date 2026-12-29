using System;
using System.Collections.Generic;

namespace SideCompare
{
    public enum ChunkKind { Same, Left, Right, Both, Conflict }

    /// <summary>A run of lines that is unchanged, changed on one side, or in conflict.</summary>
    public sealed class Chunk
    {
        public ChunkKind Kind;
        public int L0, L1, B0, B1, R0, R1;
    }

    public static class Merge3
    {
        /// <summary>
        /// Three-way merge plan. With no base, every difference between left and right is a conflict.
        /// </summary>
        public static List<Chunk> Plan(IList<string> left, IList<string> bas, IList<string> right)
        {
            List<Chunk> r = new List<Chunk>();
            Dictionary<string, int> ids = new Dictionary<string, int>(StringComparer.Ordinal);
            int[] l = Ids(left, ids), t = Ids(right, ids);
            if (bas == null)
            {
                int[] pair = Match(l, t);
                int i = 0, j = 0;
                while (i < l.Length || j < t.Length)
                {
                    int i0 = i, j0 = j;
                    while (i < l.Length && pair[i] == j && j < t.Length) { i++; j++; }
                    if (i > i0) { r.Add(new Chunk { Kind = ChunkKind.Same, L0 = i0, L1 = i, R0 = j0, R1 = j }); continue; }
                    while (i < l.Length && pair[i] < 0) i++;
                    j = i < l.Length ? pair[i] : t.Length;
                    r.Add(new Chunk { Kind = ChunkKind.Conflict, L0 = i0, L1 = i, R0 = j0, R1 = j });
                }
                return r;
            }

            int[] b = Ids(bas, ids);
            int[] toL = Match(b, l), toR = Match(b, t);
            int bi = 0, li = 0, ri = 0;
            while (bi < b.Length || li < l.Length || ri < t.Length)
            {
                int b0 = bi, l0 = li, r0 = ri;
                while (bi < b.Length && toL[bi] == li && toR[bi] == ri) { bi++; li++; ri++; }
                if (bi > b0) { r.Add(new Chunk { Kind = ChunkKind.Same, L0 = l0, L1 = li, B0 = b0, B1 = bi, R0 = r0, R1 = ri }); continue; }

                // Advance to the next base line that both sides kept.
                while (bi < b.Length && (toL[bi] < 0 || toR[bi] < 0)) bi++;
                li = bi < b.Length ? toL[bi] : l.Length;
                ri = bi < b.Length ? toR[bi] : t.Length;
                Chunk c = new Chunk { L0 = l0, L1 = li, B0 = b0, B1 = bi, R0 = r0, R1 = ri };
                bool lSame = Equal(l, l0, li, b, b0, bi), rSame = Equal(t, r0, ri, b, b0, bi);
                c.Kind = lSame && rSame ? ChunkKind.Same : lSame ? ChunkKind.Right : rSame ? ChunkKind.Left
                    : Equal(l, l0, li, t, r0, ri) ? ChunkKind.Both : ChunkKind.Conflict;
                r.Add(c);
            }
            return r;
        }

        /// <summary>Merges three documents, or returns null when changes conflict.</summary>
        public static string Combine(TextDoc left, TextDoc bas, TextDoc right)
        {
            List<Line> r = new List<Line>();
            foreach (Chunk c in Plan(left.Texts, bas.Texts, right.Texts))
            {
                if (c.Kind == ChunkKind.Conflict) return null;
                r.AddRange(c.Kind == ChunkKind.Right ? right.GetLines(c.R0, c.R1 - c.R0) : left.GetLines(c.L0, c.L1 - c.L0));
            }
            return TextDoc.Join(r, left.DefaultEol);
        }

        static int[] Ids(IList<string> s, Dictionary<string, int> ids)
        {
            int[] r = new int[s.Count];
            for (int i = 0; i < r.Length; i++)
            {
                int id;
                if (!ids.TryGetValue(s[i], out id)) { id = ids.Count; ids.Add(s[i], id); }
                r[i] = id;
            }
            return r;
        }

        static int[] Match(int[] a, int[] b)
        {
            bool[] ca, cb;
            Diff.Compute(a, b, out ca, out cb);
            int[] r = new int[a.Length];
            int j = 0;
            for (int i = 0; i < a.Length; i++)
            {
                if (ca[i]) { r[i] = -1; continue; }
                while (cb[j]) j++;
                r[i] = j++;
            }
            return r;
        }

        static bool Equal(int[] a, int a0, int a1, int[] b, int b0, int b1)
        {
            if (a1 - a0 != b1 - b0) return false;
            for (int i = 0; i < a1 - a0; i++) if (a[a0 + i] != b[b0 + i]) return false;
            return true;
        }
    }
}
