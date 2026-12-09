using System.Numerics;

namespace LowPassFilter;

/// <summary>
/// 二維快速傅立葉轉換 (2D FFT)：以 Cooley–Tukey radix-2 演算法實作，
/// 先對每一列做 1D FFT，再對每一行做 1D FFT（可分離性）。
/// 資料以列優先 (row-major) 排列：index = y * width + x。
/// 寬與高都必須是 2 的冪次。
/// </summary>
public static class Fft2D
{
    /// <summary>原地 (in-place) 2D FFT。inverse=true 時為反轉換（已除以 width*height）。</summary>
    public static void Transform(Complex[] data, int width, int height, bool inverse)
    {
        if (!IsPowerOfTwo(width) || !IsPowerOfTwo(height))
            throw new ArgumentException("FFT 尺寸必須是 2 的冪次。");
        if (data.Length != width * height)
            throw new ArgumentException("資料長度與影像尺寸不符。");

        var buffer = new Complex[Math.Max(width, height)];

        // 1) 逐列 (row) 轉換
        for (int y = 0; y < height; y++)
        {
            Array.Copy(data, y * width, buffer, 0, width);
            Fft1D(buffer, width, inverse);
            Array.Copy(buffer, 0, data, y * width, width);
        }

        // 2) 逐行 (column) 轉換
        for (int x = 0; x < width; x++)
        {
            for (int y = 0; y < height; y++)
                buffer[y] = data[y * width + x];

            Fft1D(buffer, height, inverse);

            for (int y = 0; y < height; y++)
                data[y * width + x] = buffer[y];
        }
    }

    /// <summary>原地 1D Cooley–Tukey FFT。n 必須是 2 的冪次。</summary>
    public static void Fft1D(Complex[] a, int n, bool inverse)
    {
        // 位元反轉重排 (bit-reversal permutation)
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1)
                j ^= bit;
            j ^= bit;

            if (i < j)
                (a[i], a[j]) = (a[j], a[i]);
        }

        // 蝶形運算 (butterfly)
        for (int len = 2; len <= n; len <<= 1)
        {
            double angle = 2.0 * Math.PI / len * (inverse ? 1 : -1);
            var wLen = new Complex(Math.Cos(angle), Math.Sin(angle));
            int half = len >> 1;

            for (int i = 0; i < n; i += len)
            {
                Complex w = Complex.One;
                for (int k = 0; k < half; k++)
                {
                    Complex u = a[i + k];
                    Complex v = a[i + k + half] * w;
                    a[i + k] = u + v;
                    a[i + k + half] = u - v;
                    w *= wLen;
                }
            }
        }

        if (inverse)
        {
            for (int i = 0; i < n; i++)
                a[i] /= n;
        }
    }

    private static bool IsPowerOfTwo(int n) => n > 0 && (n & (n - 1)) == 0;
}
