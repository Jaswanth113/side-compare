using System;
using System.Collections.Generic;
using System.IO;

namespace SideCompare
{
    /// <summary>Small line-based colouring: keywords, strings, comments and numbers.</summary>
    public sealed class Highlighter
    {
        public const byte Plain = 0, Keyword = 1, Str = 2, Comment = 3, Number = 4;

        public readonly string Name;
        readonly HashSet<string> words;
        readonly string line1, line2, blockStart, blockEnd, quotes;
        readonly bool keyValue, ignoreCase;

        Highlighter(string name, string line1, string line2, string blockStart, string blockEnd, string quotes, string words, bool keyValue = false, bool ignoreCase = false)
        {
            Name = name; this.line1 = line1; this.line2 = line2; this.blockStart = blockStart; this.blockEnd = blockEnd; this.quotes = quotes;
            this.keyValue = keyValue; this.ignoreCase = ignoreCase;
            this.words = new HashSet<string>(words.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries), ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        }

        public bool HasBlocks { get { return blockStart != null; } }

        const string CWords = "abstract as async await base bool break byte case catch char class const constructor continue default delegate delete do double else enum event explicit export extends extern false final finally fixed float for foreach from func function get go goto if implements implicit import in inline instanceof int interface internal is let lock long match mod mut namespace new nil null object of operator out override package params private protected public readonly ref return sealed self set short signed sizeof static string struct super switch template this throw throws trait true try type typedef typeof uint ulong undefined unsafe unsigned use using var virtual void volatile where while with yield fn impl pub crate dyn";

        public static readonly Highlighter None = new Highlighter("Plain text", null, null, null, null, "", "");
        static readonly Highlighter C = new Highlighter("C-family code", "//", null, "/*", "*/", "\"'`", CWords);
        static readonly Highlighter Python = new Highlighter("Python", "#", null, null, null, "\"'", "and as assert async await break class continue def del elif else except False finally for from global if import in is lambda None nonlocal not or pass raise return True try while with yield match case self");
        static readonly Highlighter Shell = new Highlighter("Shell script", "#", null, null, null, "\"'", "if then else elif fi for while do done case esac function in return exit local export set unset echo foreach param process begin end try catch finally throw switch break continue", false, true);
        static readonly Highlighter Batch = new Highlighter("Batch file", "::", "rem ", null, null, "\"", "if else for in do set setlocal endlocal echo call goto exit not exist defined errorlevel pause cd", false, true);
        static readonly Highlighter Config = new Highlighter("Configuration", "#", ";", null, null, "\"'", "true false yes no on off null", true, true);
        static readonly Highlighter Yaml = new Highlighter("YAML", "#", null, null, null, "\"'", "true false yes no null", true);
        static readonly Highlighter Json = new Highlighter("JSON", "//", null, "/*", "*/", "\"", "true false null");
        static readonly Highlighter Markup = new Highlighter("HTML and XML", null, null, "<!--", "-->", "\"", "");
        static readonly Highlighter Css = new Highlighter("Style sheet", null, null, "/*", "*/", "\"'", "important media import supports keyframes");
        static readonly Highlighter Sql = new Highlighter("SQL", "--", null, "/*", "*/", "'", "select from where and or not in is null insert into values update set delete create table alter drop index view join left right inner outer on group by order having limit as distinct union all case when then else end primary key foreign references default unique constraint begin commit rollback", false, true);
        public static readonly Highlighter[] All = { None, C, Python, Shell, Batch, Config, Yaml, Json, Markup, Css, Sql };

        public static Highlighter ForFile(string path)
        {
            string name = Path.GetFileName(path).ToLowerInvariant();
            if (name.StartsWith(".env") || name == ".gitconfig" || name == ".gitignore" || name == ".editorconfig" || name == ".npmrc" || name == "dockerfile") return Config;
            switch (Path.GetExtension(name))
            {
                case ".cs": case ".c": case ".h": case ".cpp": case ".hpp": case ".cc": case ".java": case ".js": case ".jsx": case ".ts": case ".tsx": case ".mjs": case ".cjs":
                case ".go": case ".rs": case ".swift": case ".kt": case ".php": case ".dart": case ".scala": return C;
                case ".py": case ".pyw": return Python;
                case ".sh": case ".bash": case ".ps1": case ".psm1": case ".rb": case ".pl": return Shell;
                case ".bat": case ".cmd": return Batch;
                case ".ini": case ".cfg": case ".conf": case ".toml": case ".properties": case ".env": case ".reg": return Config;
                case ".yml": case ".yaml": return Yaml;
                case ".json": case ".jsonc": return Json;
                case ".xml": case ".html": case ".htm": case ".xaml": case ".svg": case ".csproj": case ".config": case ".vue": return Markup;
                case ".css": case ".scss": case ".less": return Css;
                case ".sql": return Sql;
                default: return None;
            }
        }

        static bool At(string s, int i, string t, bool noCase)
        {
            return t != null && string.Compare(s, i, t, 0, t.Length, noCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) == 0 && i + t.Length <= s.Length;
        }

        /// <summary>Colours one line. kinds may be null when only the end state is wanted. Returns whether the next line starts inside a block comment.</summary>
        public bool Run(string s, bool inBlock, byte[] kinds)
        {
            int i = 0, n = s.Length;
            if (keyValue && !inBlock && kinds != null)
            {
                int cut = s.IndexOfAny(new char[] { '=', ':' }), first = 0;
                while (first < n && char.IsWhiteSpace(s[first])) first++;
                if (first < n && s[first] == '[') { for (int k = first; k < n; k++) kinds[k] = Keyword; return false; }
                if (cut > first && s.IndexOf('#', 0, cut) < 0 && s[first] != ';' && s[first] != '"') { for (int k = first; k < cut; k++) kinds[k] = Keyword; i = cut + 1; }
            }
            while (i < n)
            {
                if (inBlock)
                {
                    int e = s.IndexOf(blockEnd, i, StringComparison.Ordinal), stop = e < 0 ? n : e + blockEnd.Length;
                    if (kinds != null) for (int k = i; k < stop; k++) kinds[k] = Comment;
                    if (e < 0) return true;
                    inBlock = false; i = stop; continue;
                }
                char c = s[i];
                if (blockStart != null && At(s, i, blockStart, false)) { if (kinds != null) for (int k = 0; k < blockStart.Length; k++) kinds[i + k] = Comment; inBlock = true; i += blockStart.Length; continue; }
                bool wordStart = i == 0 || char.IsWhiteSpace(s[i - 1]);
                if (At(s, i, line1, ignoreCase) && (line1 != "#" || wordStart) || At(s, i, line2, ignoreCase) && wordStart)
                {
                    if (kinds != null) for (int k = i; k < n; k++) kinds[k] = Comment;
                    return false;
                }
                if (quotes.IndexOf(c) >= 0)
                {
                    int e = i + 1;
                    while (e < n && s[e] != c) e += s[e] == '\\' ? 2 : 1;
                    e = Math.Min(n, e + 1);
                    if (kinds != null) for (int k = i; k < e; k++) kinds[k] = Str;
                    i = e; continue;
                }
                if (char.IsLetter(c) || c == '_' || c == '$' || c == '@')
                {
                    int e = i + 1;
                    while (e < n && (char.IsLetterOrDigit(s[e]) || s[e] == '_')) e++;
                    if (kinds != null && words.Count > 0 && words.Contains(s.Substring(i, e - i))) for (int k = i; k < e; k++) kinds[k] = Keyword;
                    i = e; continue;
                }
                if (char.IsDigit(c) && this != None)
                {
                    int e = i + 1;
                    while (e < n && (char.IsLetterOrDigit(s[e]) || s[e] == '.')) e++;
                    if (kinds != null) for (int k = i; k < e; k++) kinds[k] = Number;
                    i = e; continue;
                }
                i++;
            }
            return inBlock;
        }
    }
}
