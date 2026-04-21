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
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Processing;

namespace OCRTools_App.Services;

public static class ImageToPdfHistoryRecorder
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
        IReadOnlyList<ImageToPdfItem> items,
        string outputPath,
        ImageToPdfOptions options,
        CancellationToken cancellationToken = default)
    {
        var repo = AppDataSession.HistoryRepository;
        if (repo is null || !AppSettings.Current.HistoryEnabled || items.Count == 0)
            return;

        try
        {
            var opId = Guid.NewGuid().ToString("N");
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            // 所有项都已完成（转换是原子操作）
            int successCount = items.Count;
            int failedCount = 0;

            // 构建标题
            string paperSizeLabel = options.PaperSize switch
            {
                PdfPaperSize.A4 => "A4",
                PdfPaperSize.A3 => "A3",
                PdfPaperSize.Letter => "Letter",
                PdfPaperSize.Legal => "Legal",
                _ => "Original"
            };

            string layoutLabel = options.LayoutMode switch
            {
                PdfLayoutMode.TwoPerPage => "2/页",
                PdfLayoutMode.FourPerPage => "4/页",
                PdfLayoutMode.SixPerPage => "6/页",
                _ => "1/页"
            };

            string title = $"图片转PDF ({items.Count}张图片 → {paperSizeLabel}, {layoutLabel})";
            if (!string.IsNullOrEmpty(options.WatermarkText))
            {
                title += " [水印]";
            }
            if (options.EncryptPdf)
            {
                title += " [加密]";
            }

            var summaryPlain = string.Join("\n", items.Select(i => i.DisplayName));
            if (summaryPlain.Length > 32000)
                summaryPlain = summaryPlain[..32000];

            string resultJson = JsonSerializer.Serialize(options);

            var op = new OcrOperationInsert
            {
                Id = opId,
                CreatedAtUnixMs = now,
                ToolId = ToolIds.ImageToPdf,
                ProviderId = ToolIds.ImageToPdf,
                ProviderDisplayName = "图片转PDF",
                EngineDetailJson = null,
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

            // 生成首个图片的缩略图作为操作缩略图
            byte[]? firstThumb = null;
            var firstItem = items.FirstOrDefault();
            if (firstItem is not null && File.Exists(firstItem.FilePath))
            {
                try
                {
                    firstThumb = await GenerateThumbnailAsync(firstItem.FilePath, ThumbMaxEdge).ConfigureAwait(false);
                }
                catch
                {
                    // 缩略图生成失败，回退到占位图
                }
            }

            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var fileId = Guid.NewGuid().ToString("N");
                var baseRel = $"store/ocr/{opId}/{fileId}";
                var baseAbs = AppDataSession.AbsolutePathFromRelative(baseRel);
                Directory.CreateDirectory(baseAbs);

                var thumbRel = $"{baseRel}/thumb.jpg";
                var thumbAbs = AppDataSession.AbsolutePathFromRelative(thumbRel);

                // 尝试为每个图片生成缩略图
                byte[] thumbBytes;
                try
                {
                    if (i == 0 && firstThumb is not null)
                    {
                        thumbBytes = firstThumb;
                    }
                    else
                    {
                        var thumb = await GenerateThumbnailAsync(item.FilePath, ThumbMaxEdge).ConfigureAwait(false);
                        thumbBytes = thumb ?? GetPlaceholderJpeg();
                    }
                }
                catch
                {
                    thumbBytes = GetPlaceholderJpeg();
                }

                await HistoryImageEncoding.WriteJpegMaxEdgeAsync(
                    thumbBytes, thumbAbs, ThumbMaxEdge, 75).ConfigureAwait(false);

                string? sourceStoredRelative = null;
                if (copySourceFiles && File.Exists(item.FilePath))
                {
                    try
                    {
                        var ext = Path.GetExtension(item.FilePath);
                        var destName = $"source{i}{ext}";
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
                    Status = OcrFileStatus.Succeeded,
                    ErrorMessage = null,
                    ResultPlain = null,
                    ResultJson = i == 0 ? resultJson : null, // 只在第一个文件中存储完整选项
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

    private static async Task<byte[]?> GenerateThumbnailAsync(string filePath, int maxEdge)
    {
        return await Task.Run(() =>
        {
            try
            {
                if (!File.Exists(filePath)) return null;

                using var image = Image.Load(filePath);
                int width = image.Width;
                int height = image.Height;

                // 计算缩略图尺寸
                if (width > height)
                {
                    if (width > maxEdge)
                    {
                        height = (int)(height * ((double)maxEdge / width));
                        width = maxEdge;
                    }
                }
                else
                {
                    if (height > maxEdge)
                    {
                        width = (int)(width * ((double)maxEdge / height));
                        height = maxEdge;
                    }
                }

                image.Mutate(x => x.Resize(width, height));

                using var ms = new MemoryStream();
                image.SaveAsJpeg(ms, new SixLabors.ImageSharp.Formats.Jpeg.JpegEncoder { Quality = 75 });
                return ms.ToArray();
            }
            catch
            {
                return null;
            }
        });
    }
}
