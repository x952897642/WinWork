using System;
using System.Collections.Generic;
using System.Linq;
using OCRTools.OcrProviders;

namespace OCRTools_App.Services;

public static class InvoiceRoiTextExtractor
{
    /// <summary>
    /// 从 umi-ocr 的词框中按 ROI 聚合文本。ROI 与 BoundingRect 均为像素坐标（相对 OCR 输入图）。
    /// </summary>
    public static (string Text, double? Confidence) ExtractByWords(OcrResult result, global::Windows.Foundation.Rect roi)
    {
        var lines = result.Lines;
        if (lines is null || lines.Count == 0)
        {
            return (string.Empty, null);
        }

        var picked = new List<OcrWord>();
        foreach (var line in lines)
        {
            foreach (var w in line.Words)
            {
                if (IsMeaningfulRect(w.BoundingRect) && IntersectsEnough(w.BoundingRect, roi))
                {
                    picked.Add(w);
                }
            }
        }

        if (picked.Count == 0)
        {
            return (string.Empty, null);
        }

        // 按阅读顺序：先 Y 再 X
        picked.Sort(static (a, b) =>
        {
            var ay = a.BoundingRect.Y;
            var by = b.BoundingRect.Y;
            var dy = ay.CompareTo(by);
            if (dy != 0) return dy;
            return a.BoundingRect.X.CompareTo(b.BoundingRect.X);
        });

        // 以“行”为单位做聚合：用词中心 Y 进行分簇，避免同一字段多行时丢换行
        var groups = GroupIntoVisualLines(picked);
        var text = string.Join("\n", groups.Select(g => string.Concat(g.Select(w => w.Text)).Trim()));

        // 置信度：取平均
        var avg = picked.Average(w => w.Confidence);
        return (text.Trim(), avg);
    }

    private static bool IsMeaningfulRect(global::Windows.Foundation.Rect r) =>
        r.Width >= 2 && r.Height >= 2;

    private static bool IntersectsEnough(global::Windows.Foundation.Rect word, global::Windows.Foundation.Rect roi)
    {
        // 更贴近用户预期：尽量只取框内字符。
        // 优先用“词框中心点落在 ROI 内”过滤，避免类似 “姓名：张三” 时把 “姓名：” 也捎带进来。
        var cx = word.X + word.Width * 0.5;
        var cy = word.Y + word.Height * 0.5;
        if (cx >= roi.X && cx <= roi.X + roi.Width && cy >= roi.Y && cy <= roi.Y + roi.Height)
        {
            return true;
        }

        // 对边缘情况做少量容忍：只有当词框绝大部分落在 ROI 内才算入
        var ix = Math.Max(word.X, roi.X);
        var iy = Math.Max(word.Y, roi.Y);
        var ax = Math.Min(word.X + word.Width, roi.X + roi.Width);
        var ay = Math.Min(word.Y + word.Height, roi.Y + roi.Height);
        var iw = ax - ix;
        var ih = ay - iy;
        if (iw <= 0 || ih <= 0)
        {
            return false;
        }

        var interArea = iw * ih;
        var wordArea = Math.Max(1e-3, word.Width * word.Height);
        return interArea / wordArea >= 0.80;
    }

    private static List<List<OcrWord>> GroupIntoVisualLines(List<OcrWord> words)
    {
        // 经验阈值：以中位高度为参考
        var heights = words.Select(w => Math.Max(1.0, w.BoundingRect.Height)).OrderBy(x => x).ToArray();
        var medianH = heights.Length == 0 ? 12.0 : heights[heights.Length / 2];
        var yThreshold = Math.Max(6.0, 0.55 * medianH);

        var lines = new List<List<OcrWord>>();
        foreach (var w in words)
        {
            var cy = w.BoundingRect.Y + w.BoundingRect.Height * 0.5;
            List<OcrWord>? best = null;
            double bestDy = double.MaxValue;

            foreach (var line in lines)
            {
                var anchor = line[0];
                var ay = anchor.BoundingRect.Y + anchor.BoundingRect.Height * 0.5;
                var dy = Math.Abs(cy - ay);
                if (dy < bestDy)
                {
                    bestDy = dy;
                    best = line;
                }
            }

            if (best is null || bestDy > yThreshold)
            {
                lines.Add(new List<OcrWord> { w });
            }
            else
            {
                best.Add(w);
            }
        }

        // 每行按 X 排序
        foreach (var line in lines)
        {
            line.Sort(static (a, b) => a.BoundingRect.X.CompareTo(b.BoundingRect.X));
        }

        // 行按 Y 排序
        lines.Sort(static (a, b) =>
        {
            var ay = a[0].BoundingRect.Y;
            var by = b[0].BoundingRect.Y;
            return ay.CompareTo(by);
        });

        return lines;
    }
}

