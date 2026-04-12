using System;
using System.IO;
using OCRTools.Ai;
using OCRTools.Ai.Layout;

namespace OCRTools_App.Services;

public static class AiServices
{
    private static AppModelHttpDownloader? _downloader;

    public static ModelManager? Models { get; private set; }

    public static OnnxAiInferenceService? Inference { get; private set; }

    private static PpLayoutCdlaRunner? _layoutCdlaRunner;
    private static string? _layoutCdlaResolvedPath;

    public static void Initialize()
    {
        Shutdown();
        var catalog = AiModelCatalog.LoadEmbedded();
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
    }

    public static void NotifyExecutionPreferenceChanged()
    {
        Inference?.InvalidateSessions();
        InvalidateLayoutRunner();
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
}
