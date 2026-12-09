using System.Globalization;
using System.Numerics;
using System.Text;

namespace LowPassFilter;

/// <summary>
/// 頻率分析：能量分佈、截止頻率驗證、徑向功率譜、頻譜影像與報告。
/// </summary>
public static class FrequencyAnalysis
{
    private static readonly double Ln2 = Math.Log(2.0);

    /// <summary>產生文字版分析報告。</summary>
    public static string Report(GrayImage input, FilterResult r, LowPassSpec spec)
    {
        int pw = r.PaddedWidth, ph = r.PaddedHeight;

        double totalPower = 0, lowBandPower = 0, retainedPower = 0;
        for (int v = 0; v < ph; v++)
        {
            double fv = FrequencyDomainFilter.SignedFrequency(v, ph);
            for (int u = 0; u < pw; u++)
            {
                int i = v * pw + u;
                double fu = FrequencyDomainFilter.SignedFrequency(u, pw);
                double d = Math.Sqrt(fu * fu + fv * fv);
                double p = Power(r.Spectrum[i]);
                double h = r.Transfer[i];

                totalPower += p;
                if (d <= spec.CutoffD0) lowBandPower += p;
                retainedPower += p * h * h;   // 輸出頻譜 |H·F|² 的總能量
            }
        }

        // 空間域的均方根誤差 (RMSE)：衡量濾波前後的改變量
        double sse = 0;
        for (int i = 0; i < input.Pixels.Length; i++)
        {
            double diff = input.Pixels[i] - r.Output.Pixels[i];
            sse += diff * diff;
        }
        double rmse = Math.Sqrt(sse / input.Pixels.Length);

        double measured = MeasureMinus3dB(spec, pw / 2.0);
        string theory = spec.Kind switch
        {
            // 1/(1+x^(2n)) = 1/√2  ⇒  x = D/D0 = (√2-1)^(1/(2n))；注意 H(D0) = 0.5，並非 -3 dB 點
            FilterKind.Butterworth => $"{spec.CutoffD0 * Math.Pow(Math.Sqrt(2) - 1, 1.0 / (2 * spec.Order)):F2}（D0·(√2-1)^(1/2n)）",
            FilterKind.Gaussian => $"{spec.CutoffD0 * Math.Sqrt(Ln2):F2}（D0·√ln2）",
            _ => "不適用（理想濾波器在 D0 處由 1 直接跳到 0，無過渡帶）"
        };

        var sb = new StringBuilder();
        sb.AppendLine($"== 濾波器: {spec} ==");
        sb.AppendLine($"補零後 FFT 尺寸         : {pw} x {ph}");
        sb.AppendLine($"截止頻率 D0             : {spec.CutoffD0} bins");
        sb.AppendLine($"  換算為水平截止頻率    : {spec.CutoffD0 / pw:F5} cycles/pixel");
        sb.AppendLine($"理論 -3 dB 點           : {theory}");
        sb.AppendLine($"量測 H 首次低於 0.707 處 : {measured:F2} bins");
        sb.AppendLine($"輸入低頻能量 (D<=D0)    : {Percent(lowBandPower, totalPower)}");
        sb.AppendLine($"輸入高頻能量 (D>D0)     : {Percent(totalPower - lowBandPower, totalPower)}");
        sb.AppendLine($"濾波後保留的總能量       : {Percent(retainedPower, totalPower)}");
        sb.AppendLine($"被移除的能量             : {Percent(totalPower - retainedPower, totalPower)}");
        sb.AppendLine($"空間域 RMSE (輸入vs輸出) : {rmse:F3} (灰階值)");
        return sb.ToString();
    }

    /// <summary>
    /// 徑向功率分佈 CSV：每個整數半徑 bin 的輸入功率比例與輸出功率比例。
    /// 可用來畫出「能量隨頻率的分佈圖」，檢查濾波器是否在預期的位置截斷。
    /// </summary>
    /// <summary>
    /// 徑向能量分佈：回傳每個半徑 bin（四捨五入後的距離）的輸入與輸出能量比例，兩者各自加總為 1。
    /// 圖表與 CSV 共用此方法。
    /// </summary>
    public static (double[] Input, double[] Output) RadialProfile(FilterResult r)
    {
        int pw = r.PaddedWidth, ph = r.PaddedHeight;
        int maxR = MaxRadius(pw, ph);
        var inP = new double[maxR + 1];
        var outP = new double[maxR + 1];
        double total = 0;

        for (int v = 0; v < ph; v++)
        {
            double fv = FrequencyDomainFilter.SignedFrequency(v, ph);
            for (int u = 0; u < pw; u++)
            {
                int i = v * pw + u;
                double fu = FrequencyDomainFilter.SignedFrequency(u, pw);
                int bin = Math.Min(maxR, (int)Math.Round(Math.Sqrt(fu * fu + fv * fv)));
                double p = Power(r.Spectrum[i]);
                double h = r.Transfer[i];

                inP[bin] += p;
                outP[bin] += p * h * h;
                total += p;
            }
        }

        for (int b = 0; b <= maxR; b++)
        {
            inP[b] /= total;
            outP[b] /= total;
        }
        return (inP, outP);
    }

    public static void WriteRadialCsv(string path, FilterResult r, LowPassSpec spec)
    {
        var (inFrac, outFrac) = RadialProfile(r);
        int pw = r.PaddedWidth;

        var sb = new StringBuilder();
        sb.AppendLine("radius_bin,cycles_per_pixel,input_power_fraction,output_power_fraction");
        for (int b = 0; b < inFrac.Length; b++)
        {
            sb.AppendLine(string.Join(",",
                b,
                (b / (double)pw).ToString("F6", CultureInfo.InvariantCulture),
                inFrac[b].ToString("G6", CultureInfo.InvariantCulture),
                outFrac[b].ToString("G6", CultureInfo.InvariantCulture)));
        }
        File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
    }

    /// <summary>濾波器轉移函數曲線 CSV：H(D)，方便用試算表或 Python 繪圖。</summary>
    public static void WriteFilterCurveCsv(string path, FilterResult r, LowPassSpec spec)
    {
        int pw = r.PaddedWidth, ph = r.PaddedHeight;
        var sb = new StringBuilder();
        sb.AppendLine("D_bins,cycles_per_pixel,H");
        for (double d = 0; d <= MaxRadius(pw, ph); d += 0.5)
        {
            sb.AppendLine(string.Join(",",
                d.ToString("F2", CultureInfo.InvariantCulture),
                (d / pw).ToString("F6", CultureInfo.InvariantCulture),
                spec.Response(d).ToString("F6", CultureInfo.InvariantCulture)));
        }
        File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
    }

    /// <summary>
    /// 中心化的對數頻譜影像 log(1+|F|)，DC 位於影像中心，便於肉眼觀察。
    /// </summary>
    public static GrayImage SpectrumImage(FilterResult r)
    {
        int pw = r.PaddedWidth, ph = r.PaddedHeight;
        var img = new GrayImage(pw, ph);
        double max = 0;
        for (int y = 0; y < ph; y++)
        {
            for (int x = 0; x < pw; x++)
            {
                int src = ((y + ph / 2) % ph) * pw + ((x + pw / 2) % pw);   // fftshift
                double m = Math.Log(1.0 + Complex.Abs(r.Spectrum[src]));
                img.Pixels[y * pw + x] = m;
                max = Math.Max(max, m);
            }
        }
        if (max > 0)
            for (int i = 0; i < img.Pixels.Length; i++)
                img.Pixels[i] = img.Pixels[i] / max * 255.0;
        return img;
    }

    /// <summary>以掃描方式找出 H 首次低於 1/√2 的距離，用來和理論值互相驗證。</summary>
    public static double MeasureMinus3dB(LowPassSpec spec, double maxD)
    {
        double target = 1.0 / Math.Sqrt(2.0);
        for (double d = 0; d <= maxD; d += 0.01)
            if (spec.Response(d) < target) return d;
        return double.NaN;
    }

    private static int MaxRadius(int pw, int ph) =>
        (int)Math.Ceiling(Math.Sqrt((pw / 2.0) * (pw / 2.0) + (ph / 2.0) * (ph / 2.0)));

    private static double Power(Complex c) => c.Real * c.Real + c.Imaginary * c.Imaginary;

    private static string Percent(double part, double total) =>
        total <= 0 ? "N/A" : $"{part / total * 100.0:F2} %";
}
