using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace LowPassStudio;

/// <summary>
/// 可縮放、可拖曳的影像檢視器。
/// 滾輪：以游標位置為中心縮放；左鍵拖曳：移動；雙擊：還原為符合視窗大小。
/// 底部保留一條說明列（不與影像重疊）。控制項擁有其內部的 Bitmap，替換或釋放時會自動 Dispose。
/// </summary>
public sealed class ZoomImageBox : Control
{
    private const int BarHeight = 24;

    private Bitmap? _image;
    private double _zoom = 1.0;        // 相對於「符合視窗」的倍率
    private PointF _origin;            // 影像左上角在控制項中的座標
    private bool _dragging;
    private Point _dragFrom;
    private PointF _originAtDragStart;

    public ZoomImageBox()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                 | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Color.FromArgb(245, 245, 245);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Bitmap? Image
    {
        get => _image;
        set
        {
            if (ReferenceEquals(_image, value)) return;
            var old = _image;
            _image = value;
            old?.Dispose();
            ResetView();
            Invalidate();
        }
    }

    /// <summary>影像可用的區域（扣掉底部說明列）。</summary>
    private Size ImageArea => new(ClientSize.Width, Math.Max(1, ClientSize.Height - BarHeight));

    private double FitScale => _image is null
        ? 1.0
        : Math.Min(ImageArea.Width / (double)_image.Width, ImageArea.Height / (double)_image.Height);

    private double ImageScale => FitScale * _zoom;

    public void ResetView()
    {
        _zoom = 1.0;
        if (_image is null) return;
        double s = FitScale;
        _origin = new PointF((float)((ImageArea.Width - _image.Width * s) / 2),
                             (float)((ImageArea.Height - _image.Height * s) / 2));
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (_zoom == 1.0) ResetView();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.Clear(BackColor);

        if (_image is null)
        {
            g.DrawString("（尚無影像）", Font, Brushes.Gray, 10, 10);
            return;
        }

        // 影像只畫在上方區域內
        var area = ImageArea;
        g.SetClip(new Rectangle(0, 0, area.Width, area.Height));
        float s = (float)ImageScale;
        var dest = new RectangleF(_origin.X, _origin.Y, _image.Width * s, _image.Height * s);

        // 放大時用最近鄰插值，可以看清每個像素；縮小時用高品質插值
        g.InterpolationMode = s >= 1f ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBilinear;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(_image, dest);
        g.DrawRectangle(Pens.Silver, dest.X, dest.Y, dest.Width, dest.Height);
        g.ResetClip();

        // 底部說明列：淺藍底、深藍粗體字，與影像明確分開
        var bar = new Rectangle(0, area.Height, ClientSize.Width, BarHeight);
        using (var barBg = new SolidBrush(Color.FromArgb(221, 235, 247)))
            g.FillRectangle(barBg, bar);
        g.DrawLine(Pens.LightSteelBlue, 0, bar.Top, bar.Right, bar.Top);

        using var bold = new Font(Font, FontStyle.Bold);
        using var fg = new SolidBrush(Color.FromArgb(31, 78, 121));
        string text = $"縮放 {_zoom * 100:0}%　｜　滾輪：縮放　拖曳：移動　雙擊：還原";
        g.DrawString(text, bold, fg, bar.Left + 8, bar.Top + (BarHeight - bold.Height) / 2f);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        Focus();   // 讓滾輪事件在游標所在的控制項上生效
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_image is null) return;

        double factor = e.Delta > 0 ? 1.25 : 0.8;
        double oldScale = ImageScale;
        _zoom = Math.Clamp(_zoom * factor, 0.5, 40.0);
        double newScale = ImageScale;

        // 游標下的那一點保持不動
        double ix = (e.X - _origin.X) / oldScale;
        double iy = (e.Y - _origin.Y) / oldScale;
        _origin = new PointF((float)(e.X - ix * newScale), (float)(e.Y - iy * newScale));
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        _dragging = true;
        _dragFrom = e.Location;
        _originAtDragStart = _origin;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_dragging) return;
        _origin = new PointF(_originAtDragStart.X + (e.X - _dragFrom.X),
                             _originAtDragStart.Y + (e.Y - _dragFrom.Y));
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

    protected override void Dispose(bool disposing)
    {
        if (disposing) _image?.Dispose();
        base.Dispose(disposing);
    }
}
