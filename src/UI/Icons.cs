using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace SideCompare
{
    /// <summary>All artwork is drawn in code, so it is sharp at any display scale.</summary>
    public static class Icons
    {
        // Code points in the Segoe MDL2 Assets font, which is part of Windows 10 and 11.
        public const string Home = "\uE80F", Save = "\uE74E", Refresh = "\uE72C", Swap = "\uE8AB", Up = "\uE74A", Down = "\uE74B", Right = "\uE72A", Left = "\uE72B",
            Copy = "\uE8C8", Delete = "\uE74D", Edit = "\uE70F", Filter = "\uE71C", Options = "\uE713", FolderOpen = "\uED25", Search = "\uE721", Play = "\uE768",
            Add = "\uE710", Remove = "\uE738", Close = "\uE711", Accept = "\uE8FB", Rotate = "\uE7AD", ZoomIn = "\uE8A3", ZoomOut = "\uE71F", Undo = "\uE7A7", Redo = "\uE7A6",
            History = "\uE81C", List = "\uE8FD", Expand = "\uE740", Collapse = "\uE73F", Rules = "\uE9D5", Stop = "\uE71A", Fit = "\uE9A6", Key = "\uE8D7", Export = "\uEDE1", Flip = "\uE7A8", NewFolder = "\uE8F4";

        static readonly string GlyphFont = "Segoe MDL2 Assets";

        /// <summary>A toolbar image from an icon glyph, or from a plain character such as "=".</summary>
        public static Bitmap Glyph(string s, Color c, int size)
        {
            Bitmap b = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                bool symbol = s[0] >= '\uE000' && s[0] <= '\uF8FF';
                using (Font f = new Font(symbol ? GlyphFont : s[0] >= '\u2200' && s[0] != '\u2260' && s[0] != '\u2248' ? "Segoe UI Symbol" : "Segoe UI Semibold", symbol ? size * .8f : size * .95f, GraphicsUnit.Pixel))
                using (SolidBrush br = new SolidBrush(c)) using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
                {
                    sf.Alignment = sf.LineAlignment = StringAlignment.Center; sf.FormatFlags |= StringFormatFlags.NoClip;
                    g.DrawString(s, f, br, new RectangleF(0, symbol ? size * .04f : -size * .06f, size, size), sf);
                }
            }
            return b;
        }

        static readonly Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>();

        /// <summary>The icon of a comparison type: one flat shape, coloured by what the type does.</summary>
        public static Bitmap Session(SessionType t, int size)
        {
            string key = t + "/" + size; Bitmap b;
            if (cache.TryGetValue(key, out b)) return b;
            switch (t)
            {
                case SessionType.PictureCompare: b = Glyph("\uE8B9", Blue, size); break;
                case SessionType.MediaCompare: b = Glyph("\uE8D6", Blue, size); break;
                case SessionType.RegistryCompare: b = Glyph(Key, Blue, size); break;
                case SessionType.VersionCompare: b = Glyph("\uE8EC", Blue, size); break;
                case SessionType.FolderSync: b = Glyph("\uE895", Green, size); break;
                case SessionType.TextEdit: b = Glyph(Edit, Amber, size); break;
                default:
                    b = new Bitmap(size, size);
                    using (Graphics g = Graphics.FromImage(b))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                        g.ScaleTransform(size / 64f, size / 64f);
                        if (t == SessionType.HexCompare) Label(g, "01", 32, 33, 46, Blue);
                        else if (t == SessionType.TableCompare) Table(g);
                        else if (t == SessionType.TextCompare) Lines(g);
                        else if (t == SessionType.FolderCompare) OpenFolder(g);
                        else Join(g, t == SessionType.FolderMerge);
                    }
                    break;
            }
            cache[key] = b;
            return b;
        }

        static readonly Color Paper = Color.FromArgb(247, 248, 250), PaperEdge = Color.FromArgb(120, 128, 138), Ink = Color.FromArgb(130, 138, 148), Folders = Color.FromArgb(242, 201, 112),
            Blue = Color.FromArgb(56, 139, 253), Green = Color.FromArgb(46, 160, 67), Red = Color.FromArgb(218, 54, 51), Violet = Color.FromArgb(163, 113, 247), Amber = Color.FromArgb(210, 153, 34);

        static void Lines(Graphics g)
        {
            using (Pen p = new Pen(Blue, 4) { LineJoin = LineJoin.Round })
            {
                g.DrawPolygon(p, new PointF[] { P(13, 7), P(38, 7), P(51, 20), P(51, 57), P(13, 57) });
                g.DrawLine(p, 22, 29, 42, 29); g.DrawLine(p, 22, 38, 42, 38); g.DrawLine(p, 22, 47, 34, 47);
            }
        }

        static void OpenFolder(Graphics g)
        {
            using (Pen p = new Pen(Blue, 4) { LineJoin = LineJoin.Round })
            {
                g.DrawPolygon(p, new PointF[] { P(7, 13), P(25, 13), P(31, 20), P(57, 20), P(57, 52), P(7, 52) });
                g.DrawLine(p, 7, 29, 57, 29);
            }
        }

        static void Table(Graphics g)
        {
            using (Pen p = new Pen(Blue, 4)) { g.DrawRectangle(p, 9, 12, 46, 40); g.DrawLine(p, 9, 25, 55, 25); g.DrawLine(p, 9, 38, 55, 38); g.DrawLine(p, 28, 25, 28, 52); }
        }

        /// <summary>Two lines that become one. Folder merges end in a square and text merges in a dot.</summary>
        static void Join(Graphics g, bool square)
        {
            using (Pen p = new Pen(Violet, 5) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawBezier(p, 16, 10, 16, 28, 32, 24, 32, 42); g.DrawBezier(p, 48, 10, 48, 28, 32, 24, 32, 42);
            }
            using (SolidBrush b = new SolidBrush(Violet))
            {
                if (square) { g.FillRectangle(b, 8, 5, 16, 13); g.FillRectangle(b, 40, 5, 16, 13); g.FillRectangle(b, 22, 42, 20, 17); }
                else { g.FillEllipse(b, 9, 4, 14, 14); g.FillEllipse(b, 41, 4, 14, 14); g.FillEllipse(b, 23, 42, 18, 18); }
            }
        }

        static PointF P(float x, float y) { return new PointF(x, y); }

        public static void Folder(Graphics g, float x, float y, float w, float h, Color c)
        {
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddLines(new PointF[] { P(x, y + 2), P(x + 2, y), P(x + w * .38f, y), P(x + w * .48f, y + h * .14f), P(x + w - 2, y + h * .14f), P(x + w, y + h * .14f + 2), P(x + w, y + h - 2), P(x + w - 2, y + h), P(x + 2, y + h), P(x, y + h - 2) });
                p.CloseFigure();
                using (SolidBrush b = new SolidBrush(Theme.Mix(c, Color.Black, .22f))) g.FillPath(b, p);
            }
            RectangleF f = new RectangleF(x, y + h * .24f, w, h * .76f);
            using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(f.X, f.Y - 1, f.Width, f.Height + 2), Theme.Mix(c, Color.White, .35f), c, 90f)) g.FillRectangle(b, f);
            using (Pen e = new Pen(Theme.Mix(c, Color.Black, .35f), 1.2f)) g.DrawRectangle(e, f.X, f.Y, f.Width, f.Height);
        }

        static void Page(Graphics g, float x, float y, float w, float h, Color ink, bool large)
        {
            float d = w * .3f;
            PointF[] p = { P(x, y), P(x + w - d, y), P(x + w, y + d), P(x + w, y + h), P(x, y + h) };
            using (SolidBrush b = new SolidBrush(Paper)) g.FillPolygon(b, p);
            using (Pen e = new Pen(PaperEdge, large ? 1.4f : 2.4f))
            {
                g.DrawPolygon(e, p);
                g.DrawLines(e, new PointF[] { P(x + w - d, y), P(x + w - d, y + d), P(x + w, y + d) });
            }
            if (ink.A == 0) return;
            float step = large ? 6 : 9;
            using (Pen e = new Pen(ink, large ? 2 : 3.4f))
                for (float ly = y + d + step * .9f; ly < y + h - 4; ly += step) g.DrawLine(e, x + 5, ly, x + w - 5, ly);
        }

        static void Label(Graphics g, string s, float x, float y, float size, Color c)
        {
            using (Font f = new Font("Consolas", size, FontStyle.Bold, GraphicsUnit.Pixel)) using (SolidBrush b = new SolidBrush(c)) using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(s, f, b, x, y, sf);
        }

        /// <summary>16-pixel row icons for grids.</summary>
        public static Bitmap Small(string kind)
        {
            string key = "small/" + kind; Bitmap b;
            if (cache.TryGetValue(key, out b)) return b;
            int size = Theme.S(16);
            b = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.ScaleTransform(size / 64f, size / 64f);
                switch (kind)
                {
                    case "folder": Folder(g, 4, 8, 56, 48, Folders); break;
                    case "folder-diff": Folder(g, 4, 8, 56, 48, Color.FromArgb(218, 54, 51)); break;
                    case "folder-one": Folder(g, 4, 8, 56, 48, Color.FromArgb(137, 128, 230)); break;
                    case "folder-same": Folder(g, 4, 8, 56, 48, Color.FromArgb(125, 133, 144)); break;
                    case "file": Page(g, 12, 4, 40, 56, Ink, false); break;
                    case "value":
                        using (SolidBrush br = new SolidBrush(Blue)) g.FillRectangle(br, 10, 14, 44, 38); Label(g, "ab", 32, 31, 32, Color.White); break;
                }
            }
            cache[key] = b;
            return b;
        }

        /// <summary>The application icon: a red minus and a green plus side by side.</summary>
        public static Bitmap App(int size)
        {
            Bitmap b = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(b)) using (GraphicsPath p = new GraphicsPath())
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.ScaleTransform(size / 64f, size / 64f);
                p.AddArc(2, 2, 26, 26, 180, 90); p.AddArc(36, 2, 26, 26, 270, 90); p.AddArc(36, 36, 26, 26, 0, 90); p.AddArc(2, 36, 26, 26, 90, 90); p.CloseFigure();
                using (SolidBrush x = new SolidBrush(Red)) { g.SetClip(new RectangleF(0, 0, 32, 64)); g.FillPath(x, p); }
                using (SolidBrush x = new SolidBrush(Green)) { g.SetClip(new RectangleF(32, 0, 32, 64)); g.FillPath(x, p); }
                g.ResetClip();
                using (Pen w = new Pen(Color.White, 6)) { g.DrawLine(w, 9, 32, 26, 32); g.DrawLine(w, 38, 32, 55, 32); g.DrawLine(w, 46.5f, 23.5f, 46.5f, 40.5f); }
            }
            return b;
        }
    }
}
