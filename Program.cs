using System.Globalization;
using System.Text;

namespace LowPassFilter;

internal static class Program
{
    private static int Main(string[] args)
    {
        try { return Run(args); }
        catch (ArgumentException ex) { Console.Error.WriteLine("錯誤：" + ex.Message); return 1; }
    }

    private static int Run(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        var opt = ParseArgs(args);

        if (opt.ContainsKey("help"))
        {
            PrintHelp();
            return 0;
        }
        if (opt.ContainsKey("selftest"))
            return SelfTest.Run() ? 0 : 1;
        if (opt.ContainsKey("color"))
            return RunColorDemo(opt);

        string outDir = Get(opt, "out", "output");
        string filterArg = Get(opt, "filter", "all");
        double d0 = double.Parse(Get(opt, "cutoff", "30"), CultureInfo.InvariantCulture);
        int order = int.Parse(Get(opt, "order", "2"), CultureInfo.InvariantCulture);
        opt.TryGetValue("input", out string? inputPath);

        GrayImage input = inputPath is null
            ? SyntheticImage.Create(256, 256)
            : PgmIO.Read(inputPath);

        Directory.CreateDirectory(outDir);
        PgmIO.Write(Path.Combine(outDir, "input.pgm"), input);

        FilterKind[] kinds = filterArg.Equals("all", StringComparison.OrdinalIgnoreCase)
            ? Enum.GetValues<FilterKind>()
            : new[] { Enum.TryParse<FilterKind>(filterArg, ignoreCase: true, out var one) ? one : (FilterKind?)null }
                .Select(k => k ?? throw new ArgumentException($"未知的濾波器名稱：{filterArg}（請用 --help 查看可用名稱）")).ToArray();

        var report = new StringBuilder();
        report.AppendLine($"輸入影像: {inputPath ?? "合成測試影像"}  尺寸 {input.Width} x {input.Height}");

        foreach (var kind in kinds)
        {
            var spec = new LowPassSpec(kind, d0, order);
            var result = FrequencyDomainFilter.Apply(input, spec);
            string tag = kind.ToString().ToLowerInvariant();

            PgmIO.Write(Path.Combine(outDir, $"{tag}_output.pgm"), result.Output);
            PgmIO.Write(Path.Combine(outDir, $"{tag}_spectrum.pgm"), FrequencyAnalysis.SpectrumImage(result));
            FrequencyAnalysis.WriteRadialCsv(Path.Combine(outDir, $"{tag}_radial.csv"), result, spec);
            FrequencyAnalysis.WriteFilterCurveCsv(Path.Combine(outDir, $"{tag}_filter_curve.csv"), result, spec);

            report.AppendLine();
            report.Append(FrequencyAnalysis.Report(input, result, spec));
        }

        File.WriteAllText(Path.Combine(outDir, "report.txt"), report.ToString(), Encoding.UTF8);
        Console.Write(report.ToString());
        Console.WriteLine($"\n結果已輸出至: {Path.GetFullPath(outDir)}");
        return 0;
    }

    /// <summary>彩色示範：三通道各自濾波，輸出 color_input.ppm 與 color_output.ppm。</summary>
    private static int RunColorDemo(Dictionary<string, string> opt)
    {
        string outDir = Get(opt, "out", "output");
        string filterArg = Get(opt, "filter", "butterworth");
        double d0 = double.Parse(Get(opt, "cutoff", "30"), CultureInfo.InvariantCulture);
        int order = int.Parse(Get(opt, "order", "2"), CultureInfo.InvariantCulture);
        var kind = Enum.Parse<FilterKind>(filterArg.Equals("all", StringComparison.OrdinalIgnoreCase) ? "butterworth" : filterArg, ignoreCase: true);
        var spec = new LowPassSpec(kind, d0, order);

        var baseImg = SyntheticImage.Create(256, 256);
        var color = ColorFilter.FromGrayWithGains(baseImg, 1.0, 0.8, 0.6);
        var result = ColorFilter.Apply(color, spec);

        Directory.CreateDirectory(outDir);
        PgmIO.WriteColorPpm(Path.Combine(outDir, "color_input.ppm"), color);
        PgmIO.WriteColorPpm(Path.Combine(outDir, "color_output.ppm"), result.Output);

        var report = new StringBuilder();
        report.AppendLine($"彩色影像 {color.Width} x {color.Height}，三通道各自以 {spec} 濾波");
        report.AppendLine();
        report.AppendLine("--- R 通道 ---");
        report.Append(FrequencyAnalysis.Report(color.R, result.R, spec));
        report.AppendLine("--- G 通道 ---");
        report.Append(FrequencyAnalysis.Report(color.G, result.G, spec));
        report.AppendLine("--- B 通道 ---");
        report.Append(FrequencyAnalysis.Report(color.B, result.B, spec));
        File.WriteAllText(Path.Combine(outDir, "color_report.txt"), report.ToString(), Encoding.UTF8);
        Console.Write(report.ToString());
        Console.WriteLine($"\n彩色結果已輸出至: {Path.GetFullPath(outDir)}");
        return 0;
    }

    private static Dictionary<string, string> ParseArgs(string[] args)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--")) continue;
            string key = args[i][2..];
            string val = (i + 1 < args.Length && !args[i + 1].StartsWith("--")) ? args[++i] : "true";
            d[key] = val;
        }
        return d;
    }

    private static string Get(Dictionary<string, string> d, string key, string def) =>
        d.TryGetValue(key, out var v) ? v : def;

    private static void PrintHelp()
    {
        Console.WriteLine("""
            二維影像頻域低通濾波器 (C#)

            用法:
              dotnet run -- [選項]

            選項:
              --input <file.pgm>   輸入 8-bit PGM 影像 (省略則使用合成測試影像)
              --out <dir>          輸出資料夾 (預設 output)
              --filter <name>      ideal | butterworth | gaussian | all (預設 all)
              --cutoff <D0>        截止頻率 D0，單位為補零 FFT 的格點數 (預設 30)
              --order <n>          Butterworth 階數 (預設 2)
              --color              彩色示範（R/G/B 各自濾波，輸出 PPM）
              --selftest           執行數值自我測試
              --help               顯示此說明
            """);
    }
}
