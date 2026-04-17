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
        // BiRefNet 包含 Swin Transformer 算子，DML 执行提供程序对部分算子支持不完整，
        // 强制使用 CPU 以避免 DmlFusedNode 运行时错误。
        _ = preference;
        _session = OnnxSessionFactory.CreateSession(modelPath, AiExecutionPreference.CpuOnly);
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

        return U2NetPostprocessor.BuildRgbaPng(maskTensor, imageBytes, origW, origH);
    }

    public void Dispose() => _session.Dispose();
}
