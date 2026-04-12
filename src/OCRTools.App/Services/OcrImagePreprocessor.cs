using OCRTools.ImageSmartPreprocess;

namespace OCRTools_App.Services;

/// <summary>
/// 与历史代码兼容的入口：<see cref="OcrImagePreprocessOptions"/> → ImageSharp 智能管线。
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

        var smart = SmartPreprocessOptionsMapper.FromUiOptions(options, SmartPreprocessProfile.Interactive);
        return OcrSmartImagePreprocessor.PrepareForOcr(imageBytes, smart);
    }
}
