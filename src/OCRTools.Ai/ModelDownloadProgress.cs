namespace OCRTools.Ai;

public enum ModelInstallPhase
{
    Idle,
    CopyingBundled,
    Downloading,
    Verifying,
    Complete,
    Failed,
}

public sealed record ModelDownloadProgress(
    ModelInstallPhase Phase,
    long BytesTransferred,
    long? TotalBytes,
    string? CurrentFileRelativePath);
