using System;
using System.IO;
using Windows.Storage;
using OCRTools.Data.Ocr;

namespace OCRTools_App.Services;

/// <summary>应用本地数据目录与共享库（SQLite 等）初始化。</summary>
public static class AppDataSession
{
    public static string LocalFolderPath { get; private set; } = string.Empty;

    public static OcrHistoryRepository? HistoryRepository { get; private set; }

    public static void Initialize()
    {
        var local = ApplicationData.Current.LocalFolder.Path;
        LocalFolderPath = local;
        var dataDir = Path.Combine(local, "Data");
        Directory.CreateDirectory(dataDir);
        Directory.CreateDirectory(Path.Combine(local, "store"));

        var dbPath = Path.Combine(dataDir, "app.db");
        var repo = new OcrHistoryRepository(dbPath);
        repo.EnsureMigrated();
        HistoryRepository = repo;
    }

    public static string AbsolutePathFromRelative(string relativePath) =>
        Path.GetFullPath(Path.Combine(LocalFolderPath, relativePath.Replace('/', Path.DirectorySeparatorChar)));
}
