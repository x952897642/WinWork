namespace OCRTools.Rag;

/// <summary>
/// 将长文本按字符数切分为重叠 chunk，适合 embedding 入库。
/// </summary>
public static class TextChunker
{
    /// <summary>
    /// 按段落优先、字符数兜底切分文本。
    /// </summary>
    /// <param name="text">原始文本</param>
    /// <param name="maxChunkSize">每块最大字符数（默认 500）</param>
    /// <param name="overlap">相邻块重叠字符数（默认 50）</param>
    public static List<string> Chunk(string text, int maxChunkSize = 500, int overlap = 50)
    {
        if (string.IsNullOrWhiteSpace(text))
            return [];

        // 先按段落（双换行）切分
        var paragraphs = text.Split(["\r\n\r\n", "\n\n"], StringSplitOptions.RemoveEmptyEntries);
        var chunks = new List<string>();
        var current = new System.Text.StringBuilder();

        foreach (var para in paragraphs)
        {
            var trimmed = para.Trim();
            if (trimmed.Length == 0) continue;

            if (current.Length + trimmed.Length + 1 <= maxChunkSize)
            {
                if (current.Length > 0) current.Append('\n');
                current.Append(trimmed);
            }
            else
            {
                if (current.Length > 0)
                {
                    chunks.Add(current.ToString());
                    // 保留尾部 overlap 字符作为下一块开头
                    var tail = current.ToString();
                    current.Clear();
                    if (overlap > 0 && tail.Length > overlap)
                        current.Append(tail[^overlap..]);
                }

                // 段落本身超长则强制按字符切
                if (trimmed.Length > maxChunkSize)
                {
                    var subChunks = SplitBySize(trimmed, maxChunkSize, overlap);
                    for (int i = 0; i < subChunks.Count - 1; i++)
                        chunks.Add(subChunks[i]);
                    current.Clear();
                    current.Append(subChunks[^1]);
                }
                else
                {
                    current.Append(trimmed);
                }
            }
        }

        if (current.Length > 0)
            chunks.Add(current.ToString());

        return chunks;
    }

    private static List<string> SplitBySize(string text, int size, int overlap)
    {
        var result = new List<string>();
        int start = 0;
        while (start < text.Length)
        {
            int end = Math.Min(start + size, text.Length);
            result.Add(text[start..end]);
            start += size - overlap;
            if (start >= text.Length) break;
        }

        return result;
    }
}
