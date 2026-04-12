using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace OCRTools.ImageSmartPreprocess.Processing;

internal static class L8ImageTransforms
{
    public static void BrightenInPlace(Image<L8> gray, byte delta)
    {
        if (delta == 0)
        {
            return;
        }

        gray.ProcessPixelRows(accessor =>
        {
            for (int y = 0; y < accessor.Height; y++)
            {
                var row = accessor.GetRowSpan(y);
                for (int x = 0; x < row.Length; x++)
                {
                    row[x] = new L8((byte)Math.Min(255, row[x].PackedValue + delta));
                }
            }
        });
    }

    public static void HistogramStretchInPlace(Image<L8> gray, float lowPercentile, float highPercentile)
    {
        var hist = new long[256];
        gray.ProcessPixelRows(accessor =>
        {
            for (int y = 0; y < accessor.Height; y++)
            {
                var row = accessor.GetRowSpan(y);
                for (int x = 0; x < row.Length; x++)
                {
                    hist[row[x].PackedValue]++;
                }
            }
        });

        long total = gray.Width * (long)gray.Height;
        if (total <= 0)
        {
            return;
        }

        int low = PercentileFromHistogram(hist.AsSpan(), total, lowPercentile);
        int high = PercentileFromHistogram(hist.AsSpan(), total, highPercentile);
        if (high <= low + 1)
        {
            return;
        }

        double scale = 255.0 / (high - low);
        gray.ProcessPixelRows(accessor =>
        {
            for (int y = 0; y < accessor.Height; y++)
            {
                var row = accessor.GetRowSpan(y);
                for (int x = 0; x < row.Length; x++)
                {
                    int v = row[x].PackedValue;
                    int nv = (int)Math.Round((v - low) * scale);
                    row[x] = new L8((byte)Math.Clamp(nv, 0, 255));
                }
            }
        });
    }

    public static void OtsuBinarizeInPlace(Image<L8> gray)
    {
        var hist = new long[256];
        gray.ProcessPixelRows(accessor =>
        {
            for (int y = 0; y < accessor.Height; y++)
            {
                var row = accessor.GetRowSpan(y);
                for (int x = 0; x < row.Length; x++)
                {
                    hist[row[x].PackedValue]++;
                }
            }
        });

        int threshold = OtsuThreshold(hist.AsSpan(), gray.Width * gray.Height);
        gray.ProcessPixelRows(accessor =>
        {
            for (int y = 0; y < accessor.Height; y++)
            {
                var row = accessor.GetRowSpan(y);
                for (int x = 0; x < row.Length; x++)
                {
                    row[x] = row[x].PackedValue >= threshold ? new L8(255) : new L8(0);
                }
            }
        });
    }

    public static void GaussianSharpenInPlace(Image<L8> gray, float sigma)
    {
        if (sigma <= 0.01f)
        {
            return;
        }

        gray.Mutate(ctx => ctx.GaussianSharpen(sigma));
    }

    public static void GaussianBlurInPlace(Image<L8> gray, float sigma)
    {
        if (sigma < 0.05f)
        {
            return;
        }

        gray.Mutate(ctx => ctx.GaussianBlur(sigma));
    }

    public static byte[] EncodeAsRgbPng(Image<L8> gray)
    {
        using var rgb = gray.CloneAs<Rgba32>();
        using var ms = new MemoryStream();
        rgb.SaveAsPng(ms);
        return ms.ToArray();
    }

    private static int PercentileFromHistogram(ReadOnlySpan<long> hist, long total, float percentile)
    {
        percentile = Math.Clamp(percentile, 0f, 100f);
        long target = (long)Math.Round(total * (percentile / 100.0));
        target = Math.Clamp(target, 0, total - 1);
        long acc = 0;
        for (int i = 0; i < 256; i++)
        {
            acc += hist[i];
            if (acc > target)
            {
                return i;
            }
        }

        return 255;
    }

    private static int OtsuThreshold(ReadOnlySpan<long> hist, int pixelCount)
    {
        double sumAll = 0;
        for (int i = 0; i < 256; i++)
        {
            sumAll += i * hist[i];
        }

        double sumB = 0;
        long wB = 0;
        double maxVar = 0;
        int threshold = 127;
        for (int t = 0; t < 256; t++)
        {
            wB += hist[t];
            if (wB == 0)
            {
                continue;
            }

            long wF = pixelCount - wB;
            if (wF == 0)
            {
                break;
            }

            sumB += t * hist[t];
            double mB = sumB / wB;
            double mF = (sumAll - sumB) / wF;
            double between = wB * (double)wF * (mB - mF) * (mB - mF);
            if (between >= maxVar)
            {
                maxVar = between;
                threshold = t;
            }
        }

        return threshold;
    }
}
