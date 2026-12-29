using System.Drawing;
using System.Windows.Forms;
using SkiaSharp;

namespace SideCompare
{
    /// <summary>Text drawing on a fixed character grid, whatever font supplies each character.</summary>
    public static class Gdi
    {
        public static Size Cell(Control c, Font font) { return new Size(Math.Max(1, (int)Math.Round(font.Measure(new string('0', 100)) / 100)), Math.Max(1, font.Height)); }

        public static void Draw(Graphics g, Font font, List<TextRun> runs)
        {
            foreach (IGrouping<Rectangle, TextRun> part in runs.GroupBy(r => r.Clip))
            {
                int n = g.Canvas.Save(); g.Canvas.ClipRect(Sk.Of(part.Key));
                foreach (TextRun r in part) if (!string.IsNullOrWhiteSpace(r.Text)) Draw(g.Canvas, font, r);
                g.Canvas.RestoreToCount(n);
            }
        }

        static void Draw(SKCanvas canvas, Font font, TextRun r)
        {
            float[] at = new float[r.Text.Length + 1]; for (int i = 0; i < r.Text.Length; i++) at[i + 1] = at[i] + r.Dx[i];
            using (SKPaint p = new SKPaint { Color = Sk.Of(r.Color), IsAntialias = true })
                font.Split(r.Text, delegate(int from, int to, SKFont f)
                {
                    List<ushort> glyphs = new List<ushort>(); List<SKPoint> where = new List<SKPoint>();
                    for (int i = from; i < to; )
                    {
                        int len = char.IsSurrogatePair(r.Text, i) ? 2 : 1; int code = len == 2 ? char.ConvertToUtf32(r.Text, i) : r.Text[i];
                        glyphs.Add(f.GetGlyph(code)); where.Add(new SKPoint(at[i], 0)); i += len;
                    }
                    using (SKTextBlobBuilder b = new SKTextBlobBuilder()) { b.AddPositionedRun(glyphs.ToArray(), f, where.ToArray()); using (SKTextBlob t = b.Build()) if (t != null) canvas.DrawText(t, r.X, (float)Math.Round(r.Y + font.Ascent), p); }
                });
        }
    }
}
