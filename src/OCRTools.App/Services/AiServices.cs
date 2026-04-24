using System;
using System.IO;
using System.Threading;
using OCRTools.Ai;
using OCRTools.Ai.BgRemoval;
using OCRTools.Ai.Enhancement;
using OCRTools.Ai.Layout;
using OCRTools.Ai.Table;

namespace OCRTools_App.Services;

public static class AiServices
{
    private static AppModelHttpDownloader? _downloader;
    private static CancellationTokenSource? _appShutdownCts;

    public static ModelManager? Models { get; private set; }

    public static OnnxAiInferenceService? Inference { get; private set; }

    private static PpLayoutCdlaRunner? _layoutCdlaRunner;
    private static string? _layoutCdlaResolvedPath;

    private static PpSlanetTableRunner? _slanetRunner;
    private static string? _slanetResolvedPath;

    private static U2NetRunner? _u2NetRunner;
    private static string? _u2NetResolvedPath;

    private static BiRefNetRunner? _biRefNetRunner;
    private static string? _biRefNetResolvedPath;

    private static RealEsrganRunner? _esrganRunner;
    private static string? _esrganResolvedPath;

    public static void Initialize()
    {
        Shutdown();

        // 模型目录以嵌入式 catalog.json 为准，随应用升级更新，不写入本地数据库。
        var catalog = AiModelCatalog.LoadEmbedded();

        _appShutdownCts = new CancellationTokenSource();
        _downloader = new AppModelHttpDownloader();
        Models = new ModelManager(catalog, () => AppDataSession.ModelsDirectoryPath, InstallRootResolver.GetInstallRoot(), _downloader);
        Inference = new OnnxAiInferenceService(Models, () => AppSettings.Current.AiExecutionPreference);
    }

    public static void Shutdown()
    {
        // 先取消所有正在进行的下载任务
        try
        {
            _appShutdownCts?.Cancel();
        }
        catch
        {
        }

        try
        {
            Inference?.Dispose();
        }
        catch
        {
        }

        Inference = null;
        Models = null;
        InvalidateLayoutRunner();
        InvalidateSlanetRunner();
        InvalidateU2NetRunner();
        InvalidateBiRefNetRunner();
        InvalidateEsrganRunner();

        try
        {
            _downloader?.Dispose();
        }
        catch
        {
        }
        finally
        {
            _downloader = null;
        }

        try
        {
            _appShutdownCts?.Dispose();
        }
        catch
        {
        }
        finally
        {
            _appShutdownCts = null;
        }
    }

    public static void NotifyExecutionPreferenceChanged()
    {
        Inference?.InvalidateSessions();
        InvalidateLayoutRunner();
        InvalidateSlanetRunner();
        InvalidateU2NetRunner();
        InvalidateBiRefNetRunner();
        InvalidateEsrganRunner();
    }

    public static PpLayoutCdlaRunner GetOrCreateLayoutCdlaRunner()
    {
        if (Models is null)
        {
            throw new InvalidOperationException("ModelManager 未初始化。");
        }

        var path = Models.GetResolvedModelPath("pp-layout-cdla");
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            throw new FileNotFoundException("未安装 pp-layout-cdla 模型，请检查内置资源或重新安装应用。");
        }

        if (_layoutCdlaRunner is not null && string.Equals(_layoutCdlaResolvedPath, path, StringComparison.OrdinalIgnoreCase))
        {
            return _layoutCdlaRunner;
        }

        InvalidateLayoutRunner();
        _layoutCdlaResolvedPath = path;
        _layoutCdlaRunner = new PpLayoutCdlaRunner(path!, AppSettings.Current.AiExecutionPreference);
        return _layoutCdlaRunner;
    }

    public static void InvalidateLayoutRunner()
    {
        try
        {
            _layoutCdlaRunner?.Dispose();
        }
        catch
        {
        }

        _layoutCdlaRunner = null;
        _layoutCdlaResolvedPath = null;
    }

    public static PpSlanetTableRunner GetOrCreateSlanetRunner()
    {
        if (Models is null)
        {
            throw new InvalidOperationException("ModelManager 未初始化。");
        }

        var path = Models.GetResolvedModelPath("pp-slanet-mobile-v2");
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            throw new FileNotFoundException("未安装 pp-slanet-mobile-v2 模型，请检查内置资源或重新安装应用。");
        }

        if (_slanetRunner is not null && string.Equals(_slanetResolvedPath, path, StringComparison.OrdinalIgnoreCase))
        {
            return _slanetRunner;
        }

        InvalidateSlanetRunner();
        _slanetResolvedPath = path;
        _slanetRunner = new PpSlanetTableRunner(path!, AppSettings.Current.AiExecutionPreference);
        return _slanetRunner;
    }

    public static void InvalidateSlanetRunner()
    {
        try
        {
            _slanetRunner?.Dispose();
        }
        catch
        {
        }

        _slanetRunner = null;
        _slanetResolvedPath = null;
    }

    public static U2NetRunner GetOrCreateU2NetRunner()
    {
        if (Models is null)
            throw new InvalidOperationException("ModelManager 未初始化。");

        var path = Models.GetResolvedModelPath("u2netp-bg-removal");
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            throw new FileNotFoundException("未找到 u2netp-bg-removal 模型文件，请检查内置资源或重新安装应用。");

        if (_u2NetRunner is not null && string.Equals(_u2NetResolvedPath, path, StringComparison.OrdinalIgnoreCase))
            return _u2NetRunner;

        InvalidateU2NetRunner();
        _u2NetResolvedPath = path;
        _u2NetRunner = new U2NetRunner(path, AppSettings.Current.AiExecutionPreference);
        return _u2NetRunner;
    }

    public static void InvalidateU2NetRunner()
    {
        try { _u2NetRunner?.Dispose(); } catch { }
        _u2NetRunner = null;
        _u2NetResolvedPath = null;
    }

    public static BiRefNetRunner GetOrCreateBiRefNetRunner()
    {
        if (Models is null)
            throw new InvalidOperationException("ModelManager 未初始化。");

        var path = Models.GetResolvedModelPath("birefnet-lite");
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            throw new FileNotFoundException("未找到 birefnet-lite 模型文件，请先下载安装。");

        if (_biRefNetRunner is not null && string.Equals(_biRefNetResolvedPath, path, StringComparison.OrdinalIgnoreCase))
            return _biRefNetRunner;

        InvalidateBiRefNetRunner();
        _biRefNetResolvedPath = path;
        _biRefNetRunner = new BiRefNetRunner(path, AppSettings.Current.AiExecutionPreference);
        return _biRefNetRunner;
    }

    public static void InvalidateBiRefNetRunner()
    {
        try { _biRefNetRunner?.Dispose(); } catch { }
        _biRefNetRunner = null;
        _biRefNetResolvedPath = null;
    }

    public static RealEsrganRunner GetOrCreateEsrganRunner()
    {
        if (Models is null)
            throw new InvalidOperationException("ModelManager 未初始化。");

        var path = Models.GetResolvedModelPath("realesrgan-x2plus");
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            throw new FileNotFoundException("未找到 realesrgan-x2plus 模型文件，请先下载安装。");

        if (_esrganRunner is not null && string.Equals(_esrganResolvedPath, path, StringComparison.OrdinalIgnoreCase))
            return _esrganRunner;

        InvalidateEsrganRunner();
        _esrganResolvedPath = path;
        _esrganRunner = new RealEsrganRunner(path, AppSettings.Current.AiExecutionPreference);
        return _esrganRunner;
    }

    public static void InvalidateEsrganRunner()
    {
        try { _esrganRunner?.Dispose(); } catch { }
        _esrganRunner = null;
        _esrganResolvedPath = null;
    }

    /// <summary>
    /// 获取应用关闭时的取消令牌，用于在应用关闭时取消长时间运行的任务（如模型下载）。
    /// </summary>
    public static CancellationToken AppShutdownToken => _appShutdownCts?.Token ?? CancellationToken.None;
}
