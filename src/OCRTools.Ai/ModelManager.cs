using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using SharpCompress.Archives;
using SharpCompress.Archives.SevenZip;
using SharpCompress.Common;
using SharpCompress.Readers;

namespace OCRTools.Ai;

public sealed class ModelManager
{
    private readonly AiModelCatalog _catalog;
    private readonly string _userModelsRoot;
    private readonly string? _installRoot;
    private readonly IModelHttpDownloader? _downloader;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.OrdinalIgnoreCase);

    public ModelManager(
        AiModelCatalog catalog,
        string userModelsRoot,
        string? installRoot,
        IModelHttpDownloader? downloader)
    {
        _catalog = catalog;
        _userModelsRoot = userModelsRoot;
        _installRoot = string.IsNullOrWhiteSpace(installRoot) ? null : installRoot;
        _downloader = downloader;
        Directory.CreateDirectory(_userModelsRoot);
    }

    public string UserModelsRoot => _userModelsRoot;
    public AiModelCatalog Catalog => _catalog;

    public string GetVersionDirectory(string modelId, string version) =>
        Path.Combine(_userModelsRoot, modelId, version);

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

        var dir = Path.Combine(_userModelsRoot, entry.Id);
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
            var urlStr = f.Url ?? PickUrl(entry.Source)
                ?? throw new InvalidOperationException($"远程文件缺少 URL: {f.RelativePath}");

            var uri = new Uri(urlStr, UriKind.Absolute);
            var destPath = Path.Combine(destDir, NormalizeRel(f.RelativePath));
            Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);

            var tmp = destPath + ".download.tmp";
            TryDelete(tmp);

            progress?.Report(new ModelDownloadProgress(ModelInstallPhase.Downloading, 0, f.SizeBytes, f.RelativePath));
            var writtenProgress = new Progress<long>(n =>
                progress?.Report(new ModelDownloadProgress(ModelInstallPhase.Downloading, n, f.SizeBytes, f.RelativePath)));

            await _downloader!.DownloadToFileAsync(uri, tmp, writtenProgress, ct).ConfigureAwait(false);

            if (File.Exists(destPath)) File.Delete(destPath);
            File.Move(tmp, destPath);
        }
    }

    /// <summary>
    /// 安装 self-extract-exe 类型（Umi-OCR 等）：
    /// 1. 下载 .7z.exe 自解压包（不校验 SHA-256）
    /// 2. 静默运行自解压，解压到目标目录
    /// 3. 解压失败时报告错误，让用户手动安装；不抛异常阻断流程
    /// 4. 配置文件（.settings）在首次 GetResolvedModelPath 时自动复制
    /// 5. 已下载的包会保留，下次优先使用已下载的包进行解压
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

        // 检查是否已有下载的包（之前解压失败的残留）
        if (File.Exists(exePath))
        {
            Trace.TraceInformation($"[ModelManager] 发现已下载的包: {exePath}，跳过下载直接解压");
        }
        else
        {
            var urlStr = f.Url ?? PickUrl(catalogEntry.Source)
                ?? throw new InvalidOperationException("self-extract-exe 条目缺少下载 URL。");

            var uri = new Uri(urlStr, UriKind.Absolute);
            TryDelete(tmpExe);

            // 1. 下载（不校验 SHA-256）
            progress?.Report(new ModelDownloadProgress(ModelInstallPhase.Downloading, 0, f.SizeBytes, f.RelativePath));
            var writtenProgress = new Progress<long>(n =>
                progress?.Report(new ModelDownloadProgress(ModelInstallPhase.Downloading, n, f.SizeBytes, f.RelativePath)));
            await _downloader!.DownloadToFileAsync(uri, tmpExe, writtenProgress, ct).ConfigureAwait(false);

            // 下载完成，移动到目标文件名
            File.Move(tmpExe, exePath);
        }

        // 检查是否有解压失败标记，避免重复尝试解压
        if (File.Exists(failedMarker))
        {
            Trace.TraceWarning($"[ModelManager] 检测到之前的解压失败标记，跳过解压。手动删除以下文件可重试：{exePath}");
            return;
        }

        // 2. 使用 SharpCompress 直接解压 7z 文件（不运行自解压 exe）
        progress?.Report(new ModelDownloadProgress(ModelInstallPhase.Extracting, 0, null, f.RelativePath));

        try
        {
            Trace.TraceInformation($"[ModelManager] 开始解压 7z 文件: {exePath} -> {destDir}");

            // 直接打开 .7z.exe 文件（7z SFX 本质就是 7z 压缩包）
            using var fileStream = File.OpenRead(exePath);
            using var archive = SevenZipArchive.OpenArchive(fileStream);

            // 一次性解压所有文件到目标目录
            archive.WriteToDirectory(destDir, new ExtractionOptions
            {
                Overwrite = true,
                ExtractFullPath = true,
            });

            Trace.TraceInformation("[ModelManager] 7z 解压完成。");
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Trace.TraceWarning($"[ModelManager] 解压失败（{ex.Message}），已保留安装包：{exePath}");
            try { File.WriteAllText(failedMarker, $"解压失败: {ex.Message}\n时间: {DateTime.Now:yyyy-MM-dd HH:mm:ss}"); } catch { }
        }
        finally
        {
            // 主文件已存在说明解压成功，清理安装包和失败标记
            if (File.Exists(Path.Combine(destDir, catalogEntry.PrimaryFileRelativePath)))
            {
                TryDelete(exePath);
                TryDelete(failedMarker);
            }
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

    private static string? PickUrl(AiModelSource source)
    {
        if (!string.IsNullOrWhiteSpace(source.UrlCn))
        {
            var lang = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            if (string.Equals(lang, "zh", StringComparison.OrdinalIgnoreCase))
                return source.UrlCn;
        }
        return source.Url;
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
