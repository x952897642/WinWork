using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OCRTools.Data.Ocr;
using OCRTools.ImageSmartPreprocess;
using OCRTools_App.Models;

namespace OCRTools_App.Services;

public static class PdfToSearchableHistoryRecorder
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
        IReadOnlyList<PdfToSearchableItem> items,
        string format,
        CancellationToken cancellationToken = default)
    {
        var repo = AppDataSession.HistoryRepository;
        if (repo is null || !AppSettings.Current.HistoryEnabled || items.Count == 0)
            return;

        try
        {
            var opId = Guid.NewGuid().ToString("N");
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            int successCount = items.Count(i => i.Status == PdfToSearchableStatus.Completed);
            int failedCount = items.Count(i => i.Status == PdfToSearchableStatus.Failed);
            bool hasCancelled = items.Any(i => i.Status == PdfToSearchableStatus.Cancelled);

            string formatLabel = format switch
            {
                "pdfLayered" => "分层可搜索PDF",
                "pdfOneLayer" => "单层文本PDF",
                _ => "可搜索PDF"
            };
            string title = $"转换了 {items.Count} 个 PDF 文件（{formatLabel}）";

            var summaryPlain = string.Join("\n", items.Select(i => $"{i.FileName}: {i.Status switch
            {
                PdfToSearchableStatus.Completed => "完成",
                PdfToSearchableStatus.Failed => $"失败: {i.ErrorMessage}",
                PdfToSearchableStatus.Cancelled => "已取消",
                _ => "未知"
            }}"));
            if (summaryPlain.Length > 32000)
                summaryPlain = summaryPlain[..32000];

            var options = new
            {
                Format = format
            };
            string resultJson = JsonSerializer.Serialize(options);

            // 确定是否复制源文件副本
            bool copySourceFiles = AppSettings.Current.HistorySourceFilePolicy == HistorySourceFilePolicy.Always;

            var op = new OcrOperationInsert
            {
                Id = opId,
                CreatedAtUnixMs = now,
                ToolId = ToolIds.PdfToSearchable,
                ProviderId = ToolIds.PdfToSearchable,
                ProviderDisplayName = "PDF 可搜索化",
                EngineDetailJson = format,
                Title = title,
                SummaryPlain = summaryPlain,
                FileCount = items.Count,
                SuccessCount = successCount,
                FailedCount = failedCount,
                BatchStatus = hasCancelled ? OcrBatchRunStatus.Cancelled : OcrBatchRunStatus.Completed,
            };

            var files = new List<OcrOperationFileInsert>();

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

                if (item.Status == PdfToSearchableStatus.Completed)
                {
                    fileStatus = OcrFileStatus.Succeeded;
                    fileResultJson = resultJson;

                    // 写入中性灰占位缩略图
                    await HistoryImageEncoding.WriteJpegMaxEdgeAsync(
                        GetPlaceholderJpeg(), thumbAbs, ThumbMaxEdge, 70).ConfigureAwait(false);
                }
                else if (item.Status == PdfToSearchableStatus.Failed)
                {
                    fileStatus = OcrFileStatus.Failed;

                    // 失败文件写入中性灰占位缩略图
                    await HistoryImageEncoding.WriteJpegMaxEdgeAsync(
                        GetPlaceholderJpeg(), thumbAbs, ThumbMaxEdge, 70).ConfigureAwait(false);
                }
                else
                {
                    fileStatus = OcrFileStatus.Cancelled;

                    // 取消文件写入中性灰占位缩略图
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
                    DisplayName = item.FileName,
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

            await repo.InsertOperationWithFilesAsync(op, files, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // 历史写入失败不影响主流程
        }
    }
}
