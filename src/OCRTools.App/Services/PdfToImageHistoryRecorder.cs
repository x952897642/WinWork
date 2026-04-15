using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using OCRTools.Data.Ocr;
using OCRTools.ImageSmartPreprocess;
using OCRTools_App.Models;

namespace OCRTools_App.Services;

public static class PdfToImageHistoryRecorder
{
    private const int ThumbMaxEdge = 256;

    private static byte[]? _placeholderJpeg;

    private static byte[] GetPlaceholderJpeg()
    {
        if (_placeholderJpeg is not null) return _placeholderJpeg;
        _placeholderJpeg = SmartImageExport.CreateNeutralGrayJpeg(48, 70);
        return _placeholderJpeg;
    }

    public static async Task TryRecordAsync(
        IReadOnlyList<PdfToImageItem> items,
        ConversionOptions options,
        PdfToImageService service)
    {
        var repo = AppDataSession.HistoryRepository;
        if (repo is null || !AppSettings.Current.HistoryEnabled || items.Count == 0)
            return;

        try
        {
            var opId = Guid.NewGuid().ToString("N");
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            int successCount = items.Count(i => i.Status == PdfToImageItemStatus.Succeeded);
            int failedCount  = items.Count(i => i.Status == PdfToImageItemStatus.Failed);
            bool hasCancelled = items.Any(i => i.Status == PdfToImageItemStatus.Cancelled);

            string formatLabel = options.Format switch
            {
                ImageOutputFormat.Png => "PNG",
                ImageOutputFormat.Bmp => "BMP",
                _                    => "JPG",
            };
            string title = $"转换了 {items.Count} 个 PDF 文件（{formatLabel}, {options.Dpi}dpi）";

            var summaryPlain = string.Join("\n", items.Select(i => i.DisplayName));
            if (summaryPlain.Length > 32000)
                summaryPlain = summaryPlain[..32000];

            string resultJson = JsonSerializer.Serialize(options);

            // 确定是否复制源文件副本
            bool copySourceFiles = AppSettings.Current.HistorySourceFilePolicy == HistorySourceFilePolicy.Always;

            // 渲染首个成功文件的首页缩略图
            byte[]? firstSuccessThumb = null;
            var firstSuccessItem = items.FirstOrDefault(i => i.Status == PdfToImageItemStatus.Succeeded);
            if (firstSuccessItem is not null)
            {
                try
                {
                    var rendered = await service.RenderThumbnailAsync(firstSuccessItem.FilePath).ConfigureAwait(false);
                    firstSuccessThumb = rendered;
                }
                catch
                {
                    // 缩略图渲染失败，回退到占位图
                }
            }

            var op = new OcrOperationInsert
            {
                Id = opId,
                CreatedAtUnixMs = now,
                ToolId = ToolIds.PdfToImage,
                ProviderId = ToolIds.PdfToImage,
                ProviderDisplayName = "PDF 转图片",
                EngineDetailJson = null,
                Title = title,
                SummaryPlain = summaryPlain,
                FileCount = items.Count,
                SuccessCount = successCount,
                FailedCount = failedCount,
                BatchStatus = hasCancelled ? OcrBatchRunStatus.Cancelled : OcrBatchRunStatus.Completed,
            };

            var files = new List<OcrOperationFileInsert>();
            bool firstSuccessThumbWritten = false;

            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var fileId = Guid.NewGuid().ToString("N");
                var baseRel = $"store/ocr/{opId}/{fileId}";
                var baseAbs = AppDataSession.AbsolutePathFromRelative(baseRel);
                Directory.CreateDirectory(baseAbs);

                var thumbRel = $"{baseRel}/thumb.jpg";
                var thumbAbs = AppDataSession.AbsolutePathFromRelative(thumbRel);

                string fileStatus;
                string? fileResultJson = null;

                if (item.Status == PdfToImageItemStatus.Succeeded)
                {
                    fileStatus = OcrFileStatus.Succeeded;
                    fileResultJson = resultJson;

                    // 首个成功文件写入真实缩略图，其余成功文件也写入缩略图（或占位）
                    byte[] thumbBytes;
                    if (!firstSuccessThumbWritten && firstSuccessThumb is not null)
                    {
                        thumbBytes = firstSuccessThumb;
                        firstSuccessThumbWritten = true;
                    }
                    else
                    {
                        // 尝试为每个成功文件渲染缩略图
                        byte[]? rendered = null;
                        try
                        {
                            rendered = await service.RenderThumbnailAsync(item.FilePath).ConfigureAwait(false);
                        }
                        catch { }
                        thumbBytes = rendered ?? GetPlaceholderJpeg();
                    }

                    await HistoryImageEncoding.WriteJpegMaxEdgeAsync(
                        thumbBytes, thumbAbs, ThumbMaxEdge, 75).ConfigureAwait(false);
                }
                else
                {
                    fileStatus = item.Status == PdfToImageItemStatus.Failed
                        ? OcrFileStatus.Failed
                        : OcrFileStatus.Cancelled;

                    // 失败/取消文件写入中性灰占位缩略图
                    await HistoryImageEncoding.WriteJpegMaxEdgeAsync(
                        GetPlaceholderJpeg(), thumbAbs, ThumbMaxEdge, 70).ConfigureAwait(false);
                }

                string? sourceStoredRelative = null;
                if (copySourceFiles && File.Exists(item.FilePath))
                {
                    try
                    {
                        var destName = "source.pdf";
                        var destAbs = Path.Combine(baseAbs, destName);
                        File.Copy(item.FilePath, destAbs, overwrite: true);
                        sourceStoredRelative = $"{baseRel}/{destName}";
                    }
                    catch
                    {
                        // 复制失败静默忽略
                    }
                }

                files.Add(new OcrOperationFileInsert
                {
                    Id = fileId,
                    OperationId = opId,
                    SortOrder = i,
                    DisplayName = item.DisplayName,
                    Status = fileStatus,
                    ErrorMessage = item.ErrorMessage,
                    ResultPlain = null,
                    ResultJson = fileResultJson,
                    ThumbRelativePath = thumbRel,
                    OcrImageRelativePath = null,
                    SourceOriginalPath = item.FilePath,
                    SourceStoredRelativePath = sourceStoredRelative,
                });
            }

            await repo.InsertOperationWithFilesAsync(op, files).ConfigureAwait(false);
        }
        catch
        {
            // 历史写入失败不影响主流程（Requirement 9.8）
        }
    }
}
