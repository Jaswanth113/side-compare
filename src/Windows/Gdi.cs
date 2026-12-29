using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SideCompare
{
    /// <summary>Text drawing on a fixed character grid, whatever font supplies each character.</summary>
    public static class Gdi
    {
        public static Size Cell(Control c, Font font)
        {
            using (Graphics g = c.CreateGraphics())
            {
                IntPtr dc = g.GetHdc(), hf = font.ToHfont(), old = SelectObject(dc, hf);
                SIZE s; GetTextExtentPoint32(dc, new string('0', 100), 100, out s);
                SelectObject(dc, old); DeleteObject(hf); g.ReleaseHdc(dc);
                return new Size(Math.Max(1, (int)Math.Round(s.cx / 100.0)), Math.Max(1, s.cy));
            }
        }

        public static void Draw(Graphics g, Font font, List<TextRun> runs)
        {
            IntPtr dc = g.GetHdc(), hf = font.ToHfont(), old = SelectObject(dc, hf);
            try
            {
                SetBkMode(dc, 1);
                foreach (TextRun r in runs)
                {
                    SetTextColor(dc, ColorTranslator.ToWin32(r.Color));
                    RECT c = new RECT { left = r.Clip.Left, top = r.Clip.Top, right = r.Clip.Right, bottom = r.Clip.Bottom };
                    ExtTextOut(dc, r.X, r.Y, 4, ref c, r.Text, r.Text.Length, r.Dx);
                }
            }
            finally { SelectObject(dc, old); DeleteObject(hf); g.ReleaseHdc(dc); }
        }

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int left, top, right, bottom; }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern bool ExtTextOut(IntPtr dc, int x, int y, int options, ref RECT r, string s, int n, int[] dx);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern bool GetTextExtentPoint32(IntPtr dc, string s, int n, out SIZE size);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32.dll")] static extern int SetBkMode(IntPtr dc, int mode);
        [DllImport("gdi32.dll")] static extern int SetTextColor(IntPtr dc, int c);
    }
}
