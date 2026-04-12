using System.Diagnostics;
using OCRTools.ImageSmartPreprocess.Analysis;
using OCRTools.ImageSmartPreprocess.Planning;
using OCRTools.ImageSmartPreprocess.Processing;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace OCRTools.ImageSmartPreprocess;

/// <summary>
/// 入口：解码 → 结构步骤（裁边/长边/纠偏）→ 灰度 → 质量分析 → 规则规划 → 像素域处理链 → RGB PNG。
/// </summary>
public static class SmartImagePreprocessor
{
    /// <summary>单图缓存指纹等变更时递增，用于应用侧失效预处理缓存。</summary>
    public const string PipelineRevision = "3";

    public static SmartPreprocessResult Prepare(ReadOnlySpan<byte> imageBytes, SmartPreprocessOptions? options = null)
    {
        options ??= SmartPreprocessOptions.Default;
        if (imageBytes.Length == 0)
        {
            return new SmartPreprocessResult
            {
                Success = false,
                ImageBytes = Array.Empty<byte>(),
                Error = "empty input",
            };
        }

        try
        {
            using var rgba = Image.Load<Rgba32>(imageBytes);
            RgbImageHelpers.FlattenAlphaToWhite(rgba);

            if (options.TrimMargins)
            {
                MarginTrimmer.TryTrimNearWhiteMargins(rgba);
            }

            if (options.NormalizeLongEdge)
            {
                RgbImageHelpers.ResizeLongEdgeInPlace(rgba, options.MinLongEdgePixels, options.MaxLongEdgePixels);
            }

            DeskewProcessor.TryDeskew(rgba, options.Deskew, options.Profile);
            RgbImageHelpers.FlattenAlphaToWhite(rgba);

            using var gray = rgba.CloneAs<L8>();
            var analyzer = new ImageQualityAnalyzer
            {
                MaxAnalysisSide = options.MaxAnalysisSide,
                TargetSampleBudget = options.AnalysisTargetSamples,
            };
            var metrics = analyzer.Analyze(gray);

            var plan = SmartPreprocessPlanner.Build(metrics, options);
            ApplyPlan(gray, plan, options);

            var png = L8ImageTransforms.EncodeAsRgbPng(gray);
            return new SmartPreprocessResult
            {
                Success = true,
                ImageBytes = png,
                Metrics = metrics,
                Trace = plan.Trace.ToArray(),
            };
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"SmartImagePreprocessor: {ex}");
            return new SmartPreprocessResult
            {
                Success = false,
                ImageBytes = Array.Empty<byte>(),
                Metrics = default,
                Error = ex.Message,
            };
        }
    }

    private static void ApplyPlan(Image<L8> gray, SmartPreprocessPlan plan, SmartPreprocessOptions options)
    {
        if (plan.Brighten && plan.BrightenDelta > 0)
        {
            L8ImageTransforms.BrightenInPlace(gray, plan.BrightenDelta);
        }

        if (plan.HistogramStretch)
        {
            L8ImageTransforms.HistogramStretchInPlace(gray, plan.StretchLowPercentile, plan.StretchHighPercentile);
        }

        if (plan.LightSharpen)
        {
            L8ImageTransforms.GaussianSharpenInPlace(gray, plan.SharpenSigma);
        }

        if (options.PostDenoiseGaussian)
        {
            L8ImageTransforms.GaussianBlurInPlace(gray, options.PostDenoiseSigma);
        }

        if (plan.BinarizeOtsu)
        {
            L8ImageTransforms.OtsuBinarizeInPlace(gray);
        }
    }
}
