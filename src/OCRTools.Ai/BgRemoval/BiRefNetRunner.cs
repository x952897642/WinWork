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

    private readonly object _sessionLock = new();
    private readonly string _modelPath;
    private readonly AiExecutionPreference _preference;
    private InferenceSession _session;
    private bool _cpuFallbackActive;

    public BiRefNetRunner(string modelPath, AiExecutionPreference preference)
    {
        _modelPath = modelPath;
        _preference = preference;
        // 与全局推理加速设置一致；DirectML 对部分融合子图不兼容时，在首次 Run 失败后会自动回退 CPU。
        _session = OnnxSessionFactory.CreateSession(modelPath, preference);
    }

    public byte[] RemoveBackground(ReadOnlySpan<byte> imageBytes)
    {
        lock (_sessionLock)
        {
            while (true)
            {
                var inputTensor = BiRefNetPreprocessor.BuildTensor(
                    imageBytes,
                    out var origW,
                    out var origH);

                var inputs = new List<NamedOnnxValue>
                {
                    NamedOnnxValue.CreateFromTensor(InputName, inputTensor),
                };

                try
                {
                    return RunOnce(inputs, imageBytes, origW, origH);
                }
                catch (OnnxRuntimeException) when (!_cpuFallbackActive && _preference != AiExecutionPreference.CpuOnly)
                {
                    _session.Dispose();
                    _session = OnnxSessionFactory.CreateSession(_modelPath, AiExecutionPreference.CpuOnly);
                    _cpuFallbackActive = true;
                    // 重新预处理并仅用 CPU 会话再跑一轮（DirectML 融合节点在部分显卡/驱动上会失败）。
                }
            }
        }
    }

    private byte[] RunOnce(
        IReadOnlyList<NamedOnnxValue> inputs,
        ReadOnlySpan<byte> imageBytes,
        int origW,
        int origH)
    {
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

    public void Dispose()
    {
        lock (_sessionLock)
        {
            _session.Dispose();
        }
    }
}
