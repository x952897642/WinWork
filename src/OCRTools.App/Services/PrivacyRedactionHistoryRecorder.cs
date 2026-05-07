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

public static class PrivacyRedactionHistoryRecorder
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
        IReadOnlyList<PrivacyRedactionItem> items,
        List<RedactionOption> selectedOptions,
        CancellationToken cancellationToken = default)
    {
        var repo = AppDataSession.HistoryRepository;
        if (repo is null || !AppSettings.Current.HistoryEnabled || items.Count == 0)
            return;

        try
        {
            var opId = Guid.NewGuid().ToString("N");
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            int successCount = items.Count(i => i.Status == PrivacyRedactionStatus.Completed);
            int failedCount = items.Count(i => i.Status == PrivacyRedactionStatus.Failed);
            bool hasCancelled = items.Any(i => i.Status == PrivacyRedactionStatus.Cancelled);
            int totalRedactions = items.Sum(i => i.RedactionCount);

            var selectedTypeNames = selectedOptions
                .Where(o => o.IsSelected)
                .Select(o => o.DisplayName)
                .ToList();

            string typesLabel = selectedTypeNames.Count > 0
                ? string.Join(", ", selectedTypeNames)
                : "Privacy Redaction";

            string title = $"[{ToolIds.PrivacyRedaction}] {items.Count} files · {typesLabel}";
            if (totalRedactions > 0)
            {
                title += $" · {totalRedactions} redacted";
            }

            var summaryPlain = string.Join("\n", items.Select(i =>
            {
                var status = i.Status switch
                {
                    PrivacyRedactionStatus.Completed => i.RedactionCount > 0
                        ? AppResources.Format("Code_PrivacyRedaction_HistoryCompletedWithCount", i.RedactionCount)
                        : AppResources.Get("Code_PrivacyRedaction_HistoryCompleted"),
                    PrivacyRedactionStatus.Failed => AppResources.Format("Code_PrivacyRedaction_HistoryFailed", i.ErrorMessage ?? ""),
                    PrivacyRedactionStatus.Cancelled => AppResources.Get("Code_PrivacyRedaction_HistoryCancelled"),
                    _ => AppResources.Get("Code_PrivacyRedaction_HistoryUnknown")
                };
                return $"{i.FileName}: {status}";
            }));

            if (summaryPlain.Length > 32000)
                summaryPlain = summaryPlain[..32000];

            var options = new
            {
                SelectedTypes = selectedTypeNames,
                TotalRedactions = totalRedactions
            };
            string resultJson = JsonSerializer.Serialize(options);

            bool copySourceFiles = AppSettings.Current.HistorySourceFilePolicy == HistorySourceFilePolicy.Always;

            var op = new OcrOperationInsert
            {
                Id = opId,
                CreatedAtUnixMs = now,
                ToolId = ToolIds.PrivacyRedaction,
                ProviderId = ToolIds.PrivacyRedaction,
                ProviderDisplayName = "Privacy Redaction",
                EngineDetailJson = string.Join(", ", selectedTypeNames),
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

                if (item.Status == PrivacyRedactionStatus.Completed)
                {
                    fileStatus = OcrFileStatus.Succeeded;
                    var fileResult = new
                    {
                        RedactionCount = item.RedactionCount,
                        OutputPath = item.OutputPath
                    };
                    fileResultJson = JsonSerializer.Serialize(fileResult);

                    await HistoryImageEncoding.WriteJpegMaxEdgeAsync(
                        GetPlaceholderJpeg(), thumbAbs, ThumbMaxEdge, 70).ConfigureAwait(false);
                }
                else if (item.Status == PrivacyRedactionStatus.Failed)
                {
                    fileStatus = OcrFileStatus.Failed;
                    await HistoryImageEncoding.WriteJpegMaxEdgeAsync(
                        GetPlaceholderJpeg(), thumbAbs, ThumbMaxEdge, 70).ConfigureAwait(false);
                }
                else
                {
                    fileStatus = OcrFileStatus.Cancelled;
                    await HistoryImageEncoding.WriteJpegMaxEdgeAsync(
                        GetPlaceholderJpeg(), thumbAbs, ThumbMaxEdge, 70).ConfigureAwait(false);
                }

                string? sourceStoredRelative = null;
                if (copySourceFiles && File.Exists(item.FilePath))
                {
                    try
                    {
                        var ext = Path.GetExtension(item.FilePath).ToLowerInvariant();
                        var destName = ext == ".pdf" ? "source.pdf" : "source" + ext;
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
