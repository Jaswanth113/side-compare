using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace SideCompare
{
    /// <summary>Start page: two paths to compare, a card for each type, and saved and recent comparisons.</summary>
    public sealed class HomeView : SessionView
    {
        const int MinSide = 200, MinMain = 440, Pad = 28;
        readonly SidePanel side = new SidePanel();
        readonly Label sideTitle = new Label { Text = "Recent", Font = Theme.UiBold, TextAlign = ContentAlignment.MiddleLeft }, empty = new Label { Tag = "dim", TextAlign = ContentAlignment.TopCenter };
        readonly FlatButton clear = new FlatButton("Clear", null, "Clear recent comparisons");
        readonly TextBox search = new TextBox { BorderStyle = BorderStyle.FixedSingle, AccessibleName = "Search recent comparisons" };
        readonly RecentList list = new RecentList();
        readonly Grip grip = new Grip();
        readonly Label heading = new Label { Text = "What do you want to compare?", Font = Theme.UiTitle, AutoSize = true }, fromLabel = new Label { Text = "From", TextAlign = ContentAlignment.MiddleLeft }, toLabel = new Label { Text = "To", TextAlign = ContentAlignment.MiddleLeft }, note = new Label { Tag = "dim", UseMnemonic = false, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
        readonly PathBar from = new PathBar(false, "Type, browse or drop a file or folder") { FilesOrFolders = true }, to = new PathBar(false, "Type, browse or drop a file or folder") { FilesOrFolders = true };
        readonly Button compare = new Button { Text = "Compare" };
        readonly Cards cards = new Cards();
        readonly MenuGroup[] menus;
        SessionInfo picked;

        public HomeView() : base(new SessionInfo())
        {
            Theme.Cue(search, "Search");
            search.TextChanged += delegate { Fill(); };
            clear.Click += delegate { Host.ClearRecent(); };
            list.SelectedIndexChanged += delegate { ShowPicked(); };
            list.Opened += Open; list.Removed += Remove;
            ContextMenuStrip m = new ContextMenuStrip { Font = Theme.Ui }; m.Items.Add("");
            m.Opening += delegate(object s, System.ComponentModel.CancelEventArgs e) { e.Cancel = list.Selected == null; if (!e.Cancel) Cmd.Fill(m.Items, ListCmds()); };
            list.ContextMenuStrip = m;
            side.Controls.AddRange(new Control[] { sideTitle, clear, search, empty, list });

            foreach (PathBar bar in new PathBar[] { from, to })
            {
                PathBar b = bar; int n = b == from ? 0 : 1;
                b.Recent = delegate { return Settings.RecentPaths(n, null); };
                b.PathChosen += delegate(string p) { b.Path = p; }; b.DroppedMany += Drop_; b.Edited += delegate { ShowNote(); };
                b.Entered += delegate { if (from.Typed.Length > 0 && to.Typed.Length > 0) Compare(); else (b == from ? to : from).FocusBox(); };
            }
            compare.Click += delegate { Compare(); };
            cards.Chosen += delegate(SessionType t, string[] files) { SessionInfo s = new SessionInfo { Type = t }; s.Paths.AddRange(files); Host.Replace(this, s); };
            cards.Dropped += Drop_;
            AcceptDrop(this, Drop_);
            grip.Dragged += delegate(int dx) { Settings.SideWidth = (int)Math.Round(Fit(side.Width + dx) / Theme.Scale); PerformLayout(); };
            grip.Released += delegate { Settings.Save(); };
            grip.DoubleClick += delegate { Settings.SideWidth = 300; PerformLayout(); Settings.Save(); };
            Controls.AddRange(new Control[] { side, grip, heading, fromLabel, from, toLabel, to, compare, note, cards });
            menus = new MenuGroup[] { new MenuGroup("Recent", ListCmds().ToArray()) };
        }

        public override string Title { get { return "Home"; } }
        public override MenuGroup[] Menus { get { return menus; } }
        public override void Start() { Fill(); from.FocusBox(); Status = "Drop two files or folders anywhere here to compare them"; }

        public void Fill()
        {
            list.Fill(search.Text.Trim());
            empty.Visible = list.Items.Count == 0; list.Visible = !empty.Visible;
            empty.Text = search.TextLength > 0 ? "Nothing matches your search" : "Your comparisons will be listed here";
            clear.Enabled = Settings.Auto.Count > 0; clear.Invalidate();
            ShowPicked();
        }

        /// <summary>Puts the selected entry's paths in the two boxes.</summary>
        void ShowPicked()
        {
            SessionInfo s = list.Selected;
            // Only a new choice fills the boxes, so that searching does not undo what was typed in them.
            if (s != null && s != picked) { from.Path = s.Path(0); to.Path = s.Path(1); }
            picked = s;
            ShowNote();
        }

        /// <summary>An entry whose paths were not edited opens the way it was, with its own type and options.</summary>
        bool Unedited { get { SessionInfo s = list.Selected; return s != null && from.Typed == s.Path(0) && to.Typed == s.Path(1); } }

        void ShowNote()
        {
            SessionInfo s = Unedited ? list.Selected : null;
            List<string> more = new List<string>();
            if (s != null && s.Path(2).Length > 0) more.Add("base " + s.Path(2));
            if (s != null && s.Path(3).Length > 0) more.Add("result " + s.Path(3));
            note.Text = s == null ? "The type is chosen from the files" : "Opens as: " + SessionInfo.TypeName(s.Type) + (more.Count > 0 ? "  (" + string.Join(", ", more) + ")" : "");
        }

        void Open(SessionInfo s) { Host.Replace(this, s.Clone()); }

        void Drop_(string[] files)
        {
            // Opening replaces this page, so let the drop finish first.
            BeginInvoke((Action)delegate
            {
                if (IsDisposed) return;
                if (files.Length > 1) { from.Path = files[0]; to.Path = files[1]; Compare(); }
                else (from.Typed.Length == 0 ? from : to).Path = files[0];
            });
        }

        public void Compare()
        {
            if (Unedited) { Open(list.Selected); return; }
            string l = from.Typed, r = to.Typed;
            if (l.Length == 0 || r.Length == 0) { (l.Length == 0 ? from : to).FocusBox(); System.Media.SystemSounds.Beep.Play(); return; }
            string error; SessionInfo s = Program.Parse(new string[] { l, r }, out error);
            if (s != null && s.Paths.Count == 2 && s.Type != SessionType.RegistryCompare)
            {
                foreach (string p in s.Paths) if (!File.Exists(p) && !Directory.Exists(p)) { Dlg.Info(this, "Compare", "This file or folder was not found:\n" + p); return; }
                if (Directory.Exists(s.Path(0)) != Directory.Exists(s.Path(1))) { Dlg.Info(this, "Compare", "Choose two files or two folders. One of these is a file and the other is a folder."); return; }
            }
            if (s == null) Dlg.Info(this, "Compare", error); else Host.Replace(this, s);
        }

        IEnumerable<Cmd> ListCmds()
        {
            Func<bool> any = delegate { return list.Selected != null; }, named = delegate { return any() && list.Selected.Name.Length > 0; };
            yield return new Cmd("Open", delegate { Open(list.Selected); }) { Enabled = any };
            yield return new Cmd("Save with a name…", delegate { SaveNamed(); }) { Enabled = delegate { return any() && !named(); } };
            yield return new Cmd("Rename…", delegate { Rename(); }) { Enabled = named };
            yield return new Cmd("Remove from list", delegate { Remove(list.Selected); }) { Enabled = any };
            yield return null;
            yield return new Cmd("Clear recent…", delegate { Host.ClearRecent(); }) { Enabled = delegate { return Settings.Auto.Count > 0; } };
        }

        void SaveNamed()
        {
            string n = Dlg.Input(this, "Save comparison", "Name", list.Selected.Title);
            if (string.IsNullOrWhiteSpace(n)) return;
            SessionInfo c = list.Selected.Clone(); c.Name = n.Trim(); Settings.Saved.Add(c); Settings.Save(); Fill();
        }

        void Rename()
        {
            string n = Dlg.Input(this, "Rename", "Name", list.Selected.Name);
            if (string.IsNullOrWhiteSpace(n)) return;
            list.Selected.Name = n.Trim(); Settings.Save(); Fill();
        }

        void Remove(SessionInfo s)
        {
            if (s.Name.Length > 0 && Dlg.Ask(this, "Remove", "Remove the saved comparison “" + s.Name + "”? Your files are not touched.", "Remove", "Cancel") != 0) return;
            Settings.Remove(s); Settings.Save(); Fill();
        }

        int Fit(int width) { int min = Theme.S(MinSide); return Math.Max(min, Math.Min(width, Math.Max(min, Width - Theme.S(MinMain)))); }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (cards == null || cards.Parent == null || Width == 0) return;        // still being constructed
            int w = Fit(Theme.S(Settings.SideWidth)), g = Theme.S(8);
            side.SetBounds(0, 0, w, Height); grip.SetBounds(w, 0, Theme.S(5), Height);
            int cw = clear.PreferredWidth + Theme.S(6);
            sideTitle.SetBounds(Theme.S(12), Theme.S(8), Math.Max(0, w - cw - Theme.S(24)), Theme.S(26)); clear.SetBounds(w - cw - g, Theme.S(9), cw, Theme.S(24));
            search.SetBounds(Theme.S(12), Theme.S(40), w - Theme.S(20), Theme.S(24));
            list.SetBounds(0, Theme.S(72), w, Math.Max(0, Height - Theme.S(72))); empty.SetBounds(g, Theme.S(92), w - 2 * g, Theme.S(40));

            int x = grip.Right + Theme.S(Pad), room = Math.Min(Theme.S(980), Math.Max(0, Width - x - Theme.S(Pad))), label = Theme.S(46), bar = Theme.S(28);
            bool tight = Height < Theme.S(560); int y = Theme.S(tight ? 8 : 24);
            heading.Location = new Point(x - Theme.S(4), y); y += Theme.S(tight ? 32 : 44);
            fromLabel.SetBounds(x, y, label, bar); from.SetBounds(x + label, y, room - label, bar); y += bar + g;
            toLabel.SetBounds(x, y, label, bar); to.SetBounds(x + label, y, room - label, bar); y += bar + g + Theme.S(2);
            compare.SetBounds(x + label, y, Theme.S(110), Theme.S(30)); note.SetBounds(compare.Right + Theme.S(12), y, Math.Max(0, room - label - compare.Width - Theme.S(12)), Theme.S(30));
            y += Theme.S(tight ? 36 : 52);
            cards.SetBounds(x, y, room, Math.Max(0, Height - y));
        }

        sealed class SidePanel : Panel, IThemed { public void ThemeChanged() { BackColor = Theme.Side; } }

        /// <summary>The edge of the side panel. Drag it to resize the panel, or double-click it for the normal width.</summary>
        sealed class Grip : Control
        {
            public event Action<int> Dragged; public event Action Released;
            int start = -1; bool hot;
            public Grip()
            {
                SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                SetStyle(ControlStyles.Selectable, false); Cursor = Cursors.VSplit; AccessibleRole = AccessibleRole.Grip; AccessibleName = "Resize the recent list";
            }
            protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) start = e.X; Invalidate(); }
            protected override void OnMouseMove(MouseEventArgs e) { if (start >= 0 && e.X != start && Dragged != null) Dragged(e.X - start); }
            protected override void OnMouseUp(MouseEventArgs e) { if (start >= 0 && Released != null) Released(); start = -1; Invalidate(); }
            protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); }
            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(Theme.Window);
                Theme.Fill(e.Graphics, hot || start >= 0 ? Theme.Accent : Theme.Border, new Rectangle(0, 0, hot || start >= 0 ? Theme.S(3) : 1, Height));
            }
        }

        /// <summary>One card for each type. Files and folders can be dropped on a card to choose its type.</summary>
        sealed class Cards : Control
        {
            public event Action<SessionType, string[]> Chosen;
            public event Action<string[]> Dropped;
            const int First = 8;        // cards in the first group
            static readonly SessionType[] Order = { SessionType.TextCompare, SessionType.FolderCompare, SessionType.TableCompare, SessionType.PictureCompare, SessionType.HexCompare, SessionType.MediaCompare, SessionType.RegistryCompare, SessionType.VersionCompare,
                SessionType.TextMerge, SessionType.FolderMerge, SessionType.FolderSync, SessionType.TextEdit };
            static readonly string[] About = { "Lines and words", "Changed and missing files", "CSV and Excel rows by key", "Pixels that changed", "Any file, byte by byte", "Audio and video tags", Os.HasRegistry ? "Live keys and .reg files" : "Exported .reg files", "Details of exe and dll files",
                "Three-way, with a result file", "Combine two folders", "Make two folders match", "Editor with syntax colours" };
            int hot = -1, focus;

            public Cards()
            {
                SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
                TabStop = true; AllowDrop = true; AccessibleRole = AccessibleRole.List; Announce();
            }

            int Columns { get { return Width >= Theme.S(760) ? 4 : Width >= Theme.S(560) ? 3 : 2; } }
            int Rows(int count) { return (count + Columns - 1) / Columns; }
            const int Head = 28, GroupGap = 14, Gap = 8;
            // Cards lose their second line when the window is too short for it.
            bool Compact { get { return Theme.S(2 * Head + GroupGap) + (Rows(First) + Rows(Order.Length - First)) * Theme.S(56 + Gap) > Height; } }
            int RowHeight { get { return Theme.S((Compact ? 30 : 56) + (Compact ? 4 : Gap)); } }
            int SecondTop { get { return Theme.S(Head) + Rows(First) * RowHeight + Theme.S(Compact ? 4 : GroupGap); } }
            Rectangle Card(int i)
            {
                int n = i < First ? i : i - First, top = i < First ? Theme.S(Head) : SecondTop + Theme.S(Head), gap = Theme.S(Compact ? 4 : Gap), w = (Width - (Columns - 1) * gap) / Columns;
                return new Rectangle(n % Columns * (w + gap), top + n / Columns * RowHeight, w, RowHeight - gap);
            }
            int At(Point p) { for (int i = 0; i < Order.Length; i++) if (Card(i).Contains(p)) return i; return -1; }
            void SetHot(int i) { if (i == hot) return; hot = i; Cursor = i >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
            void Choose(int i, string[] files) { if (i >= 0 && Chosen != null) { SetHot(-1); Chosen(Order[i], files); } }
            void Announce() { AccessibleName = SessionInfo.TypeName(Order[focus]) + ": " + About[focus]; if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.NameChange, -1); }

            protected override void OnMouseMove(MouseEventArgs e) { SetHot(At(e.Location)); }
            protected override void OnMouseLeave(EventArgs e) { SetHot(-1); }
            protected override void OnMouseClick(MouseEventArgs e) { if (e.Button == MouseButtons.Left) Choose(At(e.Location), new string[0]); }
            protected override void OnDragOver(DragEventArgs e) { SetHot(At(PointToClient(new Point(e.X, e.Y)))); e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; }
            protected override void OnDragLeave(EventArgs e) { SetHot(-1); }
            protected override void OnDragDrop(DragEventArgs e)
            {
                string[] f = e.Data.GetData(DataFormats.FileDrop) as string[]; int i = At(PointToClient(new Point(e.X, e.Y)));
                if (f == null || f.Length == 0) return;
                if (i >= 0) BeginInvoke((Action)delegate { Choose(i, f.Take(4).ToArray()); }); else if (Dropped != null) Dropped(f);
            }
            protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || k == Keys.Enter || base.IsInputKey(k); }
            protected override void OnKeyDown(KeyEventArgs e)
            {
                int d = e.KeyCode == Keys.Left ? -1 : e.KeyCode == Keys.Right ? 1 : e.KeyCode == Keys.Up ? -Columns : e.KeyCode == Keys.Down ? Columns : 0;
                if (d != 0) { if (focus + d >= 0 && focus + d < Order.Length) { focus += d; Announce(); } Invalidate(); }
                else if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) Choose(focus, new string[0]);
                base.OnKeyDown(e);
            }
            protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
            protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics; g.Clear(Theme.Window);
                Theme.Write(g, "Or start with a type", Theme.UiBold, Theme.Dim, new Rectangle(0, 0, Width, Theme.S(22)));
                Theme.Write(g, "Merge, sync and edit", Theme.UiBold, Theme.Dim, new Rectangle(0, SecondTop, Width, Theme.S(22)));
                for (int i = 0; i < Order.Length; i++)
                {
                    Rectangle r = Card(i); int size = Theme.S(Compact ? 18 : 24), x = r.X + Theme.S(12) + size + Theme.S(12), w = r.Right - x - Theme.S(6);
                    Theme.Fill(g, i == hot ? Theme.Hover : Theme.Panel, r); Theme.Box(g, i == hot || Focused && i == focus ? Theme.Accent : Theme.Border, r);
                    g.DrawImageUnscaled(Icons.Session(Order[i], size), r.X + Theme.S(12), r.Y + (r.Height - size) / 2);
                    Theme.Write(g, SessionInfo.TypeName(Order[i]), Theme.UiBold, Theme.Text, new Rectangle(x, Compact ? r.Y : r.Y + Theme.S(9), w, Compact ? r.Height : Theme.S(19)));
                    if (!Compact) Theme.Write(g, About[i], Theme.Ui, Theme.Dim, new Rectangle(x, r.Y + Theme.S(28), w, Theme.S(19)));
                }
            }
        }
    }
}
