namespace SideCompare.Tests
{
    /// <summary>Lets the shared tests write names with a backslash on every system.</summary>
    static class Path
    {
        public static readonly char DirectorySeparatorChar = System.IO.Path.DirectorySeparatorChar;
        public static string Combine(params string[] parts) { return System.IO.Path.Combine(Array.ConvertAll(parts, p => p.Replace('\\', DirectorySeparatorChar))); }
        public static string GetTempPath() { return System.IO.Path.GetTempPath(); }
        public static string GetFileName(string p) { return System.IO.Path.GetFileName(p); }
        public static string GetDirectoryName(string p) { return System.IO.Path.GetDirectoryName(p); }
    }
}
