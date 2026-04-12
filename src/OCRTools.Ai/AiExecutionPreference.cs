namespace OCRTools.Ai;

/// <summary>ONNX Runtime 执行提供程序偏好（Windows 下 GPU 使用 DirectML）。</summary>
public enum AiExecutionPreference
{
    /// <summary>仅 CPU。</summary>
    CpuOnly = 0,

    /// <summary>自动：尝试 DirectML，失败则回退 CPU。</summary>
    Auto = 1,

    /// <summary>优先 GPU（DirectML），失败则回退 CPU。</summary>
    GpuPreferred = 2,
}
