using System.Globalization;
using System.Text;
using LowPassFilter;

namespace LowPassStudio;

/// <summary>
/// 頻率分析：把頻譜依「頻率」分組（單位 cycles/pixel = 每個像素內亮暗變化的週期數），
/// 統計能量分佈、頻帶比例、截止圈內外的比例，以及圖中最強的週期性成分（主要頻率）。
/// 純數值運算，不使用 GDI。
/// </summary>
internal static class FrequencyStats
{
    /// <summary>頻帶定義（cycles/pixel）。這是我們為了說明而訂的分界，不是國際標準。</summary>
    public static readonly (string Name, double Lo, double Hi)[] Bands =
    {
        ("低頻", 0.00, 0.05),    // 大範圍、緩慢的變化（例如整體亮度、大色塊）
        ("中頻", 0.05, 0.15),    // 一般的細節與紋理
        ("高頻", 0.15, 0.50),    // 邊緣、雜訊、細紋（變化最快）
    };

    public sealed class Result
    {
        public double[] Freq = Array.Empty<double>();    // 每個半徑格的頻率（cycles/pixel）
        public double[] InFrac = Array.Empty<double>();  // 輸入：每個半徑格的能量比例（總和為 1）
        public double[] OutFrac = Array.Empty<double>(); // 輸出：同上
        public double[] InCum = Array.Empty<double>();   // 輸入：頻率 ≤ f 的累積能量
        public double[] OutCum = Array.Empty<double>();  // 輸出：同上
        public double[] BandIn = new double[3];          // 各頻帶的輸入能量比例
        public double[] BandOut = new double[3];         // 各頻帶的輸出能量比例
        public double KeptFraction;                      // 整體保留的能量比例（輸出 ÷ 輸入）

        public bool HasPeak;
        public int PeakFu, PeakFv;                       // 主要頻率的頻譜索引（有號）
        public double PeakFx, PeakFy;                    // 主要頻率（cycles/pixel）
        public double PeakFreq;                          // |f|（cycles/pixel）
        public double PeakAngleDeg;                      // 方向角（度）
        public double PeakShare;                         // 主要頻率占總能量的比例
        public double PeakKept;                          // 主要頻率的能量保留比例（H²）
    }

    public static Result Compute(FilterResult r)
    {
        int pw = r.PaddedWidth, ph = r.PaddedHeight;
        int nb = (int)Math.Ceiling(pw * 0.5 * Math.Sqrt(2)) + 2;   // 半徑格數量，足以涵蓋四個角落
        var inP = new double[nb];
        var outP = new double[nb];
        double total = 0, totalOut = 0;

        double bestP = 0;
        int bestU = 0, bestV = 0;
        double bestH2 = 0;
        bool has = false;

        for (int v = 0; v < ph; v++)
        {
            int fv = (int)FrequencyDomainFilter.SignedFrequency(v, ph);
            for (int u = 0; u < pw; u++)
            {
                int fu = (int)FrequencyDomainFilter.SignedFrequency(u, pw);
                int i = v * pw + u;
                var c = r.Spectrum[i];
                double p = c.Real * c.Real + c.Imaginary * c.Imaginary;
                double h = r.Transfer[i];
                double po = p * h * h;

                double fx = fu / (double)pw, fy = fv / (double)ph;
                double f = Math.Sqrt(fx * fx + fy * fy);
                int bin = Math.Min(nb - 1, (int)Math.Round(f * pw));

                inP[bin] += p;
                outP[bin] += po;
                total += p;
                totalOut += po;

                // 主要頻率：排除直流與極低頻（平均亮度），取能量最大的成分
                if (f >= 0.01 && p > bestP)
                {
                    bestP = p;
                    bestU = fu;
                    bestV = fv;
                    bestH2 = h * h;
                    has = true;
                }
            }
        }

        var s = new Result();
        s.Freq = new double[nb];
        s.InFrac = new double[nb];
        s.OutFrac = new double[nb];
        s.InCum = new double[nb];
        s.OutCum = new double[nb];

        double ci = 0, co = 0;
        for (int b = 0; b < nb; b++)
        {
            s.Freq[b] = b / (double)pw;
            s.InFrac[b] = total > 0 ? inP[b] / total : 0;
            s.OutFrac[b] = total > 0 ? outP[b] / total : 0;
            ci += s.InFrac[b];
            co += s.OutFrac[b];
            s.InCum[b] = ci;
            s.OutCum[b] = co;

            int band = BandIndex(s.Freq[b]);
            s.BandIn[band] += s.InFrac[b];
            s.BandOut[band] += s.OutFrac[b];
        }

        s.KeptFraction = total > 0 ? totalOut / total : 0;

        if (has)
        {
            s.HasPeak = true;
            s.PeakFu = bestU;
            s.PeakFv = bestV;
            s.PeakFx = bestU / (double)pw;
            s.PeakFy = bestV / (double)ph;
            s.PeakFreq = Math.Sqrt(s.PeakFx * s.PeakFx + s.PeakFy * s.PeakFy);
            s.PeakAngleDeg = Math.Atan2(s.PeakFy, s.PeakFx) * 180.0 / Math.PI;
            s.PeakShare = total > 0 ? bestP / total : 0;
            s.PeakKept = bestH2;
        }
        return s;
    }

    /// <summary>
    /// 自動聚焦的橫軸上限（cycles/pixel）：三種濾網都已衰減到 0.5% 以下的最低頻率再加 10%，
    /// 且至少為截止頻率的 2.5 倍。濾網曲線與頻率分析圖共用，讓曲線佔滿圖面。
    /// </summary>
    public static double FocusEnd(double d0, int order, int pw)
    {
        double d0f = d0 / pw;
        var specs = new[] { FilterKind.Ideal, FilterKind.Butterworth, FilterKind.Gaussian }
            .Select(k => new LowPassSpec(k, d0, order)).ToArray();
        int maxR = (int)Math.Ceiling(pw * 0.5 * Math.Sqrt(2));
        double xEnd = 0;
        for (double d = 0; d <= maxR; d += 0.5)
        {
            if (specs.All(sp => sp.Response(d) < 0.005))
            {
                xEnd = d / pw;
                break;
            }
        }
        return Math.Min(Math.Max(xEnd, d0f * 2.5) * 1.1, 0.5 * Math.Sqrt(2));
    }

    public static int BandIndex(double f)
    {
        if (f < Bands[0].Hi) return 0;
        if (f < Bands[1].Hi) return 1;
        return 2;
    }

    /// <summary>產生給使用者閱讀的文字摘要（繁體中文）。</summary>
    public static string Summary(Result s, LowPassSpec spec, int pw, string? note = null)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        double d0f = spec.CutoffD0 / pw;
        int cutBin = Math.Min(s.InCum.Length - 1, (int)Math.Round(spec.CutoffD0));

        sb.AppendLine("【頻率分析】");
        if (note is not null) sb.AppendLine(note);
        sb.AppendLine("頻率單位 cycles/pixel = 每個像素內亮暗變化的週期數：");
        sb.AppendLine("  0      ＝ 亮度完全不變（整體平均亮度）");
        sb.AppendLine("  0.05   ＝ 每 20 個像素變化一次（大範圍緩慢變化）");
        sb.AppendLine("  0.50   ＝ 最高頻，每 2 個像素變化一次（再快就無法表示）");
        sb.AppendLine();

        sb.AppendLine($"截止頻率 D0 = {spec.CutoffD0:0.##} 格點 = {d0f.ToString("0.0000", inv)} cycles/pixel");
        sb.AppendLine($"  （約每 {(d0f > 0 ? 1 / d0f : 0).ToString("0.0", inv)} 像素一個週期；圈外的頻率會被濾掉）");
        sb.AppendLine($"  截止圈內（低於 D0）：輸入能量 {Pct(s.InCum[cutBin], inv)}，輸出保留 {Pct(s.OutCum[cutBin], inv)}");
        sb.AppendLine($"  截止圈外（高於 D0）：輸入能量 {Pct(1 - s.InCum[cutBin], inv)}，輸出剩 {Pct(1 - s.OutCum[cutBin], inv)}");
        sb.AppendLine($"  整體保留能量 {Pct(s.KeptFraction, inv)}（被濾掉 {Pct(1 - s.KeptFraction, inv)}）");
        sb.AppendLine();

        sb.AppendLine("頻帶能量分配（占輸入總能量的比例）：");
        sb.AppendLine("  頻帶            頻率範圍 (cycles/pixel)   輸入      輸出      保留");
        for (int k = 0; k < Bands.Length; k++)
        {
            double bi = s.BandIn[k], bo = s.BandOut[k];
            string keep = bi > 1e-12 ? Pct(bo / bi, inv) : "—";
            string range = k == Bands.Length - 1
                ? $"{Bands[k].Lo.ToString("0.00", inv)} 以上"
                : $"{Bands[k].Lo.ToString("0.00", inv)} ~ {Bands[k].Hi.ToString("0.00", inv)}";
            sb.AppendLine($"  {Bands[k].Name}            {range,-22}  "
                          + $"{Pct(bi, inv),-9} {Pct(bo, inv),-9} {keep}");
        }
        sb.AppendLine();

        sb.AppendLine("主要頻率（輸入中能量最強的週期性成分，已排除平均亮度）：");
        if (s.HasPeak)
        {
            double period = s.PeakFreq > 0 ? 1 / s.PeakFreq : 0;
            sb.AppendLine($"  頻率向量 (u, v) = ({s.PeakFx.ToString("0.0000", inv)}, {s.PeakFy.ToString("0.0000", inv)}) cycles/pixel");
            sb.AppendLine($"  大小 |f| = {s.PeakFreq.ToString("0.0000", inv)} cycles/pixel，週期約 {period.ToString("0.0", inv)} 像素，方向 {s.PeakAngleDeg.ToString("0", inv)}°");
            sb.AppendLine($"  占輸入總能量 {Pct(s.PeakShare, inv)}；濾波後此頻率保留 {Pct(s.PeakKept, inv)}");
            sb.AppendLine(s.PeakFreq <= spec.CutoffD0 / pw
                ? "  → 此頻率落在截止圈內，所以大致被保留。"
                : "  → 此頻率落在截止圈外，所以會被濾掉。");
        }
        else
        {
            sb.AppendLine("  （找不到明顯的週期性成分）");
        }
        sb.AppendLine();
        sb.AppendLine("【怎麼看這些圖】");
        sb.AppendLine("• 頻譜能量（依頻率）：橫軸是頻率，縱軸是該頻率的能量比例（對數刻度）。");
        sb.AppendLine("  輸出曲線明顯低於輸入的地方，就是被濾掉最多的頻率。");
        sb.AppendLine("• 累積能量：從低頻往高頻累加。曲線越早爬到 1，代表能量越集中在低頻。");
        sb.AppendLine("• 截止線（D0）：左側保留、右側刪減；濾網曲線的剖面就是 D0 附近的過渡區。");
        sb.AppendLine("• 頻帶表：低頻代表大範圍明暗，中頻代表一般紋理，高頻代表邊緣與雜訊。");
        sb.AppendLine("• 主要頻率：能量最強的週期性花紋；若落在截止圈內，通常會被保留。");
        return sb.ToString();
    }

    private static string Pct(double fraction, IFormatProvider inv) =>
        (fraction * 100).ToString("0.0", inv) + "%";
}
