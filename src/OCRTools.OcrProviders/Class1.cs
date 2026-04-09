using System.Diagnostics;
using System.Net.Http.Json;

namespace OCRTools.OcrProviders;

public enum OcrProviderId
{
    UmiOcr = 0,
    Microsoft = 1,
    Tencent = 2,
}

public sealed record OcrRequest(
    byte[] ImageBytes,
    string? Language = null
);

public sealed record OcrResult(
    string Text,
    OcrProviderId ProviderId,
    object? Raw = null
);

public interface IOcrProvider : IAsyncDisposable
{
    OcrProviderId Id { get; }
    string DisplayName { get; }

    Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default);

    Task<OcrResult> RecognizeAsync(OcrRequest request, CancellationToken cancellationToken = default);
}

public sealed class OcrProviderManager : IAsyncDisposable
{
    private readonly Dictionary<OcrProviderId, IOcrProvider> _providers = new();

    public OcrProviderManager(IEnumerable<IOcrProvider> providers)
    {
        foreach (var p in providers)
        {
            _providers[p.Id] = p;
        }
    }

    public IOcrProvider Get(OcrProviderId id) => _providers[id];

    public async ValueTask DisposeAsync()
    {
        foreach (var p in _providers.Values)
        {
            await p.DisposeAsync();
        }
    }
}

public sealed class UmiOcrProvider : IOcrProvider
{
    public OcrProviderId Id => OcrProviderId.UmiOcr;
    public string DisplayName => "umi-ocr";

    private const int FixedPort = 1224;
    private static readonly Uri BaseUri = new($"http://127.0.0.1:{FixedPort}");

    private readonly HttpClient _http = new()
    {
        BaseAddress = BaseUri,
        Timeout = TimeSpan.FromSeconds(30),
    };

    private Process? _process;
    private readonly string? _exePath;

    public UmiOcrProvider()
    {
        _exePath = ResolveExePath();
    }

    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
    {
        if (await IsHealthyAsync(cancellationToken))
        {
            return true;
        }

        return _exePath is not null && File.Exists(_exePath);
    }

    public async Task<OcrResult> RecognizeAsync(OcrRequest request, CancellationToken cancellationToken = default)
    {
        if (!await EnsureStartedAsync(cancellationToken))
        {
            throw new InvalidOperationException("umi-ocr 不可用：未找到 Umi-OCR.exe 或启动失败。");
        }

        var base64 = Convert.ToBase64String(request.ImageBytes);
        var options = new Dictionary<string, object?>
        {
            ["data.format"] = "text",
        };

        var resp = await _http.PostAsJsonAsync("/api/ocr", new { base64, options }, cancellationToken);
        resp.EnsureSuccessStatusCode();

        var raw = await resp.Content.ReadFromJsonAsync<UmiOcrResponse>(cancellationToken: cancellationToken);
        var text = raw?.data?.ToString() ?? string.Empty;

        return new OcrResult(text, ProviderId: Id, Raw: raw);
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
        }
        finally
        {
            _process?.Dispose();
            _process = null;
            _http.Dispose();
        }

        await Task.CompletedTask;
    }

    private async Task<bool> EnsureStartedAsync(CancellationToken cancellationToken)
    {
        if (await IsHealthyAsync(cancellationToken))
        {
            return true;
        }

        if (_exePath is null || !File.Exists(_exePath))
        {
            return false;
        }

        if (_process is null || _process.HasExited)
        {
            var psi = new ProcessStartInfo(_exePath)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(_exePath) ?? AppContext.BaseDirectory,
            };
            _process = Process.Start(psi);
        }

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

    private async Task<bool> IsHealthyAsync(CancellationToken cancellationToken)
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

    private static string? ResolveExePath()
    {
        // Packaged path: <AppBase>/OcrEngine/umi-ocr/Umi-OCR.exe
        var baseDir = AppContext.BaseDirectory;
        var packaged = Path.Combine(baseDir, "OcrEngine", "umi-ocr", "Umi-OCR.exe");
        if (File.Exists(packaged))
        {
            return packaged;
        }

        // Dev path: repoRoot/ocr-engine/vendor/umi-ocr/Umi-OCR.exe
        var repoRootGuess = Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", ".."));
        var dev = Path.Combine(repoRootGuess, "ocr-engine", "vendor", "umi-ocr", "Umi-OCR.exe");
        if (File.Exists(dev))
        {
            return dev;
        }

        return null;
    }

    private sealed record UmiOcrResponse(int code, object? data);
}
