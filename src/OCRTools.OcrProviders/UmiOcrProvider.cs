using System.Collections.Generic;
using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;

namespace OCRTools.OcrProviders;

/// <summary>
/// 主用 OCR：请求 dict，客户端按 Umi 规则拼接全文，并将块解析为 <see cref="OcrLine"/> / <see cref="OcrWord"/>。
/// 坐标、分行、批量导出等能力均以此路径为权威实现基准。
/// </summary>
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

    /// <summary>参与行聚类的最小框尺寸（像素）。</summary>
    private const double MinBBoxDimension = 2.0;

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
        ResolvePaths();
        if (_exePath is null || !File.Exists(_exePath))
        {
            throw new InvalidOperationException("umi-ocr 不可用：未找到 Umi-OCR.exe。");
        }

        if (!await EnsureOcrServiceStartedAsync(_exePath, cancellationToken))
        {
            throw new InvalidOperationException("umi-ocr 不可用：Umi-OCR.exe 启动失败或超时。");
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

        if (raw?.data is JsonElement elem)
        {
            text = ExtractUmiText(elem);
            if (elem.ValueKind == JsonValueKind.Array)
            {
                lines = ParseUmiJson(elem);
            }
            else if (elem.TryGetProperty("data", out var inner) && inner.ValueKind == JsonValueKind.Array)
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

    private static string ExtractUmiText(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.String)
        {
            return root.GetString() ?? string.Empty;
        }

        if (root.ValueKind == JsonValueKind.Array)
        {
            // 与 Umi-OCR getDataText 一致：块 text 依次拼接，块之间用当前块的 end（非最后一块）
            var blocks = new List<JsonElement>();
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

    private static bool IsMeaningfulBBox(Windows.Foundation.Rect r) =>
        r.Width >= MinBBoxDimension && r.Height >= MinBBoxDimension;

    /// <summary>
    /// 当前行已有词的垂直范围与中位行高；仅统计有效框。
    /// </summary>
    private static bool TryGetLineVerticalMetrics(
        IReadOnlyList<OcrWord> words,
        out double lineTop,
        out double lineBottom,
        out double medianWordHeight)
    {
        lineTop = double.MaxValue;
        lineBottom = double.MinValue;
        var heights = new List<double>();
        foreach (var w in words)
        {
            var r = w.BoundingRect;
            if (!IsMeaningfulBBox(r))
            {
                continue;
            }

            var t = r.Y;
            var b = r.Y + r.Height;
            if (t < lineTop)
            {
                lineTop = t;
            }

            if (b > lineBottom)
            {
                lineBottom = b;
            }

            heights.Add(r.Height);
        }

        if (lineTop >= double.MaxValue - 1 || heights.Count == 0)
        {
            medianWordHeight = 0;
            return false;
        }

        heights.Sort();
        medianWordHeight = heights[heights.Count / 2];
        return true;
    }

    /// <summary>
    /// 将下一块并入末行：用整行垂直包围盒 + 重叠比例 + 相对行高判断，避免固定像素阈值与「只对齐首词」的误合并。
    /// </summary>
    private static bool ShouldAppendToLastLine(IReadOnlyList<OcrWord> lineWords, Windows.Foundation.Rect newRect)
    {
        if (lineWords.Count == 0)
        {
            return false;
        }

        if (!TryGetLineVerticalMetrics(lineWords, out var lineTop, out var lineBottom, out var medianH))
        {
            var anchor = lineWords[^1].BoundingRect;
            var anchorMidY = anchor.Y + anchor.Height * 0.5;
            var newMidY = newRect.Y + newRect.Height * 0.5;
            var fallbackRefH = System.Math.Max(System.Math.Max(anchor.Height, newRect.Height), 10.0);
            return System.Math.Abs(newMidY - anchorMidY) <= 0.45 * fallbackRefH;
        }

        var newTop = newRect.Y;
        var newBottom = newRect.Y + newRect.Height;
        var newH = newRect.Height;
        var newCenter = (newTop + newBottom) * 0.5;
        var lineCenter = (lineTop + lineBottom) * 0.5;
        var lineSpanH = lineBottom - lineTop;
        var refH = System.Math.Max(
            medianH,
            System.Math.Max(newH, System.Math.Max(lineSpanH * 0.35, 8.0)));

        var gapBelow = newTop - lineBottom;
        var gapAbove = lineTop - newBottom;
        if (gapBelow > 0.4 * refH || gapAbove > 0.4 * refH)
        {
            return false;
        }

        var overlap = System.Math.Min(lineBottom, newBottom) - System.Math.Max(lineTop, newTop);
        var minSpan = System.Math.Max(System.Math.Min(lineSpanH, System.Math.Max(newH, 1e-3)), 1.0);
        var strongOverlap = overlap >= 0.32 * minSpan;
        var weakOverlap = overlap >= 0.12 * refH;
        var centerClose = System.Math.Abs(newCenter - lineCenter) <= 0.48 * refH;

        return strongOverlap || (weakOverlap && centerClose);
    }

    private static IReadOnlyList<OcrLine> ParseUmiJson(JsonElement dataArray)
    {
        var lines = new List<OcrLine>();
        foreach (var block in dataArray.EnumerateArray())
        {
            var wordText = block.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "";
            // 置信度字段为 "score"，取值 0~1；无此字段时取 0.0（微软 OCR 风格）
            var conf = block.TryGetProperty("score", out var sc) ? sc.GetDouble() : 0.0;

            // box: [[x0,y0],[x1,y1],[x2,y2],[x3,y3]] — 四个角点
            var rect = new Windows.Foundation.Rect(0, 0, 0, 0);
            if (block.TryGetProperty("box", out var boxElem) && boxElem.ValueKind == JsonValueKind.Array)
            {
                var points = boxElem.EnumerateArray().ToList();
                if (points.Count >= 4)
                {
                    double minX = double.MaxValue, minY = double.MaxValue;
                    double maxX = double.MinValue, maxY = double.MinValue;
                    foreach (var pt in points)
                    {
                        if (pt.ValueKind != JsonValueKind.Array) continue;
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

            OcrLine? lastLine = lines.Count > 0 ? lines[^1] : null;
            if (lastLine is null || lastLine.Words.Count == 0 || !ShouldAppendToLastLine(lastLine.Words, rect))
            {
                // 新行
                var newWords = new List<OcrWord> { new OcrWord(wordText, conf, rect) };
                lines.Add(new OcrLine(wordText, newWords));
            }
            else
            {
                // 追加到末行
                var existing = (List<OcrWord>)lastLine.Words;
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
                //FileName = exePath,
                //Arguments = "--hide",
                //UseShellExecute = true,
                //WindowStyle = ProcessWindowStyle.Minimized
                FileName = exePath,
                Arguments = "--hide", // 使用--server和--hide参数
                Verb = "runas",
                UseShellExecute = false,       // 关键：设置为false以隐藏窗口
                CreateNoWindow = true,         // 关键：不创建新窗口
                WindowStyle = ProcessWindowStyle.Hidden // 关键：隐藏窗口样式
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
