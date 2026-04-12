using System.Threading.Tasks;
using OCRTools.ImageSmartPreprocess;

namespace OCRTools_App.Services;

internal static class HistoryImageEncoding
{
    /// <summary>将图像缩放至最长边不超过 maxEdge 后写入 JPEG（ImageSharp）。</summary>
    public static Task WriteJpegMaxEdgeAsync(byte[] imageBytes, string outputFilePath, uint maxEdge, int jpegQualityPercent)
    {
        return SmartImageExport.WriteJpegMaxEdgeAsync(imageBytes, outputFilePath, maxEdge, jpegQualityPercent);
    }
}
