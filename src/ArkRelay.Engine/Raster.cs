using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace ArkRelay.Engine;

// All visual decisions use a common coordinate system. Window and ADB input
// are mapped back to the captured client area by the connection itself.
internal sealed class Raster
{
    public const int Width = 1280;
    public const int Height = 720;
    public static readonly Rectangle Bounds = new(0, 0, Width, Height);
    public readonly byte[] Bgra = new byte[Width * Height * 4];
    public Size Original { get; }

    public Raster(Bitmap image)
    {
        Original = image.Size;
        using var canvas = Resize(image, Width, Height);
        var bits = canvas.LockBits(Bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try { Marshal.Copy(bits.Scan0, Bgra, 0, Bgra.Length); }
        finally { canvas.UnlockBits(bits); }
    }

    internal static Bitmap Resize(Bitmap source, int width, int height)
    {
        var target = new Bitmap(width, height, PixelFormat.Format32bppRgb);
        using var g = Graphics.FromImage(target);
        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(source, new Rectangle(0, 0, width, height), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel);
        return target;
    }

    public static int Offset(int x, int y) => (y * Width + x) * 4;

    public int Gray(int x, int y)
    {
        int i = Offset(x, y);
        return (Bgra[i] * 29 + Bgra[i + 1] * 150 + Bgra[i + 2] * 77) >> 8;
    }

    public double Fraction(Rectangle region, Func<int, int, int, bool> criterion)
    {
        int count = 0;
        for (int y = region.Top; y < region.Bottom; y += 2)
        for (int x = region.Left; x < region.Right; x += 2)
        {
            int i = Offset(x, y);
            if (criterion(Bgra[i + 2], Bgra[i + 1], Bgra[i])) count++;
        }
        return (double)count / (((region.Width + 1) / 2) * ((region.Height + 1) / 2));
    }

    // Bilinear BGR sampling directly into the recognizer's NCHW tensor.
    public void Input(Rectangle crop, int width, int height, int stride, Span<float> rgb)
    {
        float sx = (float)crop.Width / width, sy = (float)crop.Height / height;
        int area = stride * height;
        for (int y = 0; y < height; y++)
        {
            float v = Math.Max(0, (y + .5f) * sy - .5f);
            int y0 = (int)v, y1 = Math.Min(y0 + 1, crop.Height - 1);
            float dy = v - y0;
            for (int x = 0; x < width; x++)
            {
                float u = Math.Max(0, (x + .5f) * sx - .5f);
                int x0 = (int)u, x1 = Math.Min(x0 + 1, crop.Width - 1);
                float dx = u - x0;
                int a = Offset(crop.Left + x0, crop.Top + y0), b = a + 4 * (x1 - x0);
                int c = a + (y1 - y0) * Width * 4, d = c + (b - a);
                int output = y * stride + x;
                for (int k = 0; k < 3; k++)
                {
                    float top = Bgra[a + k] * (1 - dx) + Bgra[b + k] * dx;
                    float bottom = Bgra[c + k] * (1 - dx) + Bgra[d + k] * dx;
                    rgb[output + k * area] = (top * (1 - dy) + bottom * dy) / 127.5f - 1;
                }
            }
        }
    }
}
