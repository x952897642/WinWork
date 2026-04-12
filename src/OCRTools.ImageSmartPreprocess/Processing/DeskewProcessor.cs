using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace OCRTools.ImageSmartPreprocess.Processing;

internal static class DeskewProcessor
{
    private const double MinAngleAbsDegrees = 0.35;

    /// <summary>基于行投影方差的轻量纠偏（ImageSharp），批量模式用更粗角度步进。</summary>
    public static void TryDeskew(Image<Rgba32> image, bool enabled, SmartPreprocessProfile profile)
    {
        if (!enabled)
        {
            return;
        }

        int w = image.Width;
        int h = image.Height;
        if (w < 48 || h < 48)
        {
            return;
        }

        int thumbMax = profile == SmartPreprocessProfile.Batch ? 400 : 560;
        double angleStep = profile == SmartPreprocessProfile.Batch ? 1.0 : 0.5;
        double angleMax = profile == SmartPreprocessProfile.Batch ? 5.0 : 6.0;

        using var gray = image.CloneAs<L8>();
        int maxSide = Math.Max(gray.Width, gray.Height);
        if (maxSide > thumbMax)
        {
            double sc = thumbMax / (double)maxSide;
            int tw = Math.Max(32, (int)Math.Round(gray.Width * sc));
            int th = Math.Max(32, (int)Math.Round(gray.Height * sc));
            gray.Mutate(ctx => ctx.Resize(tw, th, KnownResamplers.Lanczos3));
        }

        using var edges = BuildGradientEdges(gray);
        double bestAngle = 0;
        double bestScore = double.MinValue;
        for (double a = -angleMax; a <= angleMax + 0.001; a += angleStep)
        {
            using var rotated = edges.Clone(ctx => ctx.Rotate((float)a));
            double score = HorizontalProjectionVarianceOfRows(rotated);
            if (score > bestScore)
            {
                bestScore = score;
                bestAngle = a;
            }
        }

        if (Math.Abs(bestAngle) < MinAngleAbsDegrees)
        {
            return;
        }

        image.Mutate(ctx => ctx.Rotate((float)bestAngle));
    }

    private static Image<L8> BuildGradientEdges(Image<L8> gray)
    {
        int w = gray.Width;
        int h = gray.Height;
        var edges = new Image<L8>(w, h);
        const int t = 36;
        for (int y = 1; y < h - 1; y++)
        {
            for (int x = 1; x < w - 1; x++)
            {
                int gx = Math.Abs(gray[x + 1, y].PackedValue - gray[x - 1, y].PackedValue);
                int gy = Math.Abs(gray[x, y + 1].PackedValue - gray[x, y - 1].PackedValue);
                edges[x, y] = (gx + gy) >= t ? new L8(255) : new L8(0);
            }
        }

        return edges;
    }

    private static double HorizontalProjectionVarianceOfRows(Image<L8> gray8u1)
    {
        int h = gray8u1.Height;
        int w = gray8u1.Width;
        if (h <= 1 || w <= 0)
        {
            return 0;
        }

        var rowSums = new double[h];
        gray8u1.ProcessPixelRows(accessor =>
        {
            for (int y = 0; y < h; y++)
            {
                var row = accessor.GetRowSpan(y);
                double s = 0;
                for (int x = 0; x < row.Length; x++)
                {
                    s += row[x].PackedValue;
                }

                rowSums[y] = s;
            }
        });

        double mean = 0;
        for (int y = 0; y < h; y++)
        {
            mean += rowSums[y];
        }

        mean /= h;
        double v = 0;
        for (int y = 0; y < h; y++)
        {
            double d = rowSums[y] - mean;
            v += d * d;
        }

        return v / h;
    }
}
