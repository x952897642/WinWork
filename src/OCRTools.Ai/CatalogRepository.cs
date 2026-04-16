using System.Diagnostics;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace OCRTools.Ai;

/// <summary>
/// 表示 model_catalog 表中的一行记录。
/// </summary>
public sealed record CatalogEntry(
    string Id,
    string DisplayName,
    string Version,
    string ModelType,
    string FeatureTagsJson,
    string SourceJson,
    string FilesJson,
    string Runtime = "onnx",
    string PrimaryFile = "model.onnx"
);

/// <summary>
/// 基于 SQLite 的模型目录持久化仓库。
/// </summary>
public sealed class CatalogRepository : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly SqliteConnection _connection;

    public CatalogRepository(string dbPath)
    {
        _connection = new SqliteConnection($"Data Source={dbPath}");
        _connection.Open();
        EnsureTable();
    }

    private void EnsureTable()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS model_catalog (
                id              TEXT PRIMARY KEY,
                display_name    TEXT NOT NULL,
                version         TEXT NOT NULL,
                model_type      TEXT NOT NULL,
                feature_tags    TEXT NOT NULL,
                source_json     TEXT NOT NULL,
                files_json      TEXT NOT NULL,
                runtime         TEXT NOT NULL DEFAULT 'onnx',
                primary_file    TEXT NOT NULL DEFAULT 'model.onnx'
            );
            """;
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// 将嵌入式 catalog 条目导入 DB；已存在且版本相同或更高的条目跳过，新版本覆盖旧版本。
    /// </summary>
    public void SeedFromCatalog(AiModelCatalog catalog)
    {
        try
        {
            foreach (var entry in catalog.All)
            {
                var existing = TryGetVersion(entry.Id);
                if (existing is not null && !IsNewerVersion(existing, entry.Version))
                    continue;

                var featureTagsJson = JsonSerializer.Serialize(entry.FeatureTags);
                var sourceJson = JsonSerializer.Serialize(entry.Source);
                var filesJson = JsonSerializer.Serialize(entry.Files);

                using var cmd = _connection.CreateCommand();
                if (existing is null)
                {
                    cmd.CommandText = """
                        INSERT INTO model_catalog
                            (id, display_name, version, model_type, feature_tags, source_json, files_json, runtime, primary_file)
                        VALUES
                            (@id, @displayName, @version, @modelType, @featureTags, @sourceJson, @filesJson, @runtime, @primaryFile);
                        """;
                }
                else
                {
                    cmd.CommandText = """
                        UPDATE model_catalog
                        SET display_name = @displayName,
                            version      = @version,
                            model_type   = @modelType,
                            feature_tags = @featureTags,
                            source_json  = @sourceJson,
                            files_json   = @filesJson,
                            runtime      = @runtime,
                            primary_file = @primaryFile
                        WHERE id = @id;
                        """;
                }

                cmd.Parameters.AddWithValue("@id", entry.Id);
                cmd.Parameters.AddWithValue("@displayName", entry.DisplayName);
                cmd.Parameters.AddWithValue("@version", entry.Version);
                cmd.Parameters.AddWithValue("@modelType", entry.Source.Kind);
                cmd.Parameters.AddWithValue("@featureTags", featureTagsJson);
                cmd.Parameters.AddWithValue("@sourceJson", sourceJson);
                cmd.Parameters.AddWithValue("@filesJson", filesJson);
                cmd.Parameters.AddWithValue("@runtime", entry.Runtime);
                cmd.Parameters.AddWithValue("@primaryFile", entry.PrimaryFileRelativePath);
                cmd.ExecuteNonQuery();
            }
        }
        catch (Exception ex)
        {
            Trace.TraceError("CatalogRepository.SeedFromCatalog 失败: {0}", ex);
            throw;
        }
    }

    /// <summary>
    /// 查询所有条目；可按 model_type 和/或 featureTag 过滤（null = 不过滤）。
    /// featureTag 过滤在客户端（C# 层）执行，大小写不敏感。
    /// </summary>
    public IReadOnlyList<CatalogEntry> GetEntries(string? modelType = null, string? featureTag = null)
    {
        try
        {
            using var cmd = _connection.CreateCommand();
            if (modelType is null)
            {
                cmd.CommandText = "SELECT id, display_name, version, model_type, feature_tags, source_json, files_json, runtime, primary_file FROM model_catalog;";
            }
            else
            {
                cmd.CommandText = "SELECT id, display_name, version, model_type, feature_tags, source_json, files_json, runtime, primary_file FROM model_catalog WHERE model_type = @modelType;";
                cmd.Parameters.AddWithValue("@modelType", modelType);
            }

            var results = new List<CatalogEntry>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                results.Add(new CatalogEntry(
                    Id: reader.GetString(0),
                    DisplayName: reader.GetString(1),
                    Version: reader.GetString(2),
                    ModelType: reader.GetString(3),
                    FeatureTagsJson: reader.GetString(4),
                    SourceJson: reader.GetString(5),
                    FilesJson: reader.GetString(6),
                    Runtime: reader.GetString(7),
                    PrimaryFile: reader.GetString(8)
                ));
            }

            if (featureTag is null)
                return results;

            // 在客户端按 featureTag 过滤（大小写不敏感）
            return results.Where(e =>
            {
                var tags = JsonSerializer.Deserialize<List<string>>(e.FeatureTagsJson, JsonOptions) ?? [];
                return tags.Contains(featureTag, StringComparer.OrdinalIgnoreCase);
            }).ToList();
        }
        catch (Exception ex)
        {
            Trace.TraceError("CatalogRepository.GetEntries 失败（modelType={0}, featureTag={1}）: {2}", modelType, featureTag, ex);
            throw;
        }
    }

    /// <summary>
    /// 运行时追加新条目（不覆盖已有 id）。
    /// </summary>
    public void InsertEntry(CatalogEntry entry)
    {
        try
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = """
                INSERT OR IGNORE INTO model_catalog
                    (id, display_name, version, model_type, feature_tags, source_json, files_json, runtime, primary_file)
                VALUES
                    (@id, @displayName, @version, @modelType, @featureTags, @sourceJson, @filesJson, @runtime, @primaryFile);
                """;
            cmd.Parameters.AddWithValue("@id", entry.Id);
            cmd.Parameters.AddWithValue("@displayName", entry.DisplayName);
            cmd.Parameters.AddWithValue("@version", entry.Version);
            cmd.Parameters.AddWithValue("@modelType", entry.ModelType);
            cmd.Parameters.AddWithValue("@featureTags", entry.FeatureTagsJson);
            cmd.Parameters.AddWithValue("@sourceJson", entry.SourceJson);
            cmd.Parameters.AddWithValue("@filesJson", entry.FilesJson);
            cmd.Parameters.AddWithValue("@runtime", entry.Runtime);
            cmd.Parameters.AddWithValue("@primaryFile", entry.PrimaryFile);
            cmd.ExecuteNonQuery();
        }
        catch (Exception ex)
        {
            Trace.TraceError("CatalogRepository.InsertEntry 失败（id={0}）: {1}", entry.Id, ex);
            throw;
        }
    }

    /// <summary>
    /// 从 DB 反序列化为 AiModelCatalog（供 ModelManager 使用）。
    /// </summary>
    public AiModelCatalog ToAiModelCatalog()
    {
        try
        {
            var entries = GetEntries();
            var models = entries.Select(e =>
            {
                var source = JsonSerializer.Deserialize<AiModelSource>(e.SourceJson, JsonOptions) ?? new AiModelSource();
                var files = JsonSerializer.Deserialize<List<AiModelFileSpec>>(e.FilesJson, JsonOptions) ?? [];
                var featureTags = JsonSerializer.Deserialize<List<string>>(e.FeatureTagsJson, JsonOptions) ?? [];

                return new AiModelCatalogEntry
                {
                    Id = e.Id,
                    DisplayName = e.DisplayName,
                    Version = e.Version,
                    FeatureTags = featureTags,
                    Runtime = e.Runtime,
                    PrimaryFileRelativePath = e.PrimaryFile,
                    Source = source,
                    Files = files,
                };
            }).ToList();

            return new AiModelCatalog(models);
        }
        catch (Exception ex)
        {
            Trace.TraceError("CatalogRepository.ToAiModelCatalog 失败: {0}", ex);
            throw;
        }
    }

    public void Dispose()
    {
        _connection.Dispose();
    }

    // ── 私有辅助 ──────────────────────────────────────────────────────────────

    private string? TryGetVersion(string id)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT version FROM model_catalog WHERE id = @id;";
        cmd.Parameters.AddWithValue("@id", id);
        var result = cmd.ExecuteScalar();
        return result as string;
    }

    private static bool IsNewerVersion(string existing, string incoming)
    {
        if (Version.TryParse(existing, out var v1) && Version.TryParse(incoming, out var v2))
            return v2 > v1;
        return string.Compare(incoming, existing, StringComparison.Ordinal) > 0;
    }
}
