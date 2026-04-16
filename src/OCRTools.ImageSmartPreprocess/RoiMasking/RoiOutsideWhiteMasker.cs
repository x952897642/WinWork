using System.IO;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace OCRTools.ImageSmartPreprocess.RoiMasking;

public static class RoiOutsideWhiteMasker
{
    /// <summary>
    /// 将 ROI 以外区域涂白（保留原图尺寸），ROI 可按 paddingPx 外扩。
    /// 适合用于“只让 OCR 看到值区附近”，避免键值粘连（如“姓名：张三”整行框）。
    /// </summary>
    public static byte[] MaskOutsideToWhitePng(
        byte[] imageBytes,
        IReadOnlyList<(double X, double Y, double W, double H)> rois,
        int paddingPx = 6)
    {
        if (imageBytes is not { Length: > 0 } || rois.Count == 0)
        {
            return imageBytes;
        }

        paddingPx = Math.Clamp(paddingPx, 0, 128);

        using var src = Image.Load<Rgba32>(imageBytes);
        // 目标图先全白，再把 ROI 区域从原图贴回去
        using var dst = new Image<Rgba32>(src.Width, src.Height, Color.White.ToPixel<Rgba32>());

        foreach (var r in rois)
        {
            var rect = ToClampedRectangle(src.Width, src.Height, r.X, r.Y, r.W, r.H, paddingPx);
            if (rect.Width <= 0 || rect.Height <= 0)
            {
                continue;
            }

            using var patch = src.Clone(ctx => ctx.Crop(rect));
            dst.Mutate(ctx => ctx.DrawImage(patch, new Point(rect.X, rect.Y), 1f));
        }

        using var ms = new MemoryStream();
        dst.SaveAsPng(ms);
        return ms.ToArray();
    }

    private static Rectangle ToClampedRectangle(
        int imgW,
        int imgH,
        double x,
        double y,
        double w,
        double h,
        int paddingPx)
    {
        // 坐标来源为 OCR 输入图像像素坐标（可能为 double），这里四舍五入并做 padding 外扩
        var left = (int)Math.Floor(x) - paddingPx;
        var top = (int)Math.Floor(y) - paddingPx;
        var right = (int)Math.Ceiling(x + w) + paddingPx;
        var bottom = (int)Math.Ceiling(y + h) + paddingPx;

        left = Math.Clamp(left, 0, Math.Max(0, imgW - 1));
        top = Math.Clamp(top, 0, Math.Max(0, imgH - 1));
        right = Math.Clamp(right, 0, imgW);
        bottom = Math.Clamp(bottom, 0, imgH);

        var rw = Math.Max(0, right - left);
        var rh = Math.Max(0, bottom - top);
        return new Rectangle(left, top, rw, rh);
    }
}

