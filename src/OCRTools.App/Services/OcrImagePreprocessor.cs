using System;
using System.Linq;
using OpenCvSharp;

namespace OCRTools_App.Services;

/// <summary>
/// 使用 OpenCvSharp（OpenCV）的 OCR 预处理：灰度、裁边、按长边缩放、CLAHE、双边去噪、倾斜校正、可选透视拉平、可选自适应二值化。
/// 避免旧版「按 DPI 强行缩放」在 96dpi 截图上巨幅放大导致发糊，以及全局 Otsu 破坏深度学习检测/识别所需灰阶细节。
/// </summary>
public static class OcrImagePreprocessor
{
    private const int OcrMinLongEdge = 720;
    private const int OcrMaxLongEdge = 2048;
    private const int DeskewThumbMaxSide = 640;
    private const double DeskewMinAngleAbs = 0.35;
    private const double DeskewAngleStep = 0.5;

    /// <summary>
    /// 按选项生成供 OCR 使用的 PNG 字节；<see cref="OcrImagePreprocessOptions.HasWork"/> 为 false 时返回传入引用（不复制）。
    /// </summary>
    public static byte[] PrepareForOcr(byte[] imageBytes, OcrImagePreprocessOptions options)
    {
        if (!options.HasWork || imageBytes.Length == 0)
        {
            return imageBytes;
        }

        Mat? work = null;
        try
        {
            work = DecodeToGray(imageBytes);
            if (work is null || work.Empty())
            {
                return imageBytes;
            }

            if (options.TrimMargins)
            {
                var t = TrimWhitespaceMargins(work);
                work.Dispose();
                work = t;
            }

            if (options.NormalizeLongEdge)
            {
                var t = ResizeToOcrLongEdge(work);
                work.Dispose();
                work = t;
            }

            if (options.ContrastClahe)
            {
                using var clahe = Cv2.CreateCLAHE(2.0, new Size(8, 8));
                var enhanced = new Mat();
                clahe.Apply(work, enhanced);
                work.Dispose();
                work = enhanced;
            }

            if (options.Denoise)
            {
                var den = new Mat();
                Cv2.BilateralFilter(work, den, d: 5, sigmaColor: 45, sigmaSpace: 45);
                work.Dispose();
                work = den;
            }

            if (options.Deskew)
            {
                var deskewed = DeskewGray(work);
                work.Dispose();
                work = deskewed;
            }

            if (options.PerspectiveCorrection)
            {
                var warped = TryPerspectiveFlatten(work);
                if (warped is not null)
                {
                    work.Dispose();
                    work = warped;
                }
            }

            if (options.Binarize)
            {
                var bin = new Mat();
                Cv2.AdaptiveThreshold(
                    work,
                    bin,
                    255,
                    AdaptiveThresholdTypes.GaussianC,
                    ThresholdTypes.Binary,
                    blockSize: 35,
                    c: 9);
                work.Dispose();
                work = bin;
            }

            using var bgrOut = new Mat();
            Cv2.CvtColor(work, bgrOut, ColorConversionCodes.GRAY2BGR);
            Cv2.ImEncode(".png", bgrOut, out var png);
            return png.ToArray();
        }
        catch
        {
            return imageBytes;
        }
        finally
        {
            work?.Dispose();
        }
    }

    private static Mat? DecodeToGray(ReadOnlySpan<byte> imageBytes)
    {
        using var color = Cv2.ImDecode(imageBytes, ImreadModes.Unchanged);
        if (color.Empty())
        {
            return null;
        }

        var gray = new Mat();
        switch (color.Channels())
        {
            case 4:
                Cv2.CvtColor(color, gray, ColorConversionCodes.BGRA2GRAY);
                break;
            case 3:
                Cv2.CvtColor(color, gray, ColorConversionCodes.BGR2GRAY);
                break;
            case 1:
                color.CopyTo(gray);
                break;
            default:
                gray.Dispose();
                return null;
        }

        return gray;
    }

    /// <summary>按近似白边裁切内容区域（适合文档/截图白底）。</summary>
    private static Mat TrimWhitespaceMargins(Mat gray)
    {
        using var inv = new Mat();
        Cv2.Threshold(gray, inv, 250, 255, ThresholdTypes.BinaryInv);
        if (Cv2.CountNonZero(inv) < 120)
        {
            return gray.Clone();
        }

        var r = Cv2.BoundingRect(inv);
        if (r.Width < 24 || r.Height < 24)
        {
            return gray.Clone();
        }

        const int pad = 6;
        r.X = Math.Max(0, r.X - pad);
        r.Y = Math.Max(0, r.Y - pad);
        r.Width = Math.Min(gray.Cols - r.X, r.Width + 2 * pad);
        r.Height = Math.Min(gray.Rows - r.Y, r.Height + 2 * pad);
        using var roi = new Mat(gray, r);
        return roi.Clone();
    }

    /// <summary>将较长边限制在 [720, 2048] 像素内；过大用区域插值缩小，过小用双三次放大。不读取 DPI。</summary>
    private static Mat ResizeToOcrLongEdge(Mat gray)
    {
        int w = gray.Cols;
        int h = gray.Rows;
        int le = Math.Max(w, h);
        double scale = 1.0;
        if (le > OcrMaxLongEdge)
        {
            scale = OcrMaxLongEdge / (double)le;
        }
        else if (le < OcrMinLongEdge)
        {
            scale = OcrMinLongEdge / (double)le;
        }

        if (Math.Abs(scale - 1.0) < 0.001)
        {
            return gray.Clone();
        }

        int nw = Math.Max(1, (int)Math.Round(w * scale));
        int nh = Math.Max(1, (int)Math.Round(h * scale));
        var dst = new Mat();
        var inter = scale < 1.0 ? InterpolationFlags.Area : InterpolationFlags.Cubic;
        Cv2.Resize(gray, dst, new Size(nw, nh), 0, 0, inter);
        return dst;
    }

    private static Mat DeskewGray(Mat gray)
    {
        using var small = new Mat();
        double maxSide = Math.Max(gray.Cols, gray.Rows);
        double scale = DeskewThumbMaxSide / maxSide;
        if (scale < 1.0)
        {
            Cv2.Resize(gray, small, new Size(), scale, scale, InterpolationFlags.Area);
        }
        else
        {
            gray.CopyTo(small);
        }

        using var edges = new Mat();
        Cv2.Canny(small, edges, 60, 180, apertureSize: 3, L2gradient: true);

        double bestAngle = 0;
        double bestScore = double.MinValue;
        for (double a = -6.0; a <= 6.001; a += DeskewAngleStep)
        {
            using var rotMat = Cv2.GetRotationMatrix2D(new Point2f(small.Cols * 0.5f, small.Rows * 0.5f), a, 1.0);
            using var rotated = new Mat();
            Cv2.WarpAffine(edges, rotated, rotMat, small.Size(), InterpolationFlags.Linear, BorderTypes.Replicate);
            double score = HorizontalProjectionVarianceOfRows(rotated);
            if (score > bestScore)
            {
                bestScore = score;
                bestAngle = a;
            }
        }

        if (Math.Abs(bestAngle) < DeskewMinAngleAbs)
        {
            return gray.Clone();
        }

        var center = new Point2f(gray.Cols * 0.5f, gray.Rows * 0.5f);
        using var m = Cv2.GetRotationMatrix2D(center, bestAngle, 1.0);
        var dst = new Mat();
        Cv2.WarpAffine(gray, dst, m, gray.Size(), InterpolationFlags.Cubic, BorderTypes.Constant, Scalar.White);
        return dst;
    }

    private static double HorizontalProjectionVarianceOfRows(Mat gray8u1)
    {
        int h = gray8u1.Rows;
        int w = gray8u1.Cols;
        if (h <= 1 || w <= 0)
        {
            return 0;
        }

        var rowSums = new double[h];
        for (int y = 0; y < h; y++)
        {
            double s = 0;
            for (int x = 0; x < w; x++)
            {
                s += gray8u1.At<byte>(y, x);
            }

            rowSums[y] = s;
        }

        double mean = 0;
        for (int y = 0; y < h; y++)
        {
            mean += rowSums[y];
        }

        mean /= h;
        double v = 0;
        for (int y = 0; y < h; y++)
        {
            double d = rowSums[y] - mean;
            v += d * d;
        }

        return v / h;
    }

    private static Mat? TryPerspectiveFlatten(Mat gray)
    {
        using var blur = new Mat();
        Cv2.GaussianBlur(gray, blur, new Size(5, 5), 0);
        using var edges = new Mat();
        Cv2.Canny(blur, edges, 70, 200, apertureSize: 3, L2gradient: true);
        Cv2.FindContours(edges, out Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);

        Point[]? bestQuad = null;
        double bestArea = 0;
        double imgArea = gray.Rows * (double)gray.Cols;

        foreach (var cnt in contours)
        {
            var peri = Cv2.ArcLength(cnt, true);
            if (peri < 80)
            {
                continue;
            }

            var approx = Cv2.ApproxPolyDP(cnt, 0.02 * peri, true);
            if (approx.Length != 4)
            {
                continue;
            }

            double area = Math.Abs(Cv2.ContourArea(approx));
            if (area < 0.18 * imgArea || area > 0.96 * imgArea)
            {
                continue;
            }

            if (!Cv2.IsContourConvex(approx))
            {
                continue;
            }

            if (area > bestArea)
            {
                bestArea = area;
                bestQuad = approx.Select(p => new Point(p.X, p.Y)).ToArray();
            }
        }

        if (bestQuad is null)
        {
            return null;
        }

        var ordered = OrderQuadForWarp(bestQuad);
        float wTop = Distance(ordered[0], ordered[1]);
        float wBot = Distance(ordered[3], ordered[2]);
        float hLeft = Distance(ordered[0], ordered[3]);
        float hRight = Distance(ordered[1], ordered[2]);
        int outW = (int)Math.Round(Math.Max(wTop, wBot));
        int outH = (int)Math.Round(Math.Max(hLeft, hRight));
        outW = Math.Clamp(outW, 48, 8192);
        outH = Math.Clamp(outH, 48, 8192);

        Point2f[] src =
        {
            ordered[0], ordered[1], ordered[2], ordered[3],
        };
        Point2f[] dstPts =
        {
            new(0, 0),
            new(outW - 1, 0),
            new(outW - 1, outH - 1),
            new(0, outH - 1),
        };

        using var m = Cv2.GetPerspectiveTransform(src, dstPts);
        var warped = new Mat();
        Cv2.WarpPerspective(gray, warped, m, new Size(outW, outH), InterpolationFlags.Cubic, BorderTypes.Replicate);
        return warped;
    }

    private static Point2f[] OrderQuadForWarp(Point[] pts)
    {
        var pf = pts.Select(p => new Point2f(p.X, p.Y)).ToArray();
        var bySum = pf.OrderBy(p => p.X + p.Y).ToArray();
        var tl = bySum[0];
        var br = bySum[3];
        var byDiff = pf.OrderBy(p => p.Y - p.X).ToArray();
        var tr = byDiff[0];
        var bl = byDiff[3];
        return new[] { tl, tr, br, bl };
    }

    private static float Distance(Point2f a, Point2f b)
    {
        float dx = a.X - b.X;
        float dy = a.Y - b.Y;
        return MathF.Sqrt(dx * dx + dy * dy);
    }
}
