namespace OCRTools.Ai.Table;

/// <summary>Paddle <c>TableLabelDecode.decode</c> 的 C# 移植（SLANet loc + structure softmax）。</summary>
public sealed class PpSlanetLabelDecode
{
    private readonly string[] _character;
    private readonly int _begIdx;
    private readonly int _endIdx;
    private readonly HashSet<int> _ignored;
    private readonly HashSet<string> _tdTokenSet;

    public PpSlanetLabelDecode(string[] character)
    {
        _character = character;
        _begIdx = Array.IndexOf(character, TableStructureDictionary.BegStr);
        _endIdx = Array.IndexOf(character, TableStructureDictionary.EndStr);
        _ignored = [_begIdx, _endIdx];
        _tdTokenSet = new HashSet<string>(TableStructureDictionary.TdTokens, StringComparer.Ordinal);
    }

    public SlanetDecodeResult Decode(
        ReadOnlySpan<float> structureProbsFlat,
        int seqLen,
        int numClass,
        ReadOnlySpan<float> locPredsFlat,
        ReadOnlySpan<float> shape6)
    {
        // structureProbs: [seqLen, numClass] row-major batch 1
        var structureList = new List<string>();
        var bboxList = new List<float[]>();
        var closingTdPredIndices = new List<int>();

        var h = shape6[0];
        var w = shape6[1];

        for (var idx = 0; idx < seqLen; idx++)
        {
            var rowOff = idx * numClass;
            var maxP = float.NegativeInfinity;
            var charIdx = 0;
            for (var c = 0; c < numClass; c++)
            {
                var v = structureProbsFlat[rowOff + c];
                if (v > maxP)
                {
                    maxP = v;
                    charIdx = c;
                }
            }

            if (idx > 0 && charIdx == _endIdx)
            {
                break;
            }

            if (_ignored.Contains(charIdx))
            {
                continue;
            }

            var text = _character[charIdx];
            if (_tdTokenSet.Contains(text))
            {
                var box = new float[8];
                var baseOff = idx * 8;
                for (var k = 0; k < 8; k++)
                {
                    box[k] = locPredsFlat[baseOff + k];
                }

                BboxDecodeInPlace(box, h, w);
                bboxList.Add(box);
                if (string.Equals(text, "</td>", StringComparison.Ordinal))
                {
                    closingTdPredIndices.Add(bboxList.Count - 1);
                }
            }

            structureList.Add(text);
        }

        return new SlanetDecodeResult(structureList, bboxList, closingTdPredIndices);
    }

    private static void BboxDecodeInPlace(float[] bbox, float h, float w)
    {
        for (var i = 0; i < 8; i += 2)
        {
            bbox[i] *= w;
            bbox[i + 1] *= h;
        }
    }
}

public sealed class SlanetDecodeResult
{
    public SlanetDecodeResult(
        List<string> structureTags,
        List<float[]> cellBboxes,
        List<int> closingTdPredIndices)
    {
        StructureTags = structureTags;
        CellBboxes = cellBboxes;
        ClosingTdPredIndices = closingTdPredIndices;
    }

    public List<string> StructureTags { get; }
    public List<float[]> CellBboxes { get; }
    /// <summary>第 k 个 <c>&lt;/td&gt;</c> 在 <see cref="CellBboxes"/> 中的索引 j（与 Paddle TableMatch 的 pred_box 下标一致）。</summary>
    public List<int> ClosingTdPredIndices { get; }
}
