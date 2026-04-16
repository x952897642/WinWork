using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using OCRTools.Ai;

namespace OCRTools_App.Services;

public sealed class AppModelHttpDownloader : IModelHttpDownloader, IDisposable
{
    // 64KB 缓冲区，平衡内存使用与 I/O 效率
    private const int DownloadBufferSize = 64 * 1024;

    private readonly HttpClient _http;

    public AppModelHttpDownloader()
    {
        var handler = new SocketsHttpHandler
        {
            // 启用压缩，减少传输时间
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            // 启用响应流缓冲，提升大文件下载稳定性
            ResponseDrainTimeout = TimeSpan.FromSeconds(30),
            // 增大连接池限制，避免多线程等待
            MaxConnectionsPerServer = 4,
            // 启用 TCP Keep-Alive，长连接更稳定
            KeepAlivePingTimeout = TimeSpan.FromSeconds(30),
            KeepAlivePingDelay = TimeSpan.FromMinutes(1),
            EnableMultipleHttp2Connections = true,
        };

        _http = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromMinutes(30),
        };

        // 添加默认请求头，部分镜像源需要 User-Agent
        _http.DefaultRequestHeaders.Add("User-Agent", "OCRTools/1.0");
    }

    public async Task DownloadToFileAsync(
        Uri url,
        string destinationPath,
        IProgress<long>? bytesWritten,
        CancellationToken cancellationToken)
    {
        // 使用 HttpCompletionOption.ResponseHeadersRead 立即开始流式下载
        using var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        await using var stream = await resp.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var file = new FileStream(
            destinationPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            bufferSize: DownloadBufferSize,
            options: FileOptions.Asynchronous | FileOptions.SequentialScan);

        var buffer = new byte[DownloadBufferSize];
        long total = 0;

        // 批量读取并写入，减少系统调用开销
        while (true)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false);
            if (read == 0)
                break;

            await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            total += read;
            bytesWritten?.Report(total);
        }

        // 确保所有数据刷写到磁盘
        await file.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public void Dispose()
    {
        _http.Dispose();
    }
}
