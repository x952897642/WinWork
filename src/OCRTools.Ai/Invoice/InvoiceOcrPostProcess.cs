using OCRTools.Ai.Layout;

namespace OCRTools.Ai.Invoice;

public static class InvoiceOcrPostProcess
{
    /// <summary>
    /// 使用 PP-Structure CDLA 版面模型在整图上检测区域，并将 umi-ocr 行按几何关系挂到各区域。
    /// </summary>
    public static InvoicePostProcessResult Run(
        ReadOnlySpan<byte> imageBytes,
        int imageWidth,
        int imageHeight,
        IReadOnlyList<OcrLineGeom> lines,
        PpLayoutCdlaRunner runner)
    {
        var (boxes, scores, names) = runner.Run(imageBytes, imageWidth, imageHeight);
        var regions = new List<InvoiceLayoutRegion>();
        for (var i = 0; i < boxes.Count; i++)
        {
            var b = boxes[i];
            regions.Add(new InvoiceLayoutRegion
            {
                Label = names[i],
                Score = scores[i],
                X1 = b[0],
                Y1 = b[1],
                X2 = b[2],
                Y2 = b[3],
                MergedText = MergeLinesInBox(lines, b),
            });
        }

        return new InvoicePostProcessResult { Regions = regions };
    }

    private static string MergeLinesInBox(IReadOnlyList<OcrLineGeom> lines, float[] box)
    {
        var picked = new List<OcrLineGeom>();
        foreach (var ln in lines)
        {
            if (LineBelongsToBox(ln, box))
            {
                picked.Add(ln);
            }
        }

        if (picked.Count == 0)
        {
            return string.Empty;
        }

        picked.Sort((a, b) =>
            Math.Abs(a.Y1 - b.Y1) > 2f ? a.Y1.CompareTo(b.Y1) : a.X1.CompareTo(b.X1));
        return string.Join('\n', picked.Select(p => p.Text.Trim()));
    }

    private static bool LineBelongsToBox(OcrLineGeom ln, float[] box)
    {
        var cx = (ln.X1 + ln.X2) * 0.5f;
        var cy = (ln.Y1 + ln.Y2) * 0.5f;
        if (cx >= box[0] && cx <= box[2] && cy >= box[1] && cy <= box[3])
        {
            return true;
        }

        return Iou(ln.X1, ln.Y1, ln.X2, ln.Y2, box[0], box[1], box[2], box[3]) >= 0.12f;
    }

    private static float Iou(float ax1, float ay1, float ax2, float ay2, float bx1, float by1, float bx2, float by2)
    {
        var ix1 = Math.Max(ax1, bx1);
        var iy1 = Math.Max(ay1, by1);
        var ix2 = Math.Min(ax2, bx2);
        var iy2 = Math.Min(ay2, by2);
        var iw = Math.Max(0f, ix2 - ix1);
        var ih = Math.Max(0f, iy2 - iy1);
        var inter = iw * ih;
        var a = Math.Max(0f, ax2 - ax1) * Math.Max(0f, ay2 - ay1);
        var b = Math.Max(0f, bx2 - bx1) * Math.Max(0f, by2 - by1);
        return inter / (a + b - inter + 1e-5f);
    }
}
