using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OCRTools.ImageSmartPreprocess;
using OCRTools.Data.Ocr;
using OCRTools.OcrProviders;
using OCRTools_App.Models;

namespace OCRTools_App.Services;

public static class OcrHistoryRecorder
{
    private const int ThumbMaxEdge = 256;
    private const int OcrJpegMaxEdge = 2048;

    private static byte[]? _placeholderJpeg;

    private static byte[] GetPlaceholderJpeg()
    {
        if (_placeholderJpeg is not null)
        {
            return _placeholderJpeg;
        }

        _placeholderJpeg = SmartImageExport.CreateNeutralGrayJpeg(48, 70);
        return _placeholderJpeg;
    }

    public static async Task TryRecordSingleImageAsync(
        string title,
        string toolId,
        string providerSettingsId,
        string providerDisplayName,
        OcrResult result,
        byte[] ocrImageBytes,
        string? sourceOriginalPath,
        bool copySourceFile,
        string? engineDetailJson,
        CancellationToken cancellationToken = default)
    {
        var repo = AppDataSession.HistoryRepository;
        if (repo is null || !AppSettings.Current.HistoryEnabled)
        {
            return;
        }

        try
        {
            var opId = Guid.NewGuid().ToString("N");
            var fileId = Guid.NewGuid().ToString("N");
            var baseRel = $"store/ocr/{opId}/{fileId}";
            var baseAbs = AppDataSession.AbsolutePathFromRelative(baseRel);

            Directory.CreateDirectory(baseAbs);

            var thumbRel = $"{baseRel}/thumb.jpg";
            var ocrRel = $"{baseRel}/ocr.jpg";
            await HistoryImageEncoding.WriteJpegMaxEdgeAsync(
                ocrImageBytes,
                AppDataSession.AbsolutePathFromRelative(thumbRel),
                ThumbMaxEdge,
                75).ConfigureAwait(false);
            await HistoryImageEncoding.WriteJpegMaxEdgeAsync(
                ocrImageBytes,
                AppDataSession.AbsolutePathFromRelative(ocrRel),
                OcrJpegMaxEdge,
                88).ConfigureAwait(false);

            string? sourceStoredRelative = null;
            if (copySourceFile && !string.IsNullOrEmpty(sourceOriginalPath) && File.Exists(sourceOriginalPath))
            {
                var ext = Path.GetExtension(sourceOriginalPath);
                if (string.IsNullOrEmpty(ext))
                {
                    ext = ".bin";
                }

                var destName = "source" + ext;
                var destAbs = Path.Combine(baseAbs, destName);
                File.Copy(sourceOriginalPath, destAbs, overwrite: true);
                sourceStoredRelative = $"{baseRel}/{destName}";
            }

            var plain = result.Text ?? string.Empty;
            var resultJson = OcrPersistMapper.ToResultJson(result);
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            var op = new OcrOperationInsert
            {
                Id = opId,
                CreatedAtUnixMs = now,
                ToolId = toolId,
                ProviderId = providerSettingsId,
                ProviderDisplayName = providerDisplayName,
                EngineDetailJson = engineDetailJson,
                Title = title,
                SummaryPlain = plain.Length > 32000 ? plain[..32000] : plain,
                FileCount = 1,
                SuccessCount = 1,
                FailedCount = 0,
                BatchStatus = OcrBatchRunStatus.Completed,
            };

            var file = new OcrOperationFileInsert
            {
                Id = fileId,
                OperationId = opId,
                SortOrder = 0,
                DisplayName = title,
                Status = OcrFileStatus.Succeeded,
                ErrorMessage = null,
                ResultPlain = plain,
                ResultJson = resultJson,
                ThumbRelativePath = thumbRel,
                OcrImageRelativePath = ocrRel,
                SourceOriginalPath = sourceOriginalPath,
                SourceStoredRelativePath = sourceStoredRelative,
            };

            await repo.InsertOperationWithFilesAsync(op, new[] { file }, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // 历史写入失败不影响主流程
        }
    }

    public static async Task TryRecordBatchAsync(
        IReadOnlyList<BatchOcrItem> itemsFromRun,
        string providerSettingsId,
        string providerDisplayName,
        bool copySourceFiles,
        bool runWasCancelled,
        string? engineDetailJson,
        CancellationToken cancellationToken = default)
    {
        var repo = AppDataSession.HistoryRepository;
        if (repo is null || !AppSettings.Current.HistoryEnabled || itemsFromRun.Count == 0)
        {
            return;
        }

        try
        {
            var opId = Guid.NewGuid().ToString("N");
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var success = itemsFromRun.Count(i => i.Status == BatchItemStatus.Succeeded);
            var failed = itemsFromRun.Count(i => i.Status is BatchItemStatus.Failed or BatchItemStatus.Cancelled or BatchItemStatus.Pending);

            var title = AppResources.Format("History_BatchTitleFmt", itemsFromRun.Count, success);

            var summaryParts = new List<string>();
            foreach (var item in itemsFromRun)
            {
                if (item.Status == BatchItemStatus.Succeeded && item.Result is { Text: { Length: > 0 } t })
                {
                    summaryParts.Add(t);
                }
            }

            var summaryPlain = string.Join("\n\n", summaryParts);
            if (summaryPlain.Length > 32000)
            {
                summaryPlain = summaryPlain[..32000];
            }

            var op = new OcrOperationInsert
            {
                Id = opId,
                CreatedAtUnixMs = now,
                ToolId = ToolIds.BatchOcr,
                ProviderId = providerSettingsId,
                ProviderDisplayName = providerDisplayName,
                EngineDetailJson = engineDetailJson,
                Title = title,
                SummaryPlain = string.IsNullOrEmpty(summaryPlain) ? title : summaryPlain,
                FileCount = itemsFromRun.Count,
                SuccessCount = success,
                FailedCount = failed,
                BatchStatus = runWasCancelled ? OcrBatchRunStatus.Cancelled : OcrBatchRunStatus.Completed,
            };

            var files = new List<OcrOperationFileInsert>();
            var order = 0;
            foreach (var item in itemsFromRun)
            {
                var fileId = Guid.NewGuid().ToString("N");
                var baseRel = $"store/ocr/{opId}/{fileId}";
                var baseAbs = AppDataSession.AbsolutePathFromRelative(baseRel);
                Directory.CreateDirectory(baseAbs);

                var thumbRel = $"{baseRel}/thumb.jpg";
                string? ocrRel = null;
                string? resultJson = null;
                string? resultPlain = null;
                string? err = item.ErrorMessage;
                var status = MapBatchItemStatus(item.Status);

                try
                {
                    byte[]? raw = null;
                    try
                    {
                        raw = await File.ReadAllBytesAsync(item.File.Path, cancellationToken).ConfigureAwait(false);
                    }
                    catch
                    {
                        raw = null;
                    }

                    var thumbBytes = raw is { Length: > 0 } ? raw : GetPlaceholderJpeg();
                    await HistoryImageEncoding.WriteJpegMaxEdgeAsync(
                        thumbBytes,
                        AppDataSession.AbsolutePathFromRelative(thumbRel),
                        ThumbMaxEdge,
                        70).ConfigureAwait(false);

                    if (item.Status == BatchItemStatus.Succeeded && item.Result is { } r)
                    {
                        var prepared = OcrSmartImagePreprocessor.PrepareForOcr(raw ?? Array.Empty<byte>());
                        ocrRel = $"{baseRel}/ocr.jpg";
                        await HistoryImageEncoding.WriteJpegMaxEdgeAsync(
                            prepared,
                            AppDataSession.AbsolutePathFromRelative(ocrRel),
                            OcrJpegMaxEdge,
                            88).ConfigureAwait(false);
                        resultJson = OcrPersistMapper.ToResultJson(r);
                        resultPlain = r.Text ?? string.Empty;
                    }

                    string? sourceStoredRelative = null;
                    if (copySourceFiles && File.Exists(item.File.Path))
                    {
                        var ext = Path.GetExtension(item.File.Path);
                        if (string.IsNullOrEmpty(ext))
                        {
                            ext = ".bin";
                        }

                        var destName = "source" + ext;
                        File.Copy(item.File.Path, Path.Combine(baseAbs, destName), overwrite: true);
                        sourceStoredRelative = $"{baseRel}/{destName}";
                    }

                    files.Add(new OcrOperationFileInsert
                    {
                        Id = fileId,
                        OperationId = opId,
                        SortOrder = order++,
                        DisplayName = item.DisplayName,
                        Status = status,
                        ErrorMessage = err,
                        ResultPlain = resultPlain,
                        ResultJson = resultJson,
                        ThumbRelativePath = thumbRel,
                        OcrImageRelativePath = ocrRel,
                        SourceOriginalPath = item.File.Path,
                        SourceStoredRelativePath = sourceStoredRelative,
                    });
                }
                catch
                {
                    files.Add(new OcrOperationFileInsert
                    {
                        Id = fileId,
                        OperationId = opId,
                        SortOrder = order++,
                        DisplayName = item.DisplayName,
                        Status = status,
                        ErrorMessage = err,
                        ResultPlain = resultPlain,
                        ResultJson = resultJson,
                        ThumbRelativePath = thumbRel,
                        OcrImageRelativePath = ocrRel,
                        SourceOriginalPath = item.File.Path,
                        SourceStoredRelativePath = null,
                    });
                }
            }

            await repo.InsertOperationWithFilesAsync(op, files, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // ignore
        }
    }

    public static async Task TryRecordInvoiceBatchAsync(
        IReadOnlyList<InvoiceBatchItem> itemsFromRun,
        string providerSettingsId,
        string providerDisplayName,
        string? templateId,
        string? templateName,
        bool copySourceFiles,
        bool runWasCancelled,
        string? engineDetailJson,
        CancellationToken cancellationToken = default)
    {
        var repo = AppDataSession.HistoryRepository;
        if (repo is null || !AppSettings.Current.HistoryEnabled || itemsFromRun.Count == 0)
        {
            return;
        }

        try
        {
            var opId = Guid.NewGuid().ToString("N");
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var success = itemsFromRun.Count(i => i.Status == BatchItemStatus.Succeeded);
            var failed = itemsFromRun.Count(i => i.Status is BatchItemStatus.Failed or BatchItemStatus.Cancelled or BatchItemStatus.Pending);

            var title = $"发票批量（{itemsFromRun.Count}，成功 {success}）";
            var summaryParts = new List<string>();
            foreach (var item in itemsFromRun)
            {
                if (item.Status == BatchItemStatus.Succeeded && item.Fields.Count > 0)
                {
                    var line = string.Join("；", item.Fields.Where(f => f.FieldKey != "_fulltext").Select(f => $"{f.DisplayName}:{f.Value}".Trim()));
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        summaryParts.Add($"{item.DisplayName}：{line}");
                    }
                }
            }

            var summaryPlain = string.Join("\n", summaryParts);
            if (summaryPlain.Length > 32000)
            {
                summaryPlain = summaryPlain[..32000];
            }

            // 将模板信息写入 EngineDetailJson（不改历史表结构）
            var detail = engineDetailJson;
            try
            {
                var extra = System.Text.Json.JsonSerializer.Serialize(new
                {
                    templateId,
                    templateName,
                });
                detail = string.IsNullOrWhiteSpace(detail) ? extra : detail;
            }
            catch
            {
                // ignore
            }

            var op = new OcrOperationInsert
            {
                Id = opId,
                CreatedAtUnixMs = now,
                ToolId = ToolIds.InvoiceBatchOcr,
                ProviderId = providerSettingsId,
                ProviderDisplayName = providerDisplayName,
                EngineDetailJson = detail,
                Title = title,
                SummaryPlain = string.IsNullOrEmpty(summaryPlain) ? title : summaryPlain,
                FileCount = itemsFromRun.Count,
                SuccessCount = success,
                FailedCount = failed,
                BatchStatus = runWasCancelled ? OcrBatchRunStatus.Cancelled : OcrBatchRunStatus.Completed,
            };

            var files = new List<OcrOperationFileInsert>();
            var order = 0;
            foreach (var item in itemsFromRun)
            {
                var fileId = Guid.NewGuid().ToString("N");
                var baseRel = $"store/ocr/{opId}/{fileId}";
                var baseAbs = AppDataSession.AbsolutePathFromRelative(baseRel);
                Directory.CreateDirectory(baseAbs);

                var thumbRel = $"{baseRel}/thumb.jpg";
                string? ocrRel = null;
                string? resultJson = null;
                string? resultPlain = null;
                var err = item.ErrorMessage;
                var status = MapBatchItemStatus(item.Status);

                try
                {
                    var raw = item.PreparedImageBytes ?? item.ImageBytes;
                    var thumbBytes = raw is { Length: > 0 } ? raw : GetPlaceholderJpeg();
                    await HistoryImageEncoding.WriteJpegMaxEdgeAsync(
                        thumbBytes,
                        AppDataSession.AbsolutePathFromRelative(thumbRel),
                        ThumbMaxEdge,
                        70).ConfigureAwait(false);

                    if (item.Status == BatchItemStatus.Succeeded && item.Result is { } r && raw is { Length: > 0 })
                    {
                        ocrRel = $"{baseRel}/ocr.jpg";
                        await HistoryImageEncoding.WriteJpegMaxEdgeAsync(
                            raw,
                            AppDataSession.AbsolutePathFromRelative(ocrRel),
                            OcrJpegMaxEdge,
                            88).ConfigureAwait(false);
                        resultJson = OcrPersistMapper.ToResultJson(r);

                        // 用 JSON 记录字段值，恢复时可直接回填（比纯文本更可靠）
                        resultPlain = System.Text.Json.JsonSerializer.Serialize(
                            item.Fields.Select(f => new
                            {
                                f.FieldKey,
                                f.DisplayName,
                                f.Value,
                                f.IsEdited,
                                f.Confidence,
                            }));
                    }

                    string? sourceStoredRelative = null;
                    var srcPath = item.SourceFile?.Path;
                    if (copySourceFiles && !string.IsNullOrEmpty(srcPath) && File.Exists(srcPath))
                    {
                        var ext = Path.GetExtension(srcPath);
                        if (string.IsNullOrEmpty(ext))
                        {
                            ext = ".bin";
                        }

                        var destName = "source" + ext;
                        File.Copy(srcPath, Path.Combine(baseAbs, destName), overwrite: true);
                        sourceStoredRelative = $"{baseRel}/{destName}";
                    }

                    files.Add(new OcrOperationFileInsert
                    {
                        Id = fileId,
                        OperationId = opId,
                        SortOrder = order++,
                        DisplayName = item.DisplayName,
                        Status = status,
                        ErrorMessage = err,
                        ResultPlain = resultPlain,
                        ResultJson = resultJson,
                        ThumbRelativePath = thumbRel,
                        OcrImageRelativePath = ocrRel,
                        SourceOriginalPath = srcPath,
                        SourceStoredRelativePath = sourceStoredRelative,
                    });
                }
                catch
                {
                    files.Add(new OcrOperationFileInsert
                    {
                        Id = fileId,
                        OperationId = opId,
                        SortOrder = order++,
                        DisplayName = item.DisplayName,
                        Status = status,
                        ErrorMessage = err,
                        ResultPlain = resultPlain,
                        ResultJson = resultJson,
                        ThumbRelativePath = thumbRel,
                        OcrImageRelativePath = ocrRel,
                        SourceOriginalPath = item.SourceFile?.Path,
                        SourceStoredRelativePath = null,
                    });
                }
            }

            await repo.InsertOperationWithFilesAsync(op, files, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // ignore
        }
    }

    private static string MapBatchItemStatus(BatchItemStatus s) =>
        s switch
        {
            BatchItemStatus.Succeeded => OcrFileStatus.Succeeded,
            BatchItemStatus.Failed => OcrFileStatus.Failed,
            _ => OcrFileStatus.Cancelled,
        };

    public static async Task DeleteOperationWithFilesAsync(string operationId, CancellationToken cancellationToken = default)
    {
        var repo = AppDataSession.HistoryRepository;
        if (repo is null)
        {
            return;
        }

        try
        {
            var paths = await repo.GetAllRelativePathsForOperationAsync(operationId, cancellationToken).ConfigureAwait(false);
            foreach (var rel in paths)
            {
                try
                {
                    var abs = AppDataSession.AbsolutePathFromRelative(rel);
                    if (File.Exists(abs))
                    {
                        File.Delete(abs);
                    }
                }
                catch
                {
                    // ignore per file
                }
            }

            var opDirRel = $"store/ocr/{operationId}";
            var opDirAbs = AppDataSession.AbsolutePathFromRelative(opDirRel);
            try
            {
                if (Directory.Exists(opDirAbs))
                {
                    Directory.Delete(opDirAbs, recursive: true);
                }
            }
            catch
            {
                // ignore
            }

            await repo.DeleteOperationAsync(operationId, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // ignore
        }
    }
}
