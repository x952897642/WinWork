using System.Buffers.Text;
using System.Diagnostics;
using System.Net.Http.Json;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using Windows.Media.Ocr;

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

public sealed record OcrWord(
    string Text,
    double Confidence,
    Windows.Foundation.Rect BoundingRect
);

public sealed record OcrLine(
    string Text,
    IReadOnlyList<OcrWord> Words
);

public sealed record OcrResult(
    string Text,
    OcrProviderId ProviderId,
    object? Raw = null,
    IReadOnlyList<OcrLine>? Lines = null,
    double TextAngle = 0.0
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

    public bool TryGet(OcrProviderId id, out IOcrProvider provider) => _providers.TryGetValue(id, out provider!);

    public async ValueTask DisposeAsync()
    {
        foreach (var p in _providers.Values)
        {
            await p.DisposeAsync();
        }
    }
}

public static class OcrProviderIds
{
    public static OcrProviderId Parse(string? id) =>
        (id ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "umi-ocr" => OcrProviderId.UmiOcr,
            "microsoft" => OcrProviderId.Microsoft,
            "tencent" => OcrProviderId.Tencent,
            _ => OcrProviderId.UmiOcr,
        };

    public static string ToSettingsId(OcrProviderId id) =>
        id switch
        {
            OcrProviderId.UmiOcr => "umi-ocr",
            OcrProviderId.Microsoft => "microsoft",
            OcrProviderId.Tencent => "tencent",
            _ => "umi-ocr",
        };
}

public sealed class UmiOcrProvider : IOcrProvider
{
    public OcrProviderId Id => OcrProviderId.UmiOcr;
    public string DisplayName => "umi-ocr";

    private const int FixedPort = 1224;
    private static readonly Uri BaseUri = new($"http://127.0.0.1:{FixedPort}");
    private const string HealthPath = "/api/state";
    private const string OcrPath = "/api/ocr";
    private const int StartupWaitMs = 800;
    private const int StartupTimeoutSec = 30;

    private readonly HttpClient _http = new()
    {
        BaseAddress = BaseUri,
        Timeout = TimeSpan.FromSeconds(5), // 健康检查短超时（参考 WPF-Feat）
    };

    private Process? _process;
    private string? _exePath;
    private string? _writableExePath;

    public UmiOcrProvider()
    {
        ResolvePaths();
    }

    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
    {
        ResolvePaths();
        if (await IsHealthyAsync(cancellationToken))
        {
            return true;
        }

        return _exePath is not null && File.Exists(_exePath);
    }

    public async Task<OcrResult> RecognizeAsync(OcrRequest request, CancellationToken cancellationToken = default)
    {
        if (!await EnsureOcrServiceStartedAsync(_exePath, cancellationToken))
        {
            throw new InvalidOperationException("umi-ocr 不可用：未找到 Umi-OCR.exe 或启动失败。");
        }

        var base64 = Convert.ToBase64String(request.ImageBytes);
        // 始终请求 dict：返回含 text/box/score/end 的 JSON 数组，供坐标叠加与按 Umi 规则拼接纯文本；
        // 纯文本 / Markdown 展示在客户端由同一份 Lines 与拼接文本派生，不因切换格式重复请求。
        var options = new Dictionary<string, object?>
        {
            ["data.format"] = "dict",
        };

        using var httpLong = new HttpClient { BaseAddress = BaseUri, Timeout = Timeout.InfiniteTimeSpan };
        var resp = await httpLong.PostAsJsonAsync(OcrPath, new { base64, options }, cancellationToken);
        resp.EnsureSuccessStatusCode();

        var raw = await resp.Content.ReadFromJsonAsync<UmiOcrResponse>(cancellationToken: cancellationToken);

        string text;
        IReadOnlyList<OcrLine>? lines = null;

        if (raw?.data is System.Text.Json.JsonElement elem)
        {
            text = ExtractUmiText(elem);
            if (elem.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                lines = ParseUmiJson(elem);
            }
            else if (elem.TryGetProperty("data", out var inner) && inner.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                lines = ParseUmiJson(inner);
            }
        }
        else
        {
            text = raw?.data?.ToString() ?? string.Empty;
        }

        return new OcrResult(text, ProviderId: Id, Raw: raw, Lines: lines);
    }

    private static string ExtractUmiText(System.Text.Json.JsonElement root)
    {
        if (root.ValueKind == System.Text.Json.JsonValueKind.String)
        {
            return root.GetString() ?? string.Empty;
        }

        if (root.ValueKind == System.Text.Json.JsonValueKind.Array)
        {
            // 与 Umi-OCR getDataText 一致：块 text 依次拼接，块之间用当前块的 end（非最后一块）
            var blocks = new System.Collections.Generic.List<System.Text.Json.JsonElement>();
            foreach (var item in root.EnumerateArray())
            {
                blocks.Add(item);
            }

            var sb = new System.Text.StringBuilder();
            for (var i = 0; i < blocks.Count; i++)
            {
                var item = blocks[i];
                if (item.TryGetProperty("text", out var t))
                {
                    sb.Append(t.GetString() ?? string.Empty);
                }

                if (i < blocks.Count - 1)
                {
                    if (item.TryGetProperty("end", out var endEl))
                    {
                        sb.Append(endEl.GetString() ?? string.Empty);
                    }
                    else
                    {
                        sb.Append('\n');
                    }
                }
            }

            return sb.ToString();
        }

        if (root.TryGetProperty("text", out var t2))
        {
            return t2.GetString() ?? string.Empty;
        }

        return root.GetRawText();
    }

    private static IReadOnlyList<OcrLine> ParseUmiJson(System.Text.Json.JsonElement dataArray)
    {
        var lines = new List<OcrLine>();
        foreach (var block in dataArray.EnumerateArray())
        {
            var wordText = block.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "";
            // 置信度字段为 "score"，取值 0~1；无此字段时取 0.0（微软 OCR 风格）
            var conf = block.TryGetProperty("score", out var sc) ? sc.GetDouble() : 0.0;

            // box: [[x0,y0],[x1,y1],[x2,y2],[x3,y3]] — 四个角点
            var rect = new Windows.Foundation.Rect(0, 0, 0, 0);
            if (block.TryGetProperty("box", out var boxElem) && boxElem.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                var points = boxElem.EnumerateArray().ToList();
                if (points.Count >= 4)
                {
                    double minX = double.MaxValue, minY = double.MaxValue;
                    double maxX = double.MinValue, maxY = double.MinValue;
                    foreach (var pt in points)
                    {
                        if (pt.ValueKind != System.Text.Json.JsonValueKind.Array) continue;
                        var coords = pt.EnumerateArray().ToList();
                        if (coords.Count < 2) continue;
                        var px = coords[0].GetDouble();
                        var py = coords[1].GetDouble();
                        if (px < minX) minX = px;
                        if (py < minY) minY = py;
                        if (px > maxX) maxX = px;
                        if (py > maxY) maxY = py;
                    }
                    if (minX < double.MaxValue)
                    {
                        rect = new Windows.Foundation.Rect(minX, minY, maxX - minX, maxY - minY);
                    }
                }
            }

            // 按 Y 坐标大致分页：若与上一行的中心 Y 差超过阈值则开新行
            const double lineThreshold = 20.0;
            var lineCenterY = rect.Y + rect.Height * 0.5;

            OcrLine? lastLine = lines.Count > 0 ? lines[^1] : null;
            if (lastLine is null || lastLine.Words.Count == 0 ||
                Math.Abs(lineCenterY - (lastLine.Words[0].BoundingRect.Y + lastLine.Words[0].BoundingRect.Height * 0.5)) > lineThreshold)
            {
                // 新行
                var newWords = new List<OcrWord> { new OcrWord(wordText, conf, rect) };
                lines.Add(new OcrLine(wordText, newWords));
            }
            else
            {
                // 追加到末行
                var existing = ((List<OcrWord>)lastLine.Words);
                existing.Add(new OcrWord(wordText, conf, rect));
                // OcrLine.Text 是只读的，直接替换 lines 中最后一个条目
                var newLineText = string.Join("", existing.Select(w => w.Text));
                lines[^1] = new OcrLine(newLineText, existing);
            }
        }

        return lines;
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

    //private async Task<bool> EnsureStartedAsync(CancellationToken cancellationToken)
    //{
    //    //ResolvePaths();
    //    if (await IsHealthyAsync(cancellationToken))
    //    {
    //        return true;
    //    }

        

    //    if (_exePath is null || !File.Exists(_exePath))
    //    {
    //        return false;
    //    }
    //    EnsureOcrServiceStartedAsync(_exePath, cancellationToken);
    //    return true;
    //    if (_process is null || _process.HasExited)
    //    {
    //        var exeToRun = _writableExePath ?? _exePath;
    //        // 参考 WPF-Feat：--hide + UseShellExecute=true（更接近用户双击启动的行为）
    //        var psi = new ProcessStartInfo
    //        {
    //            FileName = exeToRun,
    //            Arguments = "--hide",
    //            UseShellExecute = true,
    //            WindowStyle = ProcessWindowStyle.Minimized,
    //            WorkingDirectory = Path.GetDirectoryName(exeToRun) ?? AppContext.BaseDirectory,
    //        };
    //        _process = Process.Start(psi);
    //    }

    //    var deadline = DateTimeOffset.UtcNow.AddSeconds(StartupTimeoutSec);
    //    while (DateTimeOffset.UtcNow < deadline)
    //    {
    //        cancellationToken.ThrowIfCancellationRequested();
    //        if (await IsHealthyAsync(cancellationToken))
    //        {
    //            return true;
    //        }
    //        await Task.Delay(StartupWaitMs, cancellationToken);
    //    }

    //    return await IsHealthyAsync(cancellationToken);
    //}

    private async Task<bool> IsHealthyAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(2));
            using var resp = await _http.GetAsync(HealthPath, cts.Token);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }


    private async Task<bool> EnsureOcrServiceStartedAsync(string exePath, CancellationToken ct)
    {
        try
        {
            if (await IsOcrHttpAliveAsync(ct).ConfigureAwait(false))
                return true;

            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = "--hide",
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Minimized
            };
            Process.Start(psi);

            var deadline = DateTime.UtcNow.AddSeconds(StartupTimeoutSec);
            while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
            {
                await Task.Delay(StartupWaitMs, ct).ConfigureAwait(false);
                if (await IsOcrHttpAliveAsync(ct).ConfigureAwait(false))
                    return true;
            }
            return false;
        }
        catch { return false; }
    }

    private async Task<bool> IsOcrHttpAliveAsync(CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(2));
            await _http.GetAsync(BaseUri + HealthPath, cts.Token).ConfigureAwait(false);
            return true;
        }
        catch { return false; }
    }

    private static string? ResolveExePath()
    {
        var baseDir = AppContext.BaseDirectory;

        // 1) Output/package layout (WPF-Feat aligned)
        var p1 = Path.Combine(baseDir, "ocr-engine", "Umi-OCR.exe");
        if (File.Exists(p1)) return p1;

        // 2) Legacy layout (older versions we used)
        var p2 = Path.Combine(baseDir, "OcrEngine", "umi-ocr", "Umi-OCR.exe");
        if (File.Exists(p2)) return p2;

        // 3) Dev repo common layouts: repoRoot/ocr-engine/Umi-OCR.exe or repoRoot/ocr-engine/vendor/umi-ocr/Umi-OCR.exe
        var repoRoot = FindRepoRoot(baseDir);
        if (repoRoot is not null)
        {
            var p3 = Path.Combine(repoRoot, "OcrEngine", "umi-ocr", "Umi-OCR.exe");
            if (File.Exists(p3)) return p3;

            var p4 = Path.Combine(repoRoot, "ocr-engine", "vendor", "umi-ocr", "Umi-OCR.exe");
            if (File.Exists(p4)) return p4;
        }

        return null;
    }

    private sealed record UmiOcrResponse(int code, object? data);

    private static string? PrepareWritableEngineIfPackaged(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            return null;
        }

        // If it's not under app base, assume dev mode already writable.
        var baseDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var normalizedExe = Path.GetFullPath(exePath);
        if (!normalizedExe.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // Copy engine to LocalAppData (writable) to avoid issues with MSIX read-only package.
        // Layout (WPF-Feat aligned): %LocalAppData%\OCRTools\ocr-engine\...
        var localRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OCRTools",
            "ocr-engine");

        try
        {
            var sourceDir = Path.GetDirectoryName(normalizedExe);
            if (string.IsNullOrWhiteSpace(sourceDir) || !Directory.Exists(sourceDir))
            {
                return null;
            }

            var destExe = Path.Combine(localRoot, Path.GetFileName(normalizedExe));

            // Fast path: already copied.
            if (File.Exists(destExe))
            {
                return destExe;
            }

            CopyDirectory(sourceDir, localRoot);
            return File.Exists(destExe) ? destExe : null;
        }
        catch
        {
            return null;
        }
    }

    private static void CopyDirectory(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);

        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.TopDirectoryOnly))
        {
            var dest = Path.Combine(destDir, Path.GetFileName(file));
            File.Copy(file, dest, overwrite: true);
        }

        foreach (var dir in Directory.EnumerateDirectories(sourceDir, "*", SearchOption.TopDirectoryOnly))
        {
            var dest = Path.Combine(destDir, Path.GetFileName(dir));
            CopyDirectory(dir, dest);
        }
    }

    private void ResolvePaths()
    {
        _exePath = ResolveExePath();
        _writableExePath = PrepareWritableEngineIfPackaged(_exePath);
    }

    private static string? FindRepoRoot(string startDir)
    {
        try
        {
            var dir = new DirectoryInfo(startDir);
            for (var i = 0; i < 10 && dir is not null; i++)
            {
                var ocrEngineDir = Path.Combine(dir.FullName, "ocr-engine");
                var sln = Path.Combine(dir.FullName, "OCRTools.sln");
                if (Directory.Exists(ocrEngineDir) || File.Exists(sln))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
        }
        catch
        {
        }
        return null;
    }
}

public sealed class MicrosoftOcrProvider : IOcrProvider
{
    public OcrProviderId Id => OcrProviderId.Microsoft;
    public string DisplayName => "Microsoft OCR";

    public Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var engine = Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages();
            return Task.FromResult(engine is not null);
        }
        catch
        {
            return Task.FromResult(false);
        }
    }

    public async Task<OcrResult> RecognizeAsync(OcrRequest request, CancellationToken cancellationToken = default)
    {
        var engine = CreateEngine(request.Language);
        if (engine is null)
        {
            throw new InvalidOperationException("Microsoft OCR 引擎不可用（系统不支持或缺少语言包）。");
        }

        var bitmap = await DecodeToSoftwareBitmapAsync(request.ImageBytes, cancellationToken);
        var ocr = await engine.RecognizeAsync(bitmap);

        var lines = ocr.Lines?.Select(line => new OcrLine(
            Text: line.Text ?? string.Empty,
            Words: line.Words?.Select(word => new OcrWord(
                Text: word.Text ?? string.Empty,
                Confidence: -1.0,
                BoundingRect: word.BoundingRect
            )).ToList() ?? new List<OcrWord>()
        )).ToList();

        return new OcrResult(
            Text: ocr.Text ?? string.Empty,
            ProviderId: Id,
            Raw: ocr,
            Lines: lines,
            TextAngle: ocr.TextAngle != null ? (double)ocr.TextAngle : 0.0
        );
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static Windows.Media.Ocr.OcrEngine? CreateEngine(string? languageTag)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(languageTag))
            {
                var lang = new Windows.Globalization.Language(languageTag);
                return Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(lang);
            }

            return Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages();
        }
        catch
        {
            return null;
        }
    }

    private static async Task<Windows.Graphics.Imaging.SoftwareBitmap> DecodeToSoftwareBitmapAsync(byte[] bytes, CancellationToken ct)
    {
        using var ms = new MemoryStream(bytes);
        var ras = ms.AsRandomAccessStream();
        var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(ras).AsTask(ct);
        var bitmap = await decoder.GetSoftwareBitmapAsync().AsTask(ct);

        // OCR engine typically expects BGRA8
        if (bitmap.BitmapPixelFormat != Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8 ||
            bitmap.BitmapAlphaMode == Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied)
        {
            bitmap = Windows.Graphics.Imaging.SoftwareBitmap.Convert(
                bitmap,
                Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
                Windows.Graphics.Imaging.BitmapAlphaMode.Ignore);
        }

        return bitmap;
    }
}
