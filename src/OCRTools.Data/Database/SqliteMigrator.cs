using Microsoft.Data.Sqlite;

namespace OCRTools.Data.Database;

internal static class SqliteMigrator
{
    internal const int LatestVersion = 1;

    public static void ApplyPendingMigrations(SqliteConnection connection)
    {
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS schema_migrations (
                  version INTEGER PRIMARY KEY NOT NULL,
                  applied_at INTEGER NOT NULL
                );
                """;
            cmd.ExecuteNonQuery();
        }

        var current = GetAppliedVersion(connection);
        if (current >= LatestVersion)
        {
            return;
        }

        using var tx = connection.BeginTransaction();
        try
        {
            if (current < 1)
            {
                ApplyVersion1(connection);
                RecordMigration(connection, 1);
            }

            tx.Commit();
        }
        catch
        {
            tx.Rollback();
            throw;
        }
    }

    private static int GetAppliedVersion(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT IFNULL(MAX(version), 0) FROM schema_migrations;";
        var result = cmd.ExecuteScalar();
        return result is long l ? (int)l : Convert.ToInt32(result ?? 0);
    }

    private static void RecordMigration(SqliteConnection connection, int version)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "INSERT INTO schema_migrations (version, applied_at) VALUES (@v, @t);";
        cmd.Parameters.AddWithValue("@v", version);
        cmd.Parameters.AddWithValue("@t", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        cmd.ExecuteNonQuery();
    }

    private static void ApplyVersion1(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            PRAGMA foreign_keys = ON;

            CREATE TABLE IF NOT EXISTS ocr_operations (
              id TEXT PRIMARY KEY NOT NULL,
              created_at INTEGER NOT NULL,
              tool_id TEXT NOT NULL,
              provider_id TEXT NOT NULL,
              provider_display_name TEXT NOT NULL,
              engine_detail_json TEXT,
              title TEXT NOT NULL,
              summary_plain TEXT NOT NULL,
              file_count INTEGER NOT NULL,
              success_count INTEGER NOT NULL,
              failed_count INTEGER NOT NULL,
              batch_status TEXT NOT NULL DEFAULT 'completed'
            );

            CREATE TABLE IF NOT EXISTS ocr_operation_files (
              id TEXT PRIMARY KEY NOT NULL,
              operation_id TEXT NOT NULL,
              sort_order INTEGER NOT NULL,
              display_name TEXT NOT NULL,
              status TEXT NOT NULL,
              error_message TEXT,
              result_plain TEXT,
              result_json TEXT,
              thumb_relative_path TEXT NOT NULL,
              ocr_image_relative_path TEXT,
              source_original_path TEXT,
              source_stored_relative_path TEXT,
              FOREIGN KEY (operation_id) REFERENCES ocr_operations(id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS idx_ocr_files_op ON ocr_operation_files(operation_id, sort_order);
            """;
        cmd.ExecuteNonQuery();
    }
}
