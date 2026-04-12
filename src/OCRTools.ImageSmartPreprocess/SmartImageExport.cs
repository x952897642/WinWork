using System.IO;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace OCRTools.ImageSmartPreprocess;

/// <summary>JPEG 导出与占位图（供应用历史缩略图等使用，避免 App 层再引用 ImageSharp）。</summary>
public static class SmartImageExport
{
    /// <summary>解码后按最长边限制缩放并写入 JPEG。</summary>
    public static Task WriteJpegMaxEdgeAsync(
        byte[] imageBytes,
        string outputFilePath,
        uint maxEdge,
        int jpegQualityPercent,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(
            () => WriteJpegMaxEdge(imageBytes, outputFilePath, maxEdge, jpegQualityPercent),
            cancellationToken);
    }

    private static void WriteJpegMaxEdge(byte[] imageBytes, string outputFilePath, uint maxEdge, int jpegQualityPercent)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outputFilePath)!);
        using var image = Image.Load<Rgba32>(imageBytes);
        int w = image.Width;
        int h = image.Height;
        int longest = Math.Max(w, h);
        if (longest > maxEdge && longest > 0)
        {
            double scale = maxEdge / (double)longest;
            int tw = Math.Max(1, (int)(w * scale));
            int th = Math.Max(1, (int)(h * scale));
            image.Mutate(ctx => ctx.Resize(tw, th, KnownResamplers.Lanczos3));
        }

        int q = Math.Clamp(jpegQualityPercent, 1, 100);
        var enc = new JpegEncoder { Quality = q };
        image.Save(outputFilePath, enc);
    }

    /// <summary>历史占位缩略图（灰底 JPEG）。</summary>
    public static byte[] CreateNeutralGrayJpeg(int edgePixels, int jpegQualityPercent)
    {
        edgePixels = Math.Clamp(edgePixels, 8, 512);
        using var img = new Image<Rgba32>(edgePixels, edgePixels, new Rgba32(220, 220, 220));
        using var ms = new MemoryStream();
        int q = Math.Clamp(jpegQualityPercent, 1, 100);
        img.SaveAsJpeg(ms, new JpegEncoder { Quality = q });
        return ms.ToArray();
    }
}
