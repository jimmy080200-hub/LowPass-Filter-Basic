namespace LowPassFilter;

/// <summary>
/// 基礎版的濾網種類：三種頻域低通濾波器。
/// （進階版另外提供 Chebyshev I/II、Bessel、均值、中值、雙邊、引導、全變分、Haar 小波。）
/// </summary>
public enum FilterType
{
    Ideal,
    Butterworth,
    Gaussian
}

/// <summary>
/// 一次濾波所需的全部設定。介面上的參數面板會組成這個物件。
/// 三種濾網都只用到截止頻率 D0；Butterworth 另外用到階數 Order。
/// </summary>
public sealed record FilterSettings(FilterType Type, double D0 = 30, int Order = 2)
{
    public string Name => FilterCatalog.Get(Type).Name;

    /// <summary>轉換成核心演算法使用的 LowPassSpec（核心只認 FilterKind，不認 FilterType）。</summary>
    public LowPassSpec ToSpec() => Type switch
    {
        FilterType.Ideal => new LowPassSpec(FilterKind.Ideal, D0, Order),
        FilterType.Butterworth => new LowPassSpec(FilterKind.Butterworth, D0, Order),
        _ => new LowPassSpec(FilterKind.Gaussian, D0, Order),
    };
}

/// <summary>參數的定義：標籤、範圍、預設值、小數位數與步進（介面自動產生輸入框）。</summary>
public sealed record ParamDef(string Key, string Label, double Min, double Max, double Default, int Decimals, double Step);

/// <summary>濾網的目錄資訊：名稱、用到哪些參數、白話說明。</summary>
public sealed record FilterInfo(FilterType Type, string Name, string[] Params, string Description);

public static class FilterCatalog
{
    public static readonly ParamDef[] ParamDefs =
    {
        new("D0", "截止頻率 D0（格點）", 1, 600, 30, 0, 1),
        new("Order", "階數 n", 1, 8, 2, 0, 1),
    };

    public static readonly FilterInfo[] All =
    {
        new(FilterType.Ideal, "理想 (Ideal)", new[] { "D0" },
            "特點：圈內全部保留、圈外全部刪除，沒有過渡帶。\n用途：教學示範。硬截止會產生振鈴（ringing）。"),
        new(FilterType.Butterworth, "Butterworth", new[] { "D0", "Order" },
            "特點：通帶最平坦，過渡平滑；階數 n 越大越接近理想濾波器。\n用途：一般平滑、去除細碎雜訊。"),
        new(FilterType.Gaussian, "高斯 (Gaussian)", new[] { "D0" },
            "特點：沒有振鈴，過渡最平滑；空間域對應的就是高斯模糊。\n用途：柔化影像、減少鋸齒。"),
    };

    public static FilterInfo Get(FilterType t)
    {
        foreach (var i in All)
            if (i.Type == t) return i;
        throw new ArgumentOutOfRangeException(nameof(t));
    }
}

/// <summary>統一的濾波入口（基礎版只有頻域濾波一條路徑）。</summary>
public static class FilterEngine
{
    public static FilterResult Apply(GrayImage input, FilterSettings s) =>
        FrequencyDomainFilter.Apply(input, s.ToSpec());

    public static ColorFilterResult ApplyColor(ColorImage input, FilterSettings s) =>
        ColorFilter.Apply(input, s.ToSpec());
}
