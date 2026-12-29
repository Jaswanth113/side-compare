// The parts of System.Drawing that Side-Compare uses, drawn with Skia.
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace System.Drawing
{
    public enum GraphicsUnit { World, Display, Pixel, Point }
    [Flags] public enum FontStyle { Regular = 0, Bold = 1, Italic = 2 }
    public enum StringAlignment { Near, Center, Far }
    [Flags] public enum StringFormatFlags { None = 0, NoWrap = 0x1000, NoClip = 0x4000 }
    public enum ContentAlignment { TopLeft = 1, TopCenter = 2, TopRight = 4, MiddleLeft = 16, MiddleCenter = 32, MiddleRight = 64, BottomLeft = 256, BottomCenter = 512, BottomRight = 1024 }
    public enum RotateFlipType { RotateNoneFlipNone, Rotate90FlipNone, Rotate180FlipNone, Rotate270FlipNone, RotateNoneFlipX, Rotate90FlipX, Rotate180FlipX, Rotate270FlipX, RotateNoneFlipY = 6 }

    static class Sk
    {
        public static SKColor Of(Color c) { return new SKColor(c.R, c.G, c.B, c.A); }
        public static SKRect Of(RectangleF r) { return new SKRect(r.Left, r.Top, r.Right, r.Bottom); }
        public static SKPoint[] Of(PointF[] p) { return Array.ConvertAll(p, x => new SKPoint(x.X, x.Y)); }
        public static PointF[] F(Point[] p) { return Array.ConvertAll(p, x => new PointF(x.X, x.Y)); }
    }

    /// <summary>A font family and size in pixels. Characters the family lacks are taken from another installed font.</summary>
    public sealed class Font : IDisposable
    {
        readonly Face face; readonly float px, points; readonly SKFont sk;
        public string Name { get; private set; }
        public float SizeInPoints { get { return points; } }
        public float Size { get { return points; } }
        internal float Pixels { get { return px; } }
        internal readonly float Ascent, Descent;
        internal bool Glyphs { get { return Name == "Segoe MDL2 Assets"; } }

        public Font(string family, float size) : this(family, size, FontStyle.Regular, GraphicsUnit.Point) { }
        public Font(string family, float size, GraphicsUnit unit) : this(family, size, FontStyle.Regular, unit) { }
        public Font(string family, float size, FontStyle style, GraphicsUnit unit)
        {
            Name = family; face = Face.Get(family, (style & FontStyle.Bold) != 0);
            float dots = SideCompare.Host.Scale * 96 / 72;
            px = (unit == GraphicsUnit.Pixel ? size : size * dots) * face.Factor; points = unit == GraphicsUnit.Pixel ? size / dots : size;
            sk = Make(face.Main); SKFontMetrics m = sk.Metrics; Ascent = -m.Ascent; Descent = m.Descent;
        }
        SKFont Make(SKTypeface t) { return new SKFont(t, px) { Subpixel = true, Edging = SKFontEdging.Antialias, Hinting = SKFontHinting.Slight }; }

        public int Height { get { return (int)Math.Ceiling(Ascent + Descent); } }
        public float GetHeight() { return Ascent + Descent; }
        public void Dispose() { }        // small and shared, so left to the garbage collector

        /// <summary>Calls back with each stretch of text that one typeface can draw.</summary>
        internal void Split(string s, Action<int, int, SKFont> part)
        {
            int start = 0; SKTypeface now = null;
            for (int i = 0; i < s.Length; )
            {
                int n = char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]) ? 2 : 1, code = n == 2 ? char.ConvertToUtf32(s[i], s[i + 1]) : s[i];
                SKTypeface t = face.For(code, now);
                if (now != null && t != now) { part(start, i, ReferenceEquals(now, face.Main) ? sk : Make(now)); start = i; }
                now = t; i += n;
            }
            if (now != null) part(start, s.Length, ReferenceEquals(now, face.Main) ? sk : Make(now));
        }
        internal float Measure(string s) { float w = 0; Split(s, (a, b, f) => w += f.MeasureText(s.AsSpan(a, b - a))); return w; }
        internal void Draw(SKCanvas c, string s, float x, float baseline, SKPaint p) { Split(s, (a, b, f) => { string t = s.Substring(a, b - a); c.DrawText(t, x, baseline, SKTextAlign.Left, f, p); x += f.MeasureText(t); }); }

        /// <summary>A typeface with its fallbacks. Interface text uses Inter, which is part of the app, so it looks the same everywhere.</summary>
        sealed class Face
        {
            static readonly Collections.Concurrent.ConcurrentDictionary<string, Face> all = new Collections.Concurrent.ConcurrentDictionary<string, Face>();
            public SKTypeface Main; public float Factor = 1;
            readonly Collections.Concurrent.ConcurrentDictionary<int, SKTypeface> other = new Collections.Concurrent.ConcurrentDictionary<int, SKTypeface>();

            public static Face Get(string family, bool bold) { return all.GetOrAdd(family + (bold ? "/b" : ""), k => new Face(family, bold)); }
            Face(string family, bool bold)
            {
                if (family.StartsWith("Segoe")) { Main = Inter(bold || family.EndsWith("Semibold") ? "SemiBold" : "Regular"); Factor = .94f; return; }
                Main = Installed(family, bold) ?? Mono(bold);
            }
            static SKTypeface Inter(string weight)
            {
                using (IO.Stream s = new Avalonia.Platform.StandardAssetLoader().Open(new Uri("avares://Avalonia.Fonts.Inter/Assets/Inter-" + weight + ".ttf"))) return SKTypeface.FromStream(s);
            }
            static SKFontStyle Style(bool bold) { return bold ? SKFontStyle.Bold : SKFontStyle.Normal; }
            static SKTypeface Installed(string family, bool bold)
            {
                SKTypeface t = SKFontManager.Default.MatchFamily(family, Style(bold));
                // Linux answers with a substitute when a family is missing.
                return t != null && t.FamilyName.Equals(family, StringComparison.OrdinalIgnoreCase) ? t : null;
            }
            static SKTypeface Mono(bool bold)
            {
                foreach (string f in SideCompare.Os.MonoFonts) { SKTypeface t = Installed(f, bold); if (t != null) return t; }
                SKTypeface any = SKFontManager.Default.MatchFamily("monospace", Style(bold));
                return any != null && any.IsFixedPitch ? any : Inter("Regular");
            }
            public SKTypeface For(int code, SKTypeface now)
            {
                if (code < 0x80 || Main.ContainsGlyph(code)) return Main;
                return other.GetOrAdd(code, c => SKFontManager.Default.MatchCharacter(c) ?? Main);
            }
        }
    }

    public abstract class Brush : IDisposable
    {
        internal abstract SKPaint Paint(bool smooth);
        public void Dispose() { }
    }
    public sealed class SolidBrush : Brush
    {
        public readonly Color Color; public SolidBrush(Color c) { Color = c; }
        internal override SKPaint Paint(bool smooth) { return new SKPaint { Color = Sk.Of(Color), IsAntialias = smooth }; }
    }
    public static class Brushes { public static readonly Brush Gold = new SolidBrush(Color.Gold), Tomato = new SolidBrush(Color.Tomato), White = new SolidBrush(Color.White), Black = new SolidBrush(Color.Black), Red = new SolidBrush(Color.Red); }

    public sealed class Pen : IDisposable
    {
        public Color Color; public float Width; public LineJoin LineJoin; public LineCap StartCap, EndCap;
        public Pen(Color c, float width = 1) { Color = c; Width = width; }
        internal SKPaint Paint(bool smooth)
        {
            return new SKPaint { Color = Sk.Of(Color), IsAntialias = smooth, IsStroke = true, StrokeWidth = Width, StrokeMiter = 10,
                StrokeJoin = LineJoin == LineJoin.Round ? SKStrokeJoin.Round : SKStrokeJoin.Miter, StrokeCap = StartCap == LineCap.Round ? SKStrokeCap.Round : SKStrokeCap.Butt };
        }
        public void Dispose() { }
    }

    public sealed class StringFormat : IDisposable
    {
        public StringAlignment Alignment, LineAlignment; public StringFormatFlags FormatFlags;
        public StringFormat() { }
        public StringFormat(StringFormat o) { Alignment = o.Alignment; LineAlignment = o.LineAlignment; FormatFlags = o.FormatFlags; }
        public static StringFormat GenericTypographic { get { return new StringFormat(); } }
        public void Dispose() { }
    }

    public sealed class Icon : IDisposable
    {
        internal Bitmap Image;
        public static Icon FromHandle(IntPtr h) { return new Icon { Image = Bitmap.IconImage }; }
        public void Dispose() { }
    }

    public abstract class Image : IDisposable
    {
        public abstract int Width { get; } public abstract int Height { get; }
        public Size Size { get { return new Size(Width, Height); } }
        public abstract void Dispose();
    }

    /// <summary>32-bit pixels. Pictures keep straight alpha until something is drawn on them.</summary>
    public sealed class Bitmap : Image
    {
        internal SKBitmap Pixels;
        public Bitmap(int w, int h) : this(w, h, PixelFormat.Format32bppArgb) { }
        public Bitmap(int w, int h, PixelFormat f) { Pixels = Make(w, h, SKAlphaType.Premul); Pixels.Erase(SKColors.Transparent); }
        internal Bitmap(SKBitmap b) { Pixels = b; }
        internal static SKBitmap Make(int w, int h, SKAlphaType a)
        {
            if (w <= 0 || h <= 0) throw new ArgumentException("A picture needs a width and a height.");
            SKBitmap b = new SKBitmap();
            if (!b.TryAllocPixels(new SKImageInfo(w, h, SKColorType.Bgra8888, a))) throw new OutOfMemoryException("There is not enough memory for this picture.");
            return b;
        }
        public override int Width { get { return Pixels.Width; } }
        public override int Height { get { return Pixels.Height; } }
        public override void Dispose() { Pixels.Dispose(); }
        public Color GetPixel(int x, int y) { SKColor c = Pixels.GetPixel(x, y); return Color.FromArgb(c.Alpha, c.Red, c.Green, c.Blue); }
        public void SetPixel(int x, int y, Color c) { Pixels.SetPixel(x, y, Sk.Of(c)); }
        internal static Bitmap IconImage;
        public IntPtr GetHicon() { IconImage = new Bitmap(Pixels.Copy()); return IntPtr.Zero; }

        internal void Convert(SKAlphaType a)
        {
            if (Pixels.AlphaType == a) return;
            SKBitmap b = Make(Width, Height, a);
            if (!Pixels.PeekPixels().ReadPixels(b.Info, b.GetPixels(), b.RowBytes)) throw new InvalidOperationException("The picture could not be converted.");
            Pixels.Dispose(); Pixels = b;
        }

        public void Save(IO.Stream s, ImageFormat f) { using (SKData d = Pixels.Encode(SKEncodedImageFormat.Png, 100)) d.SaveTo(s); }
        public void Save(string path, ImageFormat f) { using (SKData d = Pixels.Encode(SKEncodedImageFormat.Png, 100)) using (IO.FileStream s = IO.File.Create(path)) d.SaveTo(s); }

        public BitmapData LockBits(Rectangle r, ImageLockMode mode, PixelFormat f) { Convert(SKAlphaType.Unpremul); return new BitmapData { Scan0 = Pixels.GetPixels(), Stride = Pixels.RowBytes, Width = Width, Height = Height }; }
        public void UnlockBits(BitmapData d) { Pixels.NotifyPixelsChanged(); }

        public void RotateFlip(RotateFlipType t)
        {
            int turn = (int)t % 4; bool flip = (int)t >= 4;
            if (t == RotateFlipType.RotateNoneFlipY) { turn = 2; flip = true; }
            if (turn == 0 && !flip) return;
            Convert(SKAlphaType.Unpremul);
            int w = Width, h = Height, nw = turn % 2 == 0 ? w : h, nh = turn % 2 == 0 ? h : w; int[] a = new int[w * h], b = new int[nw * nh];
            Marshal.Copy(Pixels.GetPixels(), a, 0, a.Length);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int nx = turn == 0 ? x : turn == 1 ? h - 1 - y : turn == 2 ? w - 1 - x : y, ny = turn == 0 ? y : turn == 1 ? x : turn == 2 ? h - 1 - y : w - 1 - x;
                    b[ny * nw + (flip ? nw - 1 - nx : nx)] = a[y * w + x];
                }
            SKBitmap r = Make(nw, nh, SKAlphaType.Unpremul); Marshal.Copy(b, 0, r.GetPixels(), b.Length); r.NotifyPixelsChanged();
            Pixels.Dispose(); Pixels = r;
        }
    }

    public sealed class Graphics : IDisposable
    {
        internal readonly SKCanvas Canvas; readonly bool own; readonly int depth;
        public SmoothingMode SmoothingMode; public PixelOffsetMode PixelOffsetMode; public TextRenderingHint TextRenderingHint; public InterpolationMode InterpolationMode; public CompositingMode CompositingMode;

        internal Graphics(SKCanvas c, bool own = false) { Canvas = c; this.own = own; depth = c.Save(); c.Save(); }
        public static Graphics FromImage(Bitmap b) { b.Convert(SKAlphaType.Premul); return new Graphics(new SKCanvas(b.Pixels), true); }
        public static Graphics FromHwnd(IntPtr h) { return new Graphics(new SKCanvas(new SKBitmap(1, 1)), true); }
        public float DpiX { get { return 96 * SideCompare.Host.Scale; } }
        public void Dispose() { Canvas.RestoreToCount(depth); if (own) { Canvas.Flush(); Canvas.Dispose(); } }

        bool Smooth { get { return SmoothingMode == SmoothingMode.AntiAlias; } }
        // GDI+ measures from the middle of a pixel unless told otherwise.
        float Shift { get { return PixelOffsetMode == PixelOffsetMode.HighQuality ? 0 : .5f; } }
        void With(SKPaint p, float shift, Action<SKPaint> draw) { using (p) { if (shift != 0) { Canvas.Save(); Canvas.Translate(shift, shift); } draw(p); if (shift != 0) Canvas.Restore(); } }

        public void Clear(Color c) { using (SKPaint p = new SKPaint { Color = Sk.Of(c), BlendMode = SKBlendMode.Src }) Canvas.DrawPaint(p); }
        public void ScaleTransform(float x, float y) { Canvas.Scale(x, y); }
        public void TranslateTransform(float x, float y) { Canvas.Translate(x, y); }

        public void SetClip(Rectangle r) { SetClip((RectangleF)r, CombineMode.Replace); }
        public void SetClip(Rectangle r, CombineMode m) { SetClip((RectangleF)r, m); }
        public void SetClip(RectangleF r) { SetClip(r, CombineMode.Replace); }
        public void SetClip(RectangleF r, CombineMode m) { if (m == CombineMode.Replace) ResetClip(); Canvas.ClipRect(Sk.Of(r)); }
        public void ResetClip() { SKMatrix t = Canvas.TotalMatrix; Canvas.RestoreToCount(depth + 1); Canvas.Save(); Canvas.SetMatrix(t); }

        public void FillRectangle(Brush b, Rectangle r) { if (r.Width > 0 && r.Height > 0) using (SKPaint p = b.Paint(false)) Canvas.DrawRect(r.X, r.Y, r.Width, r.Height, p); }
        public void FillRectangle(Brush b, RectangleF r) { FillRectangle(b, r.X, r.Y, r.Width, r.Height); }
        public void FillRectangle(Brush b, float x, float y, float w, float h) { using (SKPaint p = b.Paint(Smooth)) Canvas.DrawRect(x, y, w, h, p); }
        public void FillEllipse(Brush b, float x, float y, float w, float h) { With(b.Paint(Smooth), Shift, p => Canvas.DrawOval(new SKRect(x, y, x + w, y + h), p)); }
        public void FillPolygon(Brush b, Point[] q) { FillPolygon(b, Sk.F(q)); }
        public void FillPolygon(Brush b, PointF[] q) { using (SKPath s = Poly(q, true)) With(b.Paint(Smooth), Shift, p => Canvas.DrawPath(s, p)); }
        public void FillPath(Brush b, GraphicsPath g) { With(b.Paint(Smooth), Shift, p => Canvas.DrawPath(g.Path, p)); }
        public void DrawPath(Pen pen, GraphicsPath g) { With(pen.Paint(Smooth), Shift, p => Canvas.DrawPath(g.Path, p)); }

        static SKPath Poly(PointF[] q, bool close) { SKPath s = new SKPath(); s.AddPoly(Sk.Of(q), close); return s; }
        public void DrawLine(Pen pen, Point a, Point b) { DrawLine(pen, a.X, a.Y, b.X, b.Y); }
        public void DrawLine(Pen pen, float x0, float y0, float x1, float y1)
        {
            // A plain line includes the pixel it ends on.
            if (!Smooth && (x0 == x1 || y0 == y1)) { float w = Math.Max(1, pen.Width); using (SKPaint p = new SKPaint { Color = Sk.Of(pen.Color) }) Canvas.DrawRect(Math.Min(x0, x1), Math.Min(y0, y1), x0 == x1 ? w : Math.Abs(x1 - x0) + 1, y0 == y1 && x0 != x1 ? w : Math.Abs(y1 - y0) + 1, p); return; }
            With(pen.Paint(Smooth), Shift, p => Canvas.DrawLine(x0, y0, x1, y1, p));
        }
        public void DrawLines(Pen pen, Point[] q) { DrawLines(pen, Sk.F(q)); }
        public void DrawLines(Pen pen, PointF[] q) { using (SKPath s = Poly(q, false)) With(pen.Paint(Smooth), Shift, p => Canvas.DrawPath(s, p)); }
        public void DrawPolygon(Pen pen, PointF[] q) { using (SKPath s = Poly(q, true)) With(pen.Paint(Smooth), Shift, p => Canvas.DrawPath(s, p)); }
        public void DrawBezier(Pen pen, float x1, float y1, float x2, float y2, float x3, float y3, float x4, float y4) { using (SKPath s = new SKPath()) { s.MoveTo(x1, y1); s.CubicTo(x2, y2, x3, y3, x4, y4); With(pen.Paint(Smooth), Shift, p => Canvas.DrawPath(s, p)); } }
        public void DrawRectangle(Pen pen, Rectangle r) { DrawRectangle(pen, r.X, r.Y, r.Width, r.Height); }
        public void DrawRectangle(Pen pen, float x, float y, float w, float h) { if (w >= 0 && h >= 0) With(pen.Paint(Smooth), Shift, p => Canvas.DrawRect(x, y, w, h, p)); }

        public void DrawImageUnscaled(Image i, int x, int y) { Canvas.DrawBitmap(((Bitmap)i).Pixels, x, y); }
        public void DrawImage(Image i, Rectangle r) { DrawImage(i, r, 0, 0, i.Width, i.Height, GraphicsUnit.Pixel); }
        public void DrawImage(Image i, RectangleF to, RectangleF from, GraphicsUnit u)
        {
            SKSamplingOptions s = InterpolationMode == InterpolationMode.NearestNeighbor ? new SKSamplingOptions(SKFilterMode.Nearest) : to.Width < from.Width ? new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear) : new SKSamplingOptions(SKCubicResampler.Mitchell);
            using (SKImage m = SKImage.FromPixels(((Bitmap)i).Pixels.PeekPixels())) using (SKPaint p = new SKPaint { BlendMode = CompositingMode == CompositingMode.SourceCopy ? SKBlendMode.Src : SKBlendMode.SrcOver }) Canvas.DrawImage(m, Sk.Of(from), Sk.Of(to), s, p);
        }
        public void DrawImage(Image i, Rectangle to, int x, int y, int w, int h, GraphicsUnit u) { DrawImage(i, (RectangleF)to, new RectangleF(x, y, w, h), u); }

        public void DrawString(string s, Font f, Brush b, RectangleF r, StringFormat sf)
        {
            if (f.Glyphs) { SideCompare.Glyphs.Draw(Canvas, s[0], r, ((SolidBrush)b).Color); return; }
            float w = f.Measure(s), x = sf.Alignment == StringAlignment.Center ? r.X + (r.Width - w) / 2 : r.X, y = sf.LineAlignment == StringAlignment.Center ? r.Y + (r.Height - f.GetHeight()) / 2 : r.Y;
            using (SKPaint p = b.Paint(true)) f.Draw(Canvas, s, x, y + f.Ascent, p);
        }
        public void DrawString(string s, Font f, Brush b, float x, float y, StringFormat sf) { float w = f.Measure(s), h = f.GetHeight(); DrawString(s, f, b, new RectangleF(sf.Alignment == StringAlignment.Center ? x - w / 2 : x, sf.LineAlignment == StringAlignment.Center ? y - h / 2 : y, w, h), new StringFormat()); }
    }

    public sealed class BufferedGraphicsManager { public static readonly BufferedGraphicsManager Current = new BufferedGraphicsManager(); public BufferedGraphics Allocate(Graphics g, Rectangle r) { return new BufferedGraphics { Graphics = g }; } }
    public sealed class BufferedGraphics : IDisposable { public Graphics Graphics; public void Render() { } public void Dispose() { } }
}

namespace System.Drawing.Text { public enum TextRenderingHint { SystemDefault, AntiAliasGridFit, AntiAlias } }

namespace System.Drawing.Imaging
{
    public enum PixelFormat { Format32bppArgb }
    public enum ImageLockMode { ReadOnly, WriteOnly, ReadWrite }
    public sealed class ImageFormat { public static readonly ImageFormat Png = new ImageFormat(); }
    public sealed class BitmapData { public IntPtr Scan0; public int Stride, Width, Height; }
}

namespace System.Drawing.Drawing2D
{
    public enum SmoothingMode { Default, None, AntiAlias }
    public enum PixelOffsetMode { Default, Half, HighQuality }
    public enum InterpolationMode { Default, NearestNeighbor, HighQualityBilinear }
    public enum CompositingMode { SourceOver, SourceCopy }
    public enum CombineMode { Replace, Intersect }
    public enum LineJoin { Miter, Round }
    public enum LineCap { Flat, Round }
    public enum HatchStyle { BackwardDiagonal, LargeCheckerBoard }

    public sealed class HatchBrush : Brush
    {
        readonly HatchStyle style; readonly Color line, back; public HatchBrush(HatchStyle s, Color line, Color back) { style = s; this.line = line; this.back = back; }
        internal override SKPaint Paint(bool smooth)
        {
            using (SKBitmap b = new SKBitmap(new SKImageInfo(8, 8, SKColorType.Bgra8888, SKAlphaType.Premul)))
            {
                b.Erase(Sk.Of(back)); for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++) if (style == HatchStyle.BackwardDiagonal ? x + y == 7 : x < 4 == y < 4) b.SetPixel(x, y, Sk.Of(line));
                using (SKImage m = SKImage.FromBitmap(b)) return new SKPaint { Shader = m.ToShader(SKShaderTileMode.Repeat, SKShaderTileMode.Repeat) };
            }
        }
    }
    public sealed class LinearGradientBrush : Brush
    {
        readonly RectangleF r; readonly Color a, b; public LinearGradientBrush(RectangleF r, Color a, Color b, float angle) { this.r = r; this.a = a; this.b = b; }
        internal override SKPaint Paint(bool smooth) { return new SKPaint { IsAntialias = smooth, Shader = SKShader.CreateLinearGradient(new SKPoint(r.X, r.Y), new SKPoint(r.X, r.Bottom), new[] { Sk.Of(a), Sk.Of(b) }, SKShaderTileMode.Clamp) }; }
    }
    public sealed class GraphicsPath : IDisposable
    {
        internal readonly SKPath Path = new SKPath(); bool open;
        public void AddLines(PointF[] q) { foreach (PointF p in q) { if (open) Path.LineTo(p.X, p.Y); else Path.MoveTo(p.X, p.Y); open = true; } }
        public void AddArc(float x, float y, float w, float h, float start, float sweep) { Path.ArcTo(new SKRect(x, y, x + w, y + h), start, sweep, !open); open = true; }
        public void CloseFigure() { Path.Close(); open = false; }
        public void Dispose() { Path.Dispose(); }
    }
}
