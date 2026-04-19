using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace OCRTools.Ai.BgRemoval;

/// <summary>
/// 运行 BiRefNet-lite ONNX 模型，输出去背景后的 RGBA PNG 字节数组。
/// 输入节点：input_image [1,3,1024,1024]
/// 输出节点：output_image [1,1,1024,1024]
/// </summary>
public sealed class BiRefNetRunner : IBgRemovalRunner, IDisposable
{
    private const string InputName  = "input_image";
    private const string OutputName = "output_image";

    private readonly InferenceSession _session;

    public BiRefNetRunner(string modelPath, AiExecutionPreference preference)
    {
        // 与全局推理加速设置一致；DirectML 对部分算子可能不兼容时，请在设置中选「仅 CPU」。
        _session = OnnxSessionFactory.CreateSession(modelPath, preference);
    }

    public byte[] RemoveBackground(ReadOnlySpan<byte> imageBytes)
    {
        var inputTensor = BiRefNetPreprocessor.BuildTensor(
            imageBytes,
            out var origW,
            out var origH);

        var inputs = new List<NamedOnnxValue>
        {
            NamedOnnxValue.CreateFromTensor(InputName, inputTensor),
        };

        using var outputs = _session.Run(inputs, [OutputName]);

        var maskTensor = outputs[0].AsTensor<float>() as DenseTensor<float>
            ?? throw new InvalidOperationException("BiRefNet 输出非 DenseTensor<float>。");

        return U2NetPostprocessor.BuildRgbaPng(
            maskTensor,
            imageBytes,
            origW,
            origH,
            MattingMaskMode.BiRefNetLogitsSigmoid);
    }

    public void Dispose() => _session.Dispose();
}
