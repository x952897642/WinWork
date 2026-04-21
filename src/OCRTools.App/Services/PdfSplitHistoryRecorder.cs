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

public static class PdfSplitHistoryRecorder
{
    public static async Task TryRecordAsync(
        PdfSplitItem sourceItem,
        List<PdfSplitResultItem> results,
        PdfSplitService.SplitMode mode,
        CancellationToken cancellationToken = default)
    {
        var repo = AppDataSession.HistoryRepository;
        if (repo is null || !AppSettings.Current.HistoryEnabled || results.Count == 0)
        {
            return;
        }

        try
        {
            var opId = Guid.NewGuid().ToString("N");
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            var successCount = results.Count(r => r.IsSuccess);
            var failCount = results.Count - successCount;

            // 构建标题
            string modeLabel = mode switch
            {
                PdfSplitService.SplitMode.PageRange => "按页码范围",
                PdfSplitService.SplitMode.FixedPageCount => "按固定页数",
                PdfSplitService.SplitMode.Bookmark => "按书签",
                PdfSplitService.SplitMode.FileSize => "按文件大小",
                _ => "拆分"
            };

            string title = $"拆分 {sourceItem.DisplayName} ({modeLabel})";

            var summaryPlain = $"源文件: {sourceItem.DisplayName}\n页数: {sourceItem.PageCount}\n生成 {successCount} 个文件";
            if (summaryPlain.Length > 32000)
            {
                summaryPlain = summaryPlain[..32000];
            }

            var op = new OcrOperationInsert
            {
                Id = opId,
                CreatedAtUnixMs = now,
                ToolId = ToolIds.PdfSplit,
                ProviderId = ToolIds.PdfSplit,
                ProviderDisplayName = "PDF 拆分",
                EngineDetailJson = mode.ToString(),
                Title = title,
                SummaryPlain = summaryPlain,
                FileCount = results.Count,
                SuccessCount = successCount,
                FailedCount = failCount,
                BatchStatus = OcrBatchRunStatus.Completed,
            };

            var files = new List<OcrOperationFileInsert>();

            // 确定是否复制源文件
            bool copySourceFiles = AppSettings.Current.HistorySourceFilePolicy == HistorySourceFilePolicy.Always;

            for (int i = 0; i < results.Count; i++)
            {
                var result = results[i];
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

                string fileStatus = result.IsSuccess ? OcrFileStatus.Succeeded : OcrFileStatus.Failed;
                string? resultJson = result.IsSuccess
                    ? $"{{\"OutputPath\":\"{result.OutputPath}\",\"StartPage\":{result.StartPage},\"EndPage\":{result.EndPage}}}"
                    : null;

                files.Add(new OcrOperationFileInsert
                {
                    Id = fileId,
                    OperationId = opId,
                    SortOrder = i,
                    DisplayName = Path.GetFileName(result.OutputPath),
                    Status = fileStatus,
                    ErrorMessage = result.ErrorMessage,
                    ResultPlain = null,
                    ResultJson = resultJson,
                    ThumbRelativePath = thumbRel,
                    OcrImageRelativePath = null,
                    SourceOriginalPath = sourceItem.FilePath,
                    SourceStoredRelativePath = null,
                });
            }

            // 如果需要保存源文件，单独处理源文件
            if (copySourceFiles && File.Exists(sourceItem.FilePath))
            {
                try
                {
                    var sourceFileId = Guid.NewGuid().ToString("N");
                    var sourceBaseRel = $"store/ocr/{opId}/{sourceFileId}";
                    var sourceBaseAbs = AppDataSession.AbsolutePathFromRelative(sourceBaseRel);
                    Directory.CreateDirectory(sourceBaseAbs);

                    var destName = "source.pdf";
                    var destAbs = Path.Combine(sourceBaseAbs, destName);
                    File.Copy(sourceItem.FilePath, destAbs, overwrite: true);

                    // 添加源文件作为额外的记录
                    var sourceThumbRel = $"{sourceBaseRel}/thumb.jpg";
                    var sourceThumbAbs = AppDataSession.AbsolutePathFromRelative(sourceThumbRel);
                    await HistoryImageEncoding.WriteJpegMaxEdgeAsync(
                        GetPlaceholderJpeg(),
                        sourceThumbAbs,
                        256,
                        70).ConfigureAwait(false);

                    files.Add(new OcrOperationFileInsert
                    {
                        Id = sourceFileId,
                        OperationId = opId,
                        SortOrder = results.Count,
                        DisplayName = $"[源] {sourceItem.DisplayName}",
                        Status = OcrFileStatus.Succeeded,
                        ErrorMessage = null,
                        ResultPlain = null,
                        ResultJson = null,
                        ThumbRelativePath = sourceThumbRel,
                        OcrImageRelativePath = null,
                        SourceOriginalPath = sourceItem.FilePath,
                        SourceStoredRelativePath = $"{sourceBaseRel}/{destName}",
                    });
                }
                catch
                {
                    // 复制失败静默忽略
                }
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
