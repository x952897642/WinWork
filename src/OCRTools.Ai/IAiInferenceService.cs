namespace OCRTools.Ai;

public interface IAiInferenceService
{
    /// <summary>验证能否为指定模型创建 ONNX 会话（用于自检）。</summary>
    Task<bool> TryWarmupSessionAsync(string modelId, CancellationToken cancellationToken = default);

    void InvalidateSessions();
}
