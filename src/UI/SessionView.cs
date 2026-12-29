using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace SideCompare
{
    public sealed class MenuGroup
    {
        public string Title; public Cmd[] Items;
        public MenuGroup(string title, params Cmd[] items) { Title = title; Items = items; }
    }

    /// <summary>Base of every page shown in the main window.</summary>
    public abstract class SessionView : UserControl
    {
        public MainForm Host;
        public SessionInfo Session;
        protected Toolbar bar;
        string status = "";
        public event Action StateChanged;

        protected SessionView(SessionInfo s) { Session = s; Font = Theme.Ui; AutoScaleMode = AutoScaleMode.None; }

        public string Status { get { return status; } protected set { status = value; Raise(); } }
        public virtual string Title { get { return Session.Title + (Modified ? " *" : ""); } }
        public virtual bool Modified { get { return false; } }
        public abstract MenuGroup[] Menus { get; }
        /// <summary>Loads the session's files once the view is on screen.</summary>
        public virtual void Start() { }
        /// <summary>Called when the application regains focus.</summary>
        public virtual void CheckDisk() { }
        /// <summary>Applies changed options.</summary>
        public virtual void OptionsChanged() { }
        /// <summary>Offers to save changes. Returns false when the user wants to stay.</summary>
        public virtual bool ConfirmClose() { return true; }

        public void Raise() { if (bar != null) bar.UpdateState(); if (StateChanged != null) StateChanged(); }

        protected Cmd HomeCmd { get { return new Cmd("Home", delegate { Host.GoHome(); }) { Glyph = Icons.Home }; } }
        protected Cmd SessionsCmd { get { return new Cmd("Recent", null) { Glyph = Icons.History, Items = delegate { return Host.SessionItems(); } }; } }

        /// <summary>Remembers the current paths as a recent comparison.</summary>
        protected void Remember(params string[] paths)
        {
            Session.Paths = paths.ToList();
            if (paths.All(p => p.Length == 0)) return;
            Settings.AddAuto(Session);
            string error = Settings.Save();
            if (error != null) Status = "Settings could not be saved: " + error;
        }

        /// <summary>Runs an action and reports file problems instead of failing.</summary>
        protected bool Try(string what, Action a)
        {
            string message;
            try { a(); return true; }
            catch (IOException e) { message = e.Message; }
            catch (UnauthorizedAccessException e) { message = e.Message; }
            catch (NotSupportedException e) { message = e.Message; }
            catch (ArgumentException e) { message = e.Message; }
            catch (System.Security.SecurityException e) { message = e.Message; }
            catch (System.Xml.XmlException e) { message = "The file is damaged. " + e.Message; }
            Dlg.Info(this, "Side-Compare", what + "\n\n" + message);
            return false;
        }

        /// <summary>
        /// Runs work on its own thread, then calls done on the UI thread with the error, if any.
        /// Shell file operations need a single-threaded apartment.
        /// </summary>
        protected void Background(Action work, Action<Exception> done)
        {
            System.Threading.Thread t = new System.Threading.Thread(delegate()
            {
                Exception error = null;
                try { work(); } catch (Exception e) { error = e; }
                try { if (!IsDisposed && IsHandleCreated) BeginInvoke((Action)delegate { if (!IsDisposed) done(error); }); }
                catch (InvalidOperationException) { }      // the view closed while the work was running
            });
            t.TrySetApartmentState(System.Threading.ApartmentState.STA); t.IsBackground = true;
            t.Start();
        }

        /// <summary>Asks for a file name and writes a report to it.</summary>
        protected void SaveReport(string filter, string name, Func<string, string> content)
        {
            string path = Dlg.SaveFile(this, filter, name);
            if (path != null && Try("The report could not be saved.", delegate { File.WriteAllText(path, content(path), new System.Text.UTF8Encoding(false)); })) Status = "Saved " + path;
        }

        protected static void Explore(string path)
        {
            if (File.Exists(path) || Directory.Exists(path)) Os.Explore(path);
        }

        /// <summary>Accepts dropped files anywhere on a control. One file goes to the side under the pointer.</summary>
        protected static void AcceptDrop(Control c, Action<string[]> dropped)
        {
            c.AllowDrop = true;
            c.DragEnter += delegate(object s, DragEventArgs e) { e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; };
            c.DragDrop += delegate(object s, DragEventArgs e) { string[] f = e.Data.GetData(DataFormats.FileDrop) as string[]; if (f != null && f.Length > 0) dropped(f); };
        }

        protected override void OnPaintBackground(PaintEventArgs e) { e.Graphics.Clear(Theme.Window); }
    }
}
