using Microsoft.Data.Sqlite;

namespace OCRTools.Data.Database;

public static class AppDatabase
{
    public static string CreateConnectionString(string databaseFilePath)
    {
        var dir = Path.GetDirectoryName(databaseFilePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        return new SqliteConnectionStringBuilder
        {
            DataSource = databaseFilePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
        }.ToString();
    }

    /// <summary>打开连接、启用 WAL、执行未完成迁移。</summary>
    public static SqliteConnection OpenAndMigrate(string databaseFilePath)
    {
        var cs = CreateConnectionString(databaseFilePath);
        var connection = new SqliteConnection(cs);
        connection.Open();
        using (var pragma = connection.CreateCommand())
        {
            pragma.CommandText = "PRAGMA journal_mode=WAL;";
            pragma.ExecuteNonQuery();
        }

        SqliteConnectionDefaults.TryLoadSqliteVec(connection);

        SqliteMigrator.ApplyPendingMigrations(connection);
        return connection;
    }
}
