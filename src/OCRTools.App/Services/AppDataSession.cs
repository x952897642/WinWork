using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Windows.Storage;
using OCRTools.Data.Ocr;
using OCRTools.Data.Invoice;

namespace OCRTools_App.Services;

/// <summary>应用本地数据目录与共享库（SQLite 等）初始化。</summary>
public static class AppDataSession
{
    public static string LocalFolderPath { get; private set; } = string.Empty;
    public static string DatabasePath { get; private set; } = string.Empty;

    private static string _defaultModelsDirectoryPath = string.Empty;

    /// <summary>按需下载与用户安装 ONNX 模型的根目录。</summary>
    public static string ModelsDirectoryPath => AppSettings.Current.GetEffectiveModelsDirectoryPath(_defaultModelsDirectoryPath);

    public static OcrHistoryRepository? HistoryRepository { get; private set; }
    public static InvoiceBatchRepository? InvoiceBatchRepository { get; private set; }
    public static InvoiceTemplateRepository? InvoiceTemplateRepository { get; private set; }

    public static async Task InitializeAsync()
    {
        var local = ApplicationData.Current.LocalFolder.Path;
        LocalFolderPath = local;
        _defaultModelsDirectoryPath = Path.Combine(local, "models");

        var dataDir = Path.Combine(local, "Data");
        Directory.CreateDirectory(dataDir);
        Directory.CreateDirectory(Path.Combine(local, "store"));
        Directory.CreateDirectory(_defaultModelsDirectoryPath);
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

        // RetentionDays <= 0 表示永久保留，跳过清理
        if (settings.HistoryRetentionDays <= 0)
        {
            return;
        }

        try
        {
            var cutoffMs = DateTimeOffset.UtcNow.AddDays(-settings.HistoryRetentionDays).ToUnixTimeMilliseconds();

            // 先查询要删除的操作ID
            var idsToDelete = new List<string>();
            await using (var connection = new Microsoft.Data.Sqlite.SqliteConnection(
                OCRTools.Data.Database.AppDatabase.CreateConnectionString(DatabasePath)))
            {
                await connection.OpenAsync().ConfigureAwait(false);
                await using var cmd = connection.CreateCommand();
                cmd.CommandText = "SELECT id FROM ocr_operations WHERE created_at < @cutoff;";
                cmd.Parameters.AddWithValue("@cutoff", cutoffMs);
                await using var reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
                while (await reader.ReadAsync().ConfigureAwait(false))
                {
                    idsToDelete.Add(reader.GetString(0));
                }
            }

            if (idsToDelete.Count == 0)
            {
                return;
            }

            // 获取所有相关文件的相对路径
            var allPaths = await HistoryRepository.GetAllRelativePathsForOperationsAsync(idsToDelete).ConfigureAwait(false);

            // 删除磁盘文件
            foreach (var relPath in allPaths)
            {
                try
                {
                    var absPath = AbsolutePathFromRelative(relPath);
                    if (File.Exists(absPath))
                    {
                        File.Delete(absPath);
                    }
                }
                catch
                {
                    // 忽略单个文件删除失败
                }
            }

            // 删除数据库记录
            await HistoryRepository.DeleteOperationsOlderThanDaysAsync(
                settings.HistoryRetentionDays).ConfigureAwait(false);

            System.Diagnostics.Debug.WriteLine($"Auto-cleanup: deleted {idsToDelete.Count} history records and {allPaths.Count} files older than {settings.HistoryRetentionDays} days");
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
