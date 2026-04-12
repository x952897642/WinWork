using OCRTools.ImageSmartPreprocess.Analysis;

namespace OCRTools.ImageSmartPreprocess;

public sealed class SmartPreprocessResult
{
    public bool Success { get; init; }

    public byte[] ImageBytes { get; init; } = Array.Empty<byte>();

    public ImageQualityMetrics Metrics { get; init; }

    public IReadOnlyList<string> Trace { get; init; } = Array.Empty<string>();

    public string? Error { get; init; }
}
