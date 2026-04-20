using System.Text;
using System.Text.RegularExpressions;

namespace OCRTools.Rag;

/// <summary>
/// 极简 WordPiece tokenizer，兼容 bert-base-multilingual / MiniLM vocab.txt。
/// 仅用于推理，不支持训练。
/// </summary>
public sealed class BertTokenizer
{
    private readonly Dictionary<string, int> _vocab;
    private readonly int _clsId;
    private readonly int _sepId;
    private readonly int _unkId;
    private readonly int _padId;

    public BertTokenizer(string vocabPath)
    {
        _vocab = new Dictionary<string, int>(StringComparer.Ordinal);
        var lines = File.ReadAllLines(vocabPath, Encoding.UTF8);
        for (int i = 0; i < lines.Length; i++)
            _vocab[lines[i]] = i;

        _clsId = _vocab.GetValueOrDefault("[CLS]", 101);
        _sepId = _vocab.GetValueOrDefault("[SEP]", 102);
        _unkId = _vocab.GetValueOrDefault("[UNK]", 100);
        _padId = _vocab.GetValueOrDefault("[PAD]", 0);
    }

    /// <summary>返回 (input_ids, attention_mask, token_type_ids)，长度均为 maxLen。</summary>
    public (long[] inputIds, long[] attentionMask, long[] tokenTypeIds) Tokenize(string text, int maxLen)
    {
        var tokens = WordPieceTokenize(text);
        // 截断到 maxLen-2（留 CLS + SEP）
        if (tokens.Count > maxLen - 2)
            tokens = tokens.GetRange(0, maxLen - 2);

        var ids = new long[maxLen];
        var mask = new long[maxLen];
        var typeIds = new long[maxLen];

        ids[0] = _clsId;
        mask[0] = 1;
        for (int i = 0; i < tokens.Count; i++)
        {
            ids[i + 1] = tokens[i];
            mask[i + 1] = 1;
        }

        ids[tokens.Count + 1] = _sepId;
        mask[tokens.Count + 1] = 1;
        // 剩余 pad，已为 0

        return (ids, mask, typeIds);
    }

    private List<int> WordPieceTokenize(string text)
    {
        var result = new List<int>();
        // 基础清洗：小写 + 中文字符按字切分
        text = text.ToLowerInvariant();
        var words = SplitIntoWords(text);

        foreach (var word in words)
        {
            var pieces = WordPiece(word);
            result.AddRange(pieces);
        }

        return result;
    }

    private static IEnumerable<string> SplitIntoWords(string text)
    {
        var sb = new StringBuilder();
        foreach (char c in text)
        {
            if (IsCjk(c) || IsPunctuation(c))
            {
                if (sb.Length > 0) { yield return sb.ToString(); sb.Clear(); }
                yield return c.ToString();
            }
            else if (char.IsWhiteSpace(c))
            {
                if (sb.Length > 0) { yield return sb.ToString(); sb.Clear(); }
            }
            else
            {
                sb.Append(c);
            }
        }

        if (sb.Length > 0) yield return sb.ToString();
    }

    private List<int> WordPiece(string word)
    {
        var result = new List<int>();
        if (_vocab.TryGetValue(word, out var directId))
        {
            result.Add(directId);
            return result;
        }

        int start = 0;
        bool isBad = false;
        var subTokens = new List<int>();

        while (start < word.Length)
        {
            int end = word.Length;
            int? curId = null;
            while (start < end)
            {
                var substr = (start == 0 ? "" : "##") + word[start..end];
                if (_vocab.TryGetValue(substr, out var vid))
                {
                    curId = vid;
                    break;
                }

                end--;
            }

            if (curId is null) { isBad = true; break; }
            subTokens.Add(curId.Value);
            start = end;
        }

        result.AddRange(isBad ? [_unkId] : subTokens);
        return result;
    }

    private static bool IsCjk(char c) =>
        (c >= 0x4E00 && c <= 0x9FFF) ||
        (c >= 0x3400 && c <= 0x4DBF) ||
        (c >= 0x20000 && c <= 0x2A6DF) ||
        (c >= 0xF900 && c <= 0xFAFF);

    private static bool IsPunctuation(char c) =>
        char.IsPunctuation(c) || char.IsSymbol(c);
}
