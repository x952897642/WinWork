using System;
using System.IO;
using Windows.Storage;
using OCRTools.Data.Ocr;
using OCRTools.Data.Invoice;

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

    public static void Initialize()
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
    }

    public static string AbsolutePathFromRelative(string relativePath) =>
        Path.GetFullPath(Path.Combine(LocalFolderPath, relativePath.Replace('/', Path.DirectorySeparatorChar)));
}
