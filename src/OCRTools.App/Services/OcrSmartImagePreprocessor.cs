using OCRTools.ImageSmartPreprocess;

namespace OCRTools_App.Services;

/// <summary>
/// 基于 ImageSharp 的智能预处理（质量分析 + 可插拔规则）。未传 <see cref="SmartPreprocessOptions"/> 时默认使用批量预设。
/// </summary>
public static class OcrSmartImagePreprocessor
{
    /// <summary>失败时返回原始字节，避免阻断 OCR。</summary>
    public static byte[] PrepareForOcr(byte[] imageBytes, SmartPreprocessOptions? options = null)
    {
        if (imageBytes.Length == 0)
        {
            return imageBytes;
        }

        var result = SmartImagePreprocessor.Prepare(imageBytes, options ?? SmartPreprocessOptions.ForBatch());
        return result.Success ? result.ImageBytes : imageBytes;
    }
}
