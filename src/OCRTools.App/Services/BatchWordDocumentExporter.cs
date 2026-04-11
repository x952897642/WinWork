using System.Collections.Generic;
using System.IO;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using OCRTools.OcrProviders;
using Windows.Foundation;

namespace OCRTools_App.Services;

public static class BatchWordDocumentExporter
{
    /// <summary>按 96 DPI 将像素差转为 Word 缩进单位（twips，1/20 磅）。</summary>
    private const double PixelsToTwips = 1440.0 / 96.0;

    /// <summary>小于该像素差的偏移视为对齐噪声，不单独加缩进。</summary>
    private const double IndentThresholdPixels = 2.5;

    /// <summary>单段左缩进上限（约 5 英寸），防止异常坐标。</summary>
    private const int MaxLeftIndentTwips = 7200;

    /// <summary>参与缩进计算的最小框尺寸（像素）。</summary>
    private const double MinRectSize = 2.0;

    public static void Export(IReadOnlyList<(string SectionTitle, OcrResult Result)> sections, Stream outputStream)
    {
        using var doc = WordprocessingDocument.Create(outputStream, WordprocessingDocumentType.Document, true);
        var mainPart = doc.AddMainDocumentPart();
        var body = new Body();
        mainPart.Document = new Document(body);

        for (var i = 0; i < sections.Count; i++)
        {
            var (title, result) = sections[i];
            if (i > 0)
            {
                body.AppendChild(new Paragraph(new Run(new Break { Type = BreakValues.Page })));
            }

            body.AppendChild(CreateTitleParagraph(title));
            body.AppendChild(new Paragraph());

            var lines = result.Lines;
            if (lines is { Count: > 0 })
            {
                // 以 umi-ocr 解析出的 OcrLine 为「一行」= Word 一段；系统 OCR 的 Lines 仅形状兼容，行内 Y 可能不齐。
                // 段间即换行；缩进只看行首词框 X。
                var sectionMinLeft = GetSectionMinLeft(lines);
                foreach (var line in lines)
                {
                    body.AppendChild(CreateLineParagraph(line, sectionMinLeft));
                }
            }
            else if (!string.IsNullOrWhiteSpace(result.Text))
            {
                // 无结构化行时按换行拆成多段，避免整坨文本挤成一段。
                foreach (var segment in SplitPhysicalLines(result.Text))
                {
                    if (segment.Length == 0)
                    {
                        body.AppendChild(new Paragraph());
                    }
                    else
                    {
                        body.AppendChild(new Paragraph(new Run(CreateText(SanitizeForOpenXml(segment)))));
                    }
                }
            }
        }

        mainPart.Document.Save();
    }

    private static bool IsMeaningfulRect(Rect r) =>
        r.Width >= MinRectSize && r.Height >= MinRectSize;

    /// <summary>本节（单张图）中所有有效词块的最左 X，作为「顶格」参考。</summary>
    private static double GetSectionMinLeft(IReadOnlyList<OcrLine> lines)
    {
        var min = double.MaxValue;
        foreach (var line in lines)
        {
            foreach (var w in line.Words)
            {
                if (!IsMeaningfulRect(w.BoundingRect))
                {
                    continue;
                }

                var x = w.BoundingRect.X;
                if (x < min)
                {
                    min = x;
                }
            }
        }

        return min >= double.MaxValue - 1 ? 0 : min;
    }

    /// <summary>行首缩进：取该行在识别顺序上第一个有效词框的 X（与按 Y 分行后的阅读顺序一致）。</summary>
    private static double? GetLineStartLeft(OcrLine line)
    {
        foreach (var w in line.Words)
        {
            if (!IsMeaningfulRect(w.BoundingRect))
            {
                continue;
            }

            return w.BoundingRect.X;
        }

        return null;
    }

    private static ParagraphProperties? BuildIndentFromGeometry(double sectionMinLeft, double? lineStartLeft)
    {
        if (!lineStartLeft.HasValue)
        {
            return null;
        }

        var deltaPx = System.Math.Max(0, lineStartLeft.Value - sectionMinLeft);
        if (deltaPx < IndentThresholdPixels)
        {
            return null;
        }

        var twips = (int)System.Math.Round(deltaPx * PixelsToTwips);
        twips = System.Math.Clamp(twips, 0, MaxLeftIndentTwips);
        if (twips <= 0)
        {
            return null;
        }

        return new ParagraphProperties(new Indentation { Left = twips.ToString() });
    }

    private static Paragraph CreateTitleParagraph(string title)
    {
        return new Paragraph(
            new ParagraphProperties(new KeepNext()),
            new Run(
                new RunProperties(
                    new Bold(),
                    new FontSize { Val = "32" }),
                CreateText(SanitizeForOpenXml(title))));
    }

    /// <summary>一段对应 OCR 一行；仅段左缩进来自行首坐标，段内多 Run 仅用于置信底纹，由 Word 自动换行排版。</summary>
    private static Paragraph CreateLineParagraph(OcrLine line, double sectionMinLeft)
    {
        var p = new Paragraph();
        var indentProps = BuildIndentFromGeometry(sectionMinLeft, GetLineStartLeft(line));
        if (indentProps is not null)
        {
            p.AppendChild(indentProps);
        }

        if (line.Words.Count == 0)
        {
            p.AppendChild(new Run(CreateText(SanitizeForOpenXml(line.Text ?? string.Empty))));
            return p;
        }

        for (var i = 0; i < line.Words.Count; i++)
        {
            var word = line.Words[i];
            var shadingHex = OcrConfidenceHelper.GetWordExportShadingHex(word.Confidence);
            var text = CreateText(SanitizeForOpenXml((word.Text ?? string.Empty)));
            if (shadingHex is not null)
            {
                var runProps = new RunProperties(
                    new Shading
                    {
                        Val = ShadingPatternValues.Clear,
                        Color = "auto",
                        Fill = shadingHex,
                    });
                p.AppendChild(new Run(runProps, text));
            }
            else
            {
                p.AppendChild(new Run(text));
            }

            if (i < line.Words.Count - 1)
            {
                p.AppendChild(new Run(CreateText(" ")));
            }
        }

        return p;
    }

    private static IEnumerable<string> SplitPhysicalLines(string text)
    {
        var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        return normalized.Split('\n');
    }

    private static Text CreateText(string value) =>
        new(value) { Space = SpaceProcessingModeValues.Preserve };

    /// <summary>
    /// 移除 Open XML 文本中非法控制字符，避免序列化或 Word 打开失败。
    /// </summary>
    public static string SanitizeForOpenXml(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            var v = rune.Value;
            if (v is '\t' or '\n' or '\r')
            {
                sb.Append(rune.ToString());
                continue;
            }

            if (v < 0x20)
            {
                continue;
            }

            if (v is >= 0xD800 and <= 0xDFFF)
            {
                continue;
            }

            if (v is 0xFFFE or 0xFFFF)
            {
                continue;
            }

            sb.Append(rune.ToString());
        }

        return sb.ToString();
    }
}
