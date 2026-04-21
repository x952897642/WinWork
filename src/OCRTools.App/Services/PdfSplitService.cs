using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OCRTools_App.Models;
using PDFiumCore;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace OCRTools_App.Services;

/// <summary>
/// PDF 拆分服务，支持多种拆分模式：
/// - 按页码范围拆分
/// - 按固定页数拆分  
/// - 按书签/目录结构拆分
/// - 按文件大小拆分
/// </summary>
public sealed class PdfSplitService
{
    /// <summary>拆分模式枚举。</summary>
    public enum SplitMode
    {
        /// <summary>按页码范围拆分（如 "1-5,8-10"）。</summary>
        PageRange,
        /// <summary>按固定页数拆分（如每10页一个文件）。</summary>
        FixedPageCount,
        /// <summary>按书签/目录结构拆分。</summary>
        Bookmark,
        /// <summary>按文件大小拆分（如每个文件不超过10MB）。</summary>
        FileSize
    }

    private static bool _pdfiumInitialized;
    private static readonly object _initLock = new();

    /// <summary>确保 pdfium 原生库已初始化（进程级单例，线程安全）。</summary>
    public static void EnsureInitialized()
    {
        if (_pdfiumInitialized) return;
        lock (_initLock)
        {
            if (_pdfiumInitialized) return;
            fpdfview.FPDF_InitLibrary();
            _pdfiumInitialized = true;
        }
    }

    /// <summary>
    /// 使用 PDFiumCore（pdfium 引擎）读取 PDF 页数。
    /// 失败返回 -1。
    /// </summary>
    public int TryGetPageCount(string filePath)
    {
        try
        {
            EnsureInitialized();
            var doc = fpdfview.FPDF_LoadDocument(filePath, null);
            if (doc == null) return -1;
            try
            {
                return fpdfview.FPDF_GetPageCount(doc);
            }
            finally
            {
                fpdfview.FPDF_CloseDocument(doc);
            }
        }
        catch
        {
            return -1;
        }
    }

    /// <summary>获取文件大小（字节）。</summary>
    public long GetFileSize(string filePath)
    {
        try
        {
            return new FileInfo(filePath).Length;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    /// 解析页码范围字符串（如 "1-5,8,10-12"）。
    /// 返回排序去重后的页码列表（1-based）。
    /// </summary>
    public List<int> ParsePageRanges(string rangeText, int totalPages)
    {
        var result = new HashSet<int>();
        var parts = rangeText.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries);

        foreach (var part in parts)
        {
            var trimmed = part.Trim();
            if (string.IsNullOrEmpty(trimmed)) continue;

            // 处理范围（如 "1-5"）
            if (trimmed.Contains('-'))
            {
                var rangeParts = trimmed.Split('-', 2);
                if (int.TryParse(rangeParts[0].Trim(), out int start) &&
                    int.TryParse(rangeParts[1].Trim(), out int end))
                {
                    start = Math.Max(1, start);
                    end = Math.Min(totalPages, end);
                    for (int i = start; i <= end; i++)
                    {
                        if (i >= 1 && i <= totalPages)
                            result.Add(i);
                    }
                }
            }
            // 处理单页
            else if (int.TryParse(trimmed, out int page))
            {
                if (page >= 1 && page <= totalPages)
                    result.Add(page);
            }
        }

        return result.OrderBy(p => p).ToList();
    }

    /// <summary>
    /// 按页码范围拆分 PDF。
    /// </summary>
    public async Task<List<PdfSplitResultItem>> SplitByPageRangeAsync(
        string filePath,
        string rangeText,
        string outputFolder,
        string fileNameTemplate,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var results = new List<PdfSplitResultItem>();

            using var source = PdfReader.Open(filePath, PdfDocumentOpenMode.Import);
            int totalPages = source.PageCount;
            var pages = ParsePageRanges(rangeText, totalPages);

            if (pages.Count == 0)
            {
                results.Add(new PdfSplitResultItem
                {
                    IsSuccess = false,
                    ErrorMessage = "No valid pages specified"
                });
                return results;
            }

            // 将连续页码分组为范围
            var ranges = GroupConsecutivePages(pages);
            int index = 1;

            foreach (var (start, end) in ranges)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var outputPath = Path.Combine(outputFolder, 
                    fileNameTemplate.Replace("{index}", index.ToString("D3")));

                try
                {
                    using var output = new PdfDocument();
                    for (int p = start; p <= end; p++)
                    {
                        output.AddPage(source.Pages[p - 1]); // PdfSharp pages are 0-based
                    }
                    output.Save(outputPath);

                    results.Add(new PdfSplitResultItem
                    {
                        OutputPath = outputPath,
                        StartPage = start,
                        EndPage = end,
                        IsSuccess = true
                    });
                }
                catch (Exception ex)
                {
                    results.Add(new PdfSplitResultItem
                    {
                        OutputPath = outputPath,
                        StartPage = start,
                        EndPage = end,
                        IsSuccess = false,
                        ErrorMessage = ex.Message
                    });
                }

                progress?.Report(index);
                index++;
            }

            return results;
        }, cancellationToken);
    }

    /// <summary>
    /// 按固定页数拆分 PDF。
    /// </summary>
    public async Task<List<PdfSplitResultItem>> SplitByFixedPageCountAsync(
        string filePath,
        int pagesPerFile,
        string outputFolder,
        string fileNameTemplate,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var results = new List<PdfSplitResultItem>();

            using var source = PdfReader.Open(filePath, PdfDocumentOpenMode.Import);
            int totalPages = source.PageCount;

            if (pagesPerFile <= 0)
            {
                results.Add(new PdfSplitResultItem
                {
                    IsSuccess = false,
                    ErrorMessage = "Invalid pages per file"
                });
                return results;
            }

            int fileIndex = 1;
            for (int start = 1; start <= totalPages; start += pagesPerFile)
            {
                cancellationToken.ThrowIfCancellationRequested();

                int end = Math.Min(start + pagesPerFile - 1, totalPages);
                var outputPath = Path.Combine(outputFolder,
                    fileNameTemplate.Replace("{index}", fileIndex.ToString("D3")));

                try
                {
                    using var output = new PdfDocument();
                    for (int p = start; p <= end; p++)
                    {
                        output.AddPage(source.Pages[p - 1]);
                    }
                    output.Save(outputPath);

                    results.Add(new PdfSplitResultItem
                    {
                        OutputPath = outputPath,
                        StartPage = start,
                        EndPage = end,
                        IsSuccess = true
                    });
                }
                catch (Exception ex)
                {
                    results.Add(new PdfSplitResultItem
                    {
                        OutputPath = outputPath,
                        StartPage = start,
                        EndPage = end,
                        IsSuccess = false,
                        ErrorMessage = ex.Message
                    });
                }

                progress?.Report(fileIndex);
                fileIndex++;
            }

            return results;
        }, cancellationToken);
    }

    /// <summary>
    /// 按文件大小拆分 PDF。
    /// 注意：PDF 页面大小不一，这是近似拆分。
    /// </summary>
    public async Task<List<PdfSplitResultItem>> SplitByFileSizeAsync(
        string filePath,
        long maxFileSizeBytes,
        string outputFolder,
        string fileNameTemplate,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var results = new List<PdfSplitResultItem>();

            using var source = PdfReader.Open(filePath, PdfDocumentOpenMode.Import);
            int totalPages = source.PageCount;
            long totalFileSize = new FileInfo(filePath).Length;

            if (maxFileSizeBytes <= 0)
            {
                results.Add(new PdfSplitResultItem
                {
                    IsSuccess = false,
                    ErrorMessage = "Invalid max file size"
                });
                return results;
            }

            // 估算每页平均大小
            long avgPageSize = totalFileSize / totalPages;
            int estimatedPagesPerFile = Math.Max(1, (int)(maxFileSizeBytes / avgPageSize));

            int fileIndex = 1;
            int start = 1;

            while (start <= totalPages)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // 动态调整：尝试找到合适的页数范围
                int bestEnd = start;
                long bestSize = long.MaxValue;

                for (int tryPages = estimatedPagesPerFile; tryPages >= 1; tryPages--)
                {
                    int tryEnd = Math.Min(start + tryPages - 1, totalPages);
                    if (tryEnd < start) continue;

                    // 创建临时文档来测量大小
                    using var tempDoc = new PdfDocument();
                    for (int p = start; p <= tryEnd; p++)
                    {
                        tempDoc.AddPage(source.Pages[p - 1]);
                    }

                    using var tempStream = new MemoryStream();
                    tempDoc.Save(tempStream);
                    long size = tempStream.Length;

                    if (size <= maxFileSizeBytes)
                    {
                        bestEnd = tryEnd;
                        bestSize = size;
                        break; // 找到合适的范围
                    }
                }

                // 如果找不到合适的范围（单页就超大小），至少输出一页
                if (bestEnd < start)
                {
                    bestEnd = start;
                }

                var outputPath = Path.Combine(outputFolder,
                    fileNameTemplate.Replace("{index}", fileIndex.ToString("D3")));

                try
                {
                    using var output = new PdfDocument();
                    for (int p = start; p <= bestEnd; p++)
                    {
                        output.AddPage(source.Pages[p - 1]);
                    }
                    output.Save(outputPath);

                    results.Add(new PdfSplitResultItem
                    {
                        OutputPath = outputPath,
                        StartPage = start,
                        EndPage = bestEnd,
                        IsSuccess = true
                    });
                }
                catch (Exception ex)
                {
                    results.Add(new PdfSplitResultItem
                    {
                        OutputPath = outputPath,
                        StartPage = start,
                        EndPage = bestEnd,
                        IsSuccess = false,
                        ErrorMessage = ex.Message
                    });
                }

                progress?.Report(fileIndex);
                fileIndex++;
                start = bestEnd + 1;

                // 防止无限循环
                if (bestEnd >= totalPages) break;
            }

            return results;
        }, cancellationToken);
    }

    /// <summary>
    /// 尝试读取 PDF 的书签（大纲）。
    /// 返回书签列表，每项包含标题和页码。
    /// 注意：PdfSharp 的书签 API 较复杂，当前实现返回空列表。
    /// TODO: 需要使用更专业的 PDF 库（如 Pdfium）来实现完整书签支持。
    /// </summary>
    public List<BookmarkInfo> TryGetBookmarks(string filePath)
    {
        // PdfSharp 的书签 API 不直接提供页码映射
        // 暂时返回空列表，书签拆分功能暂时不可用
        return new List<BookmarkInfo>();
    }

    /// <summary>
    /// 按书签拆分 PDF。
    /// 每个书签创建一个文件，从该书签页到下一个书签页（或文档末尾）。
    /// </summary>
    public async Task<List<PdfSplitResultItem>> SplitByBookmarkAsync(
        string filePath,
        string outputFolder,
        string fileNameTemplate,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var results = new List<PdfSplitResultItem>();
            var bookmarks = TryGetBookmarks(filePath);

            if (bookmarks.Count == 0)
            {
                results.Add(new PdfSplitResultItem
                {
                    IsSuccess = false,
                    ErrorMessage = "No bookmarks found in PDF"
                });
                return results;
            }

            using var source = PdfReader.Open(filePath, PdfDocumentOpenMode.Import);
            int totalPages = source.PageCount;

            for (int i = 0; i < bookmarks.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var bookmark = bookmarks[i];
                int startPage = Math.Max(1, bookmark.PageNumber);
                int endPage = i + 1 < bookmarks.Count
                    ? Math.Min(bookmarks[i + 1].PageNumber - 1, totalPages)
                    : totalPages;

                // 清理文件名中的非法字符
                var safeTitle = SanitizeFileName(bookmark.Title);
                var template = fileNameTemplate.Replace("{bookmark}", safeTitle);
                var outputPath = Path.Combine(outputFolder,
                    template.Replace("{index}", (i + 1).ToString("D3")));

                try
                {
                    using var output = new PdfDocument();
                    for (int p = startPage; p <= endPage; p++)
                    {
                        if (p >= 1 && p <= totalPages)
                            output.AddPage(source.Pages[p - 1]);
                    }
                    output.Save(outputPath);

                    results.Add(new PdfSplitResultItem
                    {
                        OutputPath = outputPath,
                        StartPage = startPage,
                        EndPage = endPage,
                        BookmarkName = bookmark.Title,
                        IsSuccess = true
                    });
                }
                catch (Exception ex)
                {
                    results.Add(new PdfSplitResultItem
                    {
                        OutputPath = outputPath,
                        StartPage = startPage,
                        EndPage = endPage,
                        BookmarkName = bookmark.Title,
                        IsSuccess = false,
                        ErrorMessage = ex.Message
                    });
                }

                progress?.Report(i + 1);
            }

            return results;
        }, cancellationToken);
    }

    /// <summary>书签信息。</summary>
    public sealed class BookmarkInfo
    {
        /// <summary>书签标题。</summary>
        public string Title { get; set; } = string.Empty;

        /// <summary>目标页码（1-based）。</summary>
        public int PageNumber { get; set; }
    }

    /// <summary>
    /// 将连续的页码分组为范围列表。
    /// </summary>
    private List<(int Start, int End)> GroupConsecutivePages(List<int> pages)
    {
        var ranges = new List<(int Start, int End)>();
        if (pages.Count == 0) return ranges;

        int start = pages[0];
        int end = pages[0];

        for (int i = 1; i < pages.Count; i++)
        {
            if (pages[i] == end + 1)
            {
                end = pages[i];
            }
            else
            {
                ranges.Add((start, end));
                start = end = pages[i];
            }
        }
        ranges.Add((start, end));

        return ranges;
    }

    /// <summary>清理文件名中的非法字符。</summary>
    private string SanitizeFileName(string fileName)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var result = new string(fileName.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        // 限制长度
        if (result.Length > 50)
            result = result.Substring(0, 50);
        return result.Trim();
    }
}
