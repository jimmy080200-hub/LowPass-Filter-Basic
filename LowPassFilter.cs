using System.Numerics;

namespace LowPassFilter;

/// <summary>低通濾波器種類</summary>
public enum FilterKind
{
    Ideal,        // 理想低通 (ILPF)
    Butterworth,  // 巴特沃斯低通 (BLPF)
    Gaussian      // 高斯低通 (GLPF)
}

/// <summary>
/// 低通濾波器規格與轉移函數 H(D)。
/// D0 的單位為「頻譜格點 (bin)」，即補零後 FFT 框架中的頻率索引。
/// 換算成每像素週期數 (cycles/pixel) 為 D0 / 補零後尺寸。
/// </summary>
public sealed record LowPassSpec(FilterKind Kind, double CutoffD0, int Order = 2)
{
    public void Validate()
    {
        if (CutoffD0 <= 0)
            throw new ArgumentOutOfRangeException(nameof(CutoffD0), "截止頻率 D0 必須 > 0。");
        if (Kind == FilterKind.Butterworth && Order < 1)
            throw new ArgumentOutOfRangeException(nameof(Order), "Butterworth 階數 n 必須 >= 1。");
    }

    /// <summary>頻率距離 D 處的轉移函數值 H(D)，D = sqrt(u² + v²)。</summary>
    public double Response(double d) => Kind switch
    {
        // H = 1 if D <= D0, 否則 0
        FilterKind.Ideal => d <= CutoffD0 ? 1.0 : 0.0,

        // H = 1 / (1 + (D / D0)^(2n))
        FilterKind.Butterworth => 1.0 / (1.0 + Math.Pow(d / CutoffD0, 2.0 * Order)),

        // H = exp(-D² / (2 D0²))
        FilterKind.Gaussian => Math.Exp(-(d * d) / (2.0 * CutoffD0 * CutoffD0)),

        _ => throw new NotSupportedException($"不支援的濾波器: {Kind}")
    };

    public override string ToString() => Kind switch
    {
        FilterKind.Ideal => $"Ideal LPF (D0={CutoffD0})",
        FilterKind.Butterworth => $"Butterworth LPF (D0={CutoffD0}, n={Order})",
        FilterKind.Gaussian => $"Gaussian LPF (D0={CutoffD0})",
        _ => Kind.ToString()
    };
}

/// <summary>濾波流程的所有中間結果，供頻率分析使用。</summary>
public sealed record FilterResult(
    GrayImage Output,      // 濾波後的空間域影像（已裁切回原尺寸）
    Complex[] Spectrum,    // 輸入影像補零後的 F(u,v)（未中心化）
    double[] Transfer,     // 轉移函數 H(u,v)（未中心化，與 Spectrum 同格點）
    int PaddedWidth,
    int PaddedHeight);

/// <summary>
/// 頻域低通濾波流程：
///   1. 補零 (zero padding) 到 P ≥ 2M-1、Q ≥ 2N-1 的 2 的冪次尺寸，避免週期性捲繞 (wrap-around)
///   2. F = FFT2(f_padded)
///   3. G = H · F   （H 為對稱於 DC 的低通轉移函數）
///   4. g_padded = IFFT2(G)，取實部並裁切回原尺寸
/// 因為 H 是以 DC (索引 0) 為中心定義，所以不需要 (-1)^(x+y) 的中心化技巧。
/// </summary>
public static class FrequencyDomainFilter
{
    public static FilterResult Apply(GrayImage input, LowPassSpec spec)
    {
        spec.Validate();

        int w = input.Width;
        int h = input.Height;
        int pw = NextPowerOfTwo(2 * w - 1);
        int ph = NextPowerOfTwo(2 * h - 1);

        // 1) 補零
        var buf = new Complex[pw * ph];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                buf[y * pw + x] = input.Pixels[y * w + x];

        // 2) 正向 FFT
        Fft2D.Transform(buf, pw, ph, inverse: false);
        var spectrum = (Complex[])buf.Clone();

        // 3) 頻域相乘
        var transfer = BuildTransfer(pw, ph, spec);
        for (int i = 0; i < buf.Length; i++)
            buf[i] *= new Complex(transfer[i], 0);

        // 4) 反向 FFT，取實部，裁切
        Fft2D.Transform(buf, pw, ph, inverse: true);

        var output = new GrayImage(w, h);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                output.Pixels[y * w + x] = buf[y * pw + x].Real;

        return new FilterResult(output, spectrum, transfer, pw, ph);
    }

    /// <summary>建立 pw × ph 格點上的轉移函數 H(u,v)（未中心化）。</summary>
    public static double[] BuildTransfer(int pw, int ph, LowPassSpec spec)
    {
        var h = new double[pw * ph];
        for (int v = 0; v < ph; v++)
        {
            double fv = SignedFrequency(v, ph);
            for (int u = 0; u < pw; u++)
            {
                double fu = SignedFrequency(u, pw);
                double d = Math.Sqrt(fu * fu + fv * fv);
                h[v * pw + u] = spec.Response(d);
            }
        }
        return h;
    }

    /// <summary>將 FFT 索引轉為有號頻率：0..N/2 為正，N/2+1..N-1 為負。</summary>
    public static double SignedFrequency(int i, int n) => i <= n / 2 ? i : i - n;

    public static int NextPowerOfTwo(int n)
    {
        int p = 1;
        while (p < n) p <<= 1;
        return p;
    }
}
