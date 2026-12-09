using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace LowPassStudio;

/// <summary>
/// 3D 曲面的標記：截止圈的半徑（世界座標）與主要頻率的位置。
/// 世界座標 1 單位 = 0.5 cycles/pixel（也就是最高頻 Nyquist）。
/// </summary>
public sealed record SurfaceMarks(double RingRx, double RingRy, bool HasPeak, double PeakU, double PeakV, string PeakLabel,
                                  string RingLabel = "截止圈（圈內保留）");

/// <summary>
/// 3D 能量曲面控制項（可嵌入任何容器）。
/// x、y 軸 = 頻率（cycles/pixel，中心為 0）；高度與顏色 = 能量或濾網 H（0~1）。
/// 操作：左鍵拖曳旋轉、滾輪縮放、雙擊還原。
/// </summary>
public sealed class SurfaceView : Control
{
    public const int MaxGrid = 64;      // 降採樣後最多 64 × 64 格點，保持流暢
    private const double ZScale = 0.9;  // 高度相對於水平範圍的比例

    private double[]? _v;
    private int _nx, _ny;
    private string _name = "";
    private bool _isH;
    private SurfaceMarks? _marks;

    private double _yaw = -135, _pitch = 35, _zoom = 1.0;   // 角度以度為單位；-135° = 東北視角
    private bool _drag;
    private Point _from;
    private double _yaw0, _pitch0;

    /// <summary>使用者用滑鼠改變視角時觸發（程式設定視角不會觸發），用來讓多個視圖同步旋轉。</summary>
    public event EventHandler? ViewChanged;

    public SurfaceView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                 | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Color.White;
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public double Yaw
    {
        get => _yaw;
        set { _yaw = value; Invalidate(); }
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public double Pitch
    {
        get => _pitch;
        set { _pitch = Math.Clamp(value, 5, 89); Invalidate(); }
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public double Zoom
    {
        get => _zoom;
        set { _zoom = Math.Clamp(value, 0.3, 4.0); Invalidate(); }
    }

    private bool _flat;

    /// <summary>學術圖模式：字型改為 Times New Roman（報告用）。</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Academic { get; set; }

    private System.Drawing.FontFamily FamilyOf(System.Drawing.Font f) =>
        Academic ? System.Drawing.FontFamily.GenericSerif : f.FontFamily;

    /// <summary>有底色的文字標籤，在亮色與暗色區域都看得清楚。</summary>
    private static void DrawLabel(Graphics g, System.Drawing.Font font, string text, float x, float y)
    {
        SizeF sz = g.MeasureString(text, font);
        using var bg = new SolidBrush(Color.FromArgb(150, 20, 20, 20));
        g.FillRectangle(bg, x - 3, y - 1, sz.Width + 6, sz.Height);
        g.DrawString(text, font, Brushes.White, x, y);
    }

    /// <summary>
    /// false = 3D 立體（可拖曳旋轉）；true = 2D 平面（從正上方看，以顏色表示能量）。
    /// 兩種模式使用同一份資料、同一個色階與同一個截止圈。
    /// </summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Flat
    {
        get => _flat;
        set { _flat = value; Invalidate(); }
    }

    /// <summary>複製另一個視圖的角度與縮放（不會觸發 ViewChanged，避免互相呼叫無限迴圈）。</summary>
    public void CopyViewFrom(SurfaceView o)
    {
        _yaw = o._yaw;
        _pitch = o._pitch;
        _zoom = o._zoom;
        Invalidate();
    }

    public void SetData(double[] v, int nx, int ny, string name, bool isH, SurfaceMarks? marks)
    {
        _v = v;
        _nx = nx;
        _ny = ny;
        _name = name;
        _isH = isH;
        _marks = marks;
        Invalidate();
    }

    public static (int Nx, int Ny) GridSize(int w, int h) => (Math.Min(MaxGrid, w), Math.Min(MaxGrid, h));

    /// <summary>把 w×h 的資料以區塊平均降採樣為 nx×ny。</summary>
    public static double[] Downsample(double[] src, int w, int h, int nx, int ny)
    {
        int bx = Math.Max(1, w / nx), by = Math.Max(1, h / ny);
        var dst = new double[nx * ny];
        for (int j = 0; j < ny; j++)
        {
            for (int i = 0; i < nx; i++)
            {
                double sum = 0;
                for (int y = 0; y < by; y++)
                    for (int x = 0; x < bx; x++)
                        sum += src[(j * by + y) * w + (i * bx + x)];
                dst[j * nx + i] = sum / (bx * by);
            }
        }
        return dst;
    }

    /// <summary>
    /// 世界座標 (x, y, z) → 螢幕座標。先繞 Z 軸旋轉（yaw），再以仰角 pitch 從上方觀察。
    /// depth 越大代表越靠近觀察者（畫家演算法用）。
    /// </summary>
    private (PointF P, double Depth) Project(double x, double y, double z, double cx, double cy, double scale)
    {
        double yr = _yaw * Math.PI / 180, pr = _pitch * Math.PI / 180;
        double cyw = Math.Cos(yr), syw = Math.Sin(yr), cp = Math.Cos(pr), sp = Math.Sin(pr);

        double x1 = x * cyw - y * syw;
        double y1 = x * syw + y * cyw;
        double up = z * cp + y1 * sp;
        double depth = -y1 * cp + z * sp;

        return (new PointF((float)(cx + x1 * scale), (float)(cy - up * scale)), depth);
    }

    private static Color ColorOf(double t)
    {
        var (r, g, b) = Heatmap.Map(t);
        return Color.FromArgb(r, g, b);
    }

    /// <summary>取得世界座標 (u, v) 最近格點的數值。</summary>
    private double SampleZ(double u, double v)
    {
        int i = Math.Clamp((int)Math.Round((u + 1) / 2 * (_nx - 1)), 0, _nx - 1);
        int j = Math.Clamp((int)Math.Round((v + 1) / 2 * (_ny - 1)), 0, _ny - 1);
        return _v![j * _nx + i];
    }

    /// <summary>曲面上某位置的高度（雙線性內插，比最近格點平滑），並抬高一點避免被曲面蓋住。</summary>
    private double SurfaceHeight(double u, double v)
    {
        double fx = Math.Clamp((u + 1) / 2 * (_nx - 1), 0, _nx - 1);
        double fy = Math.Clamp((v + 1) / 2 * (_ny - 1), 0, _ny - 1);
        int i0 = (int)Math.Floor(fx), j0 = (int)Math.Floor(fy);
        int i1 = Math.Min(i0 + 1, _nx - 1), j1 = Math.Min(j0 + 1, _ny - 1);
        double tx = fx - i0, ty = fy - j0;
        double a = _v![j0 * _nx + i0], b = _v[j0 * _nx + i1];
        double c = _v[j1 * _nx + i0], d = _v[j1 * _nx + i1];
        double z = (a * (1 - tx) + b * tx) * (1 - ty) + (c * (1 - tx) + d * tx) * ty;
        return z * ZScale + 0.03;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        if (_v is null || _nx < 2 || _ny < 2)
        {
            g.DrawString("（尚無資料）", Font, Brushes.Gray, 10, 10);
            return;
        }

        using var titleFont = new Font(FamilyOf(Font), 9.5f, FontStyle.Bold);
        using var font = new Font(FamilyOf(Font), 8.5f);
        using var txt = new SolidBrush(Color.FromArgb(40, 40, 40));
        using var gray = new SolidBrush(Color.FromArgb(110, 110, 110));

        if (_flat)
        {
            PaintFlat(g, titleFont, font, txt, gray);
            return;
        }

        // 曲面所在區域（右側留給色條圖例）
        double legendW = 90;
        double cx = (Width - legendW) * 0.5;
        double cy = Height * 0.5 + 10;
        double scale = Math.Min(Width - legendW, Height) * 0.33 * _zoom;

        // ---- 1) 曲面：建立所有四邊形，遠的先畫、近的後畫 ----
        var quads = new List<(double Depth, PointF[] Pts, Color C)>((_nx - 1) * (_ny - 1));
        int[] ci = new int[4], cj = new int[4];
        for (int j = 0; j < _ny - 1; j++)
        {
            for (int i = 0; i < _nx - 1; i++)
            {
                ci[0] = i; cj[0] = j;
                ci[1] = i + 1; cj[1] = j;
                ci[2] = i + 1; cj[2] = j + 1;
                ci[3] = i; cj[3] = j + 1;

                var pts = new PointF[4];
                double depthSum = 0, valSum = 0;
                for (int k = 0; k < 4; k++)
                {
                    double val = _v[cj[k] * _nx + ci[k]];
                    double wx = -1 + 2.0 * ci[k] / (_nx - 1);
                    double wy = -1 + 2.0 * cj[k] / (_ny - 1);
                    var (p, dep) = Project(wx, wy, val * ZScale, cx, cy, scale);
                    pts[k] = p;
                    depthSum += dep;
                    valSum += val;
                }
                quads.Add((depthSum / 4, pts, ColorOf(valSum / 4)));
            }
        }
        quads.Sort((a, b) => a.Depth.CompareTo(b.Depth));

        using var edge = new Pen(Color.FromArgb(70, 30, 30, 30), 0.5f);
        foreach (var q in quads)
        {
            using var br = new SolidBrush(q.C);
            g.FillPolygon(br, q.Pts);
            g.DrawPolygon(edge, q.Pts);
        }

        // ---- 2) 座標軸（左前角）：u、v 為頻率，z 為能量 ----
        // 座標軸放在離觀察者最近的角落，避免軸被曲面擋住。
        // 觀察者方向 = (-sin yaw, -cos yaw)；-135° 時為東北（+u、+v 方向）。
        double yr0 = _yaw * Math.PI / 180;
        double sx = -Math.Sin(yr0) >= 0 ? 1 : -1;
        double sy = -Math.Cos(yr0) >= 0 ? 1 : -1;
        double ax = sx * 1.12, ay = sy * 1.12;   // origin 角落
        double ex = -sx * 1.12, ey = -sy * 1.12; // 軸的另一端
        using var axisPen = new Pen(Color.FromArgb(80, 80, 80), 1.4f)
        {
            CustomEndCap = new AdjustableArrowCap(4, 5)
        };
        var uA = Project(ax, ay, 0, cx, cy, scale).P;
        var uB = Project(ex, ay, 0, cx, cy, scale).P;
        var vB = Project(ax, ey, 0, cx, cy, scale).P;
        var zT = Project(ax, ay, ZScale * 1.05, cx, cy, scale).P;
        var o = Project(ax, ay, 0, cx, cy, scale).P;
        g.DrawLine(axisPen, uA, uB);
        g.DrawLine(axisPen, o, vB);
        using var zPen = new Pen(Color.FromArgb(80, 80, 80), 1.4f);
        g.DrawLine(zPen, o, zT);

        // 刻度：world 1 單位 = 0.5 cycles/pixel，所以刻度值 = 世界座標 × 0.5
        for (int k = -2; k <= 2; k++)
        {
            double t = k * 0.5;                  // 世界座標 -1, -0.5, 0, 0.5, 1
            string label = (t * 0.5).ToString("0.##");
            var pu = Project(t, ay, 0, cx, cy, scale).P;
            var pv = Project(ax, t, 0, cx, cy, scale).P;
            g.DrawString(label, font, gray, pu.X - 8, pu.Y + 4);
            g.DrawString(label, font, gray, pv.X - 34, pv.Y - 6);
        }
        var uLabel = Project(ex, ay, 0, cx, cy, scale).P;
        var vLabel = Project(ax, ey, 0, cx, cy, scale).P;
        var zLabel = zT;
        g.DrawString("u 頻率（cycles/pixel）", font, txt, uLabel.X - 60, uLabel.Y + 16);
        g.DrawString("v 頻率", font, txt, vLabel.X - 30, vLabel.Y - 22);
        g.DrawString(_isH ? "H（0~1）" : "能量", font, txt, zLabel.X - 20, zLabel.Y - 18);

        // ---- 3) 截止圈（白色虛線）：圈內保留、圈外濾掉 ----
        if (_marks is { } m)
        {
            double rx = Math.Min(m.RingRx, 1.2), ry = Math.Min(m.RingRy, 1.2);
            // 截止圈貼在曲面上：圈上每個點的高度 = 該位置的能量（或 H）高度，
            // 所以圈會沿著曲面起伏，而不是趴在底面。
            // 白色虛線圈 + 深色底線（亮色與暗色區域都看得清楚）
            using var ringBack = new Pen(Color.FromArgb(170, 0, 0, 0), 4.2f);
            using var ringPen = new Pen(Color.White, 2.2f) { DashStyle = DashStyle.Dash };
            var ringPts = new PointF[97];
            for (int k = 0; k <= 96; k++)
            {
                double th = 2 * Math.PI * k / 96;
                double ru = rx * Math.Cos(th), rv = ry * Math.Sin(th);
                ringPts[k] = Project(ru, rv, SurfaceHeight(ru, rv), cx, cy, scale).P;
            }
            g.DrawLines(ringBack, ringPts);
            g.DrawLines(ringPen, ringPts);
            double labU = rx * 0.71, labV = ry * 0.71;
            var lab = Project(labU, labV, SurfaceHeight(labU, labV), cx, cy, scale).P;
            DrawLabel(g, font, m.RingLabel, lab.X + 6, lab.Y - 4);
            // ---- 4) 主要頻率標記 ----
            if (m.HasPeak)
            {
                double pz = SampleZ(m.PeakU, m.PeakV) * ZScale;
                var pp = Project(m.PeakU, m.PeakV, pz, cx, cy, scale).P;
                g.FillEllipse(Brushes.White, pp.X - 5, pp.Y - 5, 10, 10);
                using var dark = new Pen(Color.Black, 1.5f);
                g.DrawEllipse(dark, pp.X - 5, pp.Y - 5, 10, 10);
                g.DrawString(m.PeakLabel, font, txt, pp.X + 8, pp.Y - 18);
            }
        }

        // ---- 5) 標題、說明、角度 ----
        g.DrawString(_name, titleFont, txt, 10, 8);
        g.DrawString($"x、y = 頻率（cycles/pixel，中心 = 0）　｜　高度 = {(_isH ? "H" : "能量")}", font, gray, 10, Height - 40);
        g.DrawString($"旋轉 {_yaw:0}°　俯仰 {_pitch:0}°　縮放 {_zoom * 100:0}%　（拖曳旋轉 · 滾輪縮放 · 雙擊還原）", font, gray, 10, Height - 22);

        DrawColorBar(g, titleFont, font, txt);
    }

    /// <summary>右側色條圖例（3D 與 2D 共用）。</summary>
    private void DrawColorBar(Graphics g, Font titleFont, Font font, SolidBrush txt)
    {
        int barX = Width - 40, barTop = 70, barH = Math.Max(120, Height - 160);
        g.DrawString(_isH ? "H" : "能量", titleFont, txt, barX - 16, barTop - 24);
        for (int k = 0; k < barH; k++)
        {
            double t = 1.0 - k / (double)(barH - 1);
            using var b = new SolidBrush(ColorOf(t));
            g.FillRectangle(b, barX, barTop + k, 18, 1);
        }
        g.DrawRectangle(Pens.Gray, barX, barTop, 18, barH);
        g.DrawString("1.0", font, txt, barX - 30, barTop - 2);
        g.DrawString("0", font, txt, barX - 14, barTop + barH - 2);
        g.DrawString(_isH ? "保留比例" : "對數刻度", font, txt, barX - 40, barTop + barH + 6);
    }

    /// <summary>
    /// 2D 平面模式：從正上方俯瞰，每個格點畫成一個色塊（顏色深淺 = 能量）。
    /// 橫軸 u、縱軸 v 為頻率；白色虛線圓為截止圈；白點為主要頻率。
    /// </summary>
    private void PaintFlat(Graphics g, Font titleFont, Font font, SolidBrush txt, SolidBrush gray)
    {
        const int top = 48, bottom = 90, left = 50, right = 110;
        double availW = Math.Max(120, Width - left - right);
        double availH = Math.Max(120, Height - top - bottom);
        double half = Math.Min(availW, availH) * 0.5 * _zoom;
        double cx = left + availW * 0.5;
        double cy = top + availH * 0.5;

        // 限制繪圖區，放大時不會蓋到標題、色條與說明文字
        float clipTop = top - 18;
        g.SetClip(new RectangleF(0, clipTop, Width - right + 10, Height - 42 - clipTop));

        // ---- 1) 色塊：每個格點一格 ----
        double cellHalf = half / (_nx - 1);
        float cs = (float)(2 * cellHalf) + 0.6f;   // 稍微加寬，避免色塊之間出現細縫
        for (int j = 0; j < _ny; j++)
        {
            for (int i = 0; i < _nx; i++)
            {
                double wx = -1 + 2.0 * i / (_nx - 1);
                double wy = -1 + 2.0 * j / (_ny - 1);
                float X = (float)(cx + wx * half), Y = (float)(cy - wy * half);
                using var br = new SolidBrush(ColorOf(_v![j * _nx + i]));
                g.FillRectangle(br, X - (float)cellHalf, Y - (float)cellHalf, cs, cs);
            }
        }

        // ---- 2) 外框與刻度 ----
        g.DrawRectangle(Pens.Gray, (float)(cx - half), (float)(cy - half), (float)(2 * half), (float)(2 * half));
        for (int k = -2; k <= 2; k++)
        {
            double t = k * 0.5;                       // 世界座標 -1 ~ 1
            string label = (t * 0.5).ToString("0.##");  // 刻度值 = 世界座標 × 0.5 cycles/pixel
            float X = (float)(cx + t * half), Y = (float)(cy - t * half);
            g.DrawString(label, font, gray, X - 8, (float)(cy + half + 3));
            g.DrawString(label, font, gray, (float)(cx - half - 34), Y - 7);
        }
        string uTitle = "u 頻率（cycles/pixel）";
        SizeF uSize = g.MeasureString(uTitle, font);
        g.DrawString(uTitle, font, txt, (float)(cx - uSize.Width / 2), (float)(cy + half + 22));
        g.DrawString("v 頻率", font, txt, (float)(cx - half - 4), (float)(cy - half - 18));

        // ---- 3) 截止圈與主要頻率 ----
        if (_marks is { } m)
        {
            double rx = Math.Min(m.RingRx, 1.2), ry = Math.Min(m.RingRy, 1.2);
            using var ringBack = new Pen(Color.FromArgb(170, 0, 0, 0), 4.2f);
            using var ringPen = new Pen(Color.White, 2.2f) { DashStyle = DashStyle.Dash };
            var ringBox = new RectangleF((float)(cx - rx * half), (float)(cy - ry * half),
                                         (float)(2 * rx * half), (float)(2 * ry * half));
            g.DrawEllipse(ringBack, ringBox);
            g.DrawEllipse(ringPen, ringBox);
            DrawLabel(g, font, m.RingLabel, (float)(cx + rx * half * 0.71 + 6), (float)(cy - ry * half * 0.71 - 16));

            if (m.HasPeak)
            {
                float px = (float)(cx + m.PeakU * half), py = (float)(cy - m.PeakV * half);
                g.FillEllipse(Brushes.White, px - 5, py - 5, 10, 10);
                using var dark = new Pen(Color.Black, 1.5f);
                g.DrawEllipse(dark, px - 5, py - 5, 10, 10);
                g.DrawString(m.PeakLabel, font, txt, px + 8, py - 18);
            }
        }

        g.ResetClip();

        // ---- 4) 標題與說明 ----
        g.DrawString(_name, titleFont, txt, 10, 8);
        g.DrawString($"2D 俯視圖：x、y = 頻率（cycles/pixel，中心 = 0），顏色深淺 = {(_isH ? "H" : "能量")}（越亮越大）",
                     font, gray, 10, Height - 40);
        g.DrawString($"縮放 {_zoom * 100:0}%　（滾輪縮放 · 雙擊還原 · 切換為 3D 可拖曳旋轉）", font, gray, 10, Height - 22);

        DrawColorBar(g, titleFont, font, txt);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        Focus();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || _flat) return;
        _drag = true;
        _from = e.Location;
        _yaw0 = _yaw;
        _pitch0 = _pitch;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_drag || _flat) return;
        _yaw = _yaw0 + (e.X - _from.X) * 0.4;
        _pitch = Math.Clamp(_pitch0 + (e.Y - _from.Y) * 0.3, 5, 89);
        Invalidate();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _drag = false;
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        _zoom = Math.Clamp(_zoom * (e.Delta > 0 ? 1.1 : 0.9), 0.3, 4.0);
        Invalidate();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        _yaw = -40;
        _pitch = 35;
        _zoom = 1.0;
        Invalidate();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }
}
