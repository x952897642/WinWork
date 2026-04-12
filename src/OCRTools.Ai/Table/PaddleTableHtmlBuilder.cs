namespace OCRTools.Ai.Table;

/// <summary>Paddle <c>TableMatch</c>：OCR 检测框与单元格框匹配并生成 HTML。</summary>
public static class PaddleTableHtmlBuilder
{
    public static string BuildHtml(
        IReadOnlyList<string> wrappedStructureTags,
        IReadOnlyList<float[]> predBboxes,
        IReadOnlyList<int> closingTdPredIndices,
        IReadOnlyList<(float X1, float Y1, float X2, float Y2)> dtBoxes,
        IReadOnlyList<string> recTexts,
        bool filterOcrAboveTable = true)
    {
        if (predBboxes.Count == 0)
        {
            return string.Empty;
        }

        var dt = dtBoxes.ToList();
        var texts = recTexts.ToList();
        if (filterOcrAboveTable)
        {
            FilterOcrAboveTable(predBboxes, dt, texts);
        }

        var matched = MatchResult(dt, predBboxes);
        return GetPredHtml(wrappedStructureTags, closingTdPredIndices, matched, texts);
    }

    private static void FilterOcrAboveTable(
        IReadOnlyList<float[]> predBboxes,
        List<(float X1, float Y1, float X2, float Y2)> dtBoxes,
        List<string> recTexts)
    {
        var minPredY = predBboxes.SelectMany(b => Enumerable.Range(0, 4).Select(i => b[i * 2 + 1])).Min();
        for (var i = dtBoxes.Count - 1; i >= 0; i--)
        {
            var maxY = Math.Max(dtBoxes[i].Y1, dtBoxes[i].Y2);
            if (maxY < minPredY)
            {
                dtBoxes.RemoveAt(i);
                recTexts.RemoveAt(i);
            }
        }
    }

    private static Dictionary<int, List<int>> MatchResult(
        IReadOnlyList<(float X1, float Y1, float X2, float Y2)> dtBoxes,
        IReadOnlyList<float[]> predBboxes)
    {
        var matched = new Dictionary<int, List<int>>();
        for (var i = 0; i < dtBoxes.Count; i++)
        {
            var gt = dtBoxes[i];
            var bestOneMinusIou = float.PositiveInfinity;
            var bestDist = float.PositiveInfinity;
            var jPick = -1;
            for (var j = 0; j < predBboxes.Count; j++)
            {
                var pred = ToAxisAligned(predBboxes[j]);
                var d = Distance(gt, pred);
                var oneMinusIou = 1f - Iou(gt, pred);
                if (oneMinusIou < bestOneMinusIou ||
                    (Math.Abs(oneMinusIou - bestOneMinusIou) < 1e-6f && d < bestDist))
                {
                    bestOneMinusIou = oneMinusIou;
                    bestDist = d;
                    jPick = j;
                }
            }

            if (jPick < 0)
            {
                continue;
            }
            if (!matched.TryGetValue(jPick, out var list))
            {
                matched[jPick] = [i];
            }
            else
            {
                list.Add(i);
            }
        }

        return matched;
    }

    private static (float X1, float Y1, float X2, float Y2) ToAxisAligned(float[] predBox)
    {
        if (predBox.Length == 8)
        {
            var xs = new[] { predBox[0], predBox[2], predBox[4], predBox[6] };
            var ys = new[] { predBox[1], predBox[3], predBox[5], predBox[7] };
            return (xs.Min(), ys.Min(), xs.Max(), ys.Max());
        }

        return (predBox[0], predBox[1], predBox[2], predBox[3]);
    }

    private static float Distance(
        (float X1, float Y1, float X2, float Y2) box1,
        (float X1, float Y1, float X2, float Y2) box2)
    {
        var x1 = box1.X1;
        var y1 = box1.Y1;
        var x2 = box1.X2;
        var y2 = box1.Y2;
        var x3 = box2.X1;
        var y3 = box2.Y1;
        var x4 = box2.X2;
        var y4 = box2.Y2;
        var dis = Math.Abs(x3 - x1) + Math.Abs(y3 - y1) + Math.Abs(x4 - x2) + Math.Abs(y4 - y2);
        var dis2 = Math.Abs(x3 - x1) + Math.Abs(y3 - y1);
        var dis3 = Math.Abs(x4 - x2) + Math.Abs(y4 - y2);
        return dis + Math.Min(dis2, dis3);
    }

    private static float Iou(
        (float X1, float Y1, float X2, float Y2) a,
        (float X1, float Y1, float X2, float Y2) b)
    {
        var ix1 = Math.Max(a.X1, b.X1);
        var iy1 = Math.Max(a.Y1, b.Y1);
        var ix2 = Math.Min(a.X2, b.X2);
        var iy2 = Math.Min(a.Y2, b.Y2);
        var iw = Math.Max(0f, ix2 - ix1);
        var ih = Math.Max(0f, iy2 - iy1);
        var inter = iw * ih;
        var aA = Math.Max(0f, a.X2 - a.X1) * Math.Max(0f, a.Y2 - a.Y1);
        var bA = Math.Max(0f, b.X2 - b.X1) * Math.Max(0f, b.Y2 - b.Y1);
        return inter / (aA + bA - inter + 1e-5f);
    }

    private static string GetPredHtml(
        IReadOnlyList<string> predStructures,
        IReadOnlyList<int> closingTdPredIndices,
        IReadOnlyDictionary<int, List<int>> matchedIndex,
        IReadOnlyList<string> ocrContents)
    {
        var endHtml = new List<string>();
        var tdIndex = 0;
        foreach (var tag in predStructures)
        {
            if (tag.Contains("</td>", StringComparison.Ordinal))
            {
                if (string.Equals(tag, "<td></td>", StringComparison.Ordinal))
                {
                    endHtml.Add("<td>");
                }

                var j = tdIndex < closingTdPredIndices.Count ? closingTdPredIndices[tdIndex] : -1;
                if (j >= 0 && matchedIndex.TryGetValue(j, out var ocrIdxs))
                {
                    var bWith = ocrIdxs.Count > 0 &&
                                ocrIdxs[0] < ocrContents.Count &&
                                ocrContents[ocrIdxs[0]].Contains("<b>", StringComparison.Ordinal);
                    if (bWith)
                    {
                        endHtml.Add("<b>");
                    }

                    for (var i = 0; i < ocrIdxs.Count; i++)
                    {
                        var idx = ocrIdxs[i];
                        if ((uint)idx >= (uint)ocrContents.Count)
                        {
                            continue;
                        }

                        var content = ocrContents[idx];
                        if (ocrIdxs.Count > 1)
                        {
                            content = NormalizeMultiCellContent(content, i, ocrIdxs.Count);
                            if (content.Length == 0)
                            {
                                continue;
                            }
                        }

                        endHtml.Add(content);
                    }

                    if (bWith)
                    {
                        endHtml.Add("</b>");
                    }
                }

                if (string.Equals(tag, "<td></td>", StringComparison.Ordinal))
                {
                    endHtml.Add("</td>");
                }
                else
                {
                    endHtml.Add(tag);
                }

                tdIndex++;
            }
            else
            {
                endHtml.Add(tag);
            }
        }

        return string.Concat(endHtml);
    }

    private static string NormalizeMultiCellContent(string content, int i, int total)
    {
        if (content.Length == 0)
        {
            return string.Empty;
        }

        if (content[0] == ' ')
        {
            content = content[1..];
        }

        var bOpen = "<b>";
        var bClose = "</b>";
        var idxB = content.IndexOf(bOpen, StringComparison.Ordinal);
        if (idxB >= 0)
        {
            content = content[(idxB + bOpen.Length)..];
        }

        var idxE = content.LastIndexOf(bClose, StringComparison.Ordinal);
        if (idxE >= 0)
        {
            content = content[..idxE];
        }

        content = content.TrimEnd();
        if (content.Length == 0)
        {
            return string.Empty;
        }

        if (i != total - 1 && !content.EndsWith(' '))
        {
            content += " ";
        }

        return content;
    }
}
