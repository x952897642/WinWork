namespace OCRTools.Ai;

public enum ModelInstallPhase
{
    Idle,
    CopyingBundled,
    Downloading,
    Extracting,
    Verifying,
    Complete,
    Failed,
}

public sealed record ModelDownloadProgress(
    ModelInstallPhase Phase,
    long BytesTransferred,
    long? TotalBytes,
    string? CurrentFileRelativePath);
