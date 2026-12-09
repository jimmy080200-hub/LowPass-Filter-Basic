using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using LowPassFilter;

namespace LowPassStudio;

/// <summary>
/// 核心影像 (GrayImage / ColorImage, 數值 0–255) 與 WinForms 點陣圖 (Bitmap) 之間的轉換。
/// </summary>
internal static class ImageConvert
{
    public static Bitmap ToBitmap(GrayImage g) => Pack(g, g, g);

    public static Bitmap ToBitmap(ColorImage c) => Pack(c.R, c.G, c.B);

    /// <summary>把任意點陣圖轉成 ColorImage（統一為 24bpp，透明區域以白色填滿）。</summary>
    public static ColorImage ToColorImage(Bitmap src)
    {
        int w = src.Width, h = src.Height;
        using var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        using (var canvas = Graphics.FromImage(bmp))
        {
            canvas.Clear(Color.White);
            canvas.DrawImage(src, 0, 0, w, h);
        }

        var red = new GrayImage(w, h);
        var green = new GrayImage(w, h);
        var blue = new GrayImage(w, h);

        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            int stride = data.Stride;
            var buffer = new byte[stride * h];
            Marshal.Copy(data.Scan0, buffer, 0, buffer.Length);

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    int o = y * stride + x * 3;   // 24bpp 的順序是 B, G, R
                    blue.Pixels[i] = buffer[o];
                    green.Pixels[i] = buffer[o + 1];
                    red.Pixels[i] = buffer[o + 2];
                }
            }
        }
        finally
        {
            bmp.UnlockBits(data);
        }

        return new ColorImage(red, green, blue);
    }

    /// <summary>若長邊超過 maxSide，等比例縮小（高品質插值）；否則回傳副本。</summary>
    public static Bitmap Fit(Bitmap src, int maxSide)
    {
        int m = Math.Max(src.Width, src.Height);
        if (m <= maxSide) return new Bitmap(src);

        double s = maxSide / (double)m;
        int w = Math.Max(1, (int)Math.Round(src.Width * s));
        int h = Math.Max(1, (int)Math.Round(src.Height * s));

        var dst = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(dst);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(src, new Rectangle(0, 0, w, h));
        return dst;
    }

    /// <summary>三個通道幾乎相同（差 ≤ 2）時視為灰階影像。</summary>
    public static bool IsGrayscale(ColorImage c)
    {
        for (int i = 0; i < c.R.Pixels.Length; i++)
        {
            if (Math.Abs(c.R.Pixels[i] - c.G.Pixels[i]) > 2 || Math.Abs(c.G.Pixels[i] - c.B.Pixels[i]) > 2)
                return false;
        }
        return true;
    }

    public static ImageFormat FormatOf(string ext) => ext switch
    {
        ".jpg" or ".jpeg" => ImageFormat.Jpeg,
        ".bmp" => ImageFormat.Bmp,
        _ => ImageFormat.Png
    };

    private static Bitmap Pack(GrayImage r, GrayImage g, GrayImage b)
    {
        int w = r.Width, h = r.Height;
        var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        try
        {
            int stride = data.Stride;
            var buffer = new byte[stride * h];

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    int o = y * stride + x * 3;   // 24bpp 的順序是 B, G, R
                    buffer[o] = ToByte(b.Pixels[i]);
                    buffer[o + 1] = ToByte(g.Pixels[i]);
                    buffer[o + 2] = ToByte(r.Pixels[i]);
                }
            }
            Marshal.Copy(buffer, 0, data.Scan0, buffer.Length);
        }
        finally
        {
            bmp.UnlockBits(data);
        }
        return bmp;
    }

    private static byte ToByte(double v) => (byte)Math.Clamp(Math.Round(v), 0.0, 255.0);
}
