using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace SideCompare
{
    /// <summary>A text pane with its path bar, format row, and loading and saving behaviour.</summary>
    public sealed class DocPanel : Control
    {
        public readonly TextPane Pane = new TextPane();
        public readonly PathBar PathBox;
        readonly FlatButton format = new FlatButton("Plain text", null, "File format") { Arrow = true }, encoding = new FlatButton("UTF-8", null, "Text encoding") { Arrow = true }, eol = new FlatButton("CRLF", null, "Line endings") { Arrow = true };
        readonly Label info = new Label { TextAlign = ContentAlignment.MiddleRight, Tag = "dim", AutoEllipsis = true };
        readonly SessionView view;
        /// <summary>Set to 0 to label the panel "From", or 1 for "To".</summary>
        public int Role = -1;
        public string Caption;
        /// <summary>Runs before saving. Return false to cancel.</summary>
        public Func<bool> BeforeSave;
        public event Action Loaded;
        public Action<string> OpenAsHex;
        /// <summary>Replaces loading when a path is chosen, for panels that only save.</summary>
        public Action<string> PathPicked;

        public DocPanel(SessionView view, SessionType type, int side, string placeholder)
        {
            this.view = view; Font = Theme.Ui;
            PathBox = new PathBar(true, placeholder) { Recent = delegate { return Settings.RecentPaths(side, type); } };
            Controls.AddRange(new Control[] { PathBox, format, encoding, eol, info, Pane });
            PathBox.PathChosen += delegate(string p) { if (p.Length == 0) PathBox.Path = Doc.Path; else if (PathPicked != null) PathPicked(p); else if (ConfirmSave()) Load(p); else PathBox.Path = Doc.Path; };
            PathBox.SaveClicked += delegate { Save(); };
            Pane.Doc.Changed += delegate { UpdateInfo(); };
            format.Menu = delegate { return FormatItems(); };
            encoding.Menu = delegate { return EncodingItems(); };
            eol.Menu = delegate { return EolItems(); };
            UpdateInfo();
        }

        public TextDoc Doc { get { return Pane.Doc; } }

        public IEnumerable<Cmd> FormatItems()
        {
            foreach (Highlighter h in Highlighter.All) { Highlighter x = h; yield return new Cmd(h.Name, delegate { Pane.SetSyntax(x); UpdateInfo(); }) { Checked = delegate { return Pane.Syntax == x; } }; }
        }
        public IEnumerable<Cmd> EncodingItems()
        {
            yield return new Cmd("Reopen as", null) { Enabled = delegate { return Doc.Path.Length > 0; }, Items = delegate { return TextEncoding.All.Select(e => new Cmd(e.Name, delegate { if (ConfirmSave()) Load(Doc.Path, e); })); } };
            yield return new Cmd("Save as", null) { Enabled = delegate { return !Pane.ReadOnly; }, Items = delegate { return TextEncoding.All.Select(e => new Cmd(e.Name, delegate { Doc.SetEncodingForSave(e); UpdateInfo(); view.Raise(); }) { Checked = delegate { return Doc.Encoding == e; } }); } };
        }
        public IEnumerable<Cmd> EolItems()
        {
            Func<bool> can = delegate { return !Pane.ReadOnly; };
            yield return new Cmd("Convert to CRLF (Windows)", delegate { Doc.ConvertEol(Eol.CrLf); UpdateInfo(); }) { Enabled = can };
            yield return new Cmd("Convert to LF (Unix)", delegate { Doc.ConvertEol(Eol.Lf); UpdateInfo(); }) { Enabled = can };
        }

        public void UpdateInfo()
        {
            format.Text = Pane.Syntax.Name; encoding.Text = Doc.Encoding.Name; eol.Text = Doc.EolName;
            string t = Doc.Path.Length == 0 || Doc.FileSize < 0 ? "" : Doc.FileTime.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") + "   " + Doc.FileSize.ToString("N0") + " bytes";
            info.Text = Caption == null ? t : t.Length == 0 ? Caption : Caption + "   " + t;
            PathBox.SaveEnabled = Doc.Modified && !Pane.ReadOnly;
            PerformLayout();
        }

        public void Clear() { Doc.Path = ""; Doc.FileSize = -1; Doc.Encoding = TextEncoding.Utf8; PathBox.Path = ""; Doc.SetText(""); UpdateInfo(); }

        public bool Load(string path, TextEncoding enc = null)
        {
            PathBox.Path = path;
            try
            {
                if (Directory.Exists(path)) throw new IOException("This is a folder. Use Folder Compare to compare folders.");
                if (enc == null && OpenAsHex != null && LooksBinary(path))
                {
                    int c = Dlg.Ask(this, "Side-Compare", "“" + Path.GetFileName(path) + "” looks like a binary file.", "Open as hex", "Open as text", "Cancel");
                    if (c == 0) { BeginInvoke((Action)delegate { OpenAsHex(path); }); return false; }
                    if (c == 2) { PathBox.Path = Doc.Path; return false; }
                }
                Doc.Load(path, enc);
            }
            catch (IOException e) { return Fail(path, e.Message); }
            catch (UnauthorizedAccessException e) { return Fail(path, e.Message); }
            catch (ArgumentException e) { return Fail(path, e.Message); }
            catch (NotSupportedException e) { return Fail(path, e.Message); }
            Pane.SetSyntax(Highlighter.ForFile(path));
            Pane.Select(new Pos(0, 0), new Pos(0, 0));
            UpdateInfo();
            if (Loaded != null) Loaded();
            return true;
        }

        static bool LooksBinary(string path)
        {
            using (FileStream f = FileIO.OpenRead(path)) { byte[] b = new byte[Math.Min(8192, f.Length)]; int n = f.Read(b, 0, b.Length); Array.Resize(ref b, n); return TextDoc.LooksBinary(b); }
        }

        bool Fail(string path, string message)
        {
            Dlg.Info(this, "Side-Compare", "Could not open this file:\n" + path + "\n\n" + message);
            PathBox.Path = Doc.Path;
            return false;
        }

        public bool Save() { return Doc.Path.Length == 0 ? SaveAs() : SaveTo(Doc.Path); }

        public bool SaveAs()
        {
            string path = Dlg.SaveFile(FindForm(), "All files|*.*", Path.GetFileName(Doc.Path), Doc.Path.Length > 0 ? null : "Save: " + Title);
            return path != null && SaveTo(path);
        }

        public bool SaveTo(string path)
        {
            if (Pane.ReadOnly || BeforeSave != null && !BeforeSave()) return false;
            if (!Doc.Encoding.CanWrite(Doc.GetText()))
            {
                if (Dlg.Ask(this, "Side-Compare", "This text has characters that " + Doc.Encoding.Name + " cannot store.", "Save as UTF-8", "Cancel") != 0) return false;
                Doc.SetEncodingForSave(TextEncoding.Utf8);
            }
            try
            {
                if (path == Doc.Path && Doc.ChangedOnDisk() && Dlg.Ask(this, "Side-Compare", "Another program changed “" + Path.GetFileName(path) + "” since it was opened. Overwrite those changes?", "Overwrite", "Cancel") != 0) return false;
                string lp = FileIO.Long(path);
                if (File.Exists(lp) && (File.GetAttributes(lp) & FileAttributes.ReadOnly) != 0)
                {
                    if (Dlg.Ask(this, "Side-Compare", "“" + Path.GetFileName(path) + "” is read-only. Save anyway?", "Save anyway", "Cancel") != 0) return false;
                    File.SetAttributes(lp, File.GetAttributes(lp) & ~FileAttributes.ReadOnly);
                }
                Doc.Save(path, Settings.Backup);
            }
            catch (IOException e) { Dlg.Info(this, "Side-Compare", "The file was not saved.\n\n" + e.Message); return false; }
            catch (UnauthorizedAccessException e) { Dlg.Info(this, "Side-Compare", "The file was not saved.\n\n" + e.Message); return false; }
            PathBox.Path = path; UpdateInfo(); view.Raise();
            return true;
        }

        string Title { get { return Doc.Path.Length > 0 ? Doc.Path : Role < 0 ? "New text" : Role == 0 ? "New text on the left" : "New text on the right"; } }

        /// <summary>Offers to save changes. Returns false when the user cancels.</summary>
        public bool ConfirmSave() { return ConfirmSave(this, this); }

        /// <summary>Offers to save every edited panel with one question.</summary>
        public static bool ConfirmSave(IWin32Window owner, params DocPanel[] panels)
        {
            return Dlg.SaveChanges(owner, panels.Where(d => d.Doc.Modified && !d.Pane.ReadOnly && (d.Doc.Path.Length > 0 || !d.Doc.IsEmpty)).Select(d => new KeyValuePair<string, Func<bool>>(d.Title, d.Save)).ToList());
        }

        public void CheckDisk()
        {
            if (!Doc.ChangedOnDisk()) return;
            if (Doc.Modified && Dlg.Ask(this, "Side-Compare", "Another program changed this file. Reload it and lose your edits?\n\n" + Doc.Path, "Reload", "Keep my edits") != 0) { Doc.AcceptDiskState(); return; }
            Pos p = Pane.Caret; int top = Pane.TopRow;
            if (Load(Doc.Path, Doc.Encoding)) { Pane.Select(p, p, false); Pane.ScrollTo(top, 0); }
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            if (Pane == null || Pane.Parent == null) return;       // still being constructed
            int h = Theme.S(26), row = Theme.S(22), x = Role < 0 ? Theme.S(4) : BadgeWidth + Theme.S(8);
            PathBox.SetBounds(0, 0, Width, h);
            foreach (FlatButton b in new FlatButton[] { format, encoding, eol }) { int w = b.PreferredWidth; b.SetBounds(x, h + Theme.S(2), w, row); x += w + Theme.S(4); }
            info.SetBounds(x, h + Theme.S(2), Math.Max(0, Width - x - Theme.S(4)), row);
            int y = h + row + Theme.S(5);
            Pane.SetBounds(0, y, Width, Math.Max(0, Height - y));
        }
        protected override void OnPaintBackground(PaintEventArgs e) { e.Graphics.Clear(BackColor); }

        static int BadgeWidth { get { return Theme.S(58); } }
        protected override void OnPaint(PaintEventArgs e)
        {
            if (Role < 0) return;
            Rectangle r = new Rectangle(Theme.S(1), Theme.S(29), BadgeWidth, Theme.S(20));
            Theme.Fill(e.Graphics, Theme.Panel, r); Theme.Box(e.Graphics, Theme.Border, r);
            Theme.Write(e.Graphics, Role == 0 ? "From" : "To", Theme.UiBold, Theme.Text, r, TextFormatFlags.HorizontalCenter);
        }
    }

    /// <summary>Commands every text view shares.</summary>
    public static class TextCmds
    {
        public static Cmd[] Edit(Func<TextPane> p)
        {
            Func<bool> can = delegate { return !p().ReadOnly; }, sel = delegate { return p().HasSelection; };
            return new Cmd[]
            {
                new Cmd("Undo", delegate { p().Undo(); }, Keys.Control | Keys.Z) { Enabled = delegate { return p().Doc.CanUndo && can(); } },
                new Cmd("Redo", delegate { p().Redo(); }, Keys.Control | Keys.Y) { Enabled = delegate { return p().Doc.CanRedo && can(); } }, null,
                new Cmd("Cut", delegate { p().Cut(); }, Keys.Control | Keys.X) { Enabled = delegate { return sel() && can(); } },
                new Cmd("Copy", delegate { p().Copy(); }, Keys.Control | Keys.C) { Enabled = sel },
                new Cmd("Paste", delegate { p().Paste(); }, Keys.Control | Keys.V) { Enabled = can },
                new Cmd("Select all", delegate { p().SelectAll(); }, Keys.Control | Keys.A)
            };
        }

        public static Cmd[] Search(Func<TextPane> p, FindBar bar)
        {
            return new Cmd[]
            {
                new Cmd("Find…", delegate { bar.Open(false); }, Keys.Control | Keys.F),
                new Cmd("Replace…", delegate { bar.Open(true); }, Keys.Control | Keys.H) { Enabled = delegate { return !p().ReadOnly; } },
                new Cmd("Find next", delegate { if (bar.Pattern.Length == 0) bar.Open(false); else bar.Find(1); }, Keys.F3),
                new Cmd("Find previous", delegate { if (bar.Pattern.Length == 0) bar.Open(false); else bar.Find(-1); }, Keys.Shift | Keys.F3), null,
                new Cmd("Go to line…", delegate
                {
                    string s = Dlg.Input(p(), "Go to line", "Line number (1 to " + p().Doc.Count + ")", (p().Caret.Line + 1).ToString()); int n;
                    if (s != null && int.TryParse(s, out n)) { Pos q = new Pos(Math.Max(1, Math.Min(n, p().Doc.Count)) - 1, 0); p().Select(q, q); p().CenterRow(p().RowOf(q.Line)); }
                }, Keys.Control | Keys.G)
            };
        }

        public static void ContextMenu(TextPane p, Func<IEnumerable<Cmd>> extra)
        {
            ContextMenuStrip m = new ContextMenuStrip { Font = Theme.Ui };
            m.Items.Add("");
            m.Opening += delegate(object s, System.ComponentModel.CancelEventArgs e) { e.Cancel = false; List<Cmd> all = extra == null ? new List<Cmd>() : extra().ToList(); if (all.Count > 0) all.Add(null); all.AddRange(Edit(() => p)); Cmd.Fill(m.Items, all); };
            p.ContextMenuStrip = m;
        }
    }
}
