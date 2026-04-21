using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using PDFiumCore;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace OCRTools_App.Services;

/// <summary>PDF 压缩模式。</summary>
public enum PdfCompressMode
{
    /// <summary>轻度压缩：保留高清画质，适合打印或正式提交，文件体积减少约30%。</summary>
    Light,

    /// <summary>标准压缩：平衡清晰度与大小，适合日常分享，体积缩减50%以上。</summary>
    Standard,

    /// <summary>深度压缩：牺牲部分图片质量换取极小体积，适合微信传输或邮箱附件。</summary>
    Deep,

    /// <summary>自定义目标大小：输入指定数值，自动调整参数达成目标。</summary>
    Custom
}

/// <summary>PDF 压缩服务。</summary>
public sealed class PdfCompressService
{
    private static bool _pdfiumInitialized;
    private static readonly object _initLock = new();

    /// <summary>确保 pdfium 原生库已初始化。</summary>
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

    /// <summary>使用 PDFiumCore 读取 PDF 页数。失败返回 -1。</summary>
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

    /// <summary>获取文件大小。</summary>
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

    /// <summary>压缩单个 PDF 文件。</summary>
    public async Task<(bool Success, long CompressedSize, string? Error)> CompressAsync(
        string inputPath,
        string outputPath,
        PdfCompressMode mode,
        long? customTargetSizeBytes = null,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run<(bool, long, string?)>(() =>
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(0);

                // 根据压缩模式确定目标质量
                int targetDpi = mode switch
                {
                    PdfCompressMode.Light => 150,
                    PdfCompressMode.Standard => 96,
                    PdfCompressMode.Deep => 72,
                    PdfCompressMode.Custom => 96,
                    _ => 96
                };

                int imageQuality = mode switch
                {
                    PdfCompressMode.Light => 85,
                    PdfCompressMode.Standard => 70,
                    PdfCompressMode.Deep => 50,
                    PdfCompressMode.Custom => 70,
                    _ => 70
                };

                // 执行压缩
                var result = CompressWithPdfium(inputPath, outputPath, targetDpi, imageQuality, progress, cancellationToken);

                // 如果是指定目标大小模式且未达到目标，进行迭代优化
                if (mode == PdfCompressMode.Custom && customTargetSizeBytes.HasValue)
                {
                    var finalSize = new FileInfo(outputPath).Length;
                    if (finalSize > customTargetSizeBytes.Value && result.Success)
                    {
                        // 需要进一步压缩，降低质量参数
                        imageQuality = 50;
                        targetDpi = 72;

                        File.Delete(outputPath);
                        result = CompressWithPdfium(inputPath, outputPath, targetDpi, imageQuality, progress, cancellationToken);

                        finalSize = new FileInfo(outputPath).Length;
                        if (finalSize > customTargetSizeBytes.Value)
                        {
                            // 更激进的压缩
                            File.Delete(outputPath);
                            imageQuality = 30;
                            targetDpi = 50;
                            result = CompressWithPdfium(inputPath, outputPath, targetDpi, imageQuality, progress, cancellationToken);
                        }
                    }
                }

                if (result.Success)
                {
                    var finalSize = new FileInfo(outputPath).Length;
                    progress?.Report(100);
                    return (true, finalSize, null);
                }

                return result;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return (false, 0, ex.Message);
            }
        }, cancellationToken);
    }

    /// <summary>使用 PDFium 渲染页面并重新编码为压缩后的 PDF。</summary>
    private (bool Success, long CompressedSize, string? Error) CompressWithPdfium(
        string inputPath,
        string outputPath,
        int targetDpi,
        int imageQuality,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            EnsureInitialized();

            // 使用 PDFium 打开文档
            var doc = fpdfview.FPDF_LoadDocument(inputPath, null);
            if (doc == null)
                return (false, 0, "Failed to load PDF document");

            try
            {
                int pageCount = fpdfview.FPDF_GetPageCount(doc);
                if (pageCount <= 0)
                    return (false, 0, "PDF has no pages");

                using var outputDoc = new PdfDocument();

                progress?.Report(5);

                for (int i = 0; i < pageCount; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var page = fpdfview.FPDF_LoadPage(doc, i);
                    if (page == null) continue;

                    try
                    {
                        // 获取页面原始尺寸（点）
                        double pageWidth = fpdfview.FPDF_GetPageWidthF(page);
                        double pageHeight = fpdfview.FPDF_GetPageHeightF(page);

                        // 计算渲染尺寸（像素）
                        float scale = targetDpi / 72f; // PDF 默认 72 DPI
                        int renderWidth = (int)Math.Max(1, pageWidth * scale);
                        int renderHeight = (int)Math.Max(1, pageHeight * scale);

                        // 渲染页面为位图
                        using var bitmap = RenderPageToBitmap(page, renderWidth, renderHeight);
                        if (bitmap == null) continue;

                        // 将位图压缩为 JPEG
                        using var jpegStream = CompressBitmapToJpeg(bitmap, imageQuality);
                        if (jpegStream == null) continue;

                        // 创建新 PDF 页面
                        var pdfPage = outputDoc.AddPage();
                        pdfPage.Width = XUnit.FromPoint(pageWidth);
                        pdfPage.Height = XUnit.FromPoint(pageHeight);

                        // 将 JPEG 绘制到页面
                        DrawJpegOnPage(pdfPage, jpegStream);
                    }
                    finally
                    {
                        fpdfview.FPDF_ClosePage(page);
                    }

                    // 报告进度
                    var pageProgress = 5 + (i + 1) * 90 / pageCount;
                    progress?.Report(pageProgress);
                }

                // 保存输出文档
                outputDoc.Save(outputPath);

                var finalSize = new FileInfo(outputPath).Length;
                return (true, finalSize, null);
            }
            finally
            {
                fpdfview.FPDF_CloseDocument(doc);
            }
        }
        catch (Exception ex)
        {
            return (false, 0, ex.Message);
        }
    }

    /// <summary>将 PDF 页面渲染为 System.Drawing.Bitmap。</summary>
    private Bitmap? RenderPageToBitmap(FpdfPageT page, int width, int height)
    {
        try
        {
            // 创建 PDFium 位图（BGRA 格式），填充白色背景
            var bitmapHandle = fpdfview.FPDFBitmapCreateEx(
                width,
                height,
                (int)FPDFBitmapFormat.BGRA,
                IntPtr.Zero,
                0);

            if (bitmapHandle == null) return null;

            try
            {
                fpdfview.FPDFBitmapFillRect(bitmapHandle, 0, 0, width, height, (uint)Color.White.ToArgb());

                // 构造缩放矩阵（pt → px）
                float scale = width / (float)fpdfview.FPDF_GetPageWidthF(page);
                using var matrix = new FS_MATRIX_();
                using var clipping = new FS_RECTF_();

                matrix.A = scale;
                matrix.B = 0;
                matrix.C = 0;
                matrix.D = scale;
                matrix.E = 0;
                matrix.F = 0;

                clipping.Left = 0;
                clipping.Right = width;
                clipping.Bottom = 0;
                clipping.Top = height;

                // 渲染页面到缓冲区
                fpdfview.FPDF_RenderPageBitmapWithMatrix(
                    bitmapHandle,
                    page,
                    matrix,
                    clipping,
                    (int)RenderFlags.RenderAnnotations);

                // 获取位图缓冲区指针
                var bufferPtr = fpdfview.FPDFBitmapGetBuffer(bitmapHandle);
                if (bufferPtr == IntPtr.Zero) return null;

                // 计算 stride
                int stride = fpdfview.FPDFBitmapGetStride(bitmapHandle);
                int byteCount = stride * height;

                // 复制像素数据
                byte[] pixels = new byte[byteCount];
                Marshal.Copy(bufferPtr, pixels, 0, byteCount);

                // 创建 System.Drawing.Bitmap
                var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
                try
                {
                    return new Bitmap(width, height, stride, PixelFormat.Format32bppArgb, handle.AddrOfPinnedObject());
                }
                finally
                {
                    handle.Free();
                }
            }
            finally
            {
                fpdfview.FPDFBitmapDestroy(bitmapHandle);
            }
        }
        catch
        {
            return null;
        }
    }

    /// <summary>将位图压缩为 JPEG 并返回内存流。</summary>
    private MemoryStream? CompressBitmapToJpeg(Bitmap bitmap, int quality)
    {
        try
        {
            var stream = new MemoryStream();

            // 设置 JPEG 编码参数
            var encoderParams = new EncoderParameters(1);
            encoderParams.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);

            // 获取 JPEG 编码器
            var jpegCodec = ImageCodecInfo.GetImageEncoders()
                .FirstOrDefault(c => c.FormatID == ImageFormat.Jpeg.Guid);

            if (jpegCodec == null)
            {
                // 回退到默认保存
                bitmap.Save(stream, ImageFormat.Jpeg);
            }
            else
            {
                bitmap.Save(stream, jpegCodec, encoderParams);
            }

            stream.Position = 0;
            return stream;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>将 JPEG 流绘制到 PDF 页面。</summary>
    private void DrawJpegOnPage(PdfPage page, MemoryStream jpegStream)
    {
        try
        {
            using var xGraphics = XGraphics.FromPdfPage(page);

            // 从流创建 XImage
            var xImage = XImage.FromStream(jpegStream);

            // 绘制图像填充整个页面
            var rect = new XRect(0, 0, page.Width.Point, page.Height.Point);
            xGraphics.DrawImage(xImage, rect);
        }
        catch
        {
            // 绘制失败不影响整体流程
        }
    }

    // 旧的压缩方法已移除，现在使用 PDFium 渲染方式实现真正的压缩

    /// <summary>批量压缩 PDF 文件。</summary>
    public async Task<List<(string FilePath, bool Success, long CompressedSize, string? Error)>> BatchCompressAsync(
        IReadOnlyList<Models.PdfCompressItem> items,
        string outputFolder,
        PdfCompressMode mode,
        long? customTargetSizeBytes = null,
        IProgress<(int Completed, int Total, string CurrentFile)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var results = new List<(string FilePath, bool Success, long CompressedSize, string? Error)>();

        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            progress?.Report((i, items.Count, item.DisplayName));

            if (item.HasError)
            {
                results.Add((item.FilePath, false, 0, "File has errors"));
                continue;
            }

            var outputPath = Path.Combine(outputFolder, $"{Path.GetFileNameWithoutExtension(item.DisplayName)}_compressed.pdf");

            // 确保文件名唯一
            int suffix = 1;
            while (File.Exists(outputPath))
            {
                outputPath = Path.Combine(outputFolder, $"{Path.GetFileNameWithoutExtension(item.DisplayName)}_compressed({suffix}).pdf");
                suffix++;
            }

            var result = await CompressAsync(
                item.FilePath,
                outputPath,
                mode,
                customTargetSizeBytes,
                null,
                cancellationToken);

            results.Add((item.FilePath, result.Success, result.CompressedSize, result.Error));
        }

        return results;
    }
}
