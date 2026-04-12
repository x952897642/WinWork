using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace OCRTools.ImageSmartPreprocess.Processing;

internal static class RgbImageHelpers
{
    public static void FlattenAlphaToWhite(Image<Rgba32> image)
    {
        image.ProcessPixelRows(accessor =>
        {
            for (int y = 0; y < accessor.Height; y++)
            {
                var row = accessor.GetRowSpan(y);
                for (int x = 0; x < row.Length; x++)
                {
                    ref var p = ref row[x];
                    byte a = p.A;
                    if (a == byte.MaxValue)
                    {
                        continue;
                    }

                    if (a == 0)
                    {
                        p = Color.White.ToPixel<Rgba32>();
                        continue;
                    }

                    float af = a / 255f;
                    p.R = (byte)MathF.Round(p.R * af + 255f * (1f - af));
                    p.G = (byte)MathF.Round(p.G * af + 255f * (1f - af));
                    p.B = (byte)MathF.Round(p.B * af + 255f * (1f - af));
                    p.A = 255;
                }
            }
        });
    }

    public static void ResizeLongEdgeInPlace(Image<Rgba32> image, int minEdge, int maxEdge)
    {
        int w = image.Width;
        int h = image.Height;
        int le = Math.Max(w, h);
        if (le <= 0)
        {
            return;
        }

        double scale = 1.0;
        if (le > maxEdge)
        {
            scale = maxEdge / (double)le;
        }
        else if (le < minEdge)
        {
            scale = minEdge / (double)le;
        }

        if (Math.Abs(scale - 1.0) < 0.001)
        {
            return;
        }

        int nw = Math.Max(1, (int)Math.Round(w * scale));
        int nh = Math.Max(1, (int)Math.Round(h * scale));
        var sampler = scale < 1.0 ? KnownResamplers.Lanczos3 : KnownResamplers.Bicubic;
        image.Mutate(ctx => ctx.Resize(nw, nh, sampler));
    }
}
