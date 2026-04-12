using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace OCRTools.Ai.Table;

/// <summary>百度 PP-Structure <c>ch_ppstructure_mobile_v2_SLANet</c> ONNX 推理（表格结构分支）。</summary>
public sealed class PpSlanetTableRunner : IDisposable
{
    public const string InputName = "x";

    public static readonly string[] OutputNamesOrdered =
    [
        "p2o.fill_constant_15.tmp_0.1",
        "softmax_1.tmp_0",
    ];

    private readonly InferenceSession _session;
    private readonly PpSlanetLabelDecode _decode;

    public PpSlanetTableRunner(string modelPath, AiExecutionPreference preference)
    {
        _session = OnnxSessionFactory.CreateSession(modelPath, preference);
        var chars = TableStructureDictionary.LoadCharacters();
        _decode = new PpSlanetLabelDecode(chars);
    }

    /// <summary>原始结构标签（无 html 包裹）+ 单元格框 + <c>&lt;/td&gt;</c> 在框列表中的下标。</summary>
    public SlanetDecodeResult RunDecode(ReadOnlySpan<byte> imagePngOrJpeg)
    {
        var (inputTensor, shape6) = PpSlanetPreprocessor.BuildTensor(imagePngOrJpeg);
        var inputs = new List<NamedOnnxValue> { NamedOnnxValue.CreateFromTensor(InputName, inputTensor) };
        using var outputs = _session.Run(inputs, OutputNamesOrdered);
        var locT = outputs[0].AsTensor<float>() as DenseTensor<float>
            ?? throw new InvalidOperationException("loc 输出非 DenseTensor。");
        var probT = outputs[1].AsTensor<float>() as DenseTensor<float>
            ?? throw new InvalidOperationException("structure 输出非 DenseTensor。");

        var dims = probT.Dimensions.ToArray();
        if (dims.Length != 3 || dims[0] != 1)
        {
            throw new InvalidOperationException($"structure 形状异常: [{string.Join(",", dims)}]");
        }

        var seqLen = dims[1];
        var numClass = dims[2];
        var locDims = locT.Dimensions.ToArray();
        if (locDims.Length != 3 || locDims[0] != 1 || locDims[1] != seqLen || locDims[2] != 8)
        {
            throw new InvalidOperationException($"loc 形状异常: [{string.Join(",", locDims)}]");
        }

        var probFlat = new float[seqLen * numClass];
        for (var i = 0; i < seqLen; i++)
        {
            for (var c = 0; c < numClass; c++)
            {
                probFlat[i * numClass + c] = probT[0, i, c];
            }
        }

        var locFlat = new float[seqLen * 8];
        for (var i = 0; i < seqLen; i++)
        {
            for (var k = 0; k < 8; k++)
            {
                locFlat[i * 8 + k] = locT[0, i, k];
            }
        }

        return _decode.Decode(probFlat, seqLen, numClass, locFlat, shape6);
    }

    /// <summary>在解码结果外包 <c>&lt;html&gt;…&lt;table&gt;</c>，与 Paddle <c>TableStructurer</c> 一致。</summary>
    public static List<string> WrapStructureTags(IReadOnlyList<string> innerTags)
    {
        var list = new List<string> { "<html>", "<body>", "<table>" };
        list.AddRange(innerTags);
        list.Add("</table>");
        list.Add("</body>");
        list.Add("</html>");
        return list;
    }

    public void Dispose() => _session.Dispose();
}
