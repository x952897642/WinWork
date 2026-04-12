namespace OCRTools.Ai;

/// <summary>由宿主（如 WinUI 应用）提供 HTTP 下载实现。</summary>
public interface IModelHttpDownloader
{
    /// <summary>将 URL 资源下载到目标文件（覆盖）。报告已写入字节数。</summary>
    Task DownloadToFileAsync(
        Uri url,
        string destinationPath,
        IProgress<long>? bytesWritten,
        CancellationToken cancellationToken);
}
