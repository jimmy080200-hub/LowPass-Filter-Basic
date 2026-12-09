using System.Globalization;
using System.Text;

namespace LowPassFilter;

/// <summary>單通道灰階影像，列優先儲存，像素值範圍約 0–255。</summary>
public sealed class GrayImage
{
    public GrayImage(int width, int height)
    {
        Width = width;
        Height = height;
        Pixels = new double[width * height];
    }

    public int Width { get; }
    public int Height { get; }
    public double[] Pixels { get; }
}

/// <summary>
/// 讀寫 PGM (Portable GrayMap) 影像。PGM 是最簡單的灰階格式，不需要任何外部套件。
/// 支援 P2 (ASCII) 與 P5 (binary)，僅限 8-bit (maxval ≤ 255)。
/// 若要讀寫 PNG/JPG，可改用 SixLabors.ImageSharp 或 System.Drawing（見文件說明）。
/// </summary>
public static class PgmIO
{
    public static GrayImage Read(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        int pos = 0;

        string NextToken()
        {
            // 跳過空白與 '#' 註解
            while (pos < data.Length)
            {
                if (data[pos] == '#')
                {
                    while (pos < data.Length && data[pos] != '\n') pos++;
                }
                else if (char.IsWhiteSpace((char)data[pos]))
                {
                    pos++;
                }
                else break;
            }

            int start = pos;
            while (pos < data.Length && !char.IsWhiteSpace((char)data[pos])) pos++;
            return Encoding.ASCII.GetString(data, start, pos - start);
        }

        string magic = NextToken();
        int w = int.Parse(NextToken(), CultureInfo.InvariantCulture);
        int h = int.Parse(NextToken(), CultureInfo.InvariantCulture);
        int maxVal = int.Parse(NextToken(), CultureInfo.InvariantCulture);

        if (maxVal > 255)
            throw new NotSupportedException("目前僅支援 8-bit PGM (maxval <= 255)。");

        var img = new GrayImage(w, h);

        if (magic == "P5")
        {
            pos++; // maxval 後面的單一空白字元
            if (data.Length - pos < w * h)
                throw new InvalidDataException("PGM 資料長度不足。");
            for (int i = 0; i < w * h; i++)
                img.Pixels[i] = data[pos + i];
        }
        else if (magic == "P2")
        {
            for (int i = 0; i < w * h; i++)
                img.Pixels[i] = int.Parse(NextToken(), CultureInfo.InvariantCulture);
        }
        else
        {
            throw new InvalidDataException($"不支援的 PGM 格式: {magic}");
        }

        return img;
    }

    /// <summary>寫出 P5 binary PGM，像素會被截斷至 0–255。</summary>
    public static void Write(string path, GrayImage img)
    {
        byte[] header = Encoding.ASCII.GetBytes($"P5\n{img.Width} {img.Height}\n255\n");
        byte[] body = new byte[img.Width * img.Height];
        for (int i = 0; i < body.Length; i++)
            body[i] = (byte)Math.Clamp(Math.Round(img.Pixels[i]), 0.0, 255.0);

        using var fs = File.Create(path);
        fs.Write(header, 0, header.Length);
        fs.Write(body, 0, body.Length);
    }

    /// <summary>寫出 P6 binary PPM（彩色），每個像素依序為 R、G、B。</summary>
    public static void WriteColorPpm(string path, ColorImage img)
    {
        int w = img.Width, h = img.Height;
        byte[] header = Encoding.ASCII.GetBytes($"P6\n{w} {h}\n255\n");
        byte[] body = new byte[w * h * 3];
        for (int i = 0; i < w * h; i++)
        {
            body[3 * i]     = (byte)Math.Clamp(Math.Round(img.R.Pixels[i]), 0.0, 255.0);
            body[3 * i + 1] = (byte)Math.Clamp(Math.Round(img.G.Pixels[i]), 0.0, 255.0);
            body[3 * i + 2] = (byte)Math.Clamp(Math.Round(img.B.Pixels[i]), 0.0, 255.0);
        }
        using var fs = File.Create(path);
        fs.Write(header, 0, header.Length);
        fs.Write(body, 0, body.Length);
    }
}

/// <summary>產生測試影像：漸層 (低頻) + 方框邊緣 + 中低頻紋理 + 高頻條紋 + 高斯雜訊。</summary>
public static class SyntheticImage
{
    public static GrayImage Create(int w, int h, int seed = 42)
    {
        var rnd = new Random(seed);
        var img = new GrayImage(w, h);

        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                double v = 90.0 + 60.0 * x / w;                                  // 低頻：水平漸層
                if (x > w / 4 && x < 3 * w / 4 && y > h / 4 && y < 3 * h / 4)
                    v += 50.0;                                                     // 方框：銳利邊緣
                v += 8.0 * Math.Sin(2 * Math.PI * 0.05 * x);                       // 中低頻紋理
                v += 25.0 * Math.Sin(2 * Math.PI * 0.35 * x) * Math.Sin(2 * Math.PI * 0.35 * y); // 高頻

                // Box-Muller 高斯雜訊 (σ = 12)
                double u1 = 1.0 - rnd.NextDouble();
                double u2 = rnd.NextDouble();
                double g = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
                v += 12.0 * g;

                img.Pixels[y * w + x] = Math.Clamp(v, 0.0, 255.0);
            }
        }
        return img;
    }
}
