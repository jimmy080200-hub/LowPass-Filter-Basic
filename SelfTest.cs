using System.Numerics;

namespace LowPassFilter;

/// <summary>
/// 自我測試：驗證 FFT 正確性 (往返、Parseval 定理)、轉移函數公式與濾波流程。
/// 執行方式： dotnet run -- --selftest
/// </summary>
public static class SelfTest
{
    public static bool Run()
    {
        bool all = true;
        var rnd = new Random(1);

        // ---- 1. FFT 往返：IFFT(FFT(x)) == x ----
        int w = 64, h = 32;
        var orig = new Complex[w * h];
        var data = new Complex[w * h];
        for (int i = 0; i < orig.Length; i++)
        {
            orig[i] = rnd.NextDouble();
            data[i] = orig[i];
        }
        Fft2D.Transform(data, w, h, inverse: false);
        Fft2D.Transform(data, w, h, inverse: true);
        double roundTripErr = 0;
        for (int i = 0; i < orig.Length; i++)
            roundTripErr = Math.Max(roundTripErr, Complex.Abs(data[i] - orig[i]));
        all &= Check($"FFT 往返誤差 < 1e-9  (實測 {roundTripErr:E2})", roundTripErr < 1e-9);

        // ---- 2. Parseval：Σ|x|² · N == Σ|X|² ----
        var spec2 = new Complex[w * h];
        for (int i = 0; i < orig.Length; i++) spec2[i] = orig[i];
        Fft2D.Transform(spec2, w, h, inverse: false);
        double timeEnergy = 0, freqEnergy = 0;
        foreach (var c in orig) timeEnergy += c.Real * c.Real;
        foreach (var c in spec2) freqEnergy += c.Real * c.Real + c.Imaginary * c.Imaginary;
        double parsevalRel = Math.Abs(freqEnergy - orig.Length * timeEnergy) / freqEnergy;
        all &= Check($"Parseval 定理相對誤差 < 1e-9 (實測 {parsevalRel:E2})", parsevalRel < 1e-9);

        // ---- 3. 轉移函數：DC 增益為 1 (低通濾波器必須保留直流成分) ----
        foreach (FilterKind kind in Enum.GetValues<FilterKind>())
        {
            var spec = new LowPassSpec(kind, 10, 2);
            double dc = FrequencyDomainFilter.BuildTransfer(w, h, spec)[0];
            all &= Check($"{kind}: H(0,0) = 1 (實測 {dc})", Math.Abs(dc - 1.0) < 1e-12);
        }

        // ---- 4. 公式驗證 ----
        double d0 = 20;
        // Butterworth 在 D0 處 H = 0.5；-3 dB 點 (H = 1/√2) 位於 D0·(√2-1)^(1/2n)
        var bwSpec = new LowPassSpec(FilterKind.Butterworth, d0, 3);
        double bw = bwSpec.Response(d0);
        all &= Check($"Butterworth: H(D0) = 0.5 (實測 {bw:F6})", Math.Abs(bw - 0.5) < 1e-12);
        double bw3dB = d0 * Math.Pow(Math.Sqrt(2) - 1, 1.0 / (2 * 3));
        all &= Check($"Butterworth: H(D0·(√2-1)^(1/2n)) = 1/√2 (實測 {bwSpec.Response(bw3dB):F6})",
            Math.Abs(bwSpec.Response(bw3dB) - 1 / Math.Sqrt(2)) < 1e-12);

        double gs = new LowPassSpec(FilterKind.Gaussian, d0).Response(d0);
        all &= Check($"Gaussian: H(D0) = e^(-1/2) (實測 {gs:F6})", Math.Abs(gs - Math.Exp(-0.5)) < 1e-12);

        var ideal = new LowPassSpec(FilterKind.Ideal, d0);
        all &= Check("Ideal: H(D0) = 1 且 H(D0+ε) = 0",
            ideal.Response(d0) == 1.0 && ideal.Response(d0 + 1e-3) == 0.0);

        // ---- 5. 濾波流程：截止頻率極大時 (H ≡ 1) 輸出應等於輸入 ----
        var img = new GrayImage(20, 13);   // 補零後為 64 x 32，驗證非 2 的冪次尺寸也能正確裁切
        for (int i = 0; i < img.Pixels.Length; i++) img.Pixels[i] = rnd.NextDouble() * 255;
        var passAll = FrequencyDomainFilter.Apply(img, new LowPassSpec(FilterKind.Ideal, 1e6));
        double maxDiff = 0;
        for (int i = 0; i < img.Pixels.Length; i++)
            maxDiff = Math.Max(maxDiff, Math.Abs(passAll.Output.Pixels[i] - img.Pixels[i]));
        all &= Check($"H ≡ 1 時輸出 = 輸入 (最大誤差 {maxDiff:E2})", maxDiff < 1e-6);

        // ---- 5b. 彩色：三通道獨立濾波，H ≡ 1 時每個通道都應等於輸入 ----
        var colorIn = ColorFilter.FromGrayWithGains(img, 1.0, 0.8, 0.6);
        var colorOut = ColorFilter.Apply(colorIn, new LowPassSpec(FilterKind.Ideal, 1e6));
        double colorDiff = 0;
        for (int i = 0; i < img.Pixels.Length; i++)
        {
            colorDiff = Math.Max(colorDiff, Math.Abs(colorOut.Output.R.Pixels[i] - colorIn.R.Pixels[i]));
            colorDiff = Math.Max(colorDiff, Math.Abs(colorOut.Output.G.Pixels[i] - colorIn.G.Pixels[i]));
            colorDiff = Math.Max(colorDiff, Math.Abs(colorOut.Output.B.Pixels[i] - colorIn.B.Pixels[i]));
        }
        all &= Check($"彩色 H ≡ 1 時三通道輸出 = 輸入 (最大誤差 {colorDiff:E2})", colorDiff < 1e-6);

        // ---- 6. 參數檢查 ----
        bool thrown = false;
        try { new LowPassSpec(FilterKind.Ideal, 0).Validate(); }
        catch (ArgumentOutOfRangeException) { thrown = true; }
        all &= Check("D0 = 0 會被拒絕", thrown);

        Console.WriteLine(all ? "\n全部測試通過。" : "\n有測試失敗，請檢查。");
        return all;
    }

    private static bool Check(string name, bool ok)
    {
        Console.WriteLine($"[{(ok ? "PASS" : "FAIL")}] {name}");
        return ok;
    }
}
