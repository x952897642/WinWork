using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using OCRTools_App.Models;
using PDFiumCore;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace OCRTools_App.Services;

/// <summary>
/// 封装 PDF 页数读取（PDFiumCore / Google pdfium 引擎）和文档合并（PdfSharp）逻辑。
/// PDFiumCore 负责高质量渲染，后续 PDF 转图片功能可直接复用 <see cref="EnsureInitialized"/>
/// 和 fpdfview 的渲染 API。
/// </summary>
public sealed class PdfMergerService
{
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

    /// <summary>
    /// 按顺序将多个 PDF 合并到 outputPath。
    /// 使用 PdfSharp 执行页面级合并，保留原始内容。
    /// 返回合并后的总页数；失败抛出异常。
    /// </summary>
    public async Task<int> MergeAsync(
        IReadOnlyList<PdfMergeItem> items,
        string outputPath,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            using var output = new PdfDocument();
            int totalPages = 0;

            for (int i = 0; i < items.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                using var source = PdfReader.Open(items[i].FilePath, PdfDocumentOpenMode.Import);
                for (int p = 0; p < source.PageCount; p++)
                {
                    output.AddPage(source.Pages[p]);
                    totalPages++;
                }

                progress?.Report(i + 1);
            }

            output.Save(outputPath);
            return totalPages;
        }, cancellationToken);
    }
}
