using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace OCRTools.ImageSmartPreprocess.Analysis;

/// <summary>
/// 轻量灰度质量分析：单趟统计均值/方差，另一趟稀疏采样边缘能量，避免 OpenCV 依赖。
/// </summary>
public sealed class ImageQualityAnalyzer
{
    /// <summary>采样步长上限：大图自动稀疏采样以控 CPU。</summary>
    public int MaxAnalysisSide { get; init; } = 640;

    public int TargetSampleBudget { get; init; } = 120_000;

    public ImageQualityMetrics Analyze(Image<L8> gray)
    {
        if (gray.Width < 2 || gray.Height < 2)
        {
            return new ImageQualityMetrics(128f, 0f, 0f);
        }

        using var work = CloneForAnalysis(gray, out var step);
        return ComputeMetrics(work, step);
    }

    private Image<L8> CloneForAnalysis(Image<L8> source, out int step)
    {
        int maxSide = Math.Max(source.Width, source.Height);
        if (maxSide <= MaxAnalysisSide)
        {
            step = ComputeStep(source.Width, source.Height, TargetSampleBudget);
            return source.Clone();
        }

        double scale = MaxAnalysisSide / (double)maxSide;
        int w = Math.Max(2, (int)Math.Round(source.Width * scale));
        int h = Math.Max(2, (int)Math.Round(source.Height * scale));
        var clone = source.Clone(ctx => ctx.Resize(w, h, KnownResamplers.Lanczos3));
        step = ComputeStep(w, h, TargetSampleBudget);
        return clone;
    }

    private static int ComputeStep(int width, int height, int targetSamples)
    {
        int area = width * height;
        if (area <= targetSamples)
        {
            return 1;
        }

        double ratio = area / (double)targetSamples;
        return Math.Max(1, (int)Math.Round(Math.Sqrt(ratio)));
    }

    private static ImageQualityMetrics ComputeMetrics(Image<L8> gray, int step)
    {
        int w = gray.Width;
        int h = gray.Height;
        double sum = 0;
        long n = 0;
        gray.ProcessPixelRows(accessor =>
        {
            for (int y = 0; y < h; y += step)
            {
                var row = accessor.GetRowSpan(y);
                for (int x = 0; x < w; x += step)
                {
                    sum += row[x].PackedValue;
                    n++;
                }
            }
        });

        double mean = n > 0 ? sum / n : 128;
        double varAcc = 0;
        gray.ProcessPixelRows(accessor =>
        {
            for (int y = 0; y < h; y += step)
            {
                var row = accessor.GetRowSpan(y);
                for (int x = 0; x < w; x += step)
                {
                    double d = row[x].PackedValue - mean;
                    varAcc += d * d;
                }
            }
        });

        double std = n > 0 ? Math.Sqrt(varAcc / n) : 0;

        double edgeSum = 0;
        long edgeCount = 0;
        int edgeStep = Math.Max(step, 1);
        gray.ProcessPixelRows(accessor =>
        {
            for (int y = 1; y < h - 1; y += edgeStep)
            {
                var r0 = accessor.GetRowSpan(y - 1);
                var r1 = accessor.GetRowSpan(y);
                var r2 = accessor.GetRowSpan(y + 1);
                for (int x = 1; x < w - 1; x += edgeStep)
                {
                    int gx = Math.Abs(r1[x + 1].PackedValue - r1[x - 1].PackedValue);
                    int gy = Math.Abs(r2[x].PackedValue - r0[x].PackedValue);
                    edgeSum += gx + gy;
                    edgeCount++;
                }
            }
        });

        float edgeEnergy = edgeCount > 0 ? (float)(edgeSum / edgeCount) : 0f;
        return new ImageQualityMetrics((float)mean, (float)std, edgeEnergy);
    }
}
