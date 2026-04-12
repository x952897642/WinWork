using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace OCRTools.Ai.Layout;

/// <summary>运行 RapidLayout 导出的 layout_cdla.onnx（PicoDet + CDLA 10 类）。</summary>
public sealed class PpLayoutCdlaRunner : IDisposable
{
    public const string InputName = "image";

    /// <summary>score s8,s16,s32,s64 然后 box 同序（与 RapidLayout / ONNX 图一致）。</summary>
    public static readonly string[] OutputNamesOrdered =
    [
        "transpose_0.tmp_0",
        "transpose_2.tmp_0",
        "transpose_4.tmp_0",
        "transpose_6.tmp_0",
        "transpose_1.tmp_0",
        "transpose_3.tmp_0",
        "transpose_5.tmp_0",
        "transpose_7.tmp_0",
    ];

    private readonly InferenceSession _session;
    private readonly PpPicoDetPostProcessor _post;

    public PpLayoutCdlaRunner(string modelPath, AiExecutionPreference preference, float confThres = 0.4f, float iouThres = 0.5f)
    {
        _session = OnnxSessionFactory.CreateSession(modelPath, preference);
        _post = new PpPicoDetPostProcessor(PpLayoutCdlaLabels.All, confThres, iouThres);
    }

    public (List<float[]> Boxes, List<float> Scores, List<string> ClassNames) Run(
        ReadOnlySpan<byte> imageBytes,
        int originWidth,
        int originHeight)
    {
        var inputTensor = PpLayoutCdlaPreprocessor.BuildTensor(imageBytes);
        var inputs = new List<NamedOnnxValue>
        {
            NamedOnnxValue.CreateFromTensor(InputName, inputTensor),
        };

        using var outputs = _session.Run(inputs, OutputNamesOrdered);
        var scoreTensors = new DenseTensor<float>[4];
        var boxTensors = new DenseTensor<float>[4];
        for (var i = 0; i < 4; i++)
        {
            scoreTensors[i] = outputs[i].AsTensor<float>() as DenseTensor<float>
                ?? throw new InvalidOperationException($"score 输出 {i} 非 DenseTensor。");
            boxTensors[i] = outputs[i + 4].AsTensor<float>() as DenseTensor<float>
                ?? throw new InvalidOperationException($"box 输出 {i} 非 DenseTensor。");
        }

        return _post.Run(
            originHeight,
            originWidth,
            PpLayoutCdlaPreprocessor.InputHeight,
            PpLayoutCdlaPreprocessor.InputWidth,
            scoreTensors,
            boxTensors);
    }

    public void Dispose() => _session.Dispose();
}
