using System;
using System.IO;
using System.Threading.Tasks;
using OpenCvSharp;

namespace OCRTools_App.Services;

internal static class HistoryImageEncoding
{
    /// <summary>将图像缩放至最长边不超过 maxEdge 后写入 JPEG（OpenCV，与工程其它图像管线一致）。</summary>
    public static Task WriteJpegMaxEdgeAsync(byte[] imageBytes, string outputFilePath, uint maxEdge, int jpegQualityPercent)
    {
        return Task.Run(() =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(outputFilePath)!);
            using var mat = Cv2.ImDecode(imageBytes, ImreadModes.Color);
            if (mat.Empty())
            {
                return;
            }

            var w = mat.Width;
            var h = mat.Height;
            var longest = Math.Max(w, h);
            if (longest > maxEdge && longest > 0)
            {
                var scale = maxEdge / (double)longest;
                var tw = Math.Max(1, (int)(w * scale));
                var th = Math.Max(1, (int)(h * scale));
                Cv2.Resize(mat, mat, new OpenCvSharp.Size(tw, th), 0, 0, InterpolationFlags.Area);
            }

            var q = Math.Clamp(jpegQualityPercent, 1, 100);
            var prms = new[] { (int)ImwriteFlags.JpegQuality, q };
            Cv2.ImEncode(".jpg", mat, out var buf, prms);
            File.WriteAllBytes(outputFilePath, buf);
        });
    }
}
