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

public static class PdfCompressHistoryRecorder
{
    public static async Task TryRecordAsync(
        IReadOnlyList<PdfCompressItem> items,
        PdfCompressMode mode,
        long? customTargetSizeBytes,
        CancellationToken cancellationToken = default)
    {
        var repo = AppDataSession.HistoryRepository;
        if (repo is null || !AppSettings.Current.HistoryEnabled || items.Count == 0)
        {
            return;
        }

        try
        {
            var opId = Guid.NewGuid().ToString("N");
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            var completedItems = items.Where(i => i.IsCompleted).ToList();
            int successCount = completedItems.Count;
            int failedCount = items.Count(i => i.HasError);

            // 计算节省的总空间
            long totalSaved = completedItems.Sum(i => i.OriginalSize - i.CompressedSize);
            long totalOriginal = items.Sum(i => i.OriginalSize);

            // 构建模式标签
            string modeLabel = mode switch
            {
                PdfCompressMode.Light => "轻度压缩",
                PdfCompressMode.Standard => "标准压缩",
                PdfCompressMode.Deep => "深度压缩",
                PdfCompressMode.Custom => $"自定义({customTargetSizeBytes / 1024 / 1024}MB)",
                _ => "压缩"
            };

            string title = $"压缩 {items.Count} 个 PDF 文件 ({modeLabel})";
            if (totalSaved > 0)
            {
                var ratio = (int)((double)totalSaved / totalOriginal * 100);
                title += $" - 节省 {ratio}%";
            }

            var summaryPlain = string.Join("\n", items.Select(i => $"{i.DisplayName}: {i.OriginalSizeText} → {i.CompressedSizeText}"));
            if (summaryPlain.Length > 32000)
            {
                summaryPlain = summaryPlain[..32000];
            }

            var options = new
            {
                Mode = mode.ToString(),
                CustomTargetSizeBytes = customTargetSizeBytes,
                TotalOriginalSize = totalOriginal,
                TotalSaved = totalSaved
            };
            string resultJson = JsonSerializer.Serialize(options);

            var op = new OcrOperationInsert
            {
                Id = opId,
                CreatedAtUnixMs = now,
                ToolId = ToolIds.PdfCompress,
                ProviderId = ToolIds.PdfCompress,
                ProviderDisplayName = "PDF 压缩",
                EngineDetailJson = mode.ToString(),
                Title = title,
                SummaryPlain = summaryPlain,
                FileCount = items.Count,
                SuccessCount = successCount,
                FailedCount = failedCount,
                BatchStatus = OcrBatchRunStatus.Completed,
            };

            var files = new List<OcrOperationFileInsert>();

            // 确定是否复制源文件
            bool copySourceFiles = AppSettings.Current.HistorySourceFilePolicy == HistorySourceFilePolicy.Always;

            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var fileId = Guid.NewGuid().ToString("N");
                var baseRel = $"store/ocr/{opId}/{fileId}";
                var baseAbs = AppDataSession.AbsolutePathFromRelative(baseRel);
                Directory.CreateDirectory(baseAbs);

                // 写入中性灰 JPEG 占位缩略图
                var thumbRel = $"{baseRel}/thumb.jpg";
                var thumbAbs = AppDataSession.AbsolutePathFromRelative(thumbRel);
                await HistoryImageEncoding.WriteJpegMaxEdgeAsync(
                    GetPlaceholderJpeg(),
                    thumbAbs,
                    256,
                    70).ConfigureAwait(false);

                string fileStatus;
                string? fileResultJson = null;

                if (item.IsCompleted)
                {
                    fileStatus = OcrFileStatus.Succeeded;
                    var fileResult = new
                    {
                        OriginalSize = item.OriginalSize,
                        CompressedSize = item.CompressedSize,
                        CompressionRatio = item.CompressionRatioText,
                        CompressedFilePath = item.CompressedFilePath
                    };
                    fileResultJson = JsonSerializer.Serialize(fileResult);
                }
                else if (item.HasError)
                {
                    fileStatus = OcrFileStatus.Failed;
                }
                else
                {
                    fileStatus = OcrFileStatus.Cancelled;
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

            await repo.InsertOperationWithFilesAsync(op, files, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // 历史写入失败不影响主流程
        }
    }

    private static byte[]? _placeholderJpeg;

    private static byte[] GetPlaceholderJpeg()
    {
        if (_placeholderJpeg is not null) return _placeholderJpeg;
        _placeholderJpeg = SmartImageExport.CreateNeutralGrayJpeg(48, 70);
        return _placeholderJpeg;
    }
}
