using OCRTools.ImageSmartPreprocess;

namespace OCRTools_App.Services;

/// <summary>
/// 单图页：<see cref="OcrImagePreprocessOptions"/> → <see cref="LabImagePreprocessor"/> 显式步骤（试验场）。
/// </summary>
public static class OcrImagePreprocessor
{
    /// <summary>
    /// 按选项生成供 OCR 使用的 PNG 字节；<see cref="OcrImagePreprocessOptions.HasWork"/> 为 false 时返回传入引用（不复制）。
    /// </summary>
    public static byte[] PrepareForOcr(byte[] imageBytes, OcrImagePreprocessOptions options)
    {
        if (!options.HasWork || imageBytes.Length == 0)
        {
            return imageBytes;
        }

        var lab = new LabPreprocessOptions
        {
            TrimMargins = options.TrimMargins,
            NormalizeLongEdge = options.NormalizeLongEdge,
            Deskew = options.Deskew,
            HistogramContrast = options.ContrastClahe,
            Denoise = options.Denoise,
            Binarize = options.Binarize,
        };

        var result = LabImagePreprocessor.Prepare(imageBytes, lab);
        return result.Success ? result.ImageBytes : imageBytes;
    }
}
