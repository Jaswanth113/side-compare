using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace SideCompare
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e) { Report(e.Exception); };
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e) { Log(e.ExceptionObject as Exception); };
            Settings.Load(); Theme.Load(Settings.Dark);

            string error; SessionInfo session = Parse(args, out error);
            using (MainForm form = new MainForm())
            {
                TextMergeView merge = null;
                form.Load += delegate
                {
                    if (error != null) Dlg.Info(form, "Side-Compare", error);
                    if (session == null) form.NewTab(); else merge = form.Open(session) as TextMergeView;
                };
                Application.Run(form);
                return merge == null || merge.Completed ? 0 : 1;      // Git asks whether the merge was completed.
            }
        }

        /// <summary>
        /// Reads "left right [base output]" with optional /type=... Returns null to show the Home page.
        /// </summary>
        public static SessionInfo Parse(string[] args, out string error)
        {
            error = null;
            SessionType? type = null; List<string> paths = new List<string>();
            foreach (string a in args)
            {
                if (a.StartsWith("/type=", StringComparison.OrdinalIgnoreCase) || a.StartsWith("--type=", StringComparison.OrdinalIgnoreCase))
                {
                    string want = a.Substring(a.IndexOf('=') + 1).Replace(" ", "").Replace("-", "");
                    List<SessionType> hit = Enum.GetValues(typeof(SessionType)).Cast<SessionType>().Where(t => t.ToString().StartsWith(want, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (want.Length == 0 || hit.Count == 0) { error = "Unknown type: " + a; return null; }
                    type = hit[0];
                }
                else paths.Add(FullPath(a));
            }
            if (paths.Count == 0) return type.HasValue ? new SessionInfo { Type = type.Value } : null;
            SessionInfo s = new SessionInfo { Paths = paths };
            s.Type = type ?? (paths.Count > 2 ? Directory.Exists(paths[0]) ? SessionType.FolderMerge : SessionType.TextMerge : Guess(paths[0], paths.Count > 1 ? paths[1] : paths[0]));
            return s;
        }

        static string FullPath(string p)
        {
            string full, sub;
            using (Microsoft.Win32.RegistryKey k = RegSource.Hive(p, out full, out sub)) if (k != null) return p;
            try { return Path.GetFullPath(p); }
            catch (ArgumentException) { return p; } catch (NotSupportedException) { return p; }
        }

        /// <summary>Picks the session type that suits two paths.</summary>
        public static SessionType Guess(string left, string right)
        {
            string p = left.Length > 0 && (File.Exists(left) || Directory.Exists(left)) ? left : right;
            if (Directory.Exists(p)) return SessionType.FolderCompare;
            string full, sub;
            using (Microsoft.Win32.RegistryKey k = RegSource.Hive(p, out full, out sub)) if (k != null) return SessionType.RegistryCompare;
            switch (Path.GetExtension(p).ToLowerInvariant())
            {
                case ".png": case ".jpg": case ".jpeg": case ".gif": case ".bmp": case ".tif": case ".tiff": case ".ico": case ".webp": return SessionType.PictureCompare;
                case ".mp3": case ".flac": case ".wav": case ".m4a": case ".wma": case ".ogg": case ".mp4": case ".mkv": case ".avi": case ".mov": case ".wmv": return SessionType.MediaCompare;
                case ".csv": case ".tsv": case ".xlsx": case ".xlsm": return SessionType.TableCompare;
                case ".exe": case ".dll": case ".sys": case ".ocx": return SessionType.VersionCompare;
                case ".reg": return SessionType.RegistryCompare;
            }
            try
            {
                using (FileStream f = FileIO.OpenRead(p)) { byte[] b = new byte[(int)Math.Min(8192, f.Length)]; f.Read(b, 0, b.Length); if (TextDoc.LooksBinary(b)) return SessionType.HexCompare; }
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { } catch (ArgumentException) { } catch (NotSupportedException) { }
            return SessionType.TextCompare;
        }

        static void Report(Exception e)
        {
            string log = Log(e);
            Dlg.Info(Form.ActiveForm, "Side-Compare", "Something went wrong and the last action may not have finished. Your open files are still here.\n\n" + e.Message + (log == null ? "" : "\n\nDetails: " + log));
        }

        static string Log(Exception e)
        {
            try
            {
                Directory.CreateDirectory(Settings.Folder);
                string p = Path.Combine(Settings.Folder, "error.log");
                File.AppendAllText(p, DateTime.Now.ToString("s") + " " + e + "\r\n\r\n");
                return p;
            }
            catch (IOException) { return null; } catch (UnauthorizedAccessException) { return null; }
        }
    }
}
