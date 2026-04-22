using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OCRTools.Data.Ocr;
using OCRTools.ImageSmartPreprocess;
using OCRTools_App.Models;
using OCRTools_App.Services;

namespace OCRTools_App.Services;

public static class BgRemovalHistoryRecorder
{
    private const int ThumbMaxEdge = 256;
    private const int ResultPngMaxEdge = 2048;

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

    public static async Task TryRecordBatchAsync(
        IReadOnlyList<BgRemovalItem> itemsFromRun,
        string modelId,
        string modelDisplayName,
        bool copySourceFiles,
        bool runWasCancelled,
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
            var success = itemsFromRun.Count(i => i.Status == BgRemovalStatus.Succeeded);
            var failed = itemsFromRun.Count(i => i.Status is BgRemovalStatus.Failed or BgRemovalStatus.Cancelled or BgRemovalStatus.Pending);

            var title = AppResources.Format("Code_BgRemove_HistoryTitleFmt", itemsFromRun.Count, success);

            var op = new OcrOperationInsert
            {
                Id = opId,
                CreatedAtUnixMs = now,
                ToolId = ToolIds.BgRemoval,
                ProviderId = modelId,
                ProviderDisplayName = modelDisplayName,
                EngineDetailJson = null,
                Title = title,
                SummaryPlain = title,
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
                string? resultRel = null;
                string? err = item.ErrorMessage;
                var status = MapBgRemovalStatus(item.Status);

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

                    if (item.Status == BgRemovalStatus.Succeeded && item.ResultBytes is { Length: > 0 })
                    {
                        resultRel = $"{baseRel}/result.png";
                        File.WriteAllBytes(AppDataSession.AbsolutePathFromRelative(resultRel), item.ResultBytes);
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
                        ResultPlain = null,
                        ResultJson = null,
                        ThumbRelativePath = thumbRel,
                        OcrImageRelativePath = resultRel,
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
                        ResultPlain = null,
                        ResultJson = null,
                        ThumbRelativePath = thumbRel,
                        OcrImageRelativePath = null,
                        SourceOriginalPath = item.File.Path,
                        SourceStoredRelativePath = null,
                    });
                }
            }

            await repo.InsertOperationWithFilesAsync(op, files, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // 历史写入失败不影响主流程
        }
    }

    private static string MapBgRemovalStatus(BgRemovalStatus s) =>
        s switch
        {
            BgRemovalStatus.Succeeded => OcrFileStatus.Succeeded,
            BgRemovalStatus.Failed => OcrFileStatus.Failed,
            _ => OcrFileStatus.Cancelled,
        };
}
