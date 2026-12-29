using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace SideCompare
{
    /// <summary>Decides which text differences are unimportant ("minor").</summary>
    public sealed class CompareRules
    {
        public bool IgnoreLeading = true, IgnoreTrailing = true, IgnoreInner, IgnoreCase, IgnoreBlankLines;
        string pattern = "";
        Regex regex;

        /// <summary>Text matching this expression is unimportant. An invalid expression throws ArgumentException.</summary>
        public string Pattern
        {
            get { return pattern; }
            set
            {
                string v = value ?? "";
                regex = v.Length == 0 ? null : new Regex(v, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));
                pattern = v;
            }
        }

        public string Normalize(string s)
        {
            if (regex != null)
            {
                try { s = regex.Replace(s, ""); }
                catch (RegexMatchTimeoutException) { }
            }
            if (IgnoreInner) s = CollapseInner(s);
            if (IgnoreLeading && IgnoreTrailing) s = s.Trim();
            else if (IgnoreLeading) s = s.TrimStart();
            else if (IgnoreTrailing) s = s.TrimEnd();
            if (IgnoreCase) s = s.ToUpperInvariant();
            return s;
        }

        // Leading and trailing whitespace have their own switches, so only the inside is collapsed.
        static string CollapseInner(string s)
        {
            int start = 0, end = s.Length;
            while (start < end && char.IsWhiteSpace(s[start])) start++;
            while (end > start && char.IsWhiteSpace(s[end - 1])) end--;
            StringBuilder sb = new StringBuilder(s.Length);
            sb.Append(s, 0, start);
            for (int i = start; i < end; i++) if (!char.IsWhiteSpace(s[i])) sb.Append(s[i]);
            sb.Append(s, end, s.Length - end);
            return sb.ToString();
        }

        public bool IsIgnorableOrphan(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return IgnoreBlankLines;
            return regex != null && Normalize(s).Trim().Length == 0;
        }

        public CompareRules Clone() { return (CompareRules)MemberwiseClone(); }

        public string Serialize()
        {
            return (IgnoreLeading ? "L" : "") + (IgnoreTrailing ? "T" : "") + (IgnoreInner ? "I" : "")
                + (IgnoreCase ? "C" : "") + (IgnoreBlankLines ? "B" : "") + "|" + Pattern;
        }

        public static CompareRules Parse(string s)
        {
            CompareRules r = new CompareRules();
            int bar = s == null ? -1 : s.IndexOf('|');
            if (bar < 0) return r;
            string flags = s.Substring(0, bar);
            r.IgnoreLeading = flags.Contains("L"); r.IgnoreTrailing = flags.Contains("T");
            r.IgnoreInner = flags.Contains("I"); r.IgnoreCase = flags.Contains("C");
            r.IgnoreBlankLines = flags.Contains("B");
            try { r.Pattern = s.Substring(bar + 1); }
            catch (ArgumentException) { }
            return r;
        }
    }
}
