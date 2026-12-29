using System;
using System.Collections.Generic;

namespace SideCompare
{
    /// <summary>
    /// Linear-space Myers diff over interned integers. Marks which items on each side have no
    /// partner; the unmarked items of A and B pair up in order.
    /// </summary>
    public static class Diff
    {
        public static void Compute(int[] a, int[] b, out bool[] changedA, out bool[] changedB)
        {
            changedA = new bool[a.Length];
            changedB = new bool[b.Length];

            // Items that never occur on the other side can never match, so they are dropped first.
            // This makes completely different inputs cheap instead of quadratic.
            HashSet<int> inA = new HashSet<int>(a), inB = new HashSet<int>(b);
            int[] mapA, mapB;
            int[] ca = Keep(a, inB, changedA, out mapA);
            int[] cb = Keep(b, inA, changedB, out mapB);

            new Worker(ca, cb, mapA, mapB, changedA, changedB).Run();
            Slide(a, changedA);
            Slide(b, changedB);
        }

        static int[] Keep(int[] items, HashSet<int> other, bool[] changed, out int[] map)
        {
            List<int> kept = new List<int>(items.Length), index = new List<int>(items.Length);
            for (int i = 0; i < items.Length; i++)
            {
                if (other.Contains(items[i])) { kept.Add(items[i]); index.Add(i); }
                else changed[i] = true;
            }
            map = index.ToArray();
            return kept.ToArray();
        }

        // Moves each changed run down while its first item equals the item after it. The matched
        // sequence keeps the same values, so the pairing stays valid, and runs end on natural
        // boundaries such as closing braces.
        static void Slide(int[] items, bool[] changed)
        {
            int n = items.Length, i = 0;
            while (i < n)
            {
                if (!changed[i]) { i++; continue; }
                int start = i, end = i;
                while (end < n && changed[end]) end++;
                while (end < n && !changed[end] && items[start] == items[end])
                {
                    changed[start++] = false;
                    changed[end++] = true;
                    while (end < n && changed[end]) end++;
                }
                i = end;
            }
        }

        sealed class Worker
        {
            readonly int[] a, b, mapA, mapB, down, up;
            readonly bool[] changedA, changedB;
            readonly int max, costCap;

            public Worker(int[] a, int[] b, int[] mapA, int[] mapB, bool[] changedA, bool[] changedB)
            {
                this.a = a; this.b = b; this.mapA = mapA; this.mapB = mapB;
                this.changedA = changedA; this.changedB = changedB;
                max = a.Length + b.Length + 1;
                down = new int[2 * max + 2];
                up = new int[2 * max + 2];
                costCap = Math.Max(1024, (int)Math.Sqrt(max));
            }

            public void Run()
            {
                Stack<int[]> work = new Stack<int[]>();
                work.Push(new int[] { 0, a.Length, 0, b.Length });
                while (work.Count > 0)
                {
                    int[] w = work.Pop();
                    int a0 = w[0], a1 = w[1], b0 = w[2], b1 = w[3];
                    while (a0 < a1 && b0 < b1 && a[a0] == b[b0]) { a0++; b0++; }
                    while (a0 < a1 && b0 < b1 && a[a1 - 1] == b[b1 - 1]) { a1--; b1--; }

                    if (a0 == a1) { for (int j = b0; j < b1; j++) changedB[mapB[j]] = true; continue; }
                    if (b0 == b1) { for (int i = a0; i < a1; i++) changedA[mapA[i]] = true; continue; }

                    int x, y;
                    Split(a0, a1, b0, b1, out x, out y);
                    bool stuck = (x == a0 && y == b0) || (x == a1 && y == b1);
                    if (stuck || x < a0 || x > a1 || y < b0 || y > b1)
                    {
                        for (int i = a0; i < a1; i++) changedA[mapA[i]] = true;
                        for (int j = b0; j < b1; j++) changedB[mapB[j]] = true;
                        continue;
                    }
                    work.Push(new int[] { x, a1, y, b1 });
                    work.Push(new int[] { a0, x, b0, y });
                }
            }

            // Finds a point on an optimal path by searching from both ends until they meet. Past the
            // cost cap it settles for the furthest point reached, which keeps huge inputs responsive.
            void Split(int a0, int a1, int b0, int b1, out int splitX, out int splitY)
            {
                int downK = a0 - b0, upK = a1 - b1;
                int delta = (a1 - a0) - (b1 - b0);
                bool odd = (delta & 1) != 0;
                int downOff = max - downK, upOff = max - upK;
                int maxD = (a1 - a0 + b1 - b0) / 2 + 1;
                down[downOff + downK + 1] = a0;
                up[upOff + upK - 1] = a1;

                for (int d = 0; d <= maxD; d++)
                {
                    int bestSum = -1, bestX = a0, bestY = b0;
                    for (int k = downK - d; k <= downK + d; k += 2)
                    {
                        int x;
                        if (k == downK - d) x = down[downOff + k + 1];
                        else
                        {
                            x = down[downOff + k - 1] + 1;
                            if (k < downK + d && down[downOff + k + 1] >= x) x = down[downOff + k + 1];
                        }
                        int y = x - k;
                        while (x < a1 && y < b1 && a[x] == b[y]) { x++; y++; }
                        down[downOff + k] = x;
                        if (x <= a1 && y <= b1 && y >= b0 && x + y > bestSum) { bestSum = x + y; bestX = x; bestY = y; }
                        if (odd && upK - d < k && k < upK + d && up[upOff + k] <= x)
                        {
                            splitX = x; splitY = x - k; return;
                        }
                    }
                    for (int k = upK - d; k <= upK + d; k += 2)
                    {
                        int x;
                        if (k == upK + d) x = up[upOff + k - 1];
                        else
                        {
                            x = up[upOff + k + 1] - 1;
                            if (k > upK - d && up[upOff + k - 1] < x) x = up[upOff + k - 1];
                        }
                        int y = x - k;
                        while (x > a0 && y > b0 && a[x - 1] == b[y - 1]) { x--; y--; }
                        up[upOff + k] = x;
                        if (!odd && downK - d <= k && k <= downK + d && x <= down[downOff + k])
                        {
                            splitX = down[downOff + k]; splitY = splitX - k; return;
                        }
                    }
                    if (d >= costCap) { splitX = bestX; splitY = bestY; return; }
                }
                splitX = a0; splitY = b0;
            }
        }
    }

    public enum RowKind { Same, Minor, Diff, LeftOnly, RightOnly }

    /// <summary>One aligned row. L or R is -1 where that side has a gap.</summary>
    public struct DiffRow
    {
        public int L, R;
        public RowKind Kind;
        public DiffRow(int l, int r, RowKind kind) { L = l; R = r; Kind = kind; }
    }

    public struct Span
    {
        public int Start, Length;
        public Span(int start, int length) { Start = start; Length = length; }
        public int End { get { return Start + Length; } }
    }

    public static class LineAligner
    {
        const double SimilarThreshold = 0.45;

        public static List<DiffRow> Align(IList<string> left, IList<string> right, CompareRules rules)
        {
            Dictionary<string, int> ids = new Dictionary<string, int>(StringComparer.Ordinal);
            int[] a = Intern(left, rules, ids), b = Intern(right, rules, ids);
            bool[] ca, cb;
            Diff.Compute(a, b, out ca, out cb);

            List<DiffRow> rows = new List<DiffRow>(Math.Max(a.Length, b.Length) + 16);
            int i = 0, j = 0;
            while (i < a.Length || j < b.Length)
            {
                int i0 = i, j0 = j;
                while (i < a.Length && ca[i]) i++;
                while (j < b.Length && cb[j]) j++;
                if (i > i0 || j > j0) AlignBlock(left, i0, i, right, j0, j, rules, rows);
                if (i < a.Length && j < b.Length)
                {
                    rows.Add(new DiffRow(i, j, left[i] == right[j] ? RowKind.Same : RowKind.Minor));
                    i++; j++;
                }
            }
            return rows;
        }

        static int[] Intern(IList<string> lines, CompareRules rules, Dictionary<string, int> ids)
        {
            int[] result = new int[lines.Count];
            for (int i = 0; i < result.Length; i++)
            {
                string key = rules.Normalize(lines[i]);
                int id;
                if (!ids.TryGetValue(key, out id)) { id = ids.Count; ids.Add(key, id); }
                result[i] = id;
            }
            return result;
        }

        static void AlignBlock(IList<string> left, int i0, int i1, IList<string> right, int j0, int j1,
            CompareRules rules, List<DiffRow> rows)
        {
            int m = i1 - i0, n = j1 - j0;
            if (m > 0 && n > 0 && !(m == 1 && n == 1) && (long)m * n <= 60000)
            {
                Profile[] pa = new Profile[m], pb = new Profile[n];
                for (int i = 0; i < m; i++) pa[i] = new Profile(left[i0 + i]);
                for (int j = 0; j < n; j++) pb[j] = new Profile(right[j0 + j]);
                double[,] best = new double[m + 1, n + 1];
                double[,] score = new double[m, n];
                for (int i = m - 1; i >= 0; i--)
                    for (int j = n - 1; j >= 0; j--)
                    {
                        double s = Profile.Similarity(pa[i], pb[j]);
                        score[i, j] = s >= SimilarThreshold ? s : 0;
                        double v = Math.Max(best[i + 1, j], best[i, j + 1]);
                        if (score[i, j] > 0) v = Math.Max(v, best[i + 1, j + 1] + score[i, j]);
                        best[i, j] = v;
                    }
                int x = 0, y = 0, px = 0, py = 0;
                while (x < m && y < n)
                {
                    if (score[x, y] > 0 && best[x, y] == best[x + 1, y + 1] + score[x, y])
                    {
                        Pad(left, i0 + px, i0 + x, right, j0 + py, j0 + y, rules, rows);
                        rows.Add(new DiffRow(i0 + x, j0 + y, RowKind.Diff));
                        x++; y++; px = x; py = y;
                    }
                    else if (best[x, y] == best[x + 1, y]) x++;
                    else y++;
                }
                Pad(left, i0 + px, i1, right, j0 + py, j1, rules, rows);
                return;
            }
            Pad(left, i0, i1, right, j0, j1, rules, rows);
        }

        // Rows without a similar partner sit side by side where possible, then as orphans.
        static void Pad(IList<string> left, int i, int i1, IList<string> right, int j, int j1,
            CompareRules rules, List<DiffRow> rows)
        {
            while (i < i1 && j < j1) rows.Add(new DiffRow(i++, j++, RowKind.Diff));
            for (; i < i1; i++) rows.Add(new DiffRow(i, -1, rules.IsIgnorableOrphan(left[i]) ? RowKind.Minor : RowKind.LeftOnly));
            for (; j < j1; j++) rows.Add(new DiffRow(-1, j, rules.IsIgnorableOrphan(right[j]) ? RowKind.Minor : RowKind.RightOnly));
        }

        sealed class Profile
        {
            readonly string key;       // name part of "NAME=value" or "name: value" lines
            readonly int[] grams;      // sorted character pairs

            public Profile(string line)
            {
                string t = line.Trim();
                int cut = t.IndexOfAny(new char[] { '=', ':' });
                if (cut > 0 && cut <= 80)
                {
                    string name = t.Substring(0, cut).Trim();
                    if (name.Length > 0 && name.IndexOf(' ') < 0 && name.IndexOf('(') < 0) key = name;
                }
                if (t.Length > 240) t = t.Substring(0, 240);
                grams = new int[Math.Max(0, t.Length - 1)];
                for (int i = 0; i < grams.Length; i++) grams[i] = (t[i] << 16) | t[i + 1];
                Array.Sort(grams);
            }

            public static double Similarity(Profile p, Profile q)
            {
                if (p.key != null && p.key == q.key) return 1.5;
                if (p.grams.Length == 0 || q.grams.Length == 0) return 0;
                int i = 0, j = 0, common = 0;
                while (i < p.grams.Length && j < q.grams.Length)
                {
                    if (p.grams[i] == q.grams[j]) { common++; i++; j++; }
                    else if (p.grams[i] < q.grams[j]) i++;
                    else j++;
                }
                return 2.0 * common / (p.grams.Length + q.grams.Length);
            }
        }
    }

    /// <summary>Character differences inside a pair of lines.</summary>
    public static class InlineDiff
    {
        public static void Compute(string a, string b, bool ignoreCase, out List<Span> left, out List<Span> right)
        {
            left = new List<Span>(); right = new List<Span>();
            string x = ignoreCase ? a.ToUpperInvariant() : a, y = ignoreCase ? b.ToUpperInvariant() : b;
            if (x.Length != a.Length || y.Length != b.Length) { x = a; y = b; }

            int pre = 0, max = Math.Min(x.Length, y.Length);
            while (pre < max && x[pre] == y[pre]) pre++;
            int suf = 0;
            while (suf < max - pre && x[x.Length - 1 - suf] == y[y.Length - 1 - suf]) suf++;
            int m = x.Length - pre - suf, n = y.Length - pre - suf;
            if (m == 0 && n == 0) return;
            if (m == 0 || n == 0 || m > 4000 || n > 4000)
            {
                if (m > 0) left.Add(new Span(pre, m));
                if (n > 0) right.Add(new Span(pre, n));
                return;
            }

            int[] ia = new int[m], ib = new int[n];
            for (int i = 0; i < m; i++) ia[i] = x[pre + i];
            for (int j = 0; j < n; j++) ib[j] = y[pre + j];
            bool[] ca, cb;
            Diff.Compute(ia, ib, out ca, out cb);

            // Matches of one or two characters between changes read as noise, so they join the change.
            int p = 0, q = 0;
            while (p < m && q < n)
            {
                if (ca[p]) { p++; continue; }
                if (cb[q]) { q++; continue; }
                int p0 = p, q0 = q;
                while (p < m && q < n && !ca[p] && !cb[q]) { p++; q++; }
                if (p - p0 < 3)
                {
                    for (int i = p0; i < p; i++) ca[i] = true;
                    for (int j = q0; j < q; j++) cb[j] = true;
                }
            }
            Collect(ca, pre, left);
            Collect(cb, pre, right);
        }

        static void Collect(bool[] changed, int offset, List<Span> spans)
        {
            for (int i = 0; i < changed.Length; i++)
            {
                if (!changed[i]) continue;
                int s = i;
                while (i < changed.Length && changed[i]) i++;
                spans.Add(new Span(offset + s, i - s));
            }
        }
    }
}
