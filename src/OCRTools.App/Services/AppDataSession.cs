using System;
using System.IO;
using Windows.Storage;
using OCRTools.Data.Ocr;
using OCRTools.Data.Invoice;
using System.Threading.Tasks;

namespace OCRTools_App.Services;

/// <summary>应用本地数据目录与共享库（SQLite 等）初始化。</summary>
public static class AppDataSession
{
    public static string LocalFolderPath { get; private set; } = string.Empty;
    public static string DatabasePath { get; private set; } = string.Empty;

    /// <summary>按需下载与用户安装 ONNX 模型的根目录。</summary>
    public static string ModelsDirectoryPath => Path.Combine(LocalFolderPath, "models");

    public static OcrHistoryRepository? HistoryRepository { get; private set; }
    public static InvoiceBatchRepository? InvoiceBatchRepository { get; private set; }
    public static InvoiceTemplateRepository? InvoiceTemplateRepository { get; private set; }

    public static async Task InitializeAsync()
    {
        var local = ApplicationData.Current.LocalFolder.Path;
        LocalFolderPath = local;
        var dataDir = Path.Combine(local, "Data");
        Directory.CreateDirectory(dataDir);
        Directory.CreateDirectory(Path.Combine(local, "store"));
        Directory.CreateDirectory(ModelsDirectoryPath);

        var dbPath = Path.Combine(dataDir, "app.db");
        DatabasePath = dbPath;
        var repo = new OcrHistoryRepository(dbPath);
        repo.EnsureMigrated();
        HistoryRepository = repo;
        InvoiceBatchRepository = new InvoiceBatchRepository(dbPath);
        InvoiceTemplateRepository = new InvoiceTemplateRepository(dbPath);

        // 执行历史记录自动清理
        await CleanupOldHistoryAsync().ConfigureAwait(false);
    }

    private static async Task CleanupOldHistoryAsync()
    {
        if (HistoryRepository == null)
        {
            return;
        }

        var settings = OCRTools_App.Services.AppSettings.Current;
        if (!settings.HistoryAutoCleanupEnabled)
        {
            return;
        }

        try
        {
            var deletedIds = await HistoryRepository.DeleteOperationsOlderThanDaysAsync(
                settings.HistoryRetentionDays).ConfigureAwait(false);

            if (deletedIds.Count > 0)
            {
                // TODO: 可以添加日志记录清理了多少条历史
                System.Diagnostics.Debug.WriteLine($"Auto-cleanup: deleted {deletedIds.Count} history records older than {settings.HistoryRetentionDays} days");
            }
        }
        catch (Exception ex)
        {
            // 清理失败不应影响应用启动，仅记录错误
            System.Diagnostics.Debug.WriteLine($"Auto-cleanup failed: {ex.Message}");
        }
    }

    public static void Initialize()
    {
        // 保留同步版本以兼容现有代码
        InitializeAsync().GetAwaiter().GetResult();
    }

    public static string AbsolutePathFromRelative(string relativePath) =>
        Path.GetFullPath(Path.Combine(LocalFolderPath, relativePath.Replace('/', Path.DirectorySeparatorChar)));
}
