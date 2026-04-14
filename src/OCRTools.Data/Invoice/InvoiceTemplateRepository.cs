using Microsoft.Data.Sqlite;
using OCRTools.Data.Database;

namespace OCRTools.Data.Invoice;

public sealed class InvoiceTemplateRepository
{
    private readonly string _connectionString;
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    public InvoiceTemplateRepository(string databaseFilePath)
    {
        _connectionString = AppDatabase.CreateConnectionString(databaseFilePath);
    }

    public async Task<IReadOnlyList<InvoiceTemplateRow>> ListTemplatesAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys=ON;";
        await pragma.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        var list = new List<InvoiceTemplateRow>();
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT id, name, json, updated_at, sample_image_bytes
            FROM invoice_templates
            ORDER BY updated_at DESC;
            """;
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(ReadRow(reader));
        }

        return list;
    }

    public async Task<InvoiceTemplateRow?> GetTemplateAsync(string id, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys=ON;";
        await pragma.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT id, name, json, updated_at, sample_image_bytes
            FROM invoice_templates
            WHERE id = @id;
            """;
        cmd.Parameters.AddWithValue("@id", id);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return ReadRow(reader);
    }

    public async Task UpsertTemplateAsync(InvoiceTemplateUpsert dto, CancellationToken cancellationToken = default)
    {
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var pragma = connection.CreateCommand();
            pragma.CommandText = "PRAGMA foreign_keys=ON;";
            await pragma.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            await using var cmd = connection.CreateCommand();
            cmd.CommandText = """
                INSERT INTO invoice_templates (id, name, json, updated_at, sample_image_bytes)
                VALUES (@id, @name, @json, @updated_at, @sample)
                ON CONFLICT(id) DO UPDATE SET
                  name = excluded.name,
                  json = excluded.json,
                  updated_at = excluded.updated_at,
                  sample_image_bytes = excluded.sample_image_bytes;
                """;
            cmd.Parameters.AddWithValue("@id", dto.Id);
            cmd.Parameters.AddWithValue("@name", dto.Name);
            cmd.Parameters.AddWithValue("@json", dto.Json);
            cmd.Parameters.AddWithValue("@updated_at", now);
            cmd.Parameters.AddWithValue("@sample", (object?)dto.SampleImageBytes ?? DBNull.Value);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async Task DeleteTemplateAsync(string id, CancellationToken cancellationToken = default)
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
            cmd.CommandText = "DELETE FROM invoice_templates WHERE id = @id;";
            cmd.Parameters.AddWithValue("@id", id);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private static InvoiceTemplateRow ReadRow(SqliteDataReader reader)
    {
        byte[]? sample = null;
        if (!reader.IsDBNull(4))
        {
            sample = (byte[])reader.GetValue(4);
        }

        return new InvoiceTemplateRow
        {
            Id = reader.GetString(0),
            Name = reader.GetString(1),
            Json = reader.GetString(2),
            UpdatedAtUnixMs = reader.GetInt64(3),
            SampleImageBytes = sample,
        };
    }
}

public sealed class InvoiceTemplateRow
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Json { get; init; }
    public required long UpdatedAtUnixMs { get; init; }
    public byte[]? SampleImageBytes { get; init; }
}

public sealed class InvoiceTemplateUpsert
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Json { get; init; }
    public byte[]? SampleImageBytes { get; init; }
}

