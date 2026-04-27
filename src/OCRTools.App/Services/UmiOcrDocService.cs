using System;
using System.Threading;
using System.Threading.Tasks;
using OCRTools.OcrProviders;
using OCRTools_App.Models;

namespace OCRTools_App.Services;

/// <summary>
/// Umi-OCR 文档识别服务轻量级封装
/// 实际核心逻辑在 UmiOcrProvider 中实现
/// </summary>
public class UmiOcrDocService
{
    /// <summary>
    /// 将PDF转换为可搜索PDF
    /// </summary>
    /// <param name="inputPath">输入PDF路径</param>
    /// <param name="outputPath">输出PDF路径</param>
    /// <param name="format">输出格式: pdfLayered(双层) 或 pdfOneLayer(单层)</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="onStatusChanged">状态变更回调</param>
    public async Task ConvertToSearchablePdfAsync(
        string inputPath,
        string outputPath,
        string format,
        CancellationToken ct,
        Action<PdfToSearchableStatus>? onStatusChanged = null)
    {
        if (!App.OcrProviders.TryGet(OcrProviderId.UmiOcr, out var provider))
        {
            throw new InvalidOperationException("Umi-OCR 引擎未注册。");
        }

        if (provider is not UmiOcrProvider umiProvider)
        {
            throw new InvalidOperationException("Umi-OCR 引擎类型不匹配。");
        }

        // 创建进度回调，转换状态
        var progress = new Progress<(string Status, int CurrPage, int TotalPage)>(p =>
        {
            var status = p.Status switch
            {
                "上传中..." => PdfToSearchableStatus.Uploading,
                "识别中..." => PdfToSearchableStatus.Processing,
                "下载结果..." => PdfToSearchableStatus.Downloading,
                _ => PdfToSearchableStatus.Processing
            };
            onStatusChanged?.Invoke(status);
        });

        await umiProvider.ConvertPdfToSearchableAsync(inputPath, outputPath, format, progress, ct);
    }
}
