using System.Drawing;
using System.Windows.Forms;

namespace LowPassStudio;

/// <summary>
/// 獨立的 3D 能量曲面視窗（非模態，可與主視窗同時開啟）。
/// 內容與「能量分佈」分頁相同，只是放大成一個獨立視窗，方便仔細旋轉觀察。
/// </summary>
public sealed class Surface3DForm : Form
{
    private readonly string[] _names = { "輸入能量 |F|²", "輸出能量 |G|²", "濾網 H(u,v)" };
    private readonly (double[] V, int Nx, int Ny)[] _grids = new (double[], int, int)[3];
    private SurfaceMarks? _marks;

    private readonly ComboBox _cmb = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
    private readonly SurfaceView _view = new() { Dock = DockStyle.Fill };
    private readonly RadioButton _rb3D = new() { Text = "3D 立體", Checked = true, AutoSize = true, Margin = new Padding(16, 6, 0, 0) };
    private readonly RadioButton _rb2D = new() { Text = "2D 平面", AutoSize = true, Margin = new Padding(6, 6, 0, 0) };

    public Surface3DForm(string title, double[] inSpec, double[] outSpec, double[] h, int w, int hgt, SurfaceMarks? marks)
    {
        Text = $"3D 能量曲面 — {title}";
        Font = new Font("Microsoft JhengHei UI", 9f);
        ClientSize = new Size(960, 720);
        MinimumSize = new Size(640, 480);
        StartPosition = FormStartPosition.CenterScreen;

        SetAll(inSpec, outSpec, h, w, hgt, marks);

        var top = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Padding = new Padding(8, 6, 8, 4)
        };
        top.Controls.Add(new Label { Text = "顯示：", AutoSize = true, Margin = new Padding(0, 7, 0, 0) });

        _cmb.Items.AddRange(_names);
        _cmb.SelectedIndex = 0;
        _cmb.SelectedIndexChanged += (_, _) => ShowSelected();
        top.Controls.Add(_cmb);

        // 3D / 2D 切換（只影響本視窗）
        _rb2D.CheckedChanged += (_, _) => _view.Flat = _rb2D.Checked;
        top.Controls.Add(_rb3D);
        top.Controls.Add(_rb2D);

        top.Controls.Add(new Label
        {
            Text = "x、y = 頻率（cycles/pixel）　能量 = 高度（3D）或顏色（2D）　紅色圈 = 截止頻率",
            AutoSize = true,
            ForeColor = Color.FromArgb(31, 78, 121),
            Margin = new Padding(16, 7, 0, 0)
        });

        // 先加 Fill 再加 Top，停靠順序才會正確
        Controls.Add(_view);
        Controls.Add(top);

        ShowSelected();
    }

    /// <summary>切換 3D（true 為 2D 平面）。</summary>
    public void SetFlat(bool flat)
    {
        if (flat) _rb2D.Checked = true;
        else _rb3D.Checked = true;
        _view.Flat = flat;
    }

    /// <summary>主視窗重新計算後呼叫，更新曲面內容與標記。</summary>
    public void UpdateData(double[] inSpec, double[] outSpec, double[] h, int w, int hgt, SurfaceMarks? marks)
    {
        SetAll(inSpec, outSpec, h, w, hgt, marks);
        ShowSelected();
    }

    private void SetAll(double[] inSpec, double[] outSpec, double[] h, int w, int hgt, SurfaceMarks? marks)
    {
        var (nx, ny) = SurfaceView.GridSize(w, hgt);
        _grids[0] = (SurfaceView.Downsample(inSpec, w, hgt, nx, ny), nx, ny);
        _grids[1] = (SurfaceView.Downsample(outSpec, w, hgt, nx, ny), nx, ny);
        _grids[2] = (SurfaceView.Downsample(h, w, hgt, nx, ny), nx, ny);
        _marks = marks;
    }

    private void ShowSelected()
    {
        int k = Math.Max(0, _cmb.SelectedIndex);
        var g = _grids[k];
        _view.SetData(g.V, g.Nx, g.Ny, _names[k], k == 2, _marks);
    }
}
