using System.Diagnostics;
using System.Net.Http.Json;

namespace OCRTools.LocalApi.UmiOcr;

public sealed class UmiOcrEngineHost : IAsyncDisposable
{
    public const int FixedPort = 1224;
    public static readonly Uri BaseUri = new($"http://127.0.0.1:{FixedPort}");

    private readonly HttpClient _http = new()
    {
        BaseAddress = BaseUri,
        Timeout = TimeSpan.FromSeconds(10),
    };

    private Process? _process;

    public bool IsRunning => _process is { HasExited: false };

    public string? ExePath { get; }

    public UmiOcrEngineHost()
    {
        ExePath = ResolveExePath();
    }

    public async Task<bool> EnsureStartedAsync(CancellationToken cancellationToken = default)
    {
        if (await IsHealthyAsync(cancellationToken))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(ExePath) || !File.Exists(ExePath))
        {
            return false;
        }

        if (!IsRunning)
        {
            var psi = new ProcessStartInfo(ExePath)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(ExePath) ?? AppContext.BaseDirectory,
            };

            _process = Process.Start(psi);
        }

        // wait for health
        var start = DateTimeOffset.UtcNow;
        while (DateTimeOffset.UtcNow - start < TimeSpan.FromSeconds(20))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await IsHealthyAsync(cancellationToken))
            {
                return true;
            }
            await Task.Delay(300, cancellationToken);
        }

        return await IsHealthyAsync(cancellationToken);
    }

    public async Task<bool> IsHealthyAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var resp = await _http.GetAsync("/", cancellationToken);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    public async Task<UmiOcrResponse?> OcrBase64Async(string base64, Dictionary<string, object?>? options = null, CancellationToken cancellationToken = default)
    {
        var req = new UmiOcrRequest(base64, options ?? new Dictionary<string, object?>());
        var resp = await _http.PostAsJsonAsync("/api/ocr", req, cancellationToken);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<UmiOcrResponse>(cancellationToken: cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_process is { HasExited: false })
            {
                _process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // ignore
        }
        finally
        {
            _process?.Dispose();
            _process = null;
            _http.Dispose();
        }

        await Task.CompletedTask;
    }

    private static string? ResolveExePath()
    {
        // Packaged path (preferred): <AppBase>/OcrEngine/umi-ocr/Umi-OCR.exe
        var baseDir = AppContext.BaseDirectory;
        var packaged = Path.Combine(baseDir, "OcrEngine", "umi-ocr", "Umi-OCR.exe");
        if (File.Exists(packaged))
        {
            return packaged;
        }

        // Dev fallback: repo-relative ocr-engine/vendor/umi-ocr/Umi-OCR.exe
        // When running LocalApi published under OCRTools.App/LocalApi, baseDir is .../LocalApi/
        var repoRootGuess = Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", ".."));
        var dev = Path.Combine(repoRootGuess, "ocr-engine", "vendor", "umi-ocr", "Umi-OCR.exe");
        if (File.Exists(dev))
        {
            return dev;
        }

        return null;
    }
}

public sealed record UmiOcrRequest(
    string base64,
    Dictionary<string, object?> options
);

public sealed record UmiOcrResponse(
    int code,
    object? data
);

