using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Net;
using System.Text;
using System.Windows.Forms;
using LowPassFilter;

namespace LowPassStudio;

/// <summary>
/// 完整報告產生器。對象為理想、Butterworth、高斯三種濾網（套用目前的 D0 與階數），輸出：
///   report.html  — 可用瀏覽器開啟，或列印成 PDF
///   figures/     — 所有圖檔（PNG，學術風格：Times 字型、黑色座標軸、圖號與圖說）
///   csv/         — 每種濾網的頻帶與濾網曲線數據
/// </summary>
internal static class ReportExporter
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private const int SurfW = 800, SurfH = 600;   // 3D／2D 曲面圖尺寸（像素）
    private const int PlotW = 800, PlotH = 520;   // 折線圖尺寸（像素）

    internal sealed record ReportItem(int Index, FilterSettings Settings, LowPassSpec Spec, MainForm.Computed C);

    internal sealed record ReportData(GrayImage? Gray, ColorImage? Color, string SourceName, string SourceDesc,
                                      FilterSettings[] Group, ReportItem[] Items);

    /// <summary>計算報告中的各濾網（可在背景執行緒呼叫，不碰 UI）。</summary>
    public static ReportData Analyze(GrayImage? gray, ColorImage? color, string name, string desc, FilterSettings[] group)
    {
        var items = new ReportItem[group.Length];
        for (int i = 0; i < group.Length; i++)
        {
            var s = group[i];
            items[i] = new ReportItem(i, s, s.ToSpec(), MainForm.Compute(gray, color, s));
        }
        return new ReportData(gray, color, name, desc, group, items);
    }

    /// <summary>寫入報告與圖檔（須在 UI 執行緒呼叫，因為要繪製控制項）。回傳 report.html 的路徑。</summary>
    public static string Write(ReportData d, string dir)
    {
        string figDir = Path.Combine(dir, "figures");
        string csvDir = Path.Combine(dir, "csv");
        Directory.CreateDirectory(figDir);
        Directory.CreateDirectory(csvDir);

        bool isColor = d.Color is not null;
        var baseS = d.Group[0];
        int pw = d.Items[0].C.PW, ph = d.Items[0].C.PH;
        double d0 = baseS.D0;
        double d0f = d0 / pw;
        int order = baseS.Order;
        double xEnd = FrequencyStats.FocusEnd(d0, order, pw);
        (double X0, double X1)? xr = (0.0, xEnd);
        string names = string.Join("、", d.Group.Select(s => s.Name));

        int fig = 0;
        var h = new StringBuilder();
        h.AppendLine(Head);
        h.AppendLine("<h1>頻域低通濾波分析報告</h1>");
        h.AppendLine($"<p class=\"meta\">來源：{Enc(d.SourceName)}（{Enc(d.SourceDesc)}）<br>產生時間：{DateTime.Now:yyyy-MM-dd HH:mm}</p>");

        // ---------- 1. 參數與方法 ----------
        h.AppendLine("<h2>1. 參數與方法</h2>");
        h.AppendLine($"<p>比較的三種濾網：{Enc(names)}。補零後 FFT 尺寸為 {pw} × {ph}。</p>");
        h.AppendLine("<p>處理流程：補零至 2 的冪次尺寸 → 二維 FFT → 頻譜乘上濾網 H(u,v) → 反 FFT → 取實部並裁切回原尺寸。</p>");
        h.AppendLine("<ul>");
        foreach (var it in d.Items)
            h.AppendLine($"<li>{Enc(it.Settings.Name)}：{Enc(MainForm.ParamText(it.Settings))}</li>");
        h.AppendLine("</ul>");
        h.AppendLine($"<p>頻率單位 cycles/pixel：0 代表亮度不變，0.5 代表每 2 像素變化一次。截止頻率 D0 = {d0.ToString("0.##", Inv)} 格點，"
                     + $"換算為 {d0f.ToString("0.0000", Inv)} cycles/pixel。</p>");
        if (isColor)
            h.AppendLine("<p class=\"note\">本影像為彩色：三個通道各自濾波。能量分佈與頻率分析以 R 通道為代表，完整 R、G、B 數據見附錄。</p>");

        // ---------- 2. 原始影像與比較 ----------
        h.AppendLine("<h2>2. 原始影像與三種濾網比較</h2>");
        Fig(h, ref fig, Save(ToBmp(d.Gray, d.Color), figDir, "input.png"), "原始輸入影像。");

        var tiles = new List<(string Label, Bitmap Img)> { ("輸入", ToBmp(d.Gray, d.Color)) };
        foreach (var it in d.Items)
            tiles.Add((it.Settings.Name, ToBmp(it.C.OutGray, it.C.OutColor)));
        using (var grid = Grid(tiles))
            Fig(h, ref fig, Save(grid, figDir, "comparison.png"), "輸入與三種濾網的輸出比較（D0 與階數相同）。");
        foreach (var t in tiles) t.Img.Dispose();

        // ---------- 3. 能量統計比較 ----------
        h.AppendLine("<h2>3. 能量統計比較</h2>");
        h.AppendLine("<table><tr><th>濾網</th><th>整體保留</th><th>低頻保留</th><th>中頻保留</th><th>高頻保留</th><th>主要頻率保留</th></tr>");
        foreach (var it in d.Items)
        {
            var fs = it.C.Freq;
            string peak = fs.HasPeak ? Pct(fs.PeakKept) : "—";
            h.AppendLine($"<tr><td>{Enc(it.Settings.Name)}</td><td>{Pct(fs.KeptFraction)}</td>"
                         + $"<td>{BandKeep(fs, 0)}</td><td>{BandKeep(fs, 1)}</td><td>{BandKeep(fs, 2)}</td><td>{peak}</td></tr>");
        }
        h.AppendLine("</table>");
        h.AppendLine("<p class=\"note\">「保留」= 輸出能量 ÷ 輸入能量（在該頻帶內）。頻帶分界：低頻 0 ~ 0.05、中頻 0.05 ~ 0.15、高頻 0.15 以上（cycles/pixel）。"
                     + "主要頻率保留 = 該頻率上濾網值的平方 H²。</p>");

        // ---------- 4. 濾網曲線 ----------
        h.AppendLine("<h2>4. 濾網曲線</h2>");
        int maxR = (int)Math.Ceiling(Math.Sqrt(Math.Pow(pw / 2.0, 2) + Math.Pow(ph / 2.0, 2)));
        var ds = Enumerable.Range(0, maxR * 2 + 1).Select(q => q * 0.5).ToArray();
        var fxs = ds.Select(q => q / pw).ToArray();
        var curveSeries = new List<PlotControl.Series>();
        foreach (var it in d.Items)
        {
            var sp = it.Settings.ToSpec();
            curveSeries.Add(new PlotControl.Series(it.Settings.Name, fxs, ds.Select(q => sp.Response(q)).ToArray(), MainForm.ColorOf(it.Settings.Type)));
        }
        using (var cb = RenderPlot(curveSeries, "頻率（cycles/pixel）", "濾網 H", false, d0f, xr))
            Fig(h, ref fig, Save(cb, figDir, "filter_curves.png"),
                "三種濾網的轉移函數 H(f)（D0 與階數相同）。縱軸為保留比例，橫軸為頻率（cycles/pixel），虛線位置為 D0。");

        // ---------- 5. 各濾網詳細結果 ----------
        h.AppendLine("<h2>5. 各濾網的詳細結果</h2>");
        var (nx, ny) = SurfaceView.GridSize(pw, ph);
        string suffix = isColor ? "_R" : "";

        foreach (var it in d.Items)
        {
            int i = it.Index;
            var s = it.Settings;
            var c = it.C;
            var fs = c.Freq;
            string key = s.Type.ToString().ToLowerInvariant();
            var marks = MainForm.MarksOf(fs, it.Spec, pw, ph);
            var color = MainForm.ColorOf(s.Type);
            string ring = "白色圈為截止圈";
            string hName = "濾網 H(u,v)";

            h.AppendLine($"<h3>5.{i + 1} 濾網：{Enc(s.Name)}</h3>");
            h.AppendLine($"<p>參數：{Enc(MainForm.ParamText(s))}。保留能量 {Pct(fs.KeptFraction)}；移除 {Pct(1 - fs.KeptFraction)}。</p>");
            Fig(h, ref fig, Save(ToBmp(c.OutGray, c.OutColor), figDir, $"{key}_output.png"),
                $"{s.Name} 濾網的輸出影像。");

            var inD = SurfaceView.Downsample(c.InSpec, pw, ph, nx, ny);
            var outD = SurfaceView.Downsample(c.OutSpec, pw, ph, nx, ny);
            var hD = SurfaceView.Downsample(c.H, pw, ph, nx, ny);

            h.AppendLine("<h4>能量分佈（3D，東北視角）</h4>");
            Fig(h, ref fig, Save(RenderSurface(inD, nx, ny, "輸入能量 |F|²", false, marks, false), figDir, $"{key}_3d_input.png"),
                $"{s.Name}：輸入能量 3D 曲面。x、y 為頻率（cycles/pixel），高度為能量（對數壓縮），{ring}。");
            Fig(h, ref fig, Save(RenderSurface(hD, nx, ny, hName, true, marks, false), figDir, $"{key}_3d_H.png"),
                $"{s.Name}：{hName} 3D 曲面。高度為保留比例，{ring}。");
            Fig(h, ref fig, Save(RenderSurface(outD, nx, ny, "輸出能量 |G|²", false, marks, false), figDir, $"{key}_3d_output.png"),
                $"{s.Name}：輸出能量 3D 曲面。圈外的能量已被濾除（頻域濾網）。");

            h.AppendLine("<h4>能量分佈（2D 平面）</h4>");
            Fig(h, ref fig, Save(RenderSurface(inD, nx, ny, "輸入能量 |F|²", false, marks, true), figDir, $"{key}_2d_input.png"),
                $"{s.Name}：輸入能量 2D 俯視圖。顏色深淺為能量，{ring}。");
            Fig(h, ref fig, Save(RenderSurface(hD, nx, ny, hName, true, marks, true), figDir, $"{key}_2d_H.png"),
                $"{s.Name}：{hName} 2D 俯視圖。");
            Fig(h, ref fig, Save(RenderSurface(outD, nx, ny, "輸出能量 |G|²", false, marks, true), figDir, $"{key}_2d_output.png"),
                $"{s.Name}：輸出能量 2D 俯視圖。");

            h.AppendLine("<h4>頻率分析</h4>");
            var radial = new[]
            {
                new PlotControl.Series("輸入", fs.Freq, fs.InFrac, Color.FromArgb(51, 51, 51)),
                new PlotControl.Series("輸出", fs.Freq, fs.OutFrac, color),
            };
            var cumul = new[]
            {
                new PlotControl.Series("輸入", fs.Freq, fs.InCum, Color.FromArgb(51, 51, 51)),
                new PlotControl.Series("輸出", fs.Freq, fs.OutCum, color),
            };
            Fig(h, ref fig, Save(RenderPlot(radial, "頻率（cycles/pixel）", "能量比例（對數）", true, d0f, (0.0, xEnd)), figDir, $"{key}_radial.png"),
                $"{s.Name}：頻譜能量隨頻率的分佈（對數刻度）。輸出低於輸入的區段即為被濾除的頻率。");
            Fig(h, ref fig, Save(RenderPlot(cumul, "頻率（cycles/pixel）", "累積比例（0~1）", false, d0f, (0.0, xEnd)), figDir, $"{key}_cumul.png"),
                $"{s.Name}：累積能量曲線。曲線越早接近 1，代表能量越集中在低頻。");

            h.AppendLine($"<pre>{Enc(FrequencyStats.Summary(fs, it.Spec, pw))}</pre>");

            FrequencyAnalysis.WriteRadialCsv(Path.Combine(csvDir, $"{key}_radial{suffix}.csv"), c.Results[0], it.Spec);
            FrequencyAnalysis.WriteFilterCurveCsv(Path.Combine(csvDir, $"{key}_filter_curve{suffix}.csv"), c.Results[0], it.Spec);
        }

        // ---------- 6. 附錄 ----------
        h.AppendLine("<h2>6. 附錄：完整分析文字</h2>");
        foreach (var it in d.Items)
        {
            h.AppendLine($"<h3>{Enc(it.Settings.Name)}</h3>");
            h.AppendLine($"<pre>{Enc(it.C.Report)}</pre>");
        }
        h.AppendLine("<p class=\"note\">本報告由 LowPassStudio 自動產生。圖檔位於 figures/，數據位於 csv/。</p>");
        h.AppendLine("</body></html>");

        string path = Path.Combine(dir, "report.html");
        File.WriteAllText(path, h.ToString(), new UTF8Encoding(false));
        return path;
    }

    // =====================================================================
    // 繪圖（離線繪製成 PNG）
    // =====================================================================

    private static Bitmap RenderPlot(IEnumerable<PlotControl.Series> series, string xl, string yl, bool logY,
                                     double? marker, (double X0, double X1)? xr)
    {
        var p = new PlotControl
        {
            Academic = true,
            XLabel = xl,
            YLabel = yl,
            LogY = logY,
            MarkerX = marker,
            PreferredXRange = xr
        };
        p.SetSeries(series);
        return RenderControl(p, PlotW, PlotH);
    }

    private static Bitmap RenderSurface(double[] v, int nx, int ny, string name, bool isH, SurfaceMarks marks, bool flat)
    {
        var sv = new SurfaceView { Academic = true, Flat = flat };
        sv.SetData(v, nx, ny, name, isH, marks);
        return RenderControl(sv, SurfW, SurfH);
    }

    /// <summary>把控制項畫到點陣圖上（DrawToBitmap 會觸發 OnPaint）。</summary>
    private static Bitmap RenderControl(Control c, int w, int h)
    {
        try
        {
            c.Size = new Size(w, h);
            c.CreateControl();
            var bmp = new Bitmap(w, h);
            c.DrawToBitmap(bmp, new Rectangle(0, 0, w, h));
            return bmp;
        }
        finally
        {
            c.Dispose();
        }
    }

    /// <summary>三張圖併排（每張置中、加上標籤），用於「輸入與三種濾網比較」。</summary>
    private static Bitmap Grid(IReadOnlyList<(string Label, Bitmap Img)> tiles)
    {
        const int tile = 420, labelH = 34, gap = 12;
        int n = tiles.Count;
        var bmp = new Bitmap(n * tile + (n + 1) * gap, tile + labelH + 2 * gap);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.White);
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        using var font = new Font(FontFamily.GenericSerif, 13f, FontStyle.Regular);
        using var txt = new SolidBrush(Color.Black);
        using var frame = new Pen(Color.FromArgb(120, 120, 120));

        for (int i = 0; i < n; i++)
        {
            int x = gap + i * (tile + gap);
            var (label, img) = tiles[i];
            SizeF sz = g.MeasureString(label, font);
            g.DrawString(label, font, txt, x + (tile - sz.Width) / 2, gap);

            float scale = Math.Min((float)tile / img.Width, (float)tile / img.Height);
            int w = (int)(img.Width * scale), hh = (int)(img.Height * scale);
            int ix = x + (tile - w) / 2, iy = gap + labelH + (tile - hh) / 2;
            g.DrawImage(img, ix, iy, w, hh);
            g.DrawRectangle(frame, ix, iy, w - 1, hh - 1);
        }
        return bmp;
    }

    // =====================================================================
    // HTML 與小工具
    // =====================================================================

    private const string Head = """
<!DOCTYPE html>
<html lang="zh-Hant">
<head>
<meta charset="utf-8">
<title>頻域低通濾波分析報告</title>
<style>
body { font-family: "Times New Roman", "Noto Serif TC", "Microsoft JhengHei", serif; max-width: 900px; margin: 40px auto; padding: 0 24px; color: #111; line-height: 1.6; }
h1 { font-size: 26px; border-bottom: 2px solid #222; padding-bottom: 6px; }
h2 { font-size: 20px; margin-top: 38px; border-bottom: 1px solid #999; padding-bottom: 3px; }
h3 { font-size: 17px; margin-top: 26px; }
h4 { font-size: 15px; margin: 18px 0 4px; font-style: italic; }
figure { margin: 16px 0 22px; text-align: center; }
figure img { max-width: 100%; border: 1px solid #ddd; }
figcaption { font-size: 14px; text-align: left; margin-top: 6px; color: #222; }
table { border-collapse: collapse; width: 100%; font-size: 14px; margin: 10px 0; }
th, td { border-top: 1px solid #888; border-bottom: 1px solid #888; padding: 5px 8px; text-align: right; }
th:first-child, td:first-child { text-align: left; }
pre { background: #f6f8fa; padding: 12px; font-size: 13px; white-space: pre-wrap; border: 1px solid #ddd; font-family: "Consolas", "Microsoft JhengHei", monospace; }
.meta { color: #555; font-size: 14px; }
.note { font-size: 14px; color: #333; }
</style>
</head>
<body>
""";

    private static void Fig(StringBuilder h, ref int n, string relPath, string caption)
    {
        n++;
        h.AppendLine("<figure>");
        h.AppendLine($"<img src=\"{relPath}\" alt=\"Fig. {n}\">");
        h.AppendLine($"<figcaption><b>Fig. {n}.</b> {Enc(caption)}</figcaption>");
        h.AppendLine("</figure>");
    }

    /// <summary>把點陣圖存成 PNG 並釋放，回傳 HTML 中使用的相對路徑。</summary>
    private static string Save(Bitmap bmp, string figDir, string name)
    {
        using (bmp)
            bmp.Save(Path.Combine(figDir, name), ImageFormat.Png);
        return "figures/" + name;
    }

    private static Bitmap ToBmp(GrayImage? g, ColorImage? c) =>
        c is not null ? ImageConvert.ToBitmap(c) : ImageConvert.ToBitmap(g!);

    private static string BandKeep(FrequencyStats.Result fs, int b) =>
        fs.BandIn[b] > 1e-12 ? Pct(fs.BandOut[b] / fs.BandIn[b]) : "—";

    private static string Pct(double fraction) => (fraction * 100).ToString("0.00", Inv) + "%";

    private static string Enc(string s) => WebUtility.HtmlEncode(s);
}
