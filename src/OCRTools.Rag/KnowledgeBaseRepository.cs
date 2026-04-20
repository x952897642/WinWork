using Microsoft.Data.Sqlite;
using OCRTools.Data.Database;
using System.Runtime.InteropServices;

namespace OCRTools.Rag;

/// <summary>
/// 知识库文档与向量的持久化仓库。
/// 使用 sqlite-vec 虚拟表存储 384 维 float32 embedding。
/// </summary>
public sealed class KnowledgeBaseRepository : IDisposable
{
    private readonly SqliteConnection _conn;

    public KnowledgeBaseRepository(string dbPath)
    {
        _conn = AppDatabase.OpenAndMigrate(dbPath);
        EnsureRagTables();
    }

    /// <summary>测试用构造函数：接受已打开的 SQLite 连接（如 :memory:）。</summary>
    internal KnowledgeBaseRepository(SqliteConnection connection)
    {
        _conn = connection;
        EnsureRagTables();
    }

    private void EnsureRagTables()
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS rag_documents (
                id          TEXT PRIMARY KEY NOT NULL,
                source_name TEXT NOT NULL,
                chunk_index INTEGER NOT NULL DEFAULT 0,
                content     TEXT NOT NULL,
                created_at  INTEGER NOT NULL
            );

            CREATE TABLE IF NOT EXISTS rag_embeddings (
                rowid       INTEGER PRIMARY KEY,
                doc_id      TEXT NOT NULL REFERENCES rag_documents(id) ON DELETE CASCADE
            );
            """;
        cmd.ExecuteNonQuery();

        // sqlite-vec 虚拟表：每行存一个 384 维向量
        TryCreateVecTable();
    }

    private void TryCreateVecTable()
    {
        try
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = $"""
                CREATE VIRTUAL TABLE IF NOT EXISTS rag_vec
                USING vec0(embedding float[{EmbeddingService.Dimensions}]);
                """;
            cmd.ExecuteNonQuery();
        }
        catch
        {
            // sqlite-vec 未加载时降级（不支持向量搜索，但文档仍可入库）
        }
    }

    /// <summary>插入或更新一段文档及其 embedding（upsert 策略，保持 rowid 不变）。</summary>
    public void InsertChunk(string docId, string sourceName, int chunkIndex, string content, float[] embedding)
    {
        using var tx = _conn.BeginTransaction();
        try
        {
            // 1. 查询是否已存在，获取现有 rowid
            using var selCmd = _conn.CreateCommand();
            selCmd.CommandText = "SELECT rowid FROM rag_documents WHERE id = @id;";
            selCmd.Parameters.AddWithValue("@id", docId);
            var existing = selCmd.ExecuteScalar();

            long rowid;
            if (existing is not null)
            {
                // 2. 已存在：UPDATE content/created_at，保持 rowid 不变
                rowid = (long)existing;

                using var updDoc = _conn.CreateCommand();
                updDoc.CommandText = """
                    UPDATE rag_documents SET content = @content, created_at = @ts
                    WHERE id = @id;
                    """;
                updDoc.Parameters.AddWithValue("@content", content);
                updDoc.Parameters.AddWithValue("@ts", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                updDoc.Parameters.AddWithValue("@id", docId);
                updDoc.ExecuteNonQuery();

                // 更新 rag_vec 中对应行的 embedding（rowid 不变，关联有效）
                TryUpdateVec(rowid, embedding);
            }
            else
            {
                // 3. 不存在：INSERT rag_documents，获取新 rowid
                using var insDoc = _conn.CreateCommand();
                insDoc.CommandText = """
                    INSERT INTO rag_documents (id, source_name, chunk_index, content, created_at)
                    VALUES (@id, @src, @ci, @content, @ts);
                    """;
                insDoc.Parameters.AddWithValue("@id", docId);
                insDoc.Parameters.AddWithValue("@src", sourceName);
                insDoc.Parameters.AddWithValue("@ci", chunkIndex);
                insDoc.Parameters.AddWithValue("@content", content);
                insDoc.Parameters.AddWithValue("@ts", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                insDoc.ExecuteNonQuery();

                using var rowCmd = _conn.CreateCommand();
                rowCmd.CommandText = "SELECT rowid FROM rag_documents WHERE id = @id;";
                rowCmd.Parameters.AddWithValue("@id", docId);
                rowid = (long)(rowCmd.ExecuteScalar() ?? 0L);

                // INSERT rag_embeddings + rag_vec
                using var embIns = _conn.CreateCommand();
                embIns.CommandText = "INSERT INTO rag_embeddings (rowid, doc_id) VALUES (@rowid, @docId);";
                embIns.Parameters.AddWithValue("@rowid", rowid);
                embIns.Parameters.AddWithValue("@docId", docId);
                embIns.ExecuteNonQuery();

                TryInsertVec(rowid, embedding);
            }

            tx.Commit();
        }
        catch
        {
            tx.Rollback();
            throw;
        }
    }

    private void TryInsertVec(long rowid, float[] embedding)
    {
        try
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "INSERT INTO rag_vec (rowid, embedding) VALUES (@rowid, @emb);";
            cmd.Parameters.AddWithValue("@rowid", rowid);
            cmd.Parameters.AddWithValue("@emb", FloatsToBytes(embedding));
            cmd.ExecuteNonQuery();
        }
        catch
        {
            // sqlite-vec 未加载时忽略
        }
    }

    private void TryUpdateVec(long rowid, float[] embedding)
    {
        try
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "UPDATE rag_vec SET embedding = @emb WHERE rowid = @rowid;";
            cmd.Parameters.AddWithValue("@emb", FloatsToBytes(embedding));
            cmd.Parameters.AddWithValue("@rowid", rowid);
            cmd.ExecuteNonQuery();
        }
        catch
        {
            // sqlite-vec 未加载时忽略
        }
    }

    /// <summary>向量相似度搜索，返回最相近的 topK 文档片段。sqlite-vec 不可用时降级到关键词搜索。</summary>
    public List<RagChunk> Search(float[] queryEmbedding, int topK = 5, string? queryText = null)
    {
        var results = new List<RagChunk>();
        try
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = $"""
                SELECT d.id, d.source_name, d.chunk_index, d.content, v.distance
                FROM rag_vec v
                JOIN rag_embeddings e ON e.rowid = v.rowid
                JOIN rag_documents d ON d.id = e.doc_id
                WHERE v.embedding MATCH @emb
                  AND k = @k
                ORDER BY v.distance;
                """;
            cmd.Parameters.AddWithValue("@emb", FloatsToBytes(queryEmbedding));
            cmd.Parameters.AddWithValue("@k", topK);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                results.Add(new RagChunk(
                    Id: reader.GetString(0),
                    SourceName: reader.GetString(1),
                    ChunkIndex: reader.GetInt32(2),
                    Content: reader.GetString(3),
                    Distance: reader.GetFloat(4)
                ));
            }
        }
        catch
        {
            // sqlite-vec 未加载时降级到关键词全文搜索
            if (queryText is not null)
                results = FallbackKeywordSearch(queryText, topK);
        }

        return results;
    }

    /// <summary>
    /// 关键词全文搜索降级方案（sqlite-vec 不可用时使用）。
    /// 将查询文本按空格和标点切词，对 content 字段做 LIKE 匹配，按匹配词数量降序返回 topK 结果。
    /// </summary>
    private List<RagChunk> FallbackKeywordSearch(string queryText, int topK)
    {
        // 按空格和标点切词，过滤空词
        var keywords = queryText
            .Split([' ', '\t', '\n', '\r', '，', '。', '！', '？', '、', '；', '：',
                    ',', '.', '!', '?', ';', ':', '"', '"', '\'', '(', ')', '（', '）',
                    '[', ']', '【', '】', '{', '}', '-', '_', '/', '\\', '|', '@', '#'],
                   StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(k => k.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (keywords.Length == 0)
            return [];

        // 查询所有文档
        var allDocs = new List<(string Id, string SourceName, int ChunkIndex, string Content)>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT id, source_name, chunk_index, content FROM rag_documents;";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            allDocs.Add((
                reader.GetString(0),
                reader.GetString(1),
                reader.GetInt32(2),
                reader.GetString(3)
            ));
        }

        // 计算每个文档匹配的关键词数量
        var scored = allDocs
            .Select(doc =>
            {
                var content = doc.Content;
                var matchCount = keywords.Count(kw =>
                    content.Contains(kw, StringComparison.OrdinalIgnoreCase));
                return (doc, matchCount);
            })
            .Where(x => x.matchCount > 0)
            .OrderByDescending(x => x.matchCount)
            .Take(topK)
            .Select(x => new RagChunk(
                Id: x.doc.Id,
                SourceName: x.doc.SourceName,
                ChunkIndex: x.doc.ChunkIndex,
                Content: x.doc.Content,
                Distance: 0.0f
            ))
            .ToList();

        return scored;
    }

    /// <summary>获取所有文档来源列表（去重）。</summary>
    public List<string> GetSources()
    {
        var list = new List<string>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT DISTINCT source_name FROM rag_documents ORDER BY source_name;";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            list.Add(reader.GetString(0));
        return list;
    }

    /// <summary>获取文档总数（chunk 数）。</summary>
    public int GetChunkCount()
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM rag_documents;";
        return Convert.ToInt32(cmd.ExecuteScalar() ?? 0);
    }

    /// <summary>删除指定来源的所有 chunk。</summary>
    public void DeleteBySource(string sourceName)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "DELETE FROM rag_documents WHERE source_name = @src;";
        cmd.Parameters.AddWithValue("@src", sourceName);
        cmd.ExecuteNonQuery();
    }

    /// <summary>清空整个知识库。</summary>
    public void ClearAll()
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "DELETE FROM rag_documents; DELETE FROM rag_embeddings;";
        cmd.ExecuteNonQuery();
        try
        {
            using var vecCmd = _conn.CreateCommand();
            vecCmd.CommandText = "DELETE FROM rag_vec;";
            vecCmd.ExecuteNonQuery();
        }
        catch { }
    }

    private static byte[] FloatsToBytes(float[] floats)
    {
        var bytes = new byte[floats.Length * sizeof(float)];
        Buffer.BlockCopy(floats, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    public void Dispose() => _conn.Dispose();
}

public sealed record RagChunk(
    string Id,
    string SourceName,
    int ChunkIndex,
    string Content,
    float Distance
);
