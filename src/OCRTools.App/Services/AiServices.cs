using System;
using System.Diagnostics;
using System.IO;
using OCRTools.Ai;
using OCRTools.Ai.BgRemoval;
using OCRTools.Ai.Layout;
using OCRTools.Ai.Table;

namespace OCRTools_App.Services;

public static class AiServices
{
    private static AppModelHttpDownloader? _downloader;

    public static CatalogRepository? Catalog { get; private set; }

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

    public static void Initialize()
    {
        Shutdown();

        var embeddedCatalog = AiModelCatalog.LoadEmbedded();
        AiModelCatalog catalog;

        try
        {
            Catalog = new CatalogRepository(AppDataSession.DatabasePath);
            Catalog.SeedFromCatalog(embeddedCatalog);
            catalog = Catalog.ToAiModelCatalog();
        }
        catch (Exception ex)
        {
            Trace.TraceError("AiServices: CatalogRepository 初始化失败，回退到嵌入式 catalog。{0}", ex);
            try { Catalog?.Dispose(); } catch { }
            Catalog = null;
            catalog = embeddedCatalog;
        }

        _downloader = new AppModelHttpDownloader();
        Models = new ModelManager(catalog, AppDataSession.ModelsDirectoryPath, InstallRootResolver.GetInstallRoot(), _downloader);
        Inference = new OnnxAiInferenceService(Models, () => AppSettings.Current.AiExecutionPreference);
    }

    public static void Shutdown()
    {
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
            Catalog?.Dispose();
        }
        catch
        {
        }
        finally
        {
            Catalog = null;
        }
    }

    public static void NotifyExecutionPreferenceChanged()
    {
        Inference?.InvalidateSessions();
        InvalidateLayoutRunner();
        InvalidateSlanetRunner();
        InvalidateU2NetRunner();
        InvalidateBiRefNetRunner();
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
}
