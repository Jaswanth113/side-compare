using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace SideCompare
{
    public class DialogBase : Form
    {
        protected readonly FlowLayoutPanel buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Bottom, WrapContents = false };
        public DialogBase(string title)
        {
            Text = title; Font = Theme.Ui; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = ShowInTaskbar = false; ShowIcon = false;
            StartPosition = FormStartPosition.CenterParent; AutoScaleMode = AutoScaleMode.None; KeyPreview = true;
            buttons.Height = Theme.S(46); buttons.Padding = new Padding(Theme.S(8), Theme.S(8), Theme.S(10), 0);
            Controls.Add(buttons); buttons.TabIndex = 1000;      // the fields come first
        }
        protected Button AddButton(string text, DialogResult result)
        {
            Button b = new Button { Text = text, DialogResult = result, AutoSize = true, MinimumSize = new Size(Theme.S(84), Theme.S(28)), Margin = new Padding(Theme.S(6), 0, 0, 0) };
            buttons.Controls.Add(b);
            return b;
        }
        protected override void OnLoad(EventArgs e) { Theme.Apply(this); base.OnLoad(e); }
    }

    public static class Dlg
    {
        /// <summary>Set by automated tests to answer questions without showing a window.</summary>
        public static Func<string, string[], int> AutoAnswer;
        public static Func<string, string, string> AutoInput;

        /// <summary>Asks a question and returns the index of the chosen button, or the last one when dismissed.</summary>
        public static int Ask(IWin32Window owner, string title, string message, params string[] choices)
        {
            if (AutoAnswer != null) return AutoAnswer(message, choices);
            using (Question q = new Question(title, message, choices)) { q.ShowDialog(owner); return q.Choice; }
        }
        public static void Info(IWin32Window owner, string title, string message) { Ask(owner, title, message, "OK"); }

        /// <summary>Asks one question about all edited files, given as names and ways to save them. Returns false when the user cancels or a save fails.</summary>
        public static bool SaveChanges(IWin32Window owner, List<KeyValuePair<string, Func<bool>>> edited)
        {
            if (edited.Count == 0) return true;
            bool one = edited.Count == 1;
            int c = Ask(owner, "Save changes", (one ? "Save changes to this file?" : "Save changes to both files?") + "\n\n" + string.Join("\n", edited.Select(e => e.Key)), one ? "Save" : "Save both", "Don't save", "Cancel");
            return c == 1 || c == 0 && edited.All(e => e.Value());
        }

        /// <summary>Asks where to save. Returns null when cancelled, and always while tests are answering.</summary>
        public static string SaveFile(IWin32Window owner, string filter, string name, string title = null)
        {
            if (AutoAnswer != null) return null;
            using (SaveFileDialog d = new SaveFileDialog { Filter = filter, FileName = name, Title = title }) return d.ShowDialog(owner) == DialogResult.OK ? d.FileName : null;
        }

        public static string OpenFile(IWin32Window owner, string filter, string start)
        {
            if (AutoAnswer != null) return null;
            using (OpenFileDialog d = new OpenFileDialog { Filter = filter })
            {
                try { if (System.IO.File.Exists(start)) { d.InitialDirectory = System.IO.Path.GetDirectoryName(start); d.FileName = System.IO.Path.GetFileName(start); } }
                catch (ArgumentException) { }
                return d.ShowDialog(owner) == DialogResult.OK ? d.FileName : null;
            }
        }

        public static string Input(IWin32Window owner, string title, string label, string value)
        {
            if (AutoInput != null) return AutoInput(label, value);
            using (InputBox b = new InputBox(title, label, value)) return b.ShowDialog(owner) == DialogResult.OK ? b.Value : null;
        }

        sealed class Question : DialogBase
        {
            public int Choice;
            public Question(string title, string message, string[] choices) : base(title)
            {
                Choice = choices.Length - 1;
                Label l = new Label { Text = message, AutoSize = true, MaximumSize = new Size(Theme.S(460), 0), Location = new Point(Theme.S(18), Theme.S(18)), UseMnemonic = false };
                Controls.Add(l);
                for (int i = choices.Length - 1; i >= 0; i--)
                {
                    int n = i;
                    Button b = AddButton(choices[i], i == choices.Length - 1 ? DialogResult.Cancel : DialogResult.OK);
                    b.Click += delegate { Choice = n; };
                    b.TabIndex = title == "Save changes" ? i : choices.Length - i;      // Enter saves here. Every other question starts on its safe answer.
                    if (i == 0) AcceptButton = b;
                    if (i == choices.Length - 1) CancelButton = b;
                }
                Size s = l.GetPreferredSize(new Size(Theme.S(460), 0));
                ClientSize = new Size(Math.Max(Theme.S(340), Math.Max(s.Width + Theme.S(40), buttons.GetPreferredSize(Size.Empty).Width + Theme.S(20))), s.Height + Theme.S(36) + buttons.Height);
            }
        }

        sealed class InputBox : DialogBase
        {
            readonly TextBox box;
            public string Value { get { return box.Text; } }
            public InputBox(string title, string label, string value) : base(title)
            {
                ClientSize = new Size(Theme.S(420), Theme.S(128));
                Controls.Add(new Label { Text = label, AutoSize = true, Location = new Point(Theme.S(16), Theme.S(16)) });
                box = new TextBox { Text = value, Location = new Point(Theme.S(18), Theme.S(40)), Width = Theme.S(384), BorderStyle = BorderStyle.FixedSingle, AccessibleName = label };
                Controls.Add(box);
                CancelButton = AddButton("Cancel", DialogResult.Cancel); AcceptButton = AddButton("OK", DialogResult.OK);
                Shown += delegate { box.Focus(); box.SelectAll(); };
            }
        }
    }

    public sealed class RulesDialog : DialogBase
    {
        readonly CheckBox lead, trail, inner, letters, blank; readonly TextBox regex; readonly Label error;
        public CompareRules Result;
        public RulesDialog(CompareRules r) : base("Comparison rules")
        {
            ClientSize = new Size(Theme.S(440), Theme.S(318));
            int y = Theme.S(14);
            Controls.Add(new Label { Text = "Treat these differences as minor:", AutoSize = true, Location = new Point(Theme.S(16), y) });
            lead = Box("Leading whitespace", r.IgnoreLeading, ref y); trail = Box("Trailing whitespace", r.IgnoreTrailing, ref y);
            inner = Box("Whitespace inside lines", r.IgnoreInner, ref y); letters = Box("Upper and lower case", r.IgnoreCase, ref y);
            blank = Box("Added or removed blank lines", r.IgnoreBlankLines, ref y);
            y += Theme.S(34);
            Controls.Add(new Label { Text = "Text matching this regular expression:", AutoSize = true, Location = new Point(Theme.S(16), y) });
            regex = new TextBox { Text = r.Pattern, Location = new Point(Theme.S(18), y + Theme.S(24)), Width = Theme.S(404), BorderStyle = BorderStyle.FixedSingle, Font = new Font("Consolas", 9.5f), AccessibleName = "Regular expression" };
            error = new Label { Text = "Example: #.*$ ignores comments that start with #", Tag = "dim", AutoSize = true, MaximumSize = new Size(Theme.S(404), 0), Location = new Point(Theme.S(16), y + Theme.S(52)) };
            Controls.Add(regex); Controls.Add(error);
            CancelButton = AddButton("Cancel", DialogResult.Cancel);
            Button ok = AddButton("OK", DialogResult.None); AcceptButton = ok;
            ok.Click += delegate
            {
                CompareRules n = new CompareRules { IgnoreLeading = lead.Checked, IgnoreTrailing = trail.Checked, IgnoreInner = inner.Checked, IgnoreCase = letters.Checked, IgnoreBlankLines = blank.Checked };
                try { n.Pattern = regex.Text; }
                catch (ArgumentException e) { error.Text = "This expression is not valid: " + e.Message; error.ForeColor = Theme.DiffText; regex.Focus(); return; }
                Result = n; DialogResult = DialogResult.OK;
            };
        }
        CheckBox Box(string text, bool on, ref int y)
        {
            y += Theme.S(26);
            CheckBox c = new CheckBox { Text = text, Checked = on, AutoSize = true, Location = new Point(Theme.S(24), y) };
            Controls.Add(c);
            return c;
        }
    }

    public sealed class OptionsDialog : DialogBase
    {
        public OptionsDialog() : base("Options")
        {
            ClientSize = new Size(Theme.S(400), Theme.S(348));
            int y = Theme.S(12);
            CheckBox dark = Box("Dark theme", Settings.Dark, ref y), numbers = Box("Show line numbers", Settings.ShowLineNumbers, ref y),
                white = Box("Show whitespace characters", Settings.ShowWhitespace, ref y), backup = Box("Keep a .bak copy when saving over a file", Settings.Backup, ref y);
            y += Theme.S(10);
            string font = Settings.EditorFont;
            Button pick = new Button { Text = Settings.EditorFont + ", " + Settings.EditorSize.ToString("0.#"), Location = new Point(Theme.S(210), y - Theme.S(3)), Size = new Size(Theme.S(170), Theme.S(27)) };
            Controls.Add(new Label { Text = "Editor font", AutoSize = true, Location = new Point(Theme.S(18), y + Theme.S(2)) }); Controls.Add(pick);
            float size = Settings.EditorSize;
            pick.Click += delegate
            {
                using (FontDialog d = new FontDialog { FixedPitchOnly = true, ShowEffects = false, AllowScriptChange = false, Font = new Font(font, size) })
                    if (d.ShowDialog(this) == DialogResult.OK) { font = d.Font.Name; size = d.Font.SizeInPoints; pick.Text = font + ", " + size.ToString("0.#"); }
            };
            y += Theme.S(36);
            TextBox tab = Num("Tab width (1 to 16)", Settings.TabWidth, ref y), ctx = Num("Context lines (0 to 100)", Settings.ContextLines, ref y), keep = Num("Recent comparisons to keep (0 to 1000)", Settings.KeepAutoSaved, ref y);
            CancelButton = AddButton("Cancel", DialogResult.Cancel);
            Button ok = AddButton("OK", DialogResult.None); AcceptButton = ok;
            ok.Click += delegate
            {
                int t, c, k;
                if (!Read(tab, 1, 16, out t) || !Read(ctx, 0, 100, out c) || !Read(keep, 0, 1000, out k)) return;
                Settings.Dark = dark.Checked; Settings.ShowLineNumbers = numbers.Checked; Settings.ShowWhitespace = white.Checked; Settings.Backup = backup.Checked;
                Settings.EditorFont = font; Settings.EditorSize = Math.Max(6, Math.Min(40, size)); Settings.TabWidth = t; Settings.ContextLines = c; Settings.KeepAutoSaved = k;
                DialogResult = DialogResult.OK;
            };
        }
        CheckBox Box(string text, bool on, ref int y)
        {
            CheckBox c = new CheckBox { Text = text, Checked = on, AutoSize = true, Location = new Point(Theme.S(20), y) };
            Controls.Add(c); y += Theme.S(27);
            return c;
        }
        TextBox Num(string label, int value, ref int y)
        {
            Controls.Add(new Label { Text = label, AutoSize = true, Location = new Point(Theme.S(18), y + Theme.S(2)) });
            TextBox t = new TextBox { Text = value.ToString(), Location = new Point(Theme.S(310), y), Width = Theme.S(70), BorderStyle = BorderStyle.FixedSingle, AccessibleName = label };
            Controls.Add(t); y += Theme.S(32);
            return t;
        }
        static bool Read(TextBox t, int min, int max, out int v)
        {
            if (int.TryParse(t.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out v) && v >= min && v <= max) return true;
            t.Focus(); t.SelectAll(); System.Media.SystemSounds.Beep.Play();
            return false;
        }
    }

    /// <summary>Tick list used to choose key columns.</summary>
    public sealed class PickDialog : DialogBase
    {
        readonly CheckedListBox list;
        public List<string> Picked { get { return list.CheckedItems.Cast<string>().ToList(); } }
        public PickDialog(string title, string label, IEnumerable<string> items, ICollection<string> on) : base(title)
        {
            ClientSize = new Size(Theme.S(380), Theme.S(360));
            Controls.Add(new Label { Text = label, AutoSize = true, MaximumSize = new Size(Theme.S(350), 0), Location = new Point(Theme.S(14), Theme.S(12)) });
            list = new CheckedListBox { Location = new Point(Theme.S(16), Theme.S(52)), Size = new Size(Theme.S(348), Theme.S(256)), CheckOnClick = true, BorderStyle = BorderStyle.FixedSingle, IntegralHeight = false };
            foreach (string s in items) list.Items.Add(s, on.Contains(s));
            Controls.Add(list);
            CancelButton = AddButton("Cancel", DialogResult.Cancel); AcceptButton = AddButton("OK", DialogResult.OK);
        }
    }
}
