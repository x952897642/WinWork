using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using OCRTools_App.Models;
using PDFiumCore;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace OCRTools_App.Services;

/// <summary>单页进度报告。</summary>
/// <param name="FileIndex">当前文件索引（0-based）。</param>
/// <param name="TotalFiles">总文件数。</param>
/// <param name="PageIndex">当前页索引（0-based）。</param>
/// <param name="TotalPages">当前文件总页数。</param>
public record PageProgress(int FileIndex, int TotalFiles, int PageIndex, int TotalPages);

/// <summary>单文件转换结果。</summary>
/// <param name="FilePath">输入 PDF 文件路径。</param>
/// <param name="Success">是否成功。</param>
/// <param name="OutputPaths">每页输出路径（合并模式为单个）。</param>
/// <param name="ErrorMessage">失败时的错误信息。</param>
public record ConversionResult(
    string FilePath,
    bool Success,
    IReadOnlyList<string> OutputPaths,
    string? ErrorMessage);

/// <summary>
/// 封装 PDFiumCore 渲染与图片编码逻辑，提供 PDF 转图片的核心服务。
/// </summary>
public sealed class PdfToImageService
{
    /// <summary>
    /// 使用 PDFiumCore 读取 PDF 页数。失败返回 -1。
    /// </summary>
    public int TryGetPageCount(string filePath)
    {
        try
        {
            PdfMergerService.EnsureInitialized();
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
    /// 渲染 PDF 首页为 JPEG 缩略图字节数组（用于 UI 预览）。
    /// 使用低 DPI（72）渲染，返回 JPEG 编码字节。失败返回 null。
    /// </summary>
    public Task<byte[]?> RenderThumbnailAsync(string filePath)
    {
        return Task.Run<byte[]?>(() =>
        {
            try
            {
                PdfMergerService.EnsureInitialized();

                var doc = fpdfview.FPDF_LoadDocument(filePath, null);
                if (doc == null) return null;

                try
                {
                    var page = fpdfview.FPDF_LoadPage(doc, 0);
                    if (page == null) return null;

                    try
                    {
                        var thumbOptions = new ConversionOptions { Dpi = 72, Format = ImageOutputFormat.Jpg, JpegQuality = 80 };

                        double widthPt  = fpdfview.FPDF_GetPageWidthF(page);
                        double heightPt = fpdfview.FPDF_GetPageHeightF(page);
                        int widthPx  = (int)Math.Round(widthPt  / 72.0 * thumbOptions.Dpi);
                        int heightPx = (int)Math.Round(heightPt / 72.0 * thumbOptions.Dpi);
                        int stride   = widthPx * 4;

                        byte[] pixels = RenderPageCore(page, thumbOptions);
                        return EncodePixels(pixels, widthPx, heightPx, stride, thumbOptions);
                    }
                    finally
                    {
                        fpdfview.FPDF_ClosePage(page);
                    }
                }
                finally
                {
                    fpdfview.FPDF_CloseDocument(doc);
                }
            }
            catch
            {
                return null;
            }
        });
    }

    /// <summary>
    /// 渲染 PDF 指定页为 BGRA 原始像素字节数组。
    /// pageIndex 为 0-based。
    /// 返回 BGRA 字节数组，长度 = widthPx * heightPx * 4。
    /// </summary>
    public Task<byte[]> RenderPageAsync(
        string filePath,
        int pageIndex,
        ConversionOptions options,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            PdfMergerService.EnsureInitialized();

            var doc = fpdfview.FPDF_LoadDocument(filePath, null);
            if (doc == null)
                throw new InvalidOperationException($"无法打开 PDF 文件：{filePath}");

            try
            {
                var page = fpdfview.FPDF_LoadPage(doc, pageIndex);
                if (page == null)
                    throw new InvalidOperationException($"无法加载页面 {pageIndex}：{filePath}");

                try
                {
                    return RenderPageCore(page, options);
                }
                finally
                {
                    fpdfview.FPDF_ClosePage(page);
                }
            }
            finally
            {
                fpdfview.FPDF_CloseDocument(doc);
            }
        }, cancellationToken);
    }

    /// <summary>
    /// 渲染 PDF 指定页并直接编码为目标图片格式（PNG/JPG/BMP）。
    /// pageIndex 为 0-based。返回编码后的图片字节与像素尺寸。
    /// </summary>
    public Task<(byte[] EncodedBytes, int WidthPx, int HeightPx)> RenderPageEncodedAsync(
        string filePath,
        int pageIndex,
        ConversionOptions options,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            PdfMergerService.EnsureInitialized();

            var doc = fpdfview.FPDF_LoadDocument(filePath, null);
            if (doc == null)
                throw new InvalidOperationException($"无法打开 PDF 文件：{filePath}");

            try
            {
                var page = fpdfview.FPDF_LoadPage(doc, pageIndex);
                if (page == null)
                    throw new InvalidOperationException($"无法加载页面 {pageIndex}：{filePath}");

                try
                {
                    double widthPt = fpdfview.FPDF_GetPageWidthF(page);
                    double heightPt = fpdfview.FPDF_GetPageHeightF(page);
                    int widthPx = (int)Math.Round(widthPt / 72.0 * options.Dpi);
                    int heightPx = (int)Math.Round(heightPt / 72.0 * options.Dpi);
                    int stride = widthPx * 4;

                    byte[] pixels = RenderPageCore(page, options);
                    byte[] encoded = EncodePixels(pixels, widthPx, heightPx, stride, options);
                    return (encoded, widthPx, heightPx);
                }
                finally
                {
                    fpdfview.FPDF_ClosePage(page);
                }
            }
            finally
            {
                fpdfview.FPDF_CloseDocument(doc);
            }
        }, cancellationToken);
    }

    /// <summary>
    /// 批量转换单个 PDF 文件。
    /// SeparatePages 模式：每页输出独立图片文件。
    /// MergedLongImage 模式：将所有页面垂直拼接为一张长图输出。
    /// </summary>
    public Task<ConversionResult> ConvertAsync(
        PdfToImageItem item,
        ConversionOptions options,
        string outputDirectory,
        IProgress<PageProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            if (options.PageMode == PageConversionMode.MergedLongImage)
                return ConvertMergedLongImage(item, options, outputDirectory, progress, cancellationToken);

            PdfMergerService.EnsureInitialized();

            var doc = fpdfview.FPDF_LoadDocument(item.FilePath, null);
            if (doc == null)
                return new ConversionResult(item.FilePath, false, [], $"无法打开 PDF 文件：{item.FilePath}");

            try
            {
                int totalPages = fpdfview.FPDF_GetPageCount(doc);
                var outputPaths = new List<string>(totalPages);
                string baseName = System.IO.Path.GetFileNameWithoutExtension(item.FilePath);

                for (int pageIndex = 0; pageIndex < totalPages; pageIndex++)
                {
                    // 取消检查
                    cancellationToken.ThrowIfCancellationRequested();

                    try
                    {
                        var page = fpdfview.FPDF_LoadPage(doc, pageIndex);
                        if (page == null)
                            throw new InvalidOperationException($"无法加载页面 {pageIndex}。");

                        byte[] pixels;
                        int widthPx, heightPx, stride;
                        try
                        {
                            // 计算像素尺寸（与 RenderPageCore 保持一致）
                            double widthPt  = fpdfview.FPDF_GetPageWidthF(page);
                            double heightPt = fpdfview.FPDF_GetPageHeightF(page);
                            widthPx  = (int)Math.Round(widthPt  / 72.0 * options.Dpi);
                            heightPx = (int)Math.Round(heightPt / 72.0 * options.Dpi);
                            stride   = widthPx * 4; // BGRA = 4 bytes per pixel

                            pixels = RenderPageCore(page, options);
                        }
                        finally
                        {
                            fpdfview.FPDF_ClosePage(page);
                        }

                        // 编码为目标格式
                        byte[] encoded = EncodePixels(pixels, widthPx, heightPx, stride, options);

                        // 构造输出文件路径
                        string fileName = ResolveFileName(
                            options.FileNameTemplate,
                            baseName,
                            pageIndex + 1,
                            totalPages)
                            + GetExtension(options.Format);
                        string outputPath = System.IO.Path.Combine(outputDirectory, fileName);

                        System.IO.File.WriteAllBytes(outputPath, encoded);
                        outputPaths.Add(outputPath);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        return new ConversionResult(
                            item.FilePath,
                            false,
                            outputPaths,
                            $"第 {pageIndex + 1} 页渲染失败：{ex.Message}");
                    }

                    // 报告进度
                    progress?.Report(new PageProgress(0, 1, pageIndex, totalPages));
                }

                return new ConversionResult(item.FilePath, true, outputPaths, null);
            }
            finally
            {
                fpdfview.FPDF_CloseDocument(doc);
            }
        }, cancellationToken);
    }

    // ── 内部渲染核心 ──────────────────────────────────────────────────────────

    /// <summary>
    /// MergedLongImage 模式：渲染所有页面后垂直拼接为一张长图，输出单个文件。
    /// </summary>
    private ConversionResult ConvertMergedLongImage(
        PdfToImageItem item,
        ConversionOptions options,
        string outputDirectory,
        IProgress<PageProgress>? progress,
        CancellationToken cancellationToken)
    {
        PdfMergerService.EnsureInitialized();

        var doc = fpdfview.FPDF_LoadDocument(item.FilePath, null);
        if (doc == null)
            return new ConversionResult(item.FilePath, false, [], $"无法打开 PDF 文件：{item.FilePath}");

        try
        {
            int totalPages = fpdfview.FPDF_GetPageCount(doc);
            string baseName = System.IO.Path.GetFileNameWithoutExtension(item.FilePath);

            // 收集每页的像素数据和尺寸
            var pagePixels  = new byte[totalPages][];
            var pageWidths  = new int[totalPages];
            var pageHeights = new int[totalPages];

            for (int pageIndex = 0; pageIndex < totalPages; pageIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var page = fpdfview.FPDF_LoadPage(doc, pageIndex);
                if (page == null)
                    return new ConversionResult(item.FilePath, false, [],
                        $"无法加载页面 {pageIndex}：{item.FilePath}");

                try
                {
                    double widthPt  = fpdfview.FPDF_GetPageWidthF(page);
                    double heightPt = fpdfview.FPDF_GetPageHeightF(page);
                    pageWidths[pageIndex]  = (int)Math.Round(widthPt  / 72.0 * options.Dpi);
                    pageHeights[pageIndex] = (int)Math.Round(heightPt / 72.0 * options.Dpi);
                    pagePixels[pageIndex]  = RenderPageCore(page, options);
                }
                finally
                {
                    fpdfview.FPDF_ClosePage(page);
                }

                progress?.Report(new PageProgress(0, 1, pageIndex, totalPages));
            }

            // 计算画布尺寸
            int canvasWidth  = 0;
            int canvasHeight = 0;
            for (int i = 0; i < totalPages; i++)
            {
                if (pageWidths[i] > canvasWidth) canvasWidth = pageWidths[i];
                canvasHeight += pageHeights[i];
            }

            // 使用 ImageSharp 拼接
            using var canvas = new Image<Bgra32>(canvasWidth, canvasHeight);

            int yOffset = 0;
            for (int i = 0; i < totalPages; i++)
            {
                int w = pageWidths[i];
                int h = pageHeights[i];
                byte[] pixels = pagePixels[i];

                // 将 BGRA 字节数组包装为 ImageSharp Image<Bgra32>
                using var pageImage = SixLabors.ImageSharp.Image.LoadPixelData<Bgra32>(pixels, w, h);

                int capturedY = yOffset;
                canvas.Mutate(ctx => ctx.DrawImage(pageImage, new SixLabors.ImageSharp.Point(0, capturedY), 1f));
                yOffset += h;
            }

            // 构造输出路径
            string fileName = ResolveFileName(options.FileNameTemplate, baseName, 1, totalPages)
                + GetExtension(options.Format);
            string outputPath = System.IO.Path.Combine(outputDirectory, fileName);

            // 编码并写入文件
            using var fs = System.IO.File.Create(outputPath);
            switch (options.Format)
            {
                case ImageOutputFormat.Png:
                    canvas.SaveAsPng(fs);
                    break;
                case ImageOutputFormat.Bmp:
                    canvas.SaveAsBmp(fs);
                    break;
                default: // Jpg
                    var jpegEncoder = new SixLabors.ImageSharp.Formats.Jpeg.JpegEncoder
                    {
                        Quality = options.JpegQuality,
                    };
                    canvas.SaveAsJpeg(fs, jpegEncoder);
                    break;
            }

            return new ConversionResult(item.FilePath, true, [outputPath], null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new ConversionResult(item.FilePath, false, [], $"合并长图失败：{ex.Message}");
        }
        finally
        {
            fpdfview.FPDF_CloseDocument(doc);
        }
    }

    /// <summary>
    /// 核心渲染逻辑：计算像素尺寸、创建 pdfium bitmap、渲染、读取 BGRA 字节。
    /// </summary>
    internal static byte[] RenderPageCore(FpdfPageT page, ConversionOptions options)
    {
        // 1. 计算目标像素尺寸（round(pt / 72 * dpi)）
        double widthPt  = fpdfview.FPDF_GetPageWidthF(page);
        double heightPt = fpdfview.FPDF_GetPageHeightF(page);
        int widthPx  = (int)Math.Round(widthPt  / 72.0 * options.Dpi);
        int heightPx = (int)Math.Round(heightPt / 72.0 * options.Dpi);

        // 2. 创建 pdfium bitmap（BGRA 格式），填充白色背景
        var bitmap = fpdfview.FPDFBitmapCreateEx(
            widthPx,
            heightPx,
            (int)FPDFBitmapFormat.BGRA,
            IntPtr.Zero,
            0);

        if (bitmap == null)
            throw new InvalidOperationException("无法创建 pdfium bitmap。");

        try
        {
            fpdfview.FPDFBitmapFillRect(bitmap, 0, 0, widthPx, heightPx, (uint)System.Drawing.Color.White.ToArgb());

            // 3. 构造缩放矩阵（pt → px）
            float scale = options.Dpi / 72.0f;
            using var matrix = new FS_MATRIX_();
            using var clipping = new FS_RECTF_();

            matrix.A = scale;
            matrix.B = 0;
            matrix.C = 0;
            matrix.D = scale;
            matrix.E = 0;
            matrix.F = 0;

            // pdfium 坐标系：Bottom < Top
            clipping.Left   = 0;
            clipping.Right  = widthPx;
            clipping.Bottom = 0;
            clipping.Top    = heightPx;

            // 4. 渲染（含注释）
            fpdfview.FPDF_RenderPageBitmapWithMatrix(
                bitmap,
                page,
                matrix,
                clipping,
                (int)RenderFlags.RenderAnnotations);

            // 5. 读取 BGRA 像素数据
            int stride     = fpdfview.FPDFBitmapGetStride(bitmap);
            IntPtr bufPtr  = fpdfview.FPDFBitmapGetBuffer(bitmap);
            int byteCount  = stride * heightPx;
            byte[] pixels  = new byte[byteCount];
            Marshal.Copy(bufPtr, pixels, 0, byteCount);
            return pixels;
        }
        finally
        {
            fpdfview.FPDFBitmapDestroy(bitmap);
        }
    }

    /// <summary>
    /// 将 BGRA 像素字节数组编码为指定格式的图片字节流。
    /// </summary>
    internal static byte[] EncodePixels(
        byte[] bgraPixels,
        int widthPx,
        int heightPx,
        int stride,
        ConversionOptions options)
    {
        var handle = GCHandle.Alloc(bgraPixels, GCHandleType.Pinned);
        try
        {
            using var bmp = new Bitmap(widthPx, heightPx, stride, PixelFormat.Format32bppArgb,
                handle.AddrOfPinnedObject());
            return EncodeBitmap(bmp, options);
        }
        finally
        {
            handle.Free();
        }
    }

    private static byte[] EncodeBitmap(Bitmap bmp, ConversionOptions options)
    {
        using var ms = new System.IO.MemoryStream();

        switch (options.Format)
        {
            case ImageOutputFormat.Png:
                bmp.Save(ms, ImageFormat.Png);
                break;
            case ImageOutputFormat.Bmp:
                bmp.Save(ms, ImageFormat.Bmp);
                break;
            default: // Jpg
                var jpegEncoder = GetEncoder(ImageFormat.Jpeg);
                var encoderParams = new EncoderParameters(1);
                encoderParams.Param[0] = new EncoderParameter(
                    Encoder.Quality, (long)options.JpegQuality);
                bmp.Save(ms, jpegEncoder, encoderParams);
                break;
        }

        return ms.ToArray();
    }

    /// <summary>
    /// 根据文件名模板和参数生成输出文件名（不含扩展名）。
    /// 支持占位符：{name}=原文件名（不含扩展名），{page}=页码（1-based），{total}=总页数。
    /// </summary>
    internal static string ResolveFileName(string template, string name, int page, int total)
    {
        return template
            .Replace("{name}", name, StringComparison.OrdinalIgnoreCase)
            .Replace("{page}", page.ToString(), StringComparison.OrdinalIgnoreCase)
            .Replace("{total}", total.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 根据输出格式枚举返回对应的文件扩展名（含点号）。
    /// </summary>
    internal static string GetExtension(ImageOutputFormat format) => format switch
    {
        ImageOutputFormat.Png => ".png",
        ImageOutputFormat.Bmp => ".bmp",
        _                     => ".jpg",
    };

    private static ImageCodecInfo GetEncoder(ImageFormat format)
    {
        foreach (var codec in ImageCodecInfo.GetImageEncoders())
        {
            if (codec.FormatID == format.Guid)
                return codec;
        }
        throw new InvalidOperationException($"找不到图片编码器：{format}");
    }
}
