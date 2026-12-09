namespace LowPassFilter;

/// <summary>
/// 彩色影像：由三個獨立的灰階通道 R、G、B 組成，尺寸必須相同。
/// </summary>
public sealed class ColorImage
{
    public ColorImage(GrayImage r, GrayImage g, GrayImage b)
    {
        if (r.Width != g.Width || r.Width != b.Width || r.Height != g.Height || r.Height != b.Height)
            throw new ArgumentException("R、G、B 三個通道的尺寸必須相同。");
        R = r;
        G = g;
        B = b;
    }

    public int Width => R.Width;
    public int Height => R.Height;
    public GrayImage R { get; }
    public GrayImage G { get; }
    public GrayImage B { get; }
}

/// <summary>彩色濾波的結果：輸出影像與三個通道各自的頻域濾波結果（供分析）。</summary>
public sealed record ColorFilterResult(ColorImage Output, FilterResult R, FilterResult G, FilterResult B);

/// <summary>
/// 彩色濾波策略：對 R、G、B 三通道各自做一次頻域低通濾波。
/// 這是最直接的做法；若要保留色彩關係，可改在 YCbCr 空間只濾亮度 Y（見操作教學）。
/// </summary>
public static class ColorFilter
{
    public static ColorFilterResult Apply(ColorImage input, LowPassSpec spec)
    {
        var r = FrequencyDomainFilter.Apply(input.R, spec);
        var g = FrequencyDomainFilter.Apply(input.G, spec);
        var b = FrequencyDomainFilter.Apply(input.B, spec);
        var output = new ColorImage(r.Output, g.Output, b.Output);
        return new ColorFilterResult(output, r, g, b);
    }

    /// <summary>
    /// 示範用彩色影像：以同一張灰階底圖，依 (rGain, gGain, bGain) 縮放三個通道，
    /// 產生色調略有差異的彩色影像。
    /// </summary>
    public static ColorImage FromGrayWithGains(GrayImage baseImage, double rGain, double gGain, double bGain)
    {
        GrayImage Scale(double gain)
        {
            var g = new GrayImage(baseImage.Width, baseImage.Height);
            for (int i = 0; i < g.Pixels.Length; i++)
                g.Pixels[i] = Math.Clamp(baseImage.Pixels[i] * gain, 0.0, 255.0);
            return g;
        }
        return new ColorImage(Scale(rGain), Scale(gGain), Scale(bGain));
    }
}
