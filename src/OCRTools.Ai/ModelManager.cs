using System.Collections.Concurrent;
using System.Diagnostics;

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

    public async Task<ModelReadiness> GetReadinessAsync(string modelId, CancellationToken ct)
    {
        var entry = _catalog.TryGet(modelId);
        if (entry is null)
        {
            return new ModelReadiness(ModelReadinessKind.InvalidCatalog, "未知模型 id。");
        }

        try
        {
            var dir = GetVersionDirectory(entry.Id, entry.Version);
            if (!Directory.Exists(dir))
            {
                return new ModelReadiness(ModelReadinessKind.Missing);
            }

            foreach (var f in entry.Files)
            {
                var path = Path.Combine(dir, NormalizeRel(f.RelativePath));
                if (!File.Exists(path))
                {
                    return new ModelReadiness(ModelReadinessKind.Missing);
                }

                var len = new FileInfo(path).Length;
                if (len != f.SizeBytes)
                {
                    return new ModelReadiness(ModelReadinessKind.Corrupt, $"大小不符: {f.RelativePath}");
                }

                var hex = await FileHash.Sha256HexAsync(path, ct).ConfigureAwait(false);
                if (!FileHash.EqualsHex(hex, f.Sha256))
                {
                    return new ModelReadiness(ModelReadinessKind.Corrupt, $"校验失败: {f.RelativePath}");
                }
            }

            return new ModelReadiness(ModelReadinessKind.Ready);
        }
        catch (Exception ex)
        {
            return new ModelReadiness(ModelReadinessKind.Corrupt, ex.Message);
        }
    }

    public string? GetResolvedModelPath(string modelId)
    {
        var entry = _catalog.TryGet(modelId);
        if (entry is null)
        {
            return null;
        }

        var dir = GetVersionDirectory(entry.Id, entry.Version);
        var rel = NormalizeRel(entry.PrimaryFileRelativePath);
        var path = Path.Combine(dir, rel);
        return File.Exists(path) ? path : null;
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
                {
                    throw new InvalidOperationException("未配置下载器，无法安装远程模型。");
                }

                await InstallRemoteAsync(entry, destDir, progress, ct).ConfigureAwait(false);
            }
            else
            {
                Trace.TraceWarning($"[ModelManager] 跳过不支持的 source.kind '{entry.Source.Kind}'（modelId={modelId}），不执行安装。");
                return;
            }

            var verify = await GetReadinessAsync(modelId, ct).ConfigureAwait(false);
            if (verify.Kind != ModelReadinessKind.Ready)
            {
                throw new IOException(verify.Detail ?? "安装后校验失败。");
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
        if (entry is null)
        {
            return Task.CompletedTask;
        }

        var dir = Path.Combine(_userModelsRoot, entry.Id);
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }

        return Task.CompletedTask;
    }

    /// <summary>列出清单中全部模型及本地占用（未安装则为 0 字节）。</summary>
    public IReadOnlyList<ModelStorageRow> ListModelStorageRows()
    {
        var list = new List<ModelStorageRow>();
        foreach (var m in _catalog.All)
        {
            var dir = GetVersionDirectory(m.Id, m.Version);
            long bytes = 0;
            var installed = Directory.Exists(dir);
            if (installed)
            {
                foreach (var f in m.Files)
                {
                    var p = Path.Combine(dir, NormalizeRel(f.RelativePath));
                    if (File.Exists(p))
                    {
                        bytes += new FileInfo(p).Length;
                    }
                }
            }

            list.Add(new ModelStorageRow(m.Id, m.DisplayName, m.Version, bytes, installed, dir));
        }

        return list;
    }

    private async Task InstallBundledAsync(
        AiModelCatalogEntry entry,
        string destDir,
        IProgress<ModelDownloadProgress>? progress,
        CancellationToken ct)
    {
        if (_installRoot is null)
        {
            throw new InvalidOperationException("未配置安装包根目录，无法复制内置模型。");
        }

        var bundledRel = entry.Source.BundledRelativePath?.Replace('/', Path.DirectorySeparatorChar)
            ?? throw new InvalidOperationException("bundled 模型缺少 bundledRelativePath。");

        var sourcePath = Path.GetFullPath(Path.Combine(_installRoot, bundledRel));
        if (!File.Exists(sourcePath))
        {
            throw new FileNotFoundException("内置模型文件不存在。", sourcePath);
        }

        foreach (var f in entry.Files)
        {
            ct.ThrowIfCancellationRequested();
            var destPath = Path.Combine(destDir, NormalizeRel(f.RelativePath));
            var destParent = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(destParent))
            {
                Directory.CreateDirectory(destParent);
            }

            progress?.Report(new ModelDownloadProgress(ModelInstallPhase.CopyingBundled, 0, f.SizeBytes, f.RelativePath));
            await CopyFileAsync(sourcePath, destPath, ct).ConfigureAwait(false);
            progress?.Report(new ModelDownloadProgress(ModelInstallPhase.CopyingBundled, f.SizeBytes, f.SizeBytes, f.RelativePath));

            progress?.Report(new ModelDownloadProgress(ModelInstallPhase.Verifying, 0, null, f.RelativePath));
            var hex = await FileHash.Sha256HexAsync(destPath, ct).ConfigureAwait(false);
            if (!FileHash.EqualsHex(hex, f.Sha256))
            {
                TryDelete(destPath);
                throw new IOException($"内置模型复制后校验失败: {f.RelativePath}");
            }
        }
    }

    private async Task InstallRemoteAsync(
        AiModelCatalogEntry entry,
        string destDir,
        IProgress<ModelDownloadProgress>? progress,
        CancellationToken ct)
    {
        foreach (var f in entry.Files)
        {
            ct.ThrowIfCancellationRequested();
            var urlStr = f.Url ?? entry.Source.Url;
            if (string.IsNullOrWhiteSpace(urlStr))
            {
                throw new InvalidOperationException($"远程文件缺少 URL: {f.RelativePath}");
            }

            var uri = new Uri(urlStr, UriKind.Absolute);
            var destPath = Path.Combine(destDir, NormalizeRel(f.RelativePath));
            var destParent = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(destParent))
            {
                Directory.CreateDirectory(destParent);
            }

            var tmp = destPath + ".download.tmp";
            TryDelete(tmp);

            progress?.Report(new ModelDownloadProgress(ModelInstallPhase.Downloading, 0, f.SizeBytes, f.RelativePath));
            var writtenProgress = new Progress<long>(n =>
                progress?.Report(new ModelDownloadProgress(ModelInstallPhase.Downloading, n, f.SizeBytes, f.RelativePath)));

            await _downloader!.DownloadToFileAsync(uri, tmp, writtenProgress, ct).ConfigureAwait(false);

            var len = new FileInfo(tmp).Length;
            if (len != f.SizeBytes)
            {
                TryDelete(tmp);
                throw new IOException($"下载大小不符: 期望 {f.SizeBytes}, 实际 {len}。");
            }

            progress?.Report(new ModelDownloadProgress(ModelInstallPhase.Verifying, len, f.SizeBytes, f.RelativePath));
            var hex = await FileHash.Sha256HexAsync(tmp, ct).ConfigureAwait(false);
            if (!FileHash.EqualsHex(hex, f.Sha256))
            {
                TryDelete(tmp);
                throw new IOException($"下载校验失败: {f.RelativePath}");
            }

            if (File.Exists(destPath))
            {
                File.Delete(destPath);
            }

            File.Move(tmp, destPath);
        }
    }

    private static async Task CopyFileAsync(string source, string dest, CancellationToken ct)
    {
        await using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read,
                   bufferSize: 1 << 16, useAsync: true))
        {
            await using var output = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None,
                bufferSize: 1 << 16, useAsync: true);
            await input.CopyToAsync(output, ct).ConfigureAwait(false);
        }
    }

    private static string NormalizeRel(string relativePath) =>
        relativePath.Replace('/', Path.DirectorySeparatorChar);

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
        }
    }
}

public sealed record ModelStorageRow(string Id, string DisplayName, string Version, long SizeBytes, bool IsInstalled, string VersionDirectoryPath)
{
    public string SizeSummary => IsInstalled ? $"{SizeBytes} B" : "—";
}
