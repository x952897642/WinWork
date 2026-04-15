using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OCRTools.Data.Ocr;
using OCRTools.ImageSmartPreprocess;
using OCRTools_App.Models;

namespace OCRTools_App.Services;

public static class PdfHistoryRecorder
{
    public static async Task TryRecordAsync(
        IReadOnlyList<PdfMergeItem> items,
        int totalPageCount,
        bool copySourceFiles,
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

            var summaryParts = items.Select(i => i.DisplayName);
            var summaryPlain = string.Join("\n", summaryParts);
            if (summaryPlain.Length > 32000)
            {
                summaryPlain = summaryPlain[..32000];
            }

            var op = new OcrOperationInsert
            {
                Id = opId,
                CreatedAtUnixMs = now,
                ToolId = ToolIds.PdfMerge,
                ProviderId = ToolIds.PdfMerge,
                ProviderDisplayName = "PDF 合并",
                EngineDetailJson = null,
                Title = $"合并了 {items.Count} 个 PDF 文件",
                SummaryPlain = summaryPlain,
                FileCount = items.Count,
                SuccessCount = items.Count,
                FailedCount = 0,
                BatchStatus = OcrBatchRunStatus.Completed,
            };

            var files = new List<OcrOperationFileInsert>();
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var fileId = Guid.NewGuid().ToString("N");
                var baseRel = $"store/ocr/{opId}/{fileId}";
                var baseAbs = AppDataSession.AbsolutePathFromRelative(baseRel);
                Directory.CreateDirectory(baseAbs);

                // 写入中性灰 JPEG 占位缩略图（PDF 无图像预览）
                var thumbRel = $"{baseRel}/thumb.jpg";
                var thumbAbs = AppDataSession.AbsolutePathFromRelative(thumbRel);
                await HistoryImageEncoding.WriteJpegMaxEdgeAsync(
                    GetPlaceholderJpeg(),
                    thumbAbs,
                    256,
                    70).ConfigureAwait(false);

                string? sourceStoredRelative = null;
                if (copySourceFiles && File.Exists(item.FilePath))
                {
                    var destName = "source.pdf";
                    var destAbs = Path.Combine(baseAbs, destName);
                    File.Copy(item.FilePath, destAbs, overwrite: true);
                    sourceStoredRelative = $"{baseRel}/{destName}";
                }

                files.Add(new OcrOperationFileInsert
                {
                    Id = fileId,
                    OperationId = opId,
                    SortOrder = i,
                    DisplayName = item.DisplayName,
                    Status = OcrFileStatus.Succeeded,
                    ErrorMessage = null,
                    ResultPlain = null,
                    ResultJson = null,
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
