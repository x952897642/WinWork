using OCRTools.Ai;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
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
    private const string DocUploadPath = "/api/doc/upload";
    private const string DocResultPath = "/api/doc/result";
    private const string DocDownloadPath = "/api/doc/download";
    private const string DocClearPath = "/api/doc/clear";
    private const int StartupWaitMs = 800;
    private const int StartupTimeoutSec = 30;

    /// <summary>参与行聚类的最小框尺寸（像素）。</summary>
    private const double MinBBoxDimension = 2.0;

    private readonly HttpClient _http = new()
    {
        BaseAddress = BaseUri,
        Timeout = TimeSpan.FromSeconds(5), // 健康检查短超时
    };

    private readonly ModelManager _modelManager;
    private Process? _process;
    private bool _ocrStarted;
    private string? _ocrExePath;

    public UmiOcrProvider(ModelManager modelManager)
    {
        _modelManager = modelManager;
    }

    private string GetExePath()
    {
        // 优先找已安装的版本（paddle 优先，其次 rapid）
        foreach (var id in new[] { "umi-ocr-paddle", "umi-ocr-rapid" })
        {
            var path = _modelManager.GetResolvedModelPath(id);
            if (path is not null)
                return path;
        }
        throw new InvalidOperationException(
            "Umi-OCR 引擎未安装，请前往模型管理页面下载。");
    }

    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
    {
        if (await IsHealthyAsync(cancellationToken))
        {
            return true;
        }

        try
        {
            var exePath = GetExePath();
            return File.Exists(exePath);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public async Task<OcrResult> RecognizeAsync(OcrRequest request, CancellationToken cancellationToken = default)
    {
        var exePath = GetExePath();

        if (!File.Exists(exePath))
        {
            throw new InvalidOperationException("umi-ocr 不可用：未找到 Umi-OCR.exe。");
        }

        if (!await EnsureOcrServiceStartedAsync(exePath, cancellationToken))
        {
            throw new InvalidOperationException("umi-ocr 不可用：Umi-OCR.exe 启动失败或超时。");
        }

        //using (MemoryStream ms = new MemoryStream(request.ImageBytes))
        //{
        //    using (var image = Image.Load(ms))
        //    {
        //        image.Save("output_image.jpg"); // 默认保存为JPEG格式，也可以指定其他格式如Png, Bmp等。
        //    }
        //}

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
        // 使用--quit参数关闭Umi-OCR
        if (_ocrStarted && _ocrExePath is not null)
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = _ocrExePath,
                    Arguments = "--quit",
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
            }
            catch { }
        }

        // 如果进程还在，强制结束
        try
        {
            if (_process is { HasExited: false })
            {
                _process.Kill(entireProcessTree: true);
                _process.WaitForExit(2000);
            }
        }
        catch { }
        finally
        {
            _process?.Dispose();
            _process = null;
            _http.Dispose();
        }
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

            // 记录启动信息
            _ocrExePath = exePath;
            _ocrStarted = true;

            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = "--hide",
                Verb = "runas",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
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

    #region PDF文档识别

    /// <summary>
    /// 将PDF转换为可搜索PDF
    /// </summary>
    /// <param name="inputPath">输入PDF路径</param>
    /// <param name="outputPath">输出PDF路径</param>
    /// <param name="format">pdfLayered(双层) 或 pdfOneLayer(单层)</param>
    /// <param name="progress">进度回调 (status, currentPage, totalPage)</param>
    /// <param name="ct">取消令牌</param>
    public async Task ConvertPdfToSearchableAsync(
        string inputPath,
        string outputPath,
        string format,
        IProgress<(string Status, int CurrPage, int TotalPage)>? progress,
        CancellationToken ct)
    {
        var exePath = GetExePath();

        if (!File.Exists(exePath))
        {
            throw new InvalidOperationException("umi-ocr 不可用：未找到 Umi-OCR.exe。");
        }

        if (!await EnsureOcrServiceStartedAsync(exePath, ct))
        {
            throw new InvalidOperationException("umi-ocr 不可用：Umi-OCR.exe 启动失败或超时。");
        }

        string? taskId = null;

        try
        {
            // 第1步：上传文件
            progress?.Report(("上传中...", 0, 0));
            taskId = await UploadDocumentAsync(inputPath, ct);

            // 第2步：轮询任务状态
            var (curr, total) = await PollTaskStatusAsync(taskId, progress, ct);

            // 第3步：获取下载链接
            progress?.Report(("下载结果...", curr, total));
            var downloadUrl = await GetDocDownloadUrlAsync(taskId, format, ct);

            // 第4步：下载结果文件
            await DownloadDocResultAsync(downloadUrl, outputPath, ct);
        }
        finally
        {
            // Umi-OCR 没有提供清理单个任务的API
            // 临时文件由Umi-OCR自动管理或在退出时清理
        }
    }

    private async Task<string> UploadDocumentAsync(string filePath, CancellationToken ct)
    {
        using var content = new MultipartFormDataContent();

        var fileContent = new StreamContent(File.OpenRead(filePath));
        var fileName = Path.GetFileName(filePath);

        // 根据扩展名设置Content-Type
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        var contentType = ext switch
        {
            ".pdf" => "application/pdf",
            ".png" => "image/png",
            ".jpg" => "image/jpeg",
            ".jpeg" => "image/jpeg",
            ".bmp" => "image/bmp",
            ".tiff" => "image/tiff",
            ".tif" => "image/tiff",
            ".webp" => "image/webp",
            _ => "application/octet-stream"
        };
        fileContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);

        // Umi-OCR (Bottle框架) 通过 raw_filename 读取文件名来判断扩展名。
        // .NET 的 MultipartFormDataContent.Add(content, name, filename) 对非ASCII文件名
        // 会生成 filename*=UTF-8''... (RFC 5987)，Bottle 无法解析，导致扩展名为空触发 code 103。
        // 解决：直接写原始 header 字符串，强制使用 filename="xxx.pdf" 格式。
        var uploadFileName = fileName.All(c => c < 128) ? fileName : "upload" + ext;
        fileContent.Headers.TryAddWithoutValidation(
            "Content-Disposition",
            $"form-data; name=\"file\"; filename=\"{uploadFileName}\"");
        content.Add(fileContent);

        // 添加配置 - 识别所有页面
        var options = new
        {
            ocr_range = (int?)null,  // null表示识别全部页面
            ocr_language = "",
            ocr_keywords = ""
        };
        content.Add(new StringContent(JsonSerializer.Serialize(options)), "json");

        var response = await _http.PostAsync(DocUploadPath, content, ct);

        // 读取原始响应以便调试
        var responseText = await response.Content.ReadAsStringAsync(ct);

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"上传请求失败: HTTP {(int)response.StatusCode} - {responseText}");
        }

        var result = JsonSerializer.Deserialize<DocApiResponse>(responseText);

        if (result?.Code != 100)
        {
            throw new InvalidOperationException($"上传失败: Code={result?.Code}, Data={result?.Data ?? "未知错误"}, 原始响应={responseText}");
        }

        return result.Data!;
    }

    private async Task<(int Curr, int Total)> PollTaskStatusAsync(
        string taskId,
        IProgress<(string Status, int CurrPage, int TotalPage)>? progress,
        CancellationToken ct)
    {
        const int pollIntervalMs = 1000;

        while (!ct.IsCancellationRequested)
        {
            var request = new { id = taskId };
            var response = await _http.PostAsJsonAsync(DocResultPath, request, ct);

            var responseText = await response.Content.ReadAsStringAsync(ct);

            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"查询状态失败: HTTP {(int)response.StatusCode} - {responseText}");
            }

            if (string.IsNullOrWhiteSpace(responseText))
            {
                throw new InvalidOperationException("查询任务状态返回空响应");
            }

            DocTaskStatusResponse? result;
            try
            {
                var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                result = JsonSerializer.Deserialize<DocTaskStatusResponse>(responseText, options);
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException($"解析任务状态响应失败: {ex.Message}, 原始响应={responseText}");
            }

            if (result == null)
            {
                throw new InvalidOperationException($"查询任务状态返回空结果: {responseText}");
            }

            // 更新进度
            if (result.TotalPage > 0)
            {
                progress?.Report(("识别中...", result.CurrPage, result.TotalPage));
            }

            // code != 100 表示查询本身失败
            if (result.Code != 100)
            {
                throw new InvalidOperationException($"查询任务状态失败: Code={result.Code}, Data={result.Data}, 原始响应={responseText}");
            }

            // 任务已结束
            if (result.IsDone)
            {
                if (result.State == "success")
                {
                    return (result.CurrPage, result.TotalPage);
                }
                throw new InvalidOperationException($"任务失败: State={result.State}, Message={result.Message}, 原始响应={responseText}");
            }

            await Task.Delay(pollIntervalMs, ct);
        }

        ct.ThrowIfCancellationRequested();
        return (0, 0);
    }

    private async Task<string> GetDocDownloadUrlAsync(string taskId, string format, CancellationToken ct)
    {
        var request = new
        {
            id = taskId,
            file_types = new[] { format },
            ignore_blank = true
        };

        var response = await _http.PostAsJsonAsync(DocDownloadPath, request, ct);

        var responseText = await response.Content.ReadAsStringAsync(ct);

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"获取下载链接请求失败: HTTP {(int)response.StatusCode} - {responseText}");
        }

        var result = JsonSerializer.Deserialize<DocDownloadResponse>(responseText);

        if (result?.Code != 100 || string.IsNullOrEmpty(result.Data))
        {
            throw new InvalidOperationException($"获取下载链接失败: Code={result?.Code}, Data={result?.Data ?? "null"}, 原始响应={responseText}");
        }

        return $"{result.Data}";
    }

    private async Task DownloadDocResultAsync(string downloadUrl, string outputPath, CancellationToken ct)
    {
        // 使用新的HttpClient，避免基础地址的影响
        using var httpClient = new HttpClient();
        httpClient.Timeout = TimeSpan.FromMinutes(5);

        var response = await httpClient.GetAsync(downloadUrl, ct);

        if (!response.IsSuccessStatusCode)
        {
            var responseText = await response.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException($"下载结果失败: HTTP {(int)response.StatusCode} - URL={downloadUrl}, 响应={responseText}");
        }

        var outputDir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(outputDir) && !Directory.Exists(outputDir))
        {
            Directory.CreateDirectory(outputDir);
        }

        await using var fs = File.Create(outputPath);
        await response.Content.CopyToAsync(fs, ct);
    }

    private sealed record DocApiResponse(
        [property: System.Text.Json.Serialization.JsonPropertyName("code")] int Code,
        [property: System.Text.Json.Serialization.JsonPropertyName("data")] string? Data);
    private sealed record DocTaskStatusResponse(
        [property: System.Text.Json.Serialization.JsonPropertyName("code")] int Code,
        [property: System.Text.Json.Serialization.JsonPropertyName("data")] System.Text.Json.JsonElement Data,
        [property: System.Text.Json.Serialization.JsonPropertyName("is_done")] bool IsDone,
        [property: System.Text.Json.Serialization.JsonPropertyName("state")] string? State,
        [property: System.Text.Json.Serialization.JsonPropertyName("message")] string? Message,
        [property: System.Text.Json.Serialization.JsonPropertyName("processed_count")] int CurrPage,
        [property: System.Text.Json.Serialization.JsonPropertyName("pages_count")] int TotalPage);

    private sealed record DocDownloadResponse(
        [property: System.Text.Json.Serialization.JsonPropertyName("code")] int Code,
        [property: System.Text.Json.Serialization.JsonPropertyName("data")] string? Data,
        [property: System.Text.Json.Serialization.JsonPropertyName("name")] string? Name);

    #endregion

    private sealed record UmiOcrResponse(int code, object? data);
}
