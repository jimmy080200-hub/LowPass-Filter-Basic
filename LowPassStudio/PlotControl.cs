using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace LowPassStudio;

/// <summary>
/// 折線圖控制項（不依賴第三方套件）。
/// 操作：滾輪縮放（以游標為中心）、左鍵拖曳平移、雙擊還原。
/// 字體與刻度數量會隨視窗大小調整，視窗太小時會提示放大，避免文字擠在一起。
/// </summary>
public sealed class PlotControl : Control
{
    private const float MarginLeft = 66, MarginRight = 18, MarginTop = 60, MarginBottom = 50;

    private readonly List<Series> _series = new();

    // 資料的自動範圍
    private double _aX0, _aX1, _aY0, _aY1;
    // 目前實際顯示的範圍（上一次繪製時的值，供滑鼠互動換算）
    private double _x0, _x1, _y0, _y1;
    // 使用者縮放／拖曳後的範圍；null 表示跟隨自動範圍
    private double? _vx0, _vx1, _vy0, _vy1;

    private RectangleF _plot;
    private bool _dragging;
    private Point _dragFrom;
    private double _dX0, _dX1, _dY0, _dY1;

    public sealed class Series
    {
        public Series(string name, double[] x, double[] y, Color color, bool dashed = false)
        {
            Name = name;
            X = x;
            Y = y;
            Color = color;
            Dashed = dashed;
        }

        public string Name { get; }
        public double[] X { get; }
        public double[] Y { get; }
        public Color Color { get; }
        public bool Dashed { get; }
    }

    public PlotControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                 | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Color.White;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Title { get; set; } = "";

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string XLabel { get; set; } = "";

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string YLabel { get; set; } = "";

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool LogY { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public double? MarkerX { get; set; }

    /// <summary>
    /// 若設定，橫軸自動範圍改用此區間（例如濾網曲線只顯示截止區附近，
    /// 避免曲線全部擠在圖的一邊）。設為 null 則依資料自動決定範圍。
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public (double X0, double X1)? PreferredXRange { get; set; }

    /// <summary>學術圖模式：Times New Roman、黑色座標軸、圖例不加底色（報告用）。</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Academic { get; set; }

    private FontFamily Fam => Academic ? FontFamily.GenericSerif : Font.FontFamily;

    /// <summary>
    /// 設定要顯示的曲線。換了資料時預設回到自動範圍；只是開關曲線時請傳 keepView: true，保留目前的縮放位置。
    /// </summary>
    public void SetSeries(IEnumerable<Series> series, bool keepView = false)
    {
        _series.Clear();
        _series.AddRange(series);
        if (!keepView) ResetViewFields();
        Invalidate();
    }

    public void ResetView()
    {
        ResetViewFields();
        Invalidate();
    }

    private void ResetViewFields()
    {
        _vx0 = null;
        _vx1 = null;
        _vy0 = null;
        _vy1 = null;
    }

    private void ComputeAutoRange()
    {
        double xMin = double.MaxValue, xMax = double.MinValue;
        double yMin = double.MaxValue, yMax = double.MinValue;
        foreach (var s in _series)
        {
            int n = Math.Min(s.X.Length, s.Y.Length);
            for (int i = 0; i < n; i++)
            {
                // 若有聚焦範圍，只用範圍內的點決定 Y 軸，避免遠處的小數值把刻度拉得很開
                if (PreferredXRange is { } pz && (s.X[i] < pz.X0 || s.X[i] > pz.X1 * 1.05)) continue;
                double yv = s.Y[i];
                if (LogY)
                {
                    if (yv <= 0) continue;
                    yv = Math.Log10(yv);
                }
                xMin = Math.Min(xMin, s.X[i]);
                xMax = Math.Max(xMax, s.X[i]);
                yMin = Math.Min(yMin, yv);
                yMax = Math.Max(yMax, yv);
            }
        }

        if (xMin > xMax) { xMin = 0; xMax = 1; }
        if (xMax - xMin < 1e-9) xMax = xMin + 1;

        if (PreferredXRange is { } pr && pr.X1 > pr.X0)
        {
            xMin = pr.X0;
            xMax = pr.X1;
        }

        if (yMin > yMax)
        {
            yMin = 0;
            yMax = 1;
        }
        else if (LogY)
        {
            yMin = Math.Floor(yMin);
            yMax = Math.Ceiling(yMax);
            if (yMax <= yMin) yMax = yMin + 1;
        }
        else
        {
            if (yMin > 0) yMin = 0;       // 線性圖從 0 開始，較容易比較
            yMax *= 1.05;
            if (yMax <= yMin) yMax = yMin + 1;
        }

        _aX0 = xMin;
        _aX1 = xMax;
        _aY0 = yMin;
        _aY1 = yMax;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        // 字體隨視窗大小縮放（限制在合理範圍內）
        float k = Math.Clamp(Math.Min(Width / 640f, Height / 440f), 0.8f, 1.2f);
        using var titleFont = new Font(Fam, 11f * k, FontStyle.Bold);
        using var labelFont = new Font(Fam, 9f * k);
        using var textBrush = new SolidBrush(Color.FromArgb(50, 50, 50));
        using var gridPen = new Pen(Color.FromArgb(228, 228, 228));
        using var axisPen = new Pen(Academic ? Color.Black : Color.FromArgb(120, 120, 120));

        g.DrawString(Title, titleFont, textBrush, 8, 6);

        _plot = new RectangleF(MarginLeft, MarginTop,
                               Width - MarginLeft - MarginRight, Height - MarginTop - MarginBottom);
        if (_plot.Width < 120 || _plot.Height < 100)
        {
            g.DrawString("視窗太小，請放大視窗", labelFont, textBrush, 10, MarginTop);
            return;
        }
        if (_series.Count == 0)
        {
            g.DrawString("（尚無資料）", labelFont, textBrush, _plot.Left + 8, _plot.Top + 8);
            return;
        }

        ComputeAutoRange();
        _x0 = _vx0 ?? _aX0;
        _x1 = _vx1 ?? _aX1;
        _y0 = _vy0 ?? _aY0;
        _y1 = _vy1 ?? _aY1;

        float MapX(double x) => _plot.Left + (float)((x - _x0) / (_x1 - _x0) * _plot.Width);

        float MapY(double y)
        {
            double v = LogY ? Math.Log10(Math.Max(y, 1e-12)) : y;
            return _plot.Bottom - (float)((v - _y0) / (_y1 - _y0) * _plot.Height);
        }

        // ---- 格線與刻度：刻度數量依寬高決定，確保標籤不會重疊 ----
        int xTicks = Math.Clamp((int)(_plot.Width / 95), 2, 8);
        int yTicks = Math.Clamp((int)(_plot.Height / 48), 2, 8);

        for (int i = 0; i <= xTicks; i++)
        {
            double xv = _x0 + (_x1 - _x0) * i / xTicks;
            float px = MapX(xv);
            g.DrawLine(gridPen, px, _plot.Top, px, _plot.Bottom);
            string xs = xv.ToString("0.###");
            SizeF sz = g.MeasureString(xs, labelFont);
            g.DrawString(xs, labelFont, textBrush, px - sz.Width / 2, _plot.Bottom + 4 * k);
        }

        for (int i = 0; i <= yTicks; i++)
        {
            double yv = _y0 + (_y1 - _y0) * i / yTicks;
            float py = _plot.Bottom - (float)(i / (double)yTicks * _plot.Height);
            g.DrawLine(gridPen, _plot.Left, py, _plot.Right, py);
            string ys = LogY ? $"1E{yv:0}" : yv.ToString("0.###");
            SizeF ysz = g.MeasureString(ys, labelFont);
            g.DrawString(ys, labelFont, textBrush, _plot.Left - ysz.Width - 6, py - ysz.Height / 2);
        }

        // ---- 曲線（裁切在繪圖區內，縮放後超出範圍的部分不會畫到標籤上）----
        g.Clip = new Region(_plot);

        if (MarkerX is double mx && mx >= _x0 && mx <= _x1)
        {
            using var markerPen = new Pen(Color.FromArgb(150, 150, 150)) { DashStyle = DashStyle.Dot };
            float mxp = MapX(mx);
            g.DrawLine(markerPen, mxp, _plot.Top, mxp, _plot.Bottom);
            g.DrawString($"D0 = {mx:0.##}", labelFont, textBrush, mxp + 4, _plot.Bottom - labelFont.Height - 6);
        }

        foreach (var s in _series)
        {
            using var pen = new Pen(s.Color, 2f);
            if (s.Dashed) pen.DashStyle = DashStyle.Dash;

            var pts = new List<PointF>(s.X.Length);
            int n = Math.Min(s.X.Length, s.Y.Length);
            for (int i = 0; i < n; i++)
            {
                if (LogY && s.Y[i] <= 0) continue;
                pts.Add(new PointF(MapX(s.X[i]), MapY(s.Y[i])));
            }
            if (pts.Count >= 2)
                g.DrawLines(pen, pts.ToArray());
        }

        g.ResetClip();
        g.DrawRectangle(axisPen, _plot.X, _plot.Y, _plot.Width, _plot.Height);

        // ---- 座標軸標題 ----
        if (XLabel.Length > 0)
        {
            SizeF xl = g.MeasureString(XLabel, labelFont);
            g.DrawString(XLabel, labelFont, textBrush, _plot.Left + (_plot.Width - xl.Width) / 2, Height - 22 * k);
        }
        if (YLabel.Length > 0)
        {
            // 單位標籤獨立成一行，貼在繪圖區上緣之上（標題在第一行，兩者不重疊）
            float yLabelY = MarginTop - labelFont.Height - 4;
            g.DrawString(YLabel, labelFont, textBrush, _plot.Left, yLabelY);
        }

        // ---- 圖例（右上角，半透明底色避免被曲線蓋住）----
        float step = labelFont.Height + 4;
        float legendW = 160 * k;
        float lx = _plot.Right - legendW;
        if (!Academic) using (var legendBg = new SolidBrush(Color.FromArgb(220, 255, 255, 255)))
            g.FillRectangle(legendBg, lx - 6, _plot.Top + 4, legendW + 4, step * _series.Count + 6);

        float ly = _plot.Top + 7;
        foreach (var s in _series)
        {
            using var swatch = new Pen(s.Color, 3f);
            g.DrawLine(swatch, lx, ly + step / 2, lx + 18, ly + step / 2);
            g.DrawString(s.Name, labelFont, textBrush, lx + 24, ly);
            ly += step;
        }
    }

    // ---- 滑鼠互動 ----

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        Focus();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_series.Count == 0 || !_plot.Contains(e.X, e.Y)) return;

        double f = e.Delta > 0 ? 0.8 : 1.25;             // 向上 = 放大（範圍變小）
        double fx = (e.X - _plot.Left) / _plot.Width;     // 游標在繪圖區的相對位置 0~1
        double fy = (_plot.Bottom - e.Y) / _plot.Height;
        double xv = _x0 + fx * (_x1 - _x0);
        double yv = _y0 + fy * (_y1 - _y0);

        // 範圍限制：最小為自動範圍的 1%，最大為 5 倍
        double spanX = Math.Clamp((_x1 - _x0) * f, (_aX1 - _aX0) * 0.01, (_aX1 - _aX0) * 5);
        double spanY = Math.Clamp((_y1 - _y0) * f, (_aY1 - _aY0) * 0.01, (_aY1 - _aY0) * 5);

        _vx0 = xv - fx * spanX;
        _vx1 = _vx0 + spanX;
        _vy0 = yv - fy * spanY;
        _vy1 = _vy0 + spanY;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || !_plot.Contains(e.X, e.Y)) return;
        _dragging = true;
        _dragFrom = e.Location;
        _dX0 = _x0;
        _dX1 = _x1;
        _dY0 = _y0;
        _dY1 = _y1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_dragging || _plot.Width <= 0 || _plot.Height <= 0) return;

        double dx = e.X - _dragFrom.X;
        double dy = e.Y - _dragFrom.Y;
        double sx = (_dX1 - _dX0) / _plot.Width;
        double sy = (_dY1 - _dY0) / _plot.Height;

        // 內容跟著滑鼠走：往右拖 = 看到左邊的資料；往下拖 = 看到上面（較大 y）的資料
        _vx0 = _dX0 - dx * sx;
        _vx1 = _dX1 - dx * sx;
        _vy0 = _dY0 + dy * sy;
        _vy1 = _dY1 + dy * sy;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _dragging = false;
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        ResetView();
    }
}
