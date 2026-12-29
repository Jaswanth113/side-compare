using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace SideCompare.Tests
{
    /// <summary>Runs every public static method named "Test..." in this assembly, or those whose "Class.Method" contains the first argument.
    /// A second argument such as "2/4" runs the second of four equal shares, so that shares can run at the same time.</summary>
    static class Runner
    {
        public static string Temp;

        [STAThread]
        static int Main(string[] args)
        {
            Temp = Path.Combine(Path.GetTempPath(), "Side-CompareTests-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(Temp);
            // Never touch the real user's settings.
            Environment.SetEnvironmentVariable("SIDECOMPARE_DATA", Path.Combine(Temp, "data"));
            string[] share = args.Length > 1 ? args[1].Split('/') : new[] { "1", "1" }; int mine = int.Parse(share[0]) - 1, shares = int.Parse(share[1]), n = 0;
            int passed = 0; List<string> failed = new List<string>();
            foreach (Type t in Assembly.GetExecutingAssembly().GetTypes())
            {
                if (t.Namespace != "SideCompare.Tests") continue;
                foreach (MethodInfo m in t.GetMethods(BindingFlags.Static | BindingFlags.Public))
                {
                    if (!m.Name.StartsWith("Test") || m.GetParameters().Length > 0 || args.Length > 0 && (t.Name + "." + m.Name).IndexOf(args[0], StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (n++ % shares != mine) continue;
                    try { m.Invoke(null, null); passed++; }
                    catch (TargetInvocationException e)
                    {
                        failed.Add(t.Name + "." + m.Name);
                        Console.WriteLine("FAIL " + t.Name + "." + m.Name + ": " + e.InnerException);
                    }
                }
            }
            try { Directory.Delete(Temp, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            if (passed + failed.Count == 0) { Console.WriteLine("No tests matched"); return 1; }
            Console.WriteLine(passed + " passed, " + failed.Count + " failed");
            return failed.Count == 0 ? 0 : 1;
        }

        public static string NewDir()
        {
            string d = Path.Combine(Temp, Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(d);
            return d;
        }

        public static string Write(string dir, string name, string text)
        {
            string p = Path.Combine(dir, name);
            Directory.CreateDirectory(Path.GetDirectoryName(p));
            File.WriteAllText(p, text);
            return p;
        }
    }

    static class Check
    {
        public static void True(bool ok, string what) { if (!ok) throw new Exception("Expected: " + what); }
        public static void Equal<T>(T expected, T actual, string what = "")
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception(what + " expected <" + expected + "> but was <" + actual + ">");
        }
    }
}
