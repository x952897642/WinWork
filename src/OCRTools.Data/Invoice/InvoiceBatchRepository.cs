using System.Text.Json;
using Microsoft.Data.Sqlite;
using OCRTools.Data.Database;

namespace OCRTools.Data.Invoice;

public sealed class InvoiceBatchRepository
{
    private readonly string _connectionString;
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    public InvoiceBatchRepository(string databaseFilePath)
    {
        _connectionString = AppDatabase.CreateConnectionString(databaseFilePath);
    }

    public async Task InsertOperationWithFilesAsync(
        InvoiceBatchOperationInsert operation,
        IReadOnlyList<InvoiceBatchFileInsert> files,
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

    private static async Task InsertOperationAsync(SqliteConnection connection, InvoiceBatchOperationInsert o, CancellationToken ct)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO invoice_batch_operations (
              id, created_at, template_id, provider_id, provider_display_name, title, status,
              file_count, success_count, failed_count
            ) VALUES (
              @id, @created_at, @template_id, @provider_id, @provider_display_name, @title, @status,
              @file_count, @success_count, @failed_count
            );
            """;
        cmd.Parameters.AddWithValue("@id", o.Id);
        cmd.Parameters.AddWithValue("@created_at", o.CreatedAtUnixMs);
        cmd.Parameters.AddWithValue("@template_id", (object?)o.TemplateId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@provider_id", o.ProviderId);
        cmd.Parameters.AddWithValue("@provider_display_name", o.ProviderDisplayName);
        cmd.Parameters.AddWithValue("@title", o.Title);
        cmd.Parameters.AddWithValue("@status", o.Status);
        cmd.Parameters.AddWithValue("@file_count", o.FileCount);
        cmd.Parameters.AddWithValue("@success_count", o.SuccessCount);
        cmd.Parameters.AddWithValue("@failed_count", o.FailedCount);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task InsertFileAsync(SqliteConnection connection, InvoiceBatchFileInsert f, CancellationToken ct)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO invoice_batch_files (
              id, operation_id, sort_order, display_name, source_type, source_name, page_index,
              image_bytes, thumbnail_bytes, ocr_result_json, field_values_json, status, error_message
            ) VALUES (
              @id, @operation_id, @sort_order, @display_name, @source_type, @source_name, @page_index,
              @image_bytes, @thumbnail_bytes, @ocr_result_json, @field_values_json, @status, @error_message
            );
            """;
        cmd.Parameters.AddWithValue("@id", f.Id);
        cmd.Parameters.AddWithValue("@operation_id", f.OperationId);
        cmd.Parameters.AddWithValue("@sort_order", f.SortOrder);
        cmd.Parameters.AddWithValue("@display_name", f.DisplayName);
        cmd.Parameters.AddWithValue("@source_type", f.SourceType);
        cmd.Parameters.AddWithValue("@source_name", (object?)f.SourceName ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@page_index", f.PageIndex);
        cmd.Parameters.AddWithValue("@image_bytes", (object?)f.ImageBytes ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@thumbnail_bytes", (object?)f.ThumbnailBytes ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@ocr_result_json", (object?)f.OcrResultJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@field_values_json", (object?)f.FieldValuesJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@status", f.Status);
        cmd.Parameters.AddWithValue("@error_message", (object?)f.ErrorMessage ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}

public sealed class InvoiceBatchOperationInsert
{
    public required string Id { get; init; }
    public required long CreatedAtUnixMs { get; init; }
    public string? TemplateId { get; init; }
    public required string ProviderId { get; init; }
    public required string ProviderDisplayName { get; init; }
    public required string Title { get; init; }
    public required string Status { get; init; }
    public required int FileCount { get; init; }
    public required int SuccessCount { get; init; }
    public required int FailedCount { get; init; }
}

public sealed class InvoiceBatchFileInsert
{
    public required string Id { get; init; }
    public required string OperationId { get; init; }
    public required int SortOrder { get; init; }
    public required string DisplayName { get; init; }
    public required string SourceType { get; init; }
    public string? SourceName { get; init; }
    public required int PageIndex { get; init; }
    public byte[]? ImageBytes { get; init; }
    public byte[]? ThumbnailBytes { get; init; }
    public string? OcrResultJson { get; init; }
    public string? FieldValuesJson { get; init; }
    public required string Status { get; init; }
    public string? ErrorMessage { get; init; }
}

