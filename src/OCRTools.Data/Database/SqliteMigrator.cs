using Microsoft.Data.Sqlite;

namespace OCRTools.Data.Database;

internal static class SqliteMigrator
{
    internal const int LatestVersion = 4;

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

            if (current < 2)
            {
                ApplyVersion2(connection);
                RecordMigration(connection, 2);
            }

            if (current < 3)
            {
                ApplyVersion3(connection);
                RecordMigration(connection, 3);
            }

            if (current < 4)
            {
                ApplyVersion4(connection);
                RecordMigration(connection, 4);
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

    private static void ApplyVersion2(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            PRAGMA foreign_keys = ON;

            CREATE TABLE IF NOT EXISTS invoice_templates (
              id TEXT PRIMARY KEY NOT NULL,
              name TEXT NOT NULL,
              json TEXT NOT NULL,
              updated_at INTEGER NOT NULL
            );

            CREATE TABLE IF NOT EXISTS invoice_batch_operations (
              id TEXT PRIMARY KEY NOT NULL,
              created_at INTEGER NOT NULL,
              template_id TEXT,
              provider_id TEXT NOT NULL,
              provider_display_name TEXT NOT NULL,
              title TEXT NOT NULL,
              status TEXT NOT NULL,
              file_count INTEGER NOT NULL,
              success_count INTEGER NOT NULL,
              failed_count INTEGER NOT NULL,
              FOREIGN KEY (template_id) REFERENCES invoice_templates(id) ON DELETE SET NULL
            );

            CREATE TABLE IF NOT EXISTS invoice_batch_files (
              id TEXT PRIMARY KEY NOT NULL,
              operation_id TEXT NOT NULL,
              sort_order INTEGER NOT NULL,
              display_name TEXT NOT NULL,
              source_type TEXT NOT NULL,
              source_name TEXT,
              page_index INTEGER NOT NULL,
              image_bytes BLOB,
              thumbnail_bytes BLOB,
              ocr_result_json TEXT,
              field_values_json TEXT,
              status TEXT NOT NULL,
              error_message TEXT,
              FOREIGN KEY (operation_id) REFERENCES invoice_batch_operations(id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS idx_invoice_files_op ON invoice_batch_files(operation_id, sort_order);
            """;
        cmd.ExecuteNonQuery();
    }

    private static void ApplyVersion3(SqliteConnection connection)
    {
        // 为模板增加样例图片（用于左侧大图预览与 ROI 坐标系基准）。
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            PRAGMA foreign_keys = ON;

            ALTER TABLE invoice_templates ADD COLUMN sample_image_bytes BLOB;
            """;
        try
        {
            cmd.ExecuteNonQuery();
        }
        catch
        {
            // SQLite 若列已存在会抛错；忽略以支持重复迁移/多次启动。
        }
    }

    private static void ApplyVersion4(SqliteConnection connection)
    {
        // RAG 对话历史持久化表。
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS rag_chat_history (
                id         INTEGER PRIMARY KEY AUTOINCREMENT,
                session_id TEXT    NOT NULL,
                role       TEXT    NOT NULL,
                content    TEXT    NOT NULL,
                sources    TEXT,
                created_at INTEGER NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_chat_history_session
                ON rag_chat_history(session_id, id);
            """;
        cmd.ExecuteNonQuery();
    }
}
