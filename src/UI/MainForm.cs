using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace SideCompare
{
    public class MainForm : Form
    {
        readonly MenuStrip menu = new MenuStrip { Dock = DockStyle.Top };
        readonly TabStrip tabs; readonly StatusLine status = new StatusLine();
        readonly Panel body = new Panel { Dock = DockStyle.Fill };
        readonly List<SessionView> views = new List<SessionView>();
        SessionView active;
        bool checking;

        public MainForm()
        {
            Text = "Side-Compare"; Font = Theme.Ui; AutoScaleMode = AutoScaleMode.None; KeyPreview = true;
            MinimumSize = new Size(Theme.S(760), Theme.S(520)); Size = new Size(Theme.S(1240), Theme.S(780)); StartPosition = FormStartPosition.CenterScreen;
            using (Bitmap b = Icons.App(32)) Icon = Icon.FromHandle(b.GetHicon());
            menu.Font = Theme.Ui; menu.Padding = new Padding(Theme.S(2), Theme.S(2), 0, Theme.S(2));
            tabs = new TabStrip(this);
            Controls.AddRange(new Control[] { body, tabs, menu, status });
            MainMenuStrip = menu;
            RestoreBounds_();
            Theme.Apply(this);
        }

        public IList<SessionView> Views { get { return views; } }
        public SessionView ActiveView { get { return active; } }

        void RestoreBounds_()
        {
            int[] v = Settings.WindowBounds.Split(',').Select(s => { int n; return int.TryParse(s, out n) ? n : int.MinValue; }).ToArray();
            if (v.Length != 5 || v.Contains(int.MinValue)) return;
            Rectangle r = new Rectangle(v[0], v[1], v[2], v[3]);
            // Ignore a position on a monitor that is no longer connected.
            if (!Screen.AllScreens.Any(s => { Rectangle i = Rectangle.Intersect(s.WorkingArea, r); return i.Width > 200 && i.Height > 100; })) return;
            StartPosition = FormStartPosition.Manual; Bounds = r;
            if (v[4] == 1) WindowState = FormWindowState.Maximized;
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Os.TitleBar(this); }

        // ---- views ----

        public static SessionView Create(SessionInfo s)
        {
            switch (s.Type)
            {
                case SessionType.FolderCompare: case SessionType.FolderSync: return new FolderView(s);
                case SessionType.FolderMerge: return new FolderMergeView(s);
                case SessionType.TextCompare: return new TextCompareView(s);
                case SessionType.TextMerge: return new TextMergeView(s);
                case SessionType.TextEdit: return new TextEditView(s);
                case SessionType.HexCompare: return new HexView(s);
                case SessionType.PictureCompare: return new PictureView(s);
                case SessionType.RegistryCompare: return new RegistryView(s);
                case SessionType.TableCompare: return new TableView(s);
                default: return new PropsView(s);
            }
        }

        /// <summary>Opens a session in a new tab.</summary>
        public SessionView Open(SessionInfo s) { SessionView v = Create(s); Insert(v, views.Count); return v; }

        void Insert(SessionView v, int index)
        {
            v.Host = this; v.Dock = DockStyle.Fill; v.Visible = false;
            views.Insert(index, v); body.Controls.Add(v); Theme.Apply(v);
            v.StateChanged += delegate { if (v == active) ShowState(); else tabs.Invalidate(); };
            Activate(v);
            v.Start(); v.Raise();
        }

        /// <summary>Puts another session in place of an open view.</summary>
        public SessionView Replace(SessionView old, SessionInfo s) { return Replace(old, Create(s)); }
        SessionView Replace(SessionView old, SessionView v)
        {
            if (!old.ConfirmClose()) { v.Dispose(); return null; }
            int i = views.IndexOf(old);
            Discard(old); Insert(v, i);
            return v;
        }

        void Discard(SessionView v)
        {
            views.Remove(v); body.Controls.Remove(v);
            if (active == v) active = null;
            // Disposed later, because the view may still be handling the click that closed it.
            BeginInvoke((Action)v.Dispose);
        }

        public void Activate(SessionView v)
        {
            if (active == v) return;
            SessionView old = active; active = v;
            v.Visible = true; v.BringToFront();
            if (old != null) old.Visible = false;
            BuildMenu(); ShowState(); v.Raise();
            if (v.CanFocus) v.SelectNextControl(null, true, true, true, false);
        }

        public void GoHome() { if (!(active is HomeView)) Replace(active, new HomeView()); }
        public void NewTab() { Insert(new HomeView(), views.Count); }

        public bool CloseView(SessionView v)
        {
            Activate(v);
            if (!v.ConfirmClose()) return false;
            if (views.Count == 1) { if (v is HomeView) { Close(); return true; } NewTab(); }
            int i = views.IndexOf(v);
            Discard(v);
            if (active == null) Activate(views[Math.Max(0, Math.Min(i, views.Count - 1))]);
            ShowState();
            return true;
        }

        void ShowState()
        {
            Text = active is HomeView ? "Side-Compare" : (active.Title == SessionInfo.TypeName(active.Session.Type) ? "" : active.Title + " - ") + SessionInfo.TypeName(active.Session.Type) + " - Side-Compare";
            status.Text = active.Status;
            if (tabs.Visible != views.Count > 1) tabs.Visible = views.Count > 1;
            tabs.Invalidate();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (e.Cancel) return;
            foreach (SessionView v in views.ToList())
            {
                if (v.Modified) Activate(v);
                if (!v.ConfirmClose()) { e.Cancel = true; return; }
            }
            Rectangle r = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            Settings.WindowBounds = string.Join(",", r.X, r.Y, r.Width, r.Height, WindowState == FormWindowState.Maximized ? 1 : 0);
            Settings.Save();
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            // A question about changed files activates the window again when it closes.
            if (checking || active == null) return;
            checking = true;
            BeginInvoke((Action)delegate { try { if (active != null) active.CheckDisk(); } finally { checking = false; } });
        }

        // ---- commands ----

        Cmd[] SessionMenu()
        {
            return new Cmd[]
            {
                new Cmd("New", null) { Items = delegate { return Enum.GetValues(typeof(SessionType)).Cast<SessionType>().Select(t => new Cmd(SessionInfo.TypeName(t), delegate { Open(new SessionInfo { Type = t }); })); } },
                new Cmd("New tab", NewTab, Keys.Control | Keys.T),
                new Cmd("Home", GoHome, Keys.Control | Keys.Shift | Keys.H) { Enabled = delegate { return !(active is HomeView); } }, null,
                new Cmd("Save this comparison…", SaveSession) { Enabled = delegate { return !(active is HomeView); } },
                new Cmd("Open recent", null) { Items = SessionItems }, null,
                new Cmd("Next tab", delegate { Activate(views[(views.IndexOf(active) + 1) % views.Count]); }, Keys.Control | Keys.Tab) { Enabled = delegate { return views.Count > 1; } },
                new Cmd("Close tab", delegate { CloseView(active); }, Keys.Control | Keys.W),
                new Cmd("Exit", Close)
            };
        }

        Cmd[] ToolsMenu()
        {
            return new Cmd[]
            {
                new Cmd("Options…", delegate { using (OptionsDialog d = new OptionsDialog()) if (d.ShowDialog(this) == DialogResult.OK) ApplyOptions(); }),
                new Cmd("Dark theme", delegate { Settings.Dark = !Settings.Dark; ApplyOptions(); }) { Checked = delegate { return Settings.Dark; } }, null,
                new Cmd("Copy Git setup commands", delegate { Clip.Set(GitSetup(Application.ExecutablePath)); Dlg.Info(this, "Git", "The commands that make Side-Compare your Git diff and merge tool are on the clipboard. Paste them into a terminal to run them."); }),
                new Cmd("Open settings folder", delegate { Directory.CreateDirectory(Settings.Folder); Os.OpenFolder(Settings.Folder); })
            };
        }

        public static string GitSetup(string exe)
        {
            string p = exe.Replace('\\', '/');
            return "git config --global diff.tool side-compare\r\n" +
                "git config --global difftool.side-compare.cmd '\"" + p + "\" \"$LOCAL\" \"$REMOTE\"'\r\n" +
                "git config --global merge.tool side-compare\r\n" +
                "git config --global mergetool.side-compare.cmd '\"" + p + "\" \"$LOCAL\" \"$REMOTE\" \"$BASE\" \"$MERGED\"'\r\n" +
                "git config --global mergetool.side-compare.trustExitCode true\r\n";
        }

        Cmd[] HelpMenu()
        {
            return new Cmd[]
            {
                new Cmd("Keyboard shortcuts", ShowKeys, Keys.F1),
                new Cmd("About Side-Compare", delegate { About(this); })
            };
        }

        public static void About(IWin32Window owner) { Dlg.Info(owner, "About", "Side-Compare " + Application.ProductVersion + "\n\nCompares and merges text, folders, tables, pictures, binary files, media tags, registry files and program versions.\n\nFree and open source under the MIT licence."); }

        void ShowKeys()
        {
            List<string> lines = new List<string>();
            foreach (Cmd c in AllCommands()) if (c != null && c.Key != Keys.None) lines.Add(Cmd.KeyName(c.Key) + "   " + c.Text.TrimEnd('…'));
            Dlg.Info(this, "Keyboard shortcuts", string.Join("\n", lines));
        }

        IEnumerable<Cmd> AllCommands() { return SessionMenu().Concat(active.Menus.SelectMany(m => m.Items)).Concat(HelpMenu()); }

        /// <summary>Saved and recent sessions, for menus.</summary>
        public IEnumerable<Cmd> SessionItems()
        {
            if (!(active is HomeView)) { yield return new Cmd("Save this comparison…", SaveSession); yield return null; }
            List<SessionInfo> list = Settings.Saved.OrderBy(s => s.Name).Concat(Settings.Auto.OrderByDescending(s => s.Used).Take(12)).ToList();
            foreach (SessionInfo s in list) { SessionInfo x = s; yield return new Cmd((x.Title + "  (" + SessionInfo.TypeName(x.Type) + ")").Replace("&", "&&"), delegate { Open(x.Clone()); }); }
            if (list.Count == 0) yield return new Cmd("Nothing here yet", null) { Enabled = delegate { return false; } };
            if (Settings.Auto.Count > 0) { yield return null; yield return new Cmd("Clear recent…", ClearRecent); }
        }

        public void ClearRecent()
        {
            if (Settings.Auto.Count == 0 || Dlg.Ask(this, "Clear recent", "Clear the list of recent comparisons? Saved comparisons stay, and your files are not touched.", "Clear", "Cancel") != 0) return;
            string error = Settings.ClearRecent();
            if (error != null) Dlg.Info(this, "Clear recent", "The change could not be saved.\n\n" + error);
            foreach (HomeView h in views.OfType<HomeView>()) h.Fill();
        }

        void SaveSession()
        {
            SessionInfo now = active.Session;
            string n = Dlg.Input(this, "Save comparison", "Name", now.Title);
            if (string.IsNullOrWhiteSpace(n)) return;
            n = n.Trim();
            SessionInfo same = Settings.Saved.FirstOrDefault(s => s.Name.Equals(n, StringComparison.CurrentCultureIgnoreCase));
            if (same != null)
            {
                if (Dlg.Ask(this, "Save comparison", "A comparison named “" + n + "” already exists. Replace it?", "Replace", "Cancel") != 0) return;
                Settings.Remove(same);
            }
            SessionInfo c = now.Clone(); c.Name = n; c.Used = DateTime.Now;
            Settings.Saved.Add(c);
            string error = Settings.Save();
            if (error != null) Dlg.Info(this, "Save comparison", "The comparison could not be saved.\n\n" + error);
        }

        public void ApplyOptions()
        {
            Theme.Load(Settings.Dark); Theme.Apply(this); BuildMenu();
            foreach (SessionView v in views) { v.OptionsChanged(); v.Raise(); }
            Settings.Save();
        }

        void BuildMenu()
        {
            menu.SuspendLayout();
            foreach (ToolStripItem i in menu.Items.Cast<ToolStripItem>().ToList()) i.Dispose();
            menu.Items.Clear();
            List<MenuGroup> all = new List<MenuGroup> { new MenuGroup("Compare", SessionMenu()) };
            all.AddRange(active.Menus);
            all.Add(new MenuGroup("Tools", ToolsMenu())); all.Add(new MenuGroup("Help", HelpMenu()));
            foreach (MenuGroup m in all)
            {
                Cmd[] items = m.Items; ToolStripMenuItem top = new ToolStripMenuItem("&" + m.Title);
                top.DropDownItems.Add("");
                top.DropDownOpening += delegate { Cmd.Fill(top.DropDownItems, items); };
                menu.Items.Add(top);
            }
            menu.ResumeLayout();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if (active != null && (key & Keys.KeyCode) != Keys.None)
            {
                // Text boxes keep their own editing keys.
                Control f = FromHandle(msg.HWnd);
                bool editing = f is TextBoxBase && (key == (Keys.Control | Keys.C) || key == (Keys.Control | Keys.V) || key == (Keys.Control | Keys.X) || key == (Keys.Control | Keys.Z) || key == (Keys.Control | Keys.A) || key == (Keys.Control | Keys.Y) || key == Keys.Delete);
                if (!editing) foreach (Cmd c in AllCommands())
                {
                    if (c == null || c.Key != key || c.Run == null) continue;
                    if (c.IsEnabled) c.Run();
                    return true;
                }
            }
            return base.ProcessCmdKey(ref msg, key);
        }

        // ---- small parts ----

        sealed class StatusLine : Control
        {
            public StatusLine()
            {
                Dock = DockStyle.Bottom; Height = Theme.S(23);
                SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            }
            protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
            protected override void OnPaint(PaintEventArgs e) { e.Graphics.Clear(Theme.Menu); Theme.Write(e.Graphics, Text, Theme.Ui, Theme.Text, new Rectangle(Theme.S(6), 0, Width - Theme.S(12), Height)); }
        }

        sealed class TabStrip : Control
        {
            readonly MainForm form; int hot = -1; bool hotClose;
            public TabStrip(MainForm f)
            {
                form = f; Dock = DockStyle.Top; Height = Theme.S(28); Visible = false; AccessibleRole = AccessibleRole.PageTabList; AccessibleName = "Open comparisons";
                SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            }
            int TabW { get { return Math.Max(Theme.S(50), Math.Min(Theme.S(210), (Width - Theme.S(4)) / Math.Max(1, form.views.Count))); } }
            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics; g.Clear(Theme.Menu); int w = TabW;
                for (int i = 0; i < form.views.Count; i++)
                {
                    SessionView v = form.views[i]; Rectangle r = new Rectangle(i * w + Theme.S(2), Theme.S(2), w - Theme.S(2), Height - Theme.S(2));
                    if (v == form.active) { Theme.Fill(g, Theme.Panel, r); Theme.Fill(g, Theme.Tab, new Rectangle(r.X, r.Y, r.Width, Theme.S(2))); }
                    else if (i == hot) Theme.Fill(g, Theme.Hover, r);
                    if (!(v is HomeView)) g.DrawImageUnscaled(Icons.Session(v.Session.Type, Theme.S(16)), r.X + Theme.S(6), r.Y + Theme.S(5));
                    int tx = v is HomeView ? Theme.S(8) : Theme.S(26);
                    Theme.Write(g, v.Title, Theme.Ui, v == form.active ? Theme.Text : Theme.Dim, new Rectangle(r.X + tx, r.Y, r.Width - tx - Theme.S(20), r.Height));
                    Rectangle c = CloseBox(i);
                    if (i == hot && hotClose) Theme.Fill(g, Theme.Pressed, c);
                    if (i == hot || v == form.active) Theme.Write(g, "\u00D7", Theme.UiLarge, Theme.Text, c, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
                }
            }
            Rectangle CloseBox(int i) { int w = TabW; return new Rectangle((i + 1) * w - Theme.S(20), Theme.S(7), Theme.S(16), Theme.S(16)); }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                int h = e.X / TabW; if (h >= form.views.Count) h = -1;
                bool c = h >= 0 && CloseBox(h).Contains(e.Location);
                if (h != hot || c != hotClose) { hot = h; hotClose = c; Invalidate(); }
            }
            protected override void OnMouseLeave(EventArgs e) { hot = -1; Invalidate(); }
            protected override void OnMouseUp(MouseEventArgs e)
            {
                int i = e.X / TabW; if (i >= form.views.Count) return;
                if (e.Button == MouseButtons.Middle || e.Button == MouseButtons.Left && CloseBox(i).Contains(e.Location)) form.CloseView(form.views[i]);
                else if (e.Button == MouseButtons.Left) form.Activate(form.views[i]);
            }
        }
    }
}
