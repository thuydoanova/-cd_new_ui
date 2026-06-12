using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

public static class ImgOps
{
    public static Bitmap Load(string path)
    {
        using (var tmp = new Bitmap(path))
        {
            var b = new Bitmap(tmp.Width, tmp.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(b)) g.DrawImage(tmp, 0, 0, tmp.Width, tmp.Height);
            return b;
        }
    }

    public static void SavePng(Bitmap b, string path) { b.Save(path, ImageFormat.Png); }

    public static void SaveJpeg(Bitmap b, string path, long quality)
    {
        var enc = GetEncoder(ImageFormat.Jpeg);
        var ep = new EncoderParameters(1);
        ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
        // JPEG can't store alpha; flatten onto white
        using (var flat = new Bitmap(b.Width, b.Height, PixelFormat.Format24bppRgb))
        {
            using (var g = Graphics.FromImage(flat)) { g.Clear(Color.White); g.DrawImage(b, 0, 0, b.Width, b.Height); }
            flat.Save(path, enc, ep);
        }
    }

    static ImageCodecInfo GetEncoder(ImageFormat format)
    {
        foreach (var c in ImageCodecInfo.GetImageDecoders()) if (c.FormatID == format.Guid) return c;
        return null;
    }

    public static Bitmap Crop(Bitmap src, int x, int y, int w, int h)
    {
        var b = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(b))
            g.DrawImage(src, new Rectangle(0, 0, w, h), new Rectangle(x, y, w, h), GraphicsUnit.Pixel);
        return b;
    }

    public static Bitmap Resize(Bitmap src, int w, int h)
    {
        var b = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(b))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using (var wrap = new ImageAttributes())
            {
                wrap.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(src, new Rectangle(0, 0, w, h), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, wrap);
            }
        }
        return b;
    }

    // alpha of output = luminance of mask; rgb from art
    public static Bitmap MaskToAlpha(Bitmap art, Bitmap mask)
    {
        int w = art.Width, h = art.Height;
        var outB = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        var ra = art.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var rm = mask.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var ro = outB.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        unsafe
        {
            for (int y = 0; y < h; y++)
            {
                byte* pa = (byte*)ra.Scan0 + y * ra.Stride;
                byte* pm = (byte*)rm.Scan0 + y * rm.Stride;
                byte* po = (byte*)ro.Scan0 + y * ro.Stride;
                for (int x = 0; x < w; x++)
                {
                    int i = x * 4;
                    int lum = (pm[i + 2] * 299 + pm[i + 1] * 587 + pm[i] * 114) / 1000;
                    po[i] = pa[i]; po[i + 1] = pa[i + 1]; po[i + 2] = pa[i + 2];
                    po[i + 3] = (byte)lum;
                }
            }
        }
        art.UnlockBits(ra); mask.UnlockBits(rm); outB.UnlockBits(ro);
        return outB;
    }

    // Sample average color of a rect
    public static string SampleAvg(Bitmap b, int x, int y, int w, int h)
    {
        long r = 0, g = 0, bl = 0; int n = 0;
        for (int yy = y; yy < y + h; yy++)
            for (int xx = x; xx < x + w; xx++)
            { var c = b.GetPixel(xx, yy); r += c.R; g += c.G; bl += c.B; n++; }
        return string.Format("R={0} G={1} B={2}", r / n, g / n, bl / n);
    }

    // ---- sky keying ----
    // skyness in [0,1]: how much pixel looks like deep blue sky
    // calibrated by thresholds: blue dominance over red, and absolute blue level
    public static float[] BlueSkyMask(Bitmap b, int domLo, int domHi, int blueLo)
    {
        int w = b.Width, h = b.Height;
        var mask = new float[w * h];
        var rb = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        unsafe
        {
            for (int y = 0; y < h; y++)
            {
                byte* p = (byte*)rb.Scan0 + y * rb.Stride;
                for (int x = 0; x < w; x++)
                {
                    int i = x * 4;
                    int B = p[i], G = p[i + 1], R = p[i + 2];
                    int dom = B - R;              // blue dominance
                    int dom2 = B - G;             // blue over green
                    float f1 = Smooth01((dom - domLo) / (float)(domHi - domLo));
                    float f2 = Smooth01((B - blueLo) / 40f);
                    float f3 = Smooth01((dom2 - 8) / 30f);
                    mask[y * w + x] = f1 * f2 * f3;
                }
            }
        }
        b.UnlockBits(rb);
        return mask;
    }

    static float Smooth01(float t)
    {
        if (t < 0) return 0; if (t > 1) return 1;
        return t * t * (3 - 2 * t);
    }

    public static float[] BoxBlurMask(float[] m, int w, int h, int radius, int passes)
    {
        var cur = (float[])m.Clone();
        var tmp = new float[w * h];
        for (int p = 0; p < passes; p++)
        {
            // horizontal
            for (int y = 0; y < h; y++)
            {
                float sum = 0; int cnt = 0;
                int row = y * w;
                for (int x = -radius; x <= radius; x++) { int xx = Math.Min(w - 1, Math.Max(0, x)); sum += cur[row + xx]; cnt++; }
                for (int x = 0; x < w; x++)
                {
                    tmp[row + x] = sum / cnt;
                    int xAdd = Math.Min(w - 1, x + radius + 1), xRem = Math.Max(0, x - radius);
                    sum += cur[row + xAdd] - cur[row + xRem];
                }
            }
            // vertical
            for (int x = 0; x < w; x++)
            {
                float sum = 0; int cnt = 0;
                for (int y = -radius; y <= radius; y++) { int yy = Math.Min(h - 1, Math.Max(0, y)); sum += tmp[yy * w + x]; cnt++; }
                for (int y = 0; y < h; y++)
                {
                    cur[y * w + x] = sum / cnt;
                    int yAdd = Math.Min(h - 1, y + radius + 1), yRem = Math.Max(0, y - radius);
                    sum += tmp[yAdd * w + x] - tmp[yRem * w + x];
                }
            }
        }
        return cur;
    }

    // composite: out = bg*mask + fg*(1-mask)  (mask = skyness)
    public static Bitmap CompositeBySkyMask(Bitmap fg, Bitmap bg, float[] mask)
    {
        int w = fg.Width, h = fg.Height;
        var outB = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        var rf = fg.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var rg = bg.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var ro = outB.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        unsafe
        {
            for (int y = 0; y < h; y++)
            {
                byte* pf = (byte*)rf.Scan0 + y * rf.Stride;
                byte* pg = (byte*)rg.Scan0 + y * rg.Stride;
                byte* po = (byte*)ro.Scan0 + y * ro.Stride;
                for (int x = 0; x < w; x++)
                {
                    int i = x * 4;
                    float m = mask[y * w + x];
                    po[i] = (byte)(pg[i] * m + pf[i] * (1 - m));
                    po[i + 1] = (byte)(pg[i + 1] * m + pf[i + 1] * (1 - m));
                    po[i + 2] = (byte)(pg[i + 2] * m + pf[i + 2] * (1 - m));
                    po[i + 3] = 255;
                }
            }
        }
        fg.UnlockBits(rf); bg.UnlockBits(rg); outB.UnlockBits(ro);
        return outB;
    }

    // visualize a float mask as grayscale
    public static Bitmap MaskToBitmap(float[] mask, int w, int h)
    {
        var b = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        var ro = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        unsafe
        {
            for (int y = 0; y < h; y++)
            {
                byte* po = (byte*)ro.Scan0 + y * ro.Stride;
                for (int x = 0; x < w; x++)
                {
                    int i = x * 4;
                    byte v = (byte)(Math.Min(1f, Math.Max(0f, mask[y * w + x])) * 255);
                    po[i] = v; po[i + 1] = v; po[i + 2] = v; po[i + 3] = 255;
                }
            }
        }
        b.UnlockBits(ro);
        return b;
    }

    // Draw src onto dest at (dx,dy) with vertical alpha feather over 'feather' px at the TOP edge of src
    public static void DrawWithTopFeather(Bitmap dest, Bitmap src, int dx, int dy, int feather)
    {
        int w = src.Width, h = src.Height;
        using (var faded = new Bitmap(w, h, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(faded)) g.DrawImage(src, 0, 0, w, h);
            var r = faded.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            unsafe
            {
                for (int y = 0; y < Math.Min(feather, h); y++)
                {
                    float a = y / (float)feather;
                    a = a * a * (3 - 2 * a);
                    byte* p = (byte*)r.Scan0 + y * r.Stride;
                    for (int x = 0; x < w; x++)
                    {
                        int i = x * 4;
                        p[i + 3] = (byte)(p[i + 3] * a);
                    }
                }
            }
            faded.UnlockBits(r);
            using (var g2 = Graphics.FromImage(dest))
            {
                g2.CompositingQuality = CompositingQuality.HighQuality;
                g2.DrawImage(faded, dx, dy, w, h);
            }
        }
    }

    // white-balance / tone shift: scale channels, gamma on luminance preserved simple version
    public static Bitmap Grade(Bitmap b, float rMul, float gMul, float bMul, float brightness)
    {
        int w = b.Width, h = b.Height;
        var outB = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        var rb = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var ro = outB.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        unsafe
        {
            for (int y = 0; y < h; y++)
            {
                byte* p = (byte*)rb.Scan0 + y * rb.Stride;
                byte* po = (byte*)ro.Scan0 + y * ro.Stride;
                for (int x = 0; x < w; x++)
                {
                    int i = x * 4;
                    po[i] = ClampB(p[i] * bMul * brightness);
                    po[i + 1] = ClampB(p[i + 1] * gMul * brightness);
                    po[i + 2] = ClampB(p[i + 2] * rMul * brightness);
                    po[i + 3] = p[i + 3];
                }
            }
        }
        b.UnlockBits(rb); outB.UnlockBits(ro);
        return outB;
    }

    static byte ClampB(float v) { if (v < 0) return 0; if (v > 255) return 255; return (byte)v; }
}
