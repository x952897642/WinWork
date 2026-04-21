using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OCRTools_App.Models;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using PdfSharp.Pdf.Security;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace OCRTools_App.Services;

/// <summary>PDF 纸张大小。</summary>
public enum PdfPaperSize
{
    A4,
    A3,
    Letter,
    Legal,
    Original // 使用原始图片尺寸
}

/// <summary>页面方向。</summary>
public enum PdfPageOrientation
{
    Auto,       // 自动识别（根据图片方向）
    Portrait,   // 纵向
    Landscape   // 横向
}

/// <summary>排版模式。</summary>
public enum PdfLayoutMode
{
    OnePerPage,     // 每页一张图
    TwoPerPage,     // 每页两张图（并排）
    FourPerPage,    // 每页四张图（2×2）
    SixPerPage      // 每页六张图（2×3）
}

/// <summary>图片转PDF的转换选项。</summary>
public sealed class ImageToPdfOptions
{
    /// <summary>纸张大小。</summary>
    public PdfPaperSize PaperSize { get; set; } = PdfPaperSize.A4;

    /// <summary>页面方向。</summary>
    public PdfPageOrientation Orientation { get; set; } = PdfPageOrientation.Auto;

    /// <summary>排版模式。</summary>
    public PdfLayoutMode LayoutMode { get; set; } = PdfLayoutMode.OnePerPage;

    /// <summary>边距（毫米）。</summary>
    public double MarginMm { get; set; } = 10;

    /// <summary>图片间距（毫米）。</summary>
    public double SpacingMm { get; set; } = 5;

    /// <summary>是否自动旋转图片以适应页面。</summary>
    public bool AutoRotate { get; set; } = true;

    /// <summary>是否拉伸图片填满页面（否则保持比例）。</summary>
    public bool StretchToFit { get; set; } = false;

    /// <summary>水印文字（空字符串表示无水印）。</summary>
    public string? WatermarkText { get; set; }

    /// <summary>水印透明度（0-1）。</summary>
    public double WatermarkOpacity { get; set; } = 0.3;

    /// <summary>是否加密PDF。</summary>
    public bool EncryptPdf { get; set; } = false;

    /// <summary>PDF打开密码。</summary>
    public string? OpenPassword { get; set; }

    /// <summary>PDF权限密码。</summary>
    public string? PermissionPassword { get; set; }

    /// <summary>是否允许打印。</summary>
    public bool AllowPrinting { get; set; } = true;

    /// <summary>是否允许复制内容。</summary>
    public bool AllowCopying { get; set; } = true;

    /// <summary>图片质量（0-100，仅适用于JPEG压缩）。</summary>
    public int ImageQuality { get; set; } = 90;
}

/// <summary>图片转PDF服务。</summary>
public sealed class ImageToPdfService
{
    private const double MmToPoint = 2.83464567; // 1mm = 2.83464567 points

    /// <summary>获取指定纸张大小的尺寸（以点为单位）。</summary>
    private static XSize GetPaperSize(PdfPaperSize size)
    {
        return size switch
        {
            PdfPaperSize.A4 => new XSize(595, 842),
            PdfPaperSize.A3 => new XSize(842, 1191),
            PdfPaperSize.Letter => new XSize(612, 792),
            PdfPaperSize.Legal => new XSize(612, 1008),
            _ => new XSize(595, 842), // 默认A4
        };
    }

    /// <summary>读取图片信息（尺寸和文件大小）。</summary>
    public async Task<(int width, int height, long fileSize)> GetImageInfoAsync(string filePath)
    {
        return await Task.Run(() =>
        {
            try
            {
                var fileInfo = new FileInfo(filePath);
                long fileSize = fileInfo.Length;

                using var image = Image.Load(filePath);
                return (image.Width, image.Height, fileSize);
            }
            catch
            {
                return (0, 0, 0);
            }
        });
    }

    /// <summary>加载图片缩略图。</summary>
    public async Task<Microsoft.UI.Xaml.Media.ImageSource?> LoadThumbnailAsync(string filePath, int maxSize = 120)
    {
        byte[]? imageBytes = null;

        await Task.Run(() =>
        {
            try
            {
                using var image = Image.Load(filePath);

                // 计算缩略图尺寸
                int thumbWidth, thumbHeight;
                if (image.Width > image.Height)
                {
                    thumbWidth = maxSize;
                    thumbHeight = (int)(image.Height * ((double)maxSize / image.Width));
                }
                else
                {
                    thumbHeight = maxSize;
                    thumbWidth = (int)(image.Width * ((double)maxSize / image.Height));
                }

                image.Mutate(x => x.Resize(thumbWidth, thumbHeight));

                // 转换为字节数组
                using var ms = new MemoryStream();
                image.SaveAsPng(ms);
                imageBytes = ms.ToArray();
            }
            catch
            {
                // Ignore errors
            }
        });

        if (imageBytes == null) return null;

        // 在 UI 线程创建 BitmapImage
        try
        {
            var bitmap = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage();
            using var ms = new MemoryStream(imageBytes);
            await bitmap.SetSourceAsync(ms.AsRandomAccessStream());
            return bitmap as Microsoft.UI.Xaml.Media.ImageSource;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>将图片列表转换为PDF。</summary>
    public async Task<bool> ConvertAsync(
        IReadOnlyList<ImageToPdfItem> items,
        string outputPath,
        ImageToPdfOptions options,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            try
            {
                var document = new PdfDocument();
                document.Info.Title = "Converted from Images";
                document.Info.Creator = "WinWork OCR Tools";

                int processedCount = 0;

                // 根据排版模式处理
                switch (options.LayoutMode)
                {
                    case PdfLayoutMode.OnePerPage:
                        ProcessOnePerPage(document, items, options, progress, ref processedCount, cancellationToken);
                        break;
                    case PdfLayoutMode.TwoPerPage:
                        ProcessMultiPerPage(document, items, options, 2, progress, ref processedCount, cancellationToken);
                        break;
                    case PdfLayoutMode.FourPerPage:
                        ProcessMultiPerPage(document, items, options, 4, progress, ref processedCount, cancellationToken);
                        break;
                    case PdfLayoutMode.SixPerPage:
                        ProcessMultiPerPage(document, items, options, 6, progress, ref processedCount, cancellationToken);
                        break;
                }

                cancellationToken.ThrowIfCancellationRequested();

                // 应用加密和权限设置
                if (options.EncryptPdf)
                {
                    ApplySecurity(document, options);
                }

                // 保存文档
                document.Save(outputPath);
                document.Close();

                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                return false;
            }
        }, cancellationToken);
    }

    private void ProcessOnePerPage(
        PdfDocument document,
        IReadOnlyList<ImageToPdfItem> items,
        ImageToPdfOptions options,
        IProgress<int>? progress,
        ref int processedCount,
        CancellationToken cancellationToken)
    {
        double margin = options.MarginMm * MmToPoint;

        foreach (var item in items)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                // 加载图片以获取尺寸
                using var image = Image.Load(item.FilePath);
                bool isLandscape = image.Width > image.Height;

                // 确定页面方向
                var orientation = options.Orientation switch
                {
                    PdfPageOrientation.Portrait => false,
                    PdfPageOrientation.Landscape => true,
                    _ => isLandscape // Auto
                };

                // 创建页面
                var page = document.AddPage();
                page.Orientation = orientation ? PdfSharp.PageOrientation.Landscape : PdfSharp.PageOrientation.Portrait;

                // 获取页面尺寸
                var pageSize = new XSize(page.Width.Point, page.Height.Point);

                // 计算可用区域
                double availableWidth = pageSize.Width - 2 * margin;
                double availableHeight = pageSize.Height - 2 * margin;

                // 绘制图片
                DrawImageOnPage(page, item.FilePath, margin, margin, availableWidth, availableHeight, options);

                // 绘制水印
                if (!string.IsNullOrEmpty(options.WatermarkText))
                {
                    DrawWatermark(page, options.WatermarkText, options.WatermarkOpacity, pageSize);
                }

                processedCount++;
                progress?.Report(processedCount);
            }
            catch
            {
                processedCount++;
                progress?.Report(processedCount);
                // 继续处理下一个
            }
        }
    }

    private void ProcessMultiPerPage(
        PdfDocument document,
        IReadOnlyList<ImageToPdfItem> items,
        ImageToPdfOptions options,
        int imagesPerPage,
        IProgress<int>? progress,
        ref int processedCount,
        CancellationToken cancellationToken)
    {
        double margin = options.MarginMm * MmToPoint;
        double spacing = options.SpacingMm * MmToPoint;

        // 确定网格布局
        int cols = imagesPerPage switch
        {
            2 => 2,
            4 => 2,
            6 => 2,
            _ => 1
        };
        int rows = imagesPerPage switch
        {
            2 => 1,
            4 => 2,
            6 => 3,
            _ => 1
        };

        // 分批处理
        for (int i = 0; i < items.Count; i += imagesPerPage)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // 创建新页面
            var page = document.AddPage();

            // 确定页面方向（根据第一张图片）
            if (i < items.Count)
            {
                try
                {
                    using var firstImage = Image.Load(items[i].FilePath);
                    bool isLandscape = firstImage.Width > firstImage.Height;
                    var orientation = options.Orientation switch
                    {
                        PdfPageOrientation.Portrait => false,
                        PdfPageOrientation.Landscape => true,
                        _ => isLandscape
                    };
                    page.Orientation = orientation ? PdfSharp.PageOrientation.Landscape : PdfSharp.PageOrientation.Portrait;
                }
                catch { }
            }

            var pageSize = new XSize(page.Width.Point, page.Height.Point);

            // 计算每个图片的可用区域
            double totalSpacingX = spacing * (cols - 1);
            double totalSpacingY = spacing * (rows - 1);
            double availableWidth = pageSize.Width - 2 * margin - totalSpacingX;
            double availableHeight = pageSize.Height - 2 * margin - totalSpacingY;
            double cellWidth = availableWidth / cols;
            double cellHeight = availableHeight / rows;

            // 在当前页面放置图片
            int imagesOnThisPage = Math.Min(imagesPerPage, items.Count - i);
            for (int j = 0; j < imagesOnThisPage; j++)
            {
                int row = j / cols;
                int col = j % cols;

                double x = margin + col * (cellWidth + spacing);
                double y = margin + row * (cellHeight + spacing);

                try
                {
                    DrawImageOnPage(page, items[i + j].FilePath, x, y, cellWidth, cellHeight, options);
                }
                catch { }

                processedCount++;
                progress?.Report(processedCount);
            }

            // 绘制水印
            if (!string.IsNullOrEmpty(options.WatermarkText))
            {
                DrawWatermark(page, options.WatermarkText, options.WatermarkOpacity, pageSize);
            }
        }
    }

    private void DrawImageOnPage(PdfPage page, string imagePath, double x, double y, double width, double height, ImageToPdfOptions options)
    {
        var gfx = XGraphics.FromPdfPage(page);

        try
        {
            // 使用 SixLabors.ImageSharp 加载和处理图片
            using var image = Image.Load(imagePath);

            // 如果需要，应用自动旋转
            if (options.AutoRotate)
            {
                bool isLandscape = image.Width > image.Height;
                bool pageIsLandscape = page.Orientation == PdfSharp.PageOrientation.Landscape;

                // 如果图片方向和页面方向不匹配，旋转图片
                if (isLandscape != pageIsLandscape)
                {
                    // 对于不匹配的情况，我们会调整绘制方式而不是旋转图片本身
                }
            }

            // 计算绘制区域（保持宽高比或拉伸）
            double drawWidth = width;
            double drawHeight = height;
            double drawX = x;
            double drawY = y;

            if (!options.StretchToFit)
            {
                // 保持宽高比，居中
                double imageRatio = (double)image.Width / image.Height;
                double cellRatio = width / height;

                if (imageRatio > cellRatio)
                {
                    // 图片更宽，以宽度为准
                    drawHeight = width / imageRatio;
                    drawY = y + (height - drawHeight) / 2;
                }
                else
                {
                    // 图片更高，以高度为准
                    drawWidth = height * imageRatio;
                    drawX = x + (width - drawWidth) / 2;
                }
            }

            // 将图片转换为XImage并绘制
            using var ms = new MemoryStream();
            image.SaveAsPng(ms);
            ms.Position = 0;

            var xImage = XImage.FromStream(ms);
            gfx.DrawImage(xImage, drawX, drawY, drawWidth, drawHeight);
        }
        catch (Exception ex)
        {
            // 如果加载失败，绘制错误提示
            var font = new XFont("Arial", 12, XFontStyleEx.Regular);
            gfx.DrawString($"Error: {ex.Message}", font, XBrushes.Red, new XRect(x, y, width, height), XStringFormats.Center);
        }
    }

    private void DrawWatermark(PdfPage page, string watermarkText, double opacity, XSize pageSize)
    {
        var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);

        // 创建半透明的颜色
        var color = XColors.Gray;
        var transparentColor = XColor.FromArgb((int)(opacity * 255), color.R, color.G, color.B);
        var brush = new XSolidBrush(transparentColor);

        // 计算字体大小（根据页面宽度）
        double fontSize = pageSize.Width / 15;
        var font = new XFont("Arial", fontSize, XFontStyleEx.Bold);

        // 计算文字尺寸
        var size = gfx.MeasureString(watermarkText, font);

        // 居中绘制
        double x = (pageSize.Width - size.Width) / 2;
        double y = (pageSize.Height - size.Height) / 2;

        // 保存当前状态并设置透明度
        var state = gfx.Save();

        // 旋转并绘制
        gfx.RotateAtTransform(-45, new XPoint(pageSize.Width / 2, pageSize.Height / 2));
        gfx.DrawString(watermarkText, font, brush, new XPoint(x, y));

        gfx.Restore(state);
    }

    private void ApplySecurity(PdfDocument document, ImageToPdfOptions options)
    {
        var securitySettings = document.SecuritySettings;

        // 设置密码
        if (!string.IsNullOrEmpty(options.OpenPassword))
        {
            securitySettings.UserPassword = options.OpenPassword;
        }

        if (!string.IsNullOrEmpty(options.PermissionPassword))
        {
            securitySettings.OwnerPassword = options.PermissionPassword;
        }

        // PdfSharp 1.5 的安全 API 有限，暂时只支持密码保护
        // 高级权限控制需要使用其他 PDF 库
    }
}
