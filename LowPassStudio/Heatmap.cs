using System.Drawing;
using System.Drawing.Imaging;
using System.Numerics;
using System.Runtime.InteropServices;
using LowPassFilter;

namespace LowPassStudio;

/// <summary>
/// 熱力圖：把頻域上的數值（0~1）轉成彩色影像。色階為黑→紫→紅→橘→黃→白（類似 inferno）。
/// </summary>
internal static class Heatmap
{
    private static readonly (double T, int R, int G, int B)[] Stops =
    {
        (0.00,   0,   0,   4),
        (0.25,  87,  16, 110),
        (0.50, 188,  55,  84),
        (0.75, 249, 142,   9),
        (1.00, 252, 255, 164),
    };

    public static (int R, int G, int B) Map(double t)
    {
        t = Math.Clamp(t, 0.0, 1.0);
        for (int i = 1; i < Stops.Length; i++)
        {
            if (t <= Stops[i].T)
            {
                var a = Stops[i - 1];
                var b = Stops[i];
                double u = (t - a.T) / (b.T - a.T);
                return ((int)Math.Round(a.R + (b.R - a.R) * u),
                        (int)Math.Round(a.G + (b.G - a.G) * u),
                        (int)Math.Round(a.B + (b.B - a.B) * u));
            }
        }
        var last = Stops[^1];
        return (last.R, last.G, last.B);
    }

    /// <summary>values 為列優先排列的 0~1 數值，寬 w、高 h。</summary>
    public static Bitmap ToBitmap(double[] values, int w, int h)
    {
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
                    var (r, g, b) = Map(values[y * w + x]);
                    int o = y * stride + x * 3;   // 24bpp 的順序是 B, G, R
                    buffer[o] = (byte)b;
                    buffer[o + 1] = (byte)g;
                    buffer[o + 2] = (byte)r;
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

    /// <summary>
    /// 計算三張頻域圖（已 fftshift，DC 在中心，全部為 0~1）：
    ///   InSpec  = 輸入能量 log(1+|F|²)，OutSpec = 輸出能量 log(1+|G|²)，兩者共用同一個最大值，亮度可直接比較；
    ///   H       = 濾網轉移函數。
    /// 純數值運算，不使用 GDI，可在背景執行緒呼叫。
    /// </summary>
    public static (double[] InSpec, double[] OutSpec, double[] H) Spectra(FilterResult r)
    {
        int pw = r.PaddedWidth, ph = r.PaddedHeight, n = pw * ph;
        var inSpec = new double[n];
        var outSpec = new double[n];
        var h = new double[n];

        double max = 0;
        for (int y = 0; y < ph; y++)
        {
            for (int x = 0; x < pw; x++)
            {
                int src = ((y + ph / 2) % ph) * pw + ((x + pw / 2) % pw);   // fftshift
                int dst = y * pw + x;

                Complex f = r.Spectrum[src];
                double pIn = f.Real * f.Real + f.Imaginary * f.Imaginary;
                double hv = r.Transfer[src];
                double pOut = pIn * hv * hv;

                inSpec[dst] = Math.Log(1.0 + pIn);
                outSpec[dst] = Math.Log(1.0 + pOut);
                h[dst] = hv;
                max = Math.Max(max, inSpec[dst]);
            }
        }

        if (max > 0)
        {
            for (int i = 0; i < n; i++)
            {
                inSpec[i] /= max;
                outSpec[i] = Math.Min(1.0, outSpec[i] / max);
            }
        }
        return (inSpec, outSpec, h);
    }
}
