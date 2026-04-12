using System.Diagnostics;
using OCRTools.ImageSmartPreprocess.Processing;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace OCRTools.ImageSmartPreprocess;

/// <summary>
/// 单图试验场：仅按开关执行对应步骤，不做质量分析与自适应规划。智能批量请用 <see cref="SmartImagePreprocessor"/>。
/// </summary>
public static class LabImagePreprocessor
{
    /// <summary>与 <see cref="SmartImagePreprocessor.PipelineRevision"/> 独立递增，供单图页缓存失效。</summary>
    public const string PipelineRevision = "1";

    public static LabPreprocessResult Prepare(ReadOnlySpan<byte> imageBytes, LabPreprocessOptions options)
    {
        if (imageBytes.Length == 0)
        {
            return new LabPreprocessResult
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

            DeskewProcessor.TryDeskew(rgba, options.Deskew, SmartPreprocessProfile.Interactive);
            RgbImageHelpers.FlattenAlphaToWhite(rgba);

            bool needGray = options.HistogramContrast || options.Denoise || options.Binarize;
            if (!needGray)
            {
                using var ms = new MemoryStream();
                rgba.SaveAsPng(ms);
                return new LabPreprocessResult { Success = true, ImageBytes = ms.ToArray() };
            }

            using var gray = rgba.CloneAs<L8>();
            if (options.HistogramContrast)
            {
                L8ImageTransforms.HistogramStretchInPlace(gray, options.StretchLowPercentile, options.StretchHighPercentile);
            }

            if (options.Denoise)
            {
                L8ImageTransforms.GaussianBlurInPlace(gray, options.DenoiseSigma);
            }

            if (options.Binarize)
            {
                L8ImageTransforms.OtsuBinarizeInPlace(gray);
            }

            var png = L8ImageTransforms.EncodeAsRgbPng(gray);
            return new LabPreprocessResult { Success = true, ImageBytes = png };
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"LabImagePreprocessor: {ex}");
            return new LabPreprocessResult
            {
                Success = false,
                ImageBytes = Array.Empty<byte>(),
                Error = ex.Message,
            };
        }
    }
}

/// <summary>单图显式预处理参数（与 UI 勾选项一一对应，不含「智能」侧写）。</summary>
public sealed class LabPreprocessOptions
{
    public bool TrimMargins { get; init; }

    public bool NormalizeLongEdge { get; init; }

    public bool Deskew { get; init; }

    /// <summary>勾选时执行固定分位灰度拉伸（界面文案仍可能写作 CLAHE）。</summary>
    public bool HistogramContrast { get; init; }

    public bool Denoise { get; init; }

    public bool Binarize { get; init; }

    public int MinLongEdgePixels { get; init; } = 720;

    public int MaxLongEdgePixels { get; init; } = 2048;

    public float DenoiseSigma { get; init; } = 0.65f;

    public float StretchLowPercentile { get; init; } = 2f;

    public float StretchHighPercentile { get; init; } = 98f;
}

public sealed class LabPreprocessResult
{
    public bool Success { get; init; }

    public byte[] ImageBytes { get; init; } = Array.Empty<byte>();

    public string? Error { get; init; }
}
