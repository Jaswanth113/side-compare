using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace SideCompare
{
    public static class PictureDiff
    {
        public const long MaxPixels = 150L * 1000 * 1000;

        /// <summary>Loads an image as 32-bit ARGB without keeping the file open.</summary>
        public static Bitmap Load(string path) { return Os.LoadPicture(FileIO.ReadAll(path)); }

        public sealed class Result { public Bitmap Image; public long Different, Total; public int MaxDelta; public Rectangle Bounds; }

        /// <summary>
        /// Matching pixels appear as faded grayscale, pixels within the tolerance in blue and
        /// different pixels in red. Areas covered by only one picture count as different.
        /// </summary>
        public static Result Compare(Bitmap a, Bitmap b, int tolerance)
        {
            int w = Math.Max(a.Width, b.Width), h = Math.Max(a.Height, b.Height);
            Result r = new Result { Image = new Bitmap(w, h, PixelFormat.Format32bppArgb), Total = (long)w * h };
            int[] ra = new int[a.Width], rb = new int[b.Width], ro = new int[w];
            int x0 = w, y0 = h, x1 = -1, y1 = -1;
            BitmapData da = Lock(a, ImageLockMode.ReadOnly), db = ReferenceEquals(a, b) ? da : Lock(b, ImageLockMode.ReadOnly), dout = Lock(r.Image, ImageLockMode.WriteOnly);
            try
            {
                for (int y = 0; y < h; y++)
                {
                    bool ha = y < a.Height, hb = y < b.Height;
                    if (ha) Marshal.Copy(new IntPtr(da.Scan0.ToInt64() + (long)y * da.Stride), ra, 0, a.Width);
                    if (hb) Marshal.Copy(new IntPtr(db.Scan0.ToInt64() + (long)y * db.Stride), rb, 0, b.Width);
                    for (int x = 0; x < w; x++)
                    {
                        bool ia = ha && x < a.Width, ib = hb && x < b.Width;
                        int delta = 256, p = ia ? ra[x] : ib ? rb[x] : 0;
                        if (ia && ib)
                        {
                            int q = rb[x];
                            delta = p == q ? 0 : Math.Max(Math.Max(Math.Abs((p >> 16 & 255) - (q >> 16 & 255)), Math.Abs((p >> 8 & 255) - (q >> 8 & 255))),
                                Math.Max(Math.Abs((p & 255) - (q & 255)), Math.Abs((int)((uint)p >> 24) - (int)((uint)q >> 24))));
                            // Fully transparent pixels look the same whatever colour they store.
                            if ((uint)p >> 24 == 0 && (uint)q >> 24 == 0) delta = 0;
                            if (delta > r.MaxDelta) r.MaxDelta = delta;
                        }
                        else if (!ia && !ib) delta = 0;
                        int gray = ((p >> 16 & 255) * 3 + (p >> 8 & 255) * 6 + (p & 255)) / 10;
                        if (delta == 0) { int v = 40 + gray / 4; ro[x] = unchecked((int)0xFF000000) | v << 16 | v << 8 | v; }
                        else if (delta <= tolerance) ro[x] = unchecked((int)0xFF000000) | 40 << 16 | 90 << 8 | 200;
                        else
                        {
                            r.Different++;
                            ro[x] = unchecked((int)0xFF000000) | (150 + Math.Min(105, delta)) << 16 | 30 << 8 | 40;
                            if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y;
                        }
                    }
                    Marshal.Copy(ro, 0, new IntPtr(dout.Scan0.ToInt64() + (long)y * dout.Stride), w);
                }
            }
            finally { a.UnlockBits(da); if (!ReferenceEquals(a, b)) b.UnlockBits(db); r.Image.UnlockBits(dout); }
            r.Bounds = x1 < 0 ? Rectangle.Empty : Rectangle.FromLTRB(x0, y0, x1 + 1, y1 + 1);
            return r;
        }

        static BitmapData Lock(Bitmap b, ImageLockMode mode) { return b.LockBits(new Rectangle(0, 0, b.Width, b.Height), mode, PixelFormat.Format32bppArgb); }
    }
}
