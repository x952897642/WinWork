using Microsoft.Data.Sqlite;
using OCRTools.Data.Database;

namespace OCRTools.Data.Ocr;

public sealed class OcrHistoryRepository
{
    private readonly string _connectionString;
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    public OcrHistoryRepository(string databaseFilePath)
    {
        _connectionString = AppDatabase.CreateConnectionString(databaseFilePath);
    }

    public void EnsureMigrated()
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "PRAGMA foreign_keys=ON;";
            cmd.ExecuteNonQuery();
        }

        SqliteMigrator.ApplyPendingMigrations(connection);
    }

    public async Task InsertOperationWithFilesAsync(
        OcrOperationInsert operation,
        IReadOnlyList<OcrOperationFileInsert> files,
        CancellationToken cancellationToken = default)
    {
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var pragma = connection.CreateCommand();
            pragma.CommandText = "PRAGMA foreign_keys=ON;";
            await pragma.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

            await using var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await InsertOperationAsync(connection, operation, cancellationToken).ConfigureAwait(false);
            foreach (var f in files)
            {
                await InsertFileAsync(connection, f, cancellationToken).ConfigureAwait(false);
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private static async Task InsertOperationAsync(
        SqliteConnection connection,
        OcrOperationInsert o,
        CancellationToken ct)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO ocr_operations (
              id, created_at, tool_id, provider_id, provider_display_name, engine_detail_json,
              title, summary_plain, file_count, success_count, failed_count, batch_status
            ) VALUES (
              @id, @created_at, @tool_id, @provider_id, @provider_display_name, @engine_detail_json,
              @title, @summary_plain, @file_count, @success_count, @failed_count, @batch_status
            );
            """;
        AddOpParams(cmd, o);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static void AddOpParams(SqliteCommand cmd, OcrOperationInsert o)
    {
        cmd.Parameters.AddWithValue("@id", o.Id);
        cmd.Parameters.AddWithValue("@created_at", o.CreatedAtUnixMs);
        cmd.Parameters.AddWithValue("@tool_id", o.ToolId);
        cmd.Parameters.AddWithValue("@provider_id", o.ProviderId);
        cmd.Parameters.AddWithValue("@provider_display_name", o.ProviderDisplayName);
        cmd.Parameters.AddWithValue("@engine_detail_json", (object?)o.EngineDetailJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@title", o.Title);
        cmd.Parameters.AddWithValue("@summary_plain", o.SummaryPlain);
        cmd.Parameters.AddWithValue("@file_count", o.FileCount);
        cmd.Parameters.AddWithValue("@success_count", o.SuccessCount);
        cmd.Parameters.AddWithValue("@failed_count", o.FailedCount);
        cmd.Parameters.AddWithValue("@batch_status", o.BatchStatus);
    }

    private static async Task InsertFileAsync(
        SqliteConnection connection,
        OcrOperationFileInsert f,
        CancellationToken ct)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO ocr_operation_files (
              id, operation_id, sort_order, display_name, status, error_message,
              result_plain, result_json, thumb_relative_path, ocr_image_relative_path,
              source_original_path, source_stored_relative_path
            ) VALUES (
              @id, @operation_id, @sort_order, @display_name, @status, @error_message,
              @result_plain, @result_json, @thumb_relative_path, @ocr_image_relative_path,
              @source_original_path, @source_stored_relative_path
            );
            """;
        cmd.Parameters.AddWithValue("@id", f.Id);
        cmd.Parameters.AddWithValue("@operation_id", f.OperationId);
        cmd.Parameters.AddWithValue("@sort_order", f.SortOrder);
        cmd.Parameters.AddWithValue("@display_name", f.DisplayName);
        cmd.Parameters.AddWithValue("@status", f.Status);
        cmd.Parameters.AddWithValue("@error_message", (object?)f.ErrorMessage ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@result_plain", (object?)f.ResultPlain ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@result_json", (object?)f.ResultJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@thumb_relative_path", f.ThumbRelativePath);
        cmd.Parameters.AddWithValue("@ocr_image_relative_path", (object?)f.OcrImageRelativePath ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@source_original_path", (object?)f.SourceOriginalPath ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@source_stored_relative_path", (object?)f.SourceStoredRelativePath ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<OcrOperationListRow>> ListOperationsAsync(
        OcrHistoryQuery query,
        CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys=ON;";
        await pragma.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        var sql = new System.Text.StringBuilder("""
            SELECT id, created_at, tool_id, provider_id, provider_display_name, title, summary_plain,
                   file_count, success_count, failed_count
            FROM ocr_operations
            WHERE 1=1
            """);

        await using var cmd = connection.CreateCommand();
        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var kw = query.Keyword!.Trim().ToLowerInvariant();
            sql.Append(" AND (instr(lower(title), @kw) > 0 OR instr(lower(summary_plain), @kw) > 0)");
            cmd.Parameters.AddWithValue("@kw", kw);
        }

        if (!string.IsNullOrWhiteSpace(query.ToolId))
        {
            sql.Append(" AND tool_id = @tool_id");
            cmd.Parameters.AddWithValue("@tool_id", query.ToolId!.Trim());
        }

        if (!string.IsNullOrWhiteSpace(query.ProviderId))
        {
            sql.Append(" AND provider_id = @provider_id");
            cmd.Parameters.AddWithValue("@provider_id", query.ProviderId!.Trim());
        }

        if (query.CreatedFromUnixMs is { } fromMs)
        {
            sql.Append(" AND created_at >= @from_ms");
            cmd.Parameters.AddWithValue("@from_ms", fromMs);
        }

        if (query.CreatedToUnixMs is { } toMs)
        {
            sql.Append(" AND created_at <= @to_ms");
            cmd.Parameters.AddWithValue("@to_ms", toMs);
        }

        sql.Append(" ORDER BY created_at DESC LIMIT @limit OFFSET @offset;");
        cmd.Parameters.AddWithValue("@limit", query.Limit);
        cmd.Parameters.AddWithValue("@offset", query.Offset);
        cmd.CommandText = sql.ToString();

        var list = new List<OcrOperationListRow>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(ReadListRow(reader));
        }

        return list;
    }

    private static OcrOperationListRow ReadListRow(SqliteDataReader reader) =>
        new()
        {
            Id = reader.GetString(0),
            CreatedAtUnixMs = reader.GetInt64(1),
            ToolId = reader.GetString(2),
            ProviderId = reader.GetString(3),
            ProviderDisplayName = reader.GetString(4),
            Title = reader.GetString(5),
            SummaryPlain = reader.GetString(6),
            FileCount = reader.GetInt32(7),
            SuccessCount = reader.GetInt32(8),
            FailedCount = reader.GetInt32(9),
        };

    public async Task<OcrOperationDetail?> GetOperationWithFilesAsync(
        string operationId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys=ON;";
        await pragma.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        OcrOperationListRow? op = null;
        await using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = """
                SELECT id, created_at, tool_id, provider_id, provider_display_name, title, summary_plain,
                       file_count, success_count, failed_count
                FROM ocr_operations WHERE id = @id;
                """;
            cmd.Parameters.AddWithValue("@id", operationId);
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                op = ReadListRow(reader);
            }
        }

        if (op is null)
        {
            return null;
        }

        var files = new List<OcrOperationFileRow>();
        await using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = """
                SELECT id, operation_id, sort_order, display_name, status, error_message,
                       result_plain, result_json, thumb_relative_path, ocr_image_relative_path,
                       source_original_path, source_stored_relative_path
                FROM ocr_operation_files WHERE operation_id = @oid ORDER BY sort_order;
                """;
            cmd.Parameters.AddWithValue("@oid", operationId);
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                files.Add(new OcrOperationFileRow
                {
                    Id = reader.GetString(0),
                    OperationId = reader.GetString(1),
                    SortOrder = reader.GetInt32(2),
                    DisplayName = reader.GetString(3),
                    Status = reader.GetString(4),
                    ErrorMessage = reader.IsDBNull(5) ? null : reader.GetString(5),
                    ResultPlain = reader.IsDBNull(6) ? null : reader.GetString(6),
                    ResultJson = reader.IsDBNull(7) ? null : reader.GetString(7),
                    ThumbRelativePath = reader.GetString(8),
                    OcrImageRelativePath = reader.IsDBNull(9) ? null : reader.GetString(9),
                    SourceOriginalPath = reader.IsDBNull(10) ? null : reader.GetString(10),
                    SourceStoredRelativePath = reader.IsDBNull(11) ? null : reader.GetString(11),
                });
            }
        }

        return new OcrOperationDetail { Operation = op, Files = files };
    }

    /// <summary>删除指定天数之前的历史记录（级联子表）。返回删除的操作ID列表。</summary>
    public async Task<IReadOnlyList<string>> DeleteOperationsOlderThanDaysAsync(
        int days,
        CancellationToken cancellationToken = default)
    {
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var pragma = connection.CreateCommand();
            pragma.CommandText = "PRAGMA foreign_keys=ON;";
            await pragma.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

            var cutoffMs = DateTimeOffset.UtcNow.AddDays(-days).ToUnixTimeMilliseconds();

            // 先查询要删除的操作ID（用于返回）
            var idsToDelete = new List<string>();
            await using (var selectCmd = connection.CreateCommand())
            {
                selectCmd.CommandText = "SELECT id FROM ocr_operations WHERE created_at < @cutoff;";
                selectCmd.Parameters.AddWithValue("@cutoff", cutoffMs);
                await using var reader = await selectCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    idsToDelete.Add(reader.GetString(0));
                }
            }

            // 执行删除（外键级联会自动删除子表）
            await using var deleteCmd = connection.CreateCommand();
            deleteCmd.CommandText = "DELETE FROM ocr_operations WHERE created_at < @cutoff;";
            deleteCmd.Parameters.AddWithValue("@cutoff", cutoffMs);
            await deleteCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

            return idsToDelete;
        }
        finally
        {
            _writeGate.Release();
        }
    }

    /// <summary>删除操作（级联子表）。调用方应先删除磁盘文件。</summary>
    public async Task<bool> DeleteOperationAsync(string operationId, CancellationToken cancellationToken = default)
    {
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var pragma = connection.CreateCommand();
            pragma.CommandText = "PRAGMA foreign_keys=ON;";
            await pragma.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "DELETE FROM ocr_operations WHERE id = @id;";
            cmd.Parameters.AddWithValue("@id", operationId);
            var n = await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            return n > 0;
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async Task<IReadOnlyList<string>> GetAllRelativePathsForOperationAsync(
        string operationId,
        CancellationToken cancellationToken = default)
    {
        var detail = await GetOperationWithFilesAsync(operationId, cancellationToken).ConfigureAwait(false);
        if (detail is null)
        {
            return Array.Empty<string>();
        }

        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in detail.Files)
        {
            if (!string.IsNullOrEmpty(f.ThumbRelativePath))
            {
                paths.Add(f.ThumbRelativePath);
            }

            if (!string.IsNullOrEmpty(f.OcrImageRelativePath))
            {
                paths.Add(f.OcrImageRelativePath);
            }

            if (!string.IsNullOrEmpty(f.SourceStoredRelativePath))
            {
                paths.Add(f.SourceStoredRelativePath);
            }
        }

        return paths.ToList();
    }

    /// <summary>获取多个操作的所有相关文件路径（用于批量删除前清理文件）。</summary>
    public async Task<IReadOnlyList<string>> GetAllRelativePathsForOperationsAsync(
        IReadOnlyList<string> operationIds,
        CancellationToken cancellationToken = default)
    {
        var allPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var opId in operationIds)
        {
            var paths = await GetAllRelativePathsForOperationAsync(opId, cancellationToken).ConfigureAwait(false);
            foreach (var path in paths)
            {
                allPaths.Add(path);
            }
        }
        return allPaths.ToList();
    }
}
