using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Windows.Forms;

namespace SideCompare
{
    /// <summary>Left and right pictures above a map of their differences, sharing zoom and position.</summary>
    public sealed class PictureView : PairView
    {
        readonly Canvas canvas; readonly MenuGroup[] menus;
        readonly Bitmap[] pics = new Bitmap[3];
        int tolerance; PictureDiff.Result result;

        public PictureView(SessionInfo s) : base(s, false)
        {
            int.TryParse(s.Get("tolerance", "0"), out tolerance);
            LeftBox.Filter = RightBox.Filter = "Pictures|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.tif;*.tiff;*.ico;*.webp|All files|*.*";
            canvas = new Canvas(this);
            Cmd zin = new Cmd("Zoom in", delegate { canvas.ZoomBy(1.25f); }, Keys.Control | Keys.Oemplus) { Glyph = Icons.ZoomIn }, zout = new Cmd("Zoom out", delegate { canvas.ZoomBy(.8f); }, Keys.Control | Keys.OemMinus) { Glyph = Icons.ZoomOut }, fit = new Cmd("Zoom to fit", delegate { canvas.Fit(); }, Keys.Control | Keys.D0) { Short = "Fit", Glyph = Icons.Fit }, full = new Cmd("Actual size", delegate { canvas.Actual(); }, Keys.Control | Keys.D1) { Short = "1:1", Glyph = "1" };
            Func<bool> l = delegate { return pics[0] != null; }, r = delegate { return pics[1] != null; };
            Cmd turn = new Cmd("Rotate and flip", null) { Short = "Rotate", Glyph = Icons.Rotate, Items = delegate { return new Cmd[] { Turn("Rotate left picture", 0, RotateFlipType.Rotate90FlipNone, l), Turn("Flip left picture horizontally", 0, RotateFlipType.RotateNoneFlipX, l), Turn("Flip left picture vertically", 0, RotateFlipType.RotateNoneFlipY, l), null, Turn("Rotate right picture", 1, RotateFlipType.Rotate90FlipNone, r), Turn("Flip right picture horizontally", 1, RotateFlipType.RotateNoneFlipX, r), Turn("Flip right picture vertically", 1, RotateFlipType.RotateNoneFlipY, r) }; } };
            Cmd tol = new Cmd("Tolerance", null) { Glyph = "\u2248", Items = delegate { return new int[] { 0, 2, 5, 10, 25, 50, 100 }.Select(n => new Cmd(n == 0 ? "Exact match" : "Ignore differences up to " + n + " of 255", delegate { tolerance = n; Session.Options["tolerance"] = n.ToString(); Difference(); }) { Checked = delegate { return tolerance == n; } }); } };
            Cmd jump = new Cmd("Go to differences", delegate { if (result != null && !result.Bounds.IsEmpty) canvas.Show(result.Bounds); }, Keys.F8) { Short = "Find Change", Glyph = Icons.Search, Enabled = delegate { return result != null && result.Different > 0; } };
            Cmd save = new Cmd("Save difference picture…", delegate
            {
                string path = Dlg.SaveFile(this, "PNG picture|*.png", "difference.png");
                if (path != null) Try("The picture could not be saved.", delegate { using (System.IO.MemoryStream m = new System.IO.MemoryStream()) { pics[2].Save(m, ImageFormat.Png); FileIO.WriteAll(path, m.ToArray(), false); } });
            }) { Enabled = delegate { return pics[2] != null; } };
            Cmd swap = SwapCmd, reload = ReloadCmd;
            menus = new MenuGroup[] { new MenuGroup("File", save, reload), new MenuGroup("Edit", turn, tol), new MenuGroup("View", zin, zout, fit, full, null, jump, null, swap) };
            SetContent(new Toolbar(new Cmd[] { HomeCmd, SessionsCmd, null, zin, zout, fit, full, null, jump, tol, turn, null, swap, reload }), canvas, null);
        }

        Cmd Turn(string text, int side, RotateFlipType how, Func<bool> can) { return new Cmd(text, delegate { pics[side].RotateFlip(how); Difference(); canvas.Fit(); }) { Enabled = can }; }
        public override MenuGroup[] Menus { get { return menus; } }
        protected override void ShowRows() { }
        public PictureDiff.Result Result { get { return result; } }
        protected override void Dispose(bool d) { if (d) foreach (Bitmap b in pics) if (b != null) b.Dispose(); base.Dispose(d); }

        protected override void Compare()
        {
            for (int s = 0; s < 2; s++)
            {
                if (pics[s] != null) pics[s].Dispose(); pics[s] = null;
                string p = (s == 0 ? LeftBox : RightBox).Path; int n = s;
                if (p.Length > 0) Try("Could not open this picture:\n" + p, delegate { pics[n] = PictureDiff.Load(p); });
            }
            Difference(); canvas.Fit();
        }

        void Difference()
        {
            if (pics[2] != null) pics[2].Dispose(); pics[2] = null; result = null;
            if (pics[0] != null && pics[1] != null)
            {
                Cursor = Cursors.WaitCursor;
                try { result = PictureDiff.Compare(pics[0], pics[1], tolerance); pics[2] = result.Image; } finally { Cursor = Cursors.Default; }
            }
            canvas.Invalidate(); ShowStatus(new Point(-1, -1)); Raise();
        }

        void ShowStatus(Point p)
        {
            string t = "";
            if (result != null) t = result.Different == 0 ? result.MaxDelta == 0 ? "The pictures are identical" : "No differences above the tolerance" : result.Different.ToString("N0") + " pixels differ (" + (100.0 * result.Different / result.Total).ToString(result.Different * 10000 < result.Total ? "0.####" : "0.##") + "%)";
            for (int s = 0; s < 2; s++)
            {
                if (pics[s] == null) continue;
                t += "     " + (s == 0 ? "Left " : "Right ") + pics[s].Width + " × " + pics[s].Height;
                if (p.X >= 0 && p.Y >= 0 && p.X < pics[s].Width && p.Y < pics[s].Height) { Color c = pics[s].GetPixel(p.X, p.Y); t += " #" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2") + (c.A < 255 ? " alpha " + c.A : ""); }
            }
            if (p.X >= 0) t += "     Pixel " + p.X + ", " + p.Y;
            Status = t.Trim().Length == 0 ? "Choose two pictures to compare" : t;
        }

        sealed class Canvas : Control
        {
            readonly PictureView view; float zoom = 1; PointF centre; Point drag; bool fit = true;
            public Canvas(PictureView v)
            {
                view = v; AccessibleName = "Pictures";
                SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.Opaque, true);
            }
            Size Biggest { get { return new Size(view.pics.Where(p => p != null).Select(p => p.Width).DefaultIfEmpty(1).Max(), view.pics.Where(p => p != null).Select(p => p.Height).DefaultIfEmpty(1).Max()); } }
            Rectangle Cell(int i) { int g = Theme.S(4), w = (Width - g) / 2, h = (Height - g) / 2; return i == 0 ? new Rectangle(0, 0, w, h) : i == 1 ? new Rectangle(w + g, 0, Width - w - g, h) : new Rectangle(0, h + g, Width, Height - h - g); }
            public void Fit() { fit = true; Size s = Biggest; Rectangle c = Cell(0); int head = Theme.S(22); zoom = Math.Max(.01f, Math.Min(8, Math.Min((c.Width - 10f) / s.Width, (c.Height - head - 10f) / s.Height))); if (zoom > 1 && s.Width * s.Height > 4096) zoom = Math.Max(1, (float)Math.Floor(zoom)); centre = new PointF(s.Width / 2f, s.Height / 2f); Invalidate(); }
            public void Actual() { fit = false; zoom = 1; Invalidate(); }
            public void ZoomBy(float f) { fit = false; zoom = Math.Max(.01f, Math.Min(64, zoom * f)); Invalidate(); }
            public void Show(Rectangle r) { fit = false; Rectangle c = Cell(0); centre = new PointF(r.X + r.Width / 2f, r.Y + r.Height / 2f); zoom = Math.Max(.01f, Math.Min(16, Math.Min(c.Width * .7f / r.Width, c.Height * .6f / r.Height))); Invalidate(); }
            protected override void OnResize(EventArgs e) { base.OnResize(e); if (fit && Width > 0) Fit(); }

            Rectangle View(int i) { Rectangle c = Cell(i); int h = Theme.S(22); return new Rectangle(c.X, c.Y + h, c.Width, Math.Max(1, c.Height - h)); }
            PointF ToPixel(Point p) { for (int i = 0; i < 3; i++) { Rectangle v = View(i); if (v.Contains(p)) return new PointF((p.X - v.X - v.Width / 2f) / zoom + centre.X, (p.Y - v.Y - v.Height / 2f) / zoom + centre.Y); } return new PointF(-1, -1); }

            protected override void OnMouseDown(MouseEventArgs e) { Focus(); drag = e.Location; }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) { fit = false; centre = new PointF(centre.X - (e.X - drag.X) / zoom, centre.Y - (e.Y - drag.Y) / zoom); drag = e.Location; Cursor = Cursors.SizeAll; Invalidate(); return; }
                Cursor = Cursors.Default; PointF p = ToPixel(e.Location); view.ShowStatus(new Point((int)Math.Floor(p.X), (int)Math.Floor(p.Y)));
            }
            protected override void OnMouseWheel(MouseEventArgs e)
            {
                HandledMouseEventArgs h = e as HandledMouseEventArgs; if (h != null) h.Handled = true;
                PointF before = ToPixel(e.Location); ZoomBy(e.Delta > 0 ? 1.25f : .8f); PointF after = ToPixel(e.Location);
                centre = new PointF(centre.X + before.X - after.X, centre.Y + before.Y - after.Y);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics; g.Clear(Theme.Border); string[] names = { "Left", "Right", "Difference" };
                for (int i = 0; i < 3; i++)
                {
                    Rectangle c = Cell(i), v = View(i); Theme.Fill(g, Theme.Panel, c); Theme.Fill(g, Theme.Side, v);
                    Theme.Write(g, names[i], Theme.UiBold, Theme.Text, new Rectangle(c.X + Theme.S(6), c.Y, Theme.S(90), Theme.S(22)));
                    if (i == 2 && view.pics[2] != null) Theme.Write(g, "Red differs, blue is within the tolerance, grey matches", Theme.Ui, Theme.Dim, new Rectangle(c.X + Theme.S(90), c.Y, c.Width - Theme.S(94), Theme.S(22)));
                    if (i == 0) Theme.Write(g, (zoom * 100).ToString("0") + "%", Theme.Ui, Theme.Dim, new Rectangle(c.X, c.Y, c.Width - Theme.S(6), Theme.S(22)), TextFormatFlags.Right);
                    Bitmap b = view.pics[i];
                    if (b == null) { Theme.Write(g, i == 2 ? "Differences appear here" : "Drop a picture here or use the path box above", Theme.Ui, Theme.Dim, v, TextFormatFlags.HorizontalCenter); continue; }
                    g.SetClip(v);
                    RectangleF to = new RectangleF(v.X + v.Width / 2f - centre.X * zoom, v.Y + v.Height / 2f - centre.Y * zoom, b.Width * zoom, b.Height * zoom);
                    using (HatchBrush h = new HatchBrush(HatchStyle.LargeCheckerBoard, Color.FromArgb(150, 150, 150), Color.FromArgb(110, 110, 110))) g.FillRectangle(h, to);
                    // Draw only the visible part, which stays fast at high zoom.
                    RectangleF seen = RectangleF.Intersect(to, v);
                    if (seen.Width > 0 && seen.Height > 0)
                    {
                        g.InterpolationMode = zoom >= 1 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBilinear; g.PixelOffsetMode = PixelOffsetMode.Half;
                        int x0 = Math.Max(0, (int)Math.Floor((seen.X - to.X) / zoom)), y0 = Math.Max(0, (int)Math.Floor((seen.Y - to.Y) / zoom)), x1 = Math.Min(b.Width, (int)Math.Ceiling((seen.Right - to.X) / zoom)), y1 = Math.Min(b.Height, (int)Math.Ceiling((seen.Bottom - to.Y) / zoom));
                        if (x1 > x0 && y1 > y0) g.DrawImage(b, new RectangleF(to.X + x0 * zoom, to.Y + y0 * zoom, (x1 - x0) * zoom, (y1 - y0) * zoom), new RectangleF(x0, y0, x1 - x0, y1 - y0), GraphicsUnit.Pixel);
                        g.PixelOffsetMode = PixelOffsetMode.Default;
                    }
                    g.ResetClip();
                }
            }
        }
    }
}
