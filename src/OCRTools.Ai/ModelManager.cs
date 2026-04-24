using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using SharpCompress.Archives;
using SharpCompress.Archives.SevenZip;
using SharpCompress.Common;
using SharpCompress.Readers;

namespace OCRTools.Ai;

public sealed class ModelManager
{
    private readonly AiModelCatalog _catalog;
    private readonly Func<string> _getUserModelsRoot;
    private readonly string? _installRoot;
    private readonly IModelHttpDownloader? _downloader;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.OrdinalIgnoreCase);

    public ModelManager(
        AiModelCatalog catalog,
        Func<string> getUserModelsRoot,
        string? installRoot,
        IModelHttpDownloader? downloader)
    {
        _catalog = catalog;
        _getUserModelsRoot = getUserModelsRoot;
        _installRoot = string.IsNullOrWhiteSpace(installRoot) ? null : installRoot;
        _downloader = downloader;
        Directory.CreateDirectory(_getUserModelsRoot());
    }

    public string UserModelsRoot => _getUserModelsRoot();
    public AiModelCatalog Catalog => _catalog;

    public string GetVersionDirectory(string modelId, string version) =>
        Path.Combine(_getUserModelsRoot(), modelId, version);

    public Task<ModelReadiness> GetReadinessAsync(string modelId, CancellationToken ct)
    {
        var entry = _catalog.TryGet(modelId);
        if (entry is null)
            return Task.FromResult(new ModelReadiness(ModelReadinessKind.InvalidCatalog, "未知模型 id。"));

        try
        {
            var dir = GetVersionDirectory(entry.Id, entry.Version);
            if (!Directory.Exists(dir))
                return Task.FromResult(new ModelReadiness(ModelReadinessKind.Missing));

            // 所有类型：只检查主程序/主文件是否存在，不做 SHA-256 校验
            var primaryPath = Path.Combine(dir, NormalizeRel(entry.PrimaryFileRelativePath));
            return Task.FromResult(File.Exists(primaryPath)
                ? new ModelReadiness(ModelReadinessKind.Ready)
                : new ModelReadiness(ModelReadinessKind.Missing));
        }
        catch (Exception ex)
        {
            return Task.FromResult(new ModelReadiness(ModelReadinessKind.Corrupt, ex.Message));
        }
    }

    /// <summary>
    /// 返回已安装模型的主文件路径。
    /// 对 self-extract-exe 类型，首次调用时自动尝试复制配置文件（如 .settings）。
    /// </summary>
    public string? GetResolvedModelPath(string modelId)
    {
        var entry = _catalog.TryGet(modelId);
        if (entry is null) return null;

        var dir = GetVersionDirectory(entry.Id, entry.Version);
        var path = Path.Combine(dir, NormalizeRel(entry.PrimaryFileRelativePath));
        if (!File.Exists(path)) return null;

        // 首次使用时自动复制配置文件（幂等，已存在则跳过）
        if (entry.Source.InstallKind == "self-extract-exe" &&
            entry.Source.PostInstallCopyFiles is { Count: > 0 } copyMap)
        {
            TryCopyPostInstallFiles(dir, copyMap);
        }

        return path;
    }

    public async Task EnsureModelAsync(
        string modelId,
        IProgress<ModelDownloadProgress>? progress,
        CancellationToken ct)
    {
        var gate = _locks.GetOrAdd(modelId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var ready = await GetReadinessAsync(modelId, ct).ConfigureAwait(false);
            if (ready.Kind == ModelReadinessKind.Ready)
            {
                progress?.Report(new ModelDownloadProgress(ModelInstallPhase.Complete, 0, 0, null));
                return;
            }

            var entry = _catalog.GetRequired(modelId);
            var destDir = GetVersionDirectory(entry.Id, entry.Version);
            Directory.CreateDirectory(destDir);

            var kind = entry.Source.Kind.Trim().ToLowerInvariant();
            if (kind == "bundled")
            {
                progress?.Report(new ModelDownloadProgress(ModelInstallPhase.CopyingBundled, 0, null, null));
                await InstallBundledAsync(entry, destDir, progress, ct).ConfigureAwait(false);
            }
            else if (kind == "remote")
            {
                if (_downloader is null)
                    throw new InvalidOperationException("未配置下载器，无法安装远程模型。");

                var installKind = entry.Source.InstallKind.Trim().ToLowerInvariant();
                if (installKind == "self-extract-exe")
                    await InstallSelfExtractExeAsync(entry, destDir, progress, ct).ConfigureAwait(false);
                else
                    await InstallRemoteAsync(entry, destDir, progress, ct).ConfigureAwait(false);
            }
            else
            {
                Trace.TraceWarning($"[ModelManager] 跳过不支持的 source.kind '{entry.Source.Kind}'（modelId={modelId}）。");
                return;
            }

            progress?.Report(new ModelDownloadProgress(ModelInstallPhase.Complete, 0, 0, null));
        }
        finally
        {
            gate.Release();
        }
    }

    public Task DeleteUserInstalledAsync(string modelId, CancellationToken ct)
    {
        var entry = _catalog.TryGet(modelId);
        if (entry is null) return Task.CompletedTask;

        var dir = Path.Combine(_getUserModelsRoot(), entry.Id);
        if (Directory.Exists(dir))
            Directory.Delete(dir, recursive: true);

        return Task.CompletedTask;
    }

    public IReadOnlyList<ModelStorageRow> ListModelStorageRows()
    {
        var list = new List<ModelStorageRow>();
        foreach (var m in _catalog.All)
        {
            var dir = GetVersionDirectory(m.Id, m.Version);
            var primaryPath = Path.Combine(dir, NormalizeRel(m.PrimaryFileRelativePath));
            var installed = File.Exists(primaryPath);
            long bytes = 0;
            if (installed && Directory.Exists(dir))
            {
                try
                {
                    bytes = new DirectoryInfo(dir)
                        .EnumerateFiles("*", SearchOption.AllDirectories)
                        .Sum(f => f.Length);
                }
                catch { /* 忽略枚举错误 */ }
            }
            list.Add(new ModelStorageRow(m.Id, m.DisplayName, m.Version, bytes, installed, dir));
        }
        return list;
    }

    // ── 私有安装方法 ──────────────────────────────────────────────────────────

    private async Task InstallBundledAsync(
        AiModelCatalogEntry entry,
        string destDir,
        IProgress<ModelDownloadProgress>? progress,
        CancellationToken ct)
    {
        if (_installRoot is null)
            throw new InvalidOperationException("未配置安装包根目录，无法复制内置模型。");

        var bundledRel = entry.Source.BundledRelativePath?.Replace('/', Path.DirectorySeparatorChar)
            ?? throw new InvalidOperationException("bundled 模型缺少 bundledRelativePath。");

        var sourcePath = Path.GetFullPath(Path.Combine(_installRoot, bundledRel));
        if (!File.Exists(sourcePath))
            throw new FileNotFoundException("内置模型文件不存在。", sourcePath);

        foreach (var f in entry.Files)
        {
            ct.ThrowIfCancellationRequested();
            var destPath = Path.Combine(destDir, NormalizeRel(f.RelativePath));
            Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);

            progress?.Report(new ModelDownloadProgress(ModelInstallPhase.CopyingBundled, 0, f.SizeBytes, f.RelativePath));
            await CopyFileAsync(sourcePath, destPath, ct).ConfigureAwait(false);
            progress?.Report(new ModelDownloadProgress(ModelInstallPhase.CopyingBundled, f.SizeBytes, f.SizeBytes, f.RelativePath));
        }
    }

    /// <summary>下载远程文件，不做 SHA-256 校验，下载完成即认为成功。</summary>
    private async Task InstallRemoteAsync(
        AiModelCatalogEntry entry,
        string destDir,
        IProgress<ModelDownloadProgress>? progress,
        CancellationToken ct)
    {
        foreach (var f in entry.Files)
        {
            ct.ThrowIfCancellationRequested();
            var destPath = Path.Combine(destDir, NormalizeRel(f.RelativePath));
            Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);

            var tmp = destPath + ".download.tmp";
            TryDelete(tmp);

            progress?.Report(new ModelDownloadProgress(ModelInstallPhase.Downloading, 0, f.SizeBytes, f.RelativePath));
            var writtenProgress = new Progress<long>(n =>
                progress?.Report(new ModelDownloadProgress(ModelInstallPhase.Downloading, n, f.SizeBytes, f.RelativePath)));

            var urls = GetUrlCandidates(entry.Source, f.Url);
            Exception? last = null;
            foreach (var urlStr in urls)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var uri = new Uri(urlStr, UriKind.Absolute);
                    Trace.TraceInformation($"[ModelManager] 开始下载: {uri}");
                    TryDelete(tmp);
                    await _downloader!.DownloadToFileAsync(uri, tmp, writtenProgress, ct).ConfigureAwait(false);
                    last = null;
                    break;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    last = ex;
                    Trace.TraceWarning($"[ModelManager] 下载失败，将尝试下一个地址（{urlStr}）：{ex.Message}");
                }
            }

            if (last is not null)
                throw new InvalidOperationException($"下载失败：{f.RelativePath}", last);

            if (File.Exists(destPath)) File.Delete(destPath);
            File.Move(tmp, destPath);
        }
    }

    /// <summary>
    /// 安装 self-extract-exe 类型（Umi-OCR 等）：
    /// 1. 下载 .7z.exe 自解压包（不校验 SHA-256）
    /// 2. 移动到临时短路径目录，避免 Windows 长路径限制（260字符）
    /// 3. 静默运行自解压，解压到临时目录
    /// 4. 将解压结果拷贝到目标目录
    /// 5. 清理临时目录
    /// 6. 解压失败时报告错误，让用户手动安装；不抛异常阻断流程
    /// 7. 配置文件（.settings）在首次 GetResolvedModelPath 时自动复制
    /// </summary>
    private async Task InstallSelfExtractExeAsync(
        AiModelCatalogEntry catalogEntry,
        string destDir,
        IProgress<ModelDownloadProgress>? progress,
        CancellationToken ct)
    {
        var f = catalogEntry.Files.Count > 0
            ? catalogEntry.Files[0]
            : throw new InvalidOperationException("self-extract-exe 条目缺少 files 定义。");

        var exePath = Path.Combine(destDir, f.RelativePath);
        var failedMarker = exePath + ".extract.failed";
        var tmpExe = Path.Combine(destDir, f.RelativePath + ".download.tmp");
        var primaryPath = Path.Combine(destDir, NormalizeRel(catalogEntry.PrimaryFileRelativePath));

        // 检查是否已有下载的包（之前解压失败的残留）
        if (File.Exists(exePath))
        {
            Trace.TraceInformation($"[ModelManager] 发现已下载的包: {exePath}，跳过下载直接解压");
        }
        else
        {
            TryDelete(tmpExe);

            // 1. 下载（不校验 SHA-256）
            progress?.Report(new ModelDownloadProgress(ModelInstallPhase.Downloading, 0, f.SizeBytes, f.RelativePath));
            var writtenProgress = new Progress<long>(n =>
                progress?.Report(new ModelDownloadProgress(ModelInstallPhase.Downloading, n, f.SizeBytes, f.RelativePath)));

            var urls = GetUrlCandidates(catalogEntry.Source, f.Url);
            Exception? last = null;
            foreach (var urlStr in urls)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var uri = new Uri(urlStr, UriKind.Absolute);
                    Trace.TraceInformation($"[ModelManager] 开始下载: {uri}");
                    TryDelete(tmpExe);
                    await _downloader!.DownloadToFileAsync(uri, tmpExe, writtenProgress, ct).ConfigureAwait(false);
                    last = null;
                    break;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    last = ex;
                    Trace.TraceWarning($"[ModelManager] 下载失败，将尝试下一个地址（{urlStr}）：{ex.Message}");
                }
            }

            if (last is not null)
                throw new InvalidOperationException("self-extract-exe 下载失败。", last);

            // 下载完成，移动到目标文件名
            File.Move(tmpExe, exePath, overwrite: true);
        }

        // 检查是否有解压失败标记，避免重复尝试解压
        if (File.Exists(failedMarker))
        {
            Trace.TraceWarning($"[ModelManager] 检测到之前的解压失败标记，跳过解压。手动删除以下文件可重试：{exePath}");
            return;
        }

        // 2. 创建临时短路径目录，用于解压（避免 Windows 260字符路径限制）
        var tempExtractDir = Path.Combine(Path.GetTempPath(), $"ocrm_{Guid.NewGuid():N}");
        var tempExePath = Path.Combine(tempExtractDir, f.RelativePath);
        Directory.CreateDirectory(tempExtractDir);

        progress?.Report(new ModelDownloadProgress(ModelInstallPhase.Extracting, 0, null, f.RelativePath));

        try
        {
            Trace.TraceInformation($"[ModelManager] 将安装包复制到临时目录: {exePath} -> {tempExePath}");
            File.Copy(exePath, tempExePath, overwrite: true);

            Trace.TraceInformation($"[ModelManager] 开始在临时目录静默解压: {tempExePath} -> {tempExtractDir}");

            // 部分 SFX 会解压到子目录，稍后会尝试自动"提升"到根目录
            await TryExtractByRunningSfxAsync(tempExePath, tempExtractDir, ct).ConfigureAwait(false);

            // 若解压到了子目录，自动搬运到临时目录根
            TryPromoteNestedInstallToRoot(tempExtractDir, Path.GetFileName(NormalizeRel(catalogEntry.PrimaryFileRelativePath)));

            // 仍未就绪则回退 SharpCompress（SFX 运行失败/不支持参数时）
            var tempPrimaryPath = Path.Combine(tempExtractDir, Path.GetFileName(NormalizeRel(catalogEntry.PrimaryFileRelativePath)));
            if (!File.Exists(tempPrimaryPath))
            {
                Trace.TraceWarning("[ModelManager] SFX 静默解压后未找到主文件，回退使用 SharpCompress 解压（可能较慢）。");
                TryExtractBySharpCompress(tempExePath, tempExtractDir);
                TryPromoteNestedInstallToRoot(tempExtractDir, Path.GetFileName(NormalizeRel(catalogEntry.PrimaryFileRelativePath)));
            }

            if (!File.Exists(tempPrimaryPath))
                throw new InvalidOperationException("解压完成但未找到主程序文件，可能是安装包结构发生变化。");

            // 3. 将解压结果从临时目录拷贝到目标目录
            Trace.TraceInformation($"[ModelManager] 将解压结果从临时目录拷贝到目标目录: {tempExtractDir} -> {destDir}");
            MoveDirectoryContents(tempExtractDir, destDir);

            Trace.TraceInformation("[ModelManager] 解压完成。");
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Trace.TraceWarning($"[ModelManager] 解压失败（{ex.Message}），已保留安装包：{exePath}");
            progress?.Report(new ModelDownloadProgress(ModelInstallPhase.Failed, 0, null, f.RelativePath));
            try { File.WriteAllText(failedMarker, $"解压失败: {ex}\n时间: {DateTime.Now:yyyy-MM-dd HH:mm:ss}"); } catch { }
        }
        finally
        {
            // 清理临时目录
            try
            {
                if (Directory.Exists(tempExtractDir))
                {
                    Directory.Delete(tempExtractDir, recursive: true);
                    Trace.TraceInformation($"[ModelManager] 已清理临时目录: {tempExtractDir}");
                }
            }
            catch (Exception ex)
            {
                Trace.TraceWarning($"[ModelManager] 清理临时目录失败: {ex.Message}");
            }

            // 主文件已存在说明解压成功，清理安装包和失败标记
            if (File.Exists(primaryPath))
            {
                TryDelete(exePath);
                TryDelete(failedMarker);
            }
        }
    }

    private static async Task TryExtractByRunningSfxAsync(string exePath, string destDir, CancellationToken ct)
    {
        Directory.CreateDirectory(destDir);

        // 常见 7z SFX 参数：-y 自动同意；-o 指定输出目录
        // 不同 SFX 构建可能对参数兼容性略有差异，所以这里做多种尝试。
        var attempts = new[]
        {
            $"-y -o\"{destDir}\"",
            $"-y -o\"{destDir}\" -aoa",
            $"-y -o\"{destDir}\" -bb0",
        };

        Exception? lastError = null;
        foreach (var args in attempts)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var (code, stdout, stderr) = await RunProcessAsync(exePath, args, destDir, ct).ConfigureAwait(false);
                if (code == 0)
                    return;

                lastError = new InvalidOperationException(
                    $"SFX 返回非 0 退出码: {code}\n参数: {args}\nstdout:\n{stdout}\nstderr:\n{stderr}");
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                lastError = ex;
            }
        }

        if (lastError is not null)
            throw lastError;
    }

    private static async Task<(int exitCode, string stdout, string stderr)> RunProcessAsync(
        string fileName,
        string arguments,
        string workingDirectory,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        using var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();

        p.OutputDataReceived += (_, e) => { if (e.Data is not null) stdout.AppendLine(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data is not null) stderr.AppendLine(e.Data); };

        if (!p.Start())
            throw new InvalidOperationException("无法启动解压程序。");

        p.BeginOutputReadLine();
        p.BeginErrorReadLine();

        try
        {
            await p.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch { }
            throw;
        }

        return (p.ExitCode, stdout.ToString(), stderr.ToString());
    }

    private static void TryExtractBySharpCompress(string exePath, string destDir)
    {
        // 直接打开 .7z.exe（7z SFX 本质上携带 7z 数据；SharpCompress 可能不总能识别，但作为回退尝试）
        using var fileStream = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var archive = SevenZipArchive.OpenArchive(fileStream);
        archive.WriteToDirectory(destDir, new ExtractionOptions
        {
            Overwrite = true,
            ExtractFullPath = true,
        });
    }

    private static void TryPromoteNestedInstallToRoot(string destDir, string primaryFileName)
    {
        if (string.IsNullOrWhiteSpace(primaryFileName)) return;

        // 已在根目录，直接返回
        if (File.Exists(Path.Combine(destDir, primaryFileName)))
            return;

        string? found = null;
        try
        {
            found = Directory.EnumerateFiles(destDir, primaryFileName, SearchOption.AllDirectories)
                .FirstOrDefault();
        }
        catch
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(found)) return;

        // 目标：把“包含主文件的那个子目录”的内容提升到 destDir，且不产生重复文件
        // 例如：destDir\Umi-OCR_Paddle_v2.1.4\Umi-OCR.exe 这种结构，需要提升 Umi-OCR_Paddle_v2.1.4 到根。
        var nestedRoot = GetTopLevelChildUnder(destDir, Path.GetDirectoryName(found)!);
        if (string.IsNullOrWhiteSpace(nestedRoot)) return;

        // 避免把根目录当成“子目录”
        if (PathsEqual(nestedRoot, destDir))
            return;

        try
        {
            MoveDirectoryContents(nestedRoot, destDir);
            try { Directory.Delete(nestedRoot, recursive: true); } catch { }
        }
        catch
        {
            // 提升失败不阻断；后续由主文件检查决定是否成功
        }
    }

    private static bool PathsEqual(string a, string b) =>
        Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar)
            .Equals(Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 将某个深层目录映射到 destDir 的“一级子目录”（若本身已是一级子目录则返回自身）。
    /// </summary>
    private static string? GetTopLevelChildUnder(string destDir, string deepDir)
    {
        try
        {
            var fullDest = Path.GetFullPath(destDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var fullDeep = Path.GetFullPath(deepDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!fullDeep.StartsWith(fullDest, StringComparison.OrdinalIgnoreCase))
                return null;

            var rel = fullDeep.Substring(fullDest.Length).TrimEnd(Path.DirectorySeparatorChar);
            if (string.IsNullOrWhiteSpace(rel))
                return null;

            var first = rel.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (string.IsNullOrWhiteSpace(first))
                return null;

            return Path.Combine(destDir, first);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 将 sourceDir 下的所有文件/目录移动到 destDir（覆盖同名文件），避免复制导致重复占用空间。
    /// </summary>
    private static void MoveDirectoryContents(string sourceDir, string destDir)
    {
        // 先确保目标根存在
        Directory.CreateDirectory(destDir);

        // 先创建目录结构（保证后续 Move 文件时目录存在）
        foreach (var dirPath in Directory.EnumerateDirectories(sourceDir, "*", SearchOption.AllDirectories)
                     .OrderBy(p => p.Length))
        {
            var rel = Path.GetRelativePath(sourceDir, dirPath);
            Directory.CreateDirectory(Path.Combine(destDir, rel));
        }

        // 逐文件移动（覆盖），然后再尝试清理空目录
        foreach (var filePath in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(sourceDir, filePath);
            var target = Path.Combine(destDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            TryDelete(target);
            File.Move(filePath, target, overwrite: true);
        }
    }

    /// <summary>首次使用时将嵌入的配置文件复制到目标目录（已存在则跳过）。</summary>
    private static void TryCopyPostInstallFiles(string destDir, Dictionary<string, string> copyMap)
    {
        var assembly = typeof(ModelManager).Assembly;
        foreach (var (resourceSuffix, targetRel) in copyMap)
        {
            var targetPath = Path.Combine(destDir, NormalizeRel(targetRel));
            if (File.Exists(targetPath)) continue; // 已存在，跳过

            var resName = assembly.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith(resourceSuffix, StringComparison.OrdinalIgnoreCase));
            if (resName is null)
            {
                Trace.TraceWarning($"[ModelManager] 找不到嵌入资源 '{resourceSuffix}'，跳过配置文件复制。");
                continue;
            }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
                using var resStream = assembly.GetManifestResourceStream(resName)!;
                using var fileStream = File.Create(targetPath);
                resStream.CopyTo(fileStream);
                Trace.TraceInformation($"[ModelManager] 已复制配置文件: {targetPath}");
            }
            catch (Exception ex)
            {
                Trace.TraceWarning($"[ModelManager] 复制配置文件失败 ({targetPath}): {ex.Message}");
            }
        }
    }

    private static IReadOnlyList<string> GetUrlCandidates(AiModelSource source, string? fileUrlOverride)
    {
        // fileUrlOverride（files[].url）优先级最高，若存在则仅使用它
        if (!string.IsNullOrWhiteSpace(fileUrlOverride))
            return [fileUrlOverride];

        var url = source.Url?.Trim();
        var urlCn = source.UrlCn?.Trim();

        var list = new List<string>(capacity: 2);
        var lang = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        var zh = string.Equals(lang, "zh", StringComparison.OrdinalIgnoreCase);

        if (zh)
        {
            if (!string.IsNullOrWhiteSpace(urlCn)) list.Add(urlCn);
            if (!string.IsNullOrWhiteSpace(url)) list.Add(url);
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(url)) list.Add(url);
            if (!string.IsNullOrWhiteSpace(urlCn)) list.Add(urlCn);
        }

        // 去重
        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static async Task CopyFileAsync(string source, string dest, CancellationToken ct)
    {
        await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, true);
        await using var output = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, true);
        await input.CopyToAsync(output, ct).ConfigureAwait(false);
    }

    private static string NormalizeRel(string relativePath) =>
        relativePath.Replace('/', Path.DirectorySeparatorChar);

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

}

public sealed record ModelStorageRow(string Id, string DisplayName, string Version, long SizeBytes, bool IsInstalled, string VersionDirectoryPath)
{
    public string SizeSummary => IsInstalled ? $"{SizeBytes} B" : "—";
}
