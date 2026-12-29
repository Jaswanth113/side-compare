using System.Drawing;
using SkiaSharp;

namespace SideCompare
{
    /// <summary>Toolbar icons as lines on a 24 by 24 grid, for systems without the Windows icon font.</summary>
    static class Glyphs
    {
        static readonly Dictionary<char, string> paths = new Dictionary<char, string>
        {
            { Icons.Home[0], "M4 11.5 12 4l8 7.5M6 10v10h4.5v-6h3v6H18V10" },
            { Icons.Save[0], "M4 4h13l3 3v13H4ZM8 4v5h7V4M7 20v-7h10v7" },
            { Icons.Refresh[0], "M19 12a7 7 0 1 1-2.2-5.1M19.5 3.5V8H15" },
            { Icons.Swap[0], "M4 8.5h15M15.5 5 19 8.5 15.5 12M20 15.500H5M8.5 12 5 15.5 8.5 19" },
            { Icons.Up[0], "M12 20V4.500M5.5 11 12 4.5 18.5 11" }, { Icons.Down[0], "M12 4v15.500M5.5 13 12 19.5 18.5 13" },
            { Icons.Right[0], "M4 12h15.500M13 5.5 19.5 12 13 18.5" }, { Icons.Left[0], "M20 12H4.500M11 5.5 4.5 12 11 18.5" },
            { Icons.Copy[0], "M8 8h12v12H8ZM16 8V4H4v12h4" },
            { Icons.Delete[0], "M4 6.500h16M9 6.500V4h6v2.500M6 6.5 7 20h10L18 6.500M10 10v6.500M14 10v6.5" },
            { Icons.Edit[0], "M4 20l1-4.500L16 4.5 19.5 8 8.5 19ZM13.5 7 17 10.5" },
            { Icons.Filter[0], "M4 5h16l-6.5 7.500V20l-3-2v-5.500Z" },
            { Icons.Options[0], "M4 7h8M16 7h4M4 17h4M12 17h8M12 7a2 2 0 1 0 4 0a2 2 0 1 0-4 0M8 17a2 2 0 1 0 4 0a2 2 0 1 0-4 0" },
            { Icons.FolderOpen[0], "M4 19V5h6l2 2.500h7V10M4 19l3-9h14.500L18.5 19Z" },
            { Icons.Search[0], "M4 10.500a6.5 6.5 0 1 0 13 0a6.5 6.5 0 1 0-13 0M15.2 15.2 20.5 20.5" },
            { Icons.Play[0], "M7 4.5 19 12 7 19.500Z" }, { Icons.Add[0], "M12 4.500v15M4.5 12h15" }, { Icons.Remove[0], "M4.5 12h15" }, { Icons.Close[0], "M5.5 5.500l13 13M18.5 5.500l-13 13" }, { Icons.Accept[0], "M4.5 12.5 9.5 17.5 19.5 7" },
            { Icons.Rotate[0], "M5 12a7 7 0 1 0 2.2-5.100M4.5 3.500V8H9" },
            { Icons.ZoomIn[0], "M4 10.500a6.5 6.5 0 1 0 13 0a6.5 6.5 0 1 0-13 0M15.2 15.2 20.5 20.500M10.5 7.500v6M7.5 10.500h6" }, { Icons.ZoomOut[0], "M4 10.500a6.5 6.5 0 1 0 13 0a6.5 6.5 0 1 0-13 0M15.2 15.2 20.5 20.500M7.5 10.500h6" },
            { Icons.Undo[0], "M9 5 4.5 9.5 9 14M4.5 9.500H14a5.250 5.250 0 0 1 0 10.500H8" }, { Icons.Redo[0], "M15 5l4.5 4.500L15 14M19.5 9.500H10a5.250 5.250 0 0 0 0 10.500h6" },
            { Icons.History[0], "M4.5 12a7.5 7.5 0 1 0 2.4-5.500M4.5 3.500v4h4M12 8v4.500l3 2" },
            { Icons.List[0], "M8.5 6H20M8.5 12H20M8.5 18H20M4 6h.8M4 12h.8M4 18h.8" },
            { Icons.Expand[0], "M14 4h6v6M20 4l-6.5 6.500M10 20H4v-6M4 20l6.5-6.5" }, { Icons.Collapse[0], "M20 10h-6V4M14 10l6-6M4 14h6v6M10 14l-6 6" },
            { Icons.Rules[0], "M4 6.5 6 8.5 9 5M4 16.500l2 2L9 15M12.5 7H20M12.5 17H20" },
            { Icons.Stop[0], "M6 6h12v12H6Z" }, { Icons.Fit[0], "M4 9V4h5M15 4h5v5M20 15v5h-5M9 20H4v-5M9 9h6v6H9Z" },
            { Icons.Key[0], "M4 15.500a4.5 4.5 0 1 0 9 0a4.5 4.5 0 1 0-9 0M11.7 12.3 20 4M16.5 7.500l2.5 2.5" },
            { Icons.Export[0], "M12 15V4M7.5 8.5 12 4l4.5 4.500M5 12.500V20h14v-7.5" },
            { Icons.Flip[0], "M12 3.500v17M9 6.5 3.5 17.500H9ZM15 6.500l5.5 11H15Z" },
            { Icons.NewFolder[0], "M20 11V7h-8L10 4.500H4V19h9M17.5 14v7M14 17.500h7" },
            { '\uE8B9', "M4 5h16v14H4ZM4 16l4.5-5 4 4.5 2.5-2.5 5 5M14.5 9h1" },
            { '\uE8D6', "M9 17.500V5.500L19 3.500v12M4 17.500a2.5 2.5 0 1 0 5 0a2.5 2.5 0 1 0-5 0M14 15.500a2.5 2.5 0 1 0 5 0a2.5 2.5 0 1 0-5 0" },
            { '\uE8EC', "M4 4h8l8.5 8.5-8 8L4 12ZM8 8h.6" },
            { '\uE895', "M5 11a7.2 7.2 0 0 1 12.5-4L19.5 9M19.5 4v5h-5M19 13a7.2 7.2 0 0 1-12.5 4L4.5 15M4.5 20v-5h5" },
        };

        public static bool Has(char c) { return paths.ContainsKey(c); }

        public static void Draw(SKCanvas canvas, char c, RectangleF r, Color color)
        {
            string d; if (!paths.TryGetValue(c, out d)) return;
            float s = Math.Min(r.Width, r.Height); int n = canvas.Save(); canvas.Translate(r.X + (r.Width - s) / 2, (r.Height - s) / 2); canvas.Scale(s / 24);
            using (SKPath p = SKPath.ParseSvgPathData(d)) using (SKPaint k = new SKPaint { Color = Sk.Of(color), IsAntialias = true, IsStroke = true, StrokeWidth = 1.7f, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round }) canvas.DrawPath(p, k);
            canvas.RestoreToCount(n);
        }
    }
}
