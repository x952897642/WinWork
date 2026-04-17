using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace OCRTools.Ai.BgRemoval;

/// <summary>
/// 运行 U2Netp ONNX 模型，输出去背景后的 RGBA PNG 字节数组。
/// </summary>
public sealed class U2NetRunner : IBgRemovalRunner, IDisposable
{
    // 实测节点名（onnxruntime metadata）
    private const string InputName  = "input.1";
    private const string OutputName = "1959"; // 第一个输出为最高分辨率显著图

    private readonly InferenceSession _session;

    public U2NetRunner(string modelPath, AiExecutionPreference preference)
    {
        _session = OnnxSessionFactory.CreateSession(modelPath, preference);
    }

    /// <summary>
    /// 对单张图片执行抠图，返回 RGBA PNG 字节数组（背景透明）。
    /// </summary>
    /// <param name="imageBytes">原始图像字节（PNG/JPG/BMP/WebP）</param>
    public byte[] RemoveBackground(ReadOnlySpan<byte> imageBytes)
    {
        var inputTensor = U2NetPreprocessor.BuildTensor(
            imageBytes,
            out var origW,
            out var origH);

        var inputs = new List<NamedOnnxValue>
        {
            NamedOnnxValue.CreateFromTensor(InputName, inputTensor),
        };

        using var outputs = _session.Run(inputs, [OutputName]);

        var maskTensor = outputs[0].AsTensor<float>() as DenseTensor<float>
            ?? throw new InvalidOperationException("U2Net 输出非 DenseTensor<float>。");

        return U2NetPostprocessor.BuildRgbaPng(maskTensor, imageBytes, origW, origH);
    }

    public void Dispose() => _session.Dispose();
}
