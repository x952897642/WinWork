using CsCheck;
using Microsoft.Data.Sqlite;
using OCRTools.Rag;
using Xunit;

namespace OCRTools.Rag.Tests;

/// <summary>
/// RagService 单元测试。
/// 使用内存 SQLite 和固定向量的假 embedder，无需真实模型文件。
/// </summary>
public class RagServiceTests : IDisposable
{
    private const int Dims = EmbeddingService.Dimensions; // 384

    // 固定的 384 维单位向量（L2 归一化）
    private static readonly float[] FixedVector = CreateFixedVector();

    private static float[] CreateFixedVector()
    {
        var v = new float[Dims];
        v[0] = 1.0f; // 单位向量：第一维为 1，其余为 0
        return v;
    }

    // 每个测试使用独立的内存数据库连接
    private readonly SqliteConnection _conn;
    private readonly KnowledgeBaseRepository _repo;
    private readonly RagService _sut;

    public RagServiceTests()
    {
        // 使用命名内存数据库，Cache=Shared 保证同一连接内可见
        var cs = new SqliteConnectionStringBuilder
        {
            DataSource = $"file:ragtest_{Guid.NewGuid():N}?mode=memory&cache=shared",
            Mode = SqliteOpenMode.Memory,
            Cache = SqliteCacheMode.Shared,
        }.ToString();

        _conn = new SqliteConnection(cs);
        _conn.Open();

        _repo = new KnowledgeBaseRepository(_conn);
        _sut = new RagService((_) => FixedVector, _repo);
    }

    public void Dispose()
    {
        _sut.Dispose();
        _conn.Dispose();
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 20.1  属性测试：IndexTextAsync 进度单调递增（属性 9）
    // Validates: Requirements 4.2
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// 属性 9：对任意包含至少一个 chunk 的文本，
    /// IndexTextAsync 的进度回调值序列单调不减，且最终值为 1.0。
    /// Validates: Requirements 4.2
    /// </summary>
    [Fact]
    public void IndexTextAsync_Progress_IsMonotonicallyNonDecreasing_AndEndsAt1()
    {
        // 使用 CsCheck 生成多种文本（至少产生 1 个 chunk）
        Gen.String
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Sample(text =>
            {
                var progressValues = new List<double>();
                var progress = new Progress<double>(v => progressValues.Add(v));

                // 每次测试使用独立的内存数据库
                using var conn = CreateMemoryConnection();
                using var repo = new KnowledgeBaseRepository(conn);
                using var svc = new RagService((_) => FixedVector, repo);

                svc.IndexTextAsync("test-source", text, progress).GetAwaiter().GetResult();

                // 如果没有 chunk（纯空白），进度回调不会被触发，跳过验证
                if (progressValues.Count == 0) return;

                // 验证单调不减
                for (int i = 1; i < progressValues.Count; i++)
                {
                    Assert.True(progressValues[i] >= progressValues[i - 1],
                        $"进度回调不单调：values[{i - 1}]={progressValues[i - 1]}, values[{i}]={progressValues[i]}");
                }

                // 验证最终值为 1.0
                Assert.Equal(1.0, progressValues[^1], precision: 10);
            });
    }

    /// <summary>
    /// 确定性测试：多 chunk 文本的进度回调序列单调不减且最终为 1.0。
    /// Validates: Requirements 4.2
    /// </summary>
    [Fact]
    public async Task IndexTextAsync_MultiChunkText_ProgressMonotonicAndEndsAt1()
    {
        // 构造一个肯定会产生多个 chunk 的文本（多段落）
        var paragraphs = Enumerable.Range(1, 10)
            .Select(i => new string('A', 100) + $" 段落{i}")
            .ToArray();
        var text = string.Join("\n\n", paragraphs);

        var progressValues = new List<double>();
        var progress = new Progress<double>(v => progressValues.Add(v));

        await _sut.IndexTextAsync("multi-chunk-source", text, progress);

        Assert.NotEmpty(progressValues);

        // 单调不减
        for (int i = 1; i < progressValues.Count; i++)
        {
            Assert.True(progressValues[i] >= progressValues[i - 1],
                $"进度不单调：[{i - 1}]={progressValues[i - 1]}, [{i}]={progressValues[i]}");
        }

        // 最终值为 1.0
        Assert.Equal(1.0, progressValues[^1], precision: 10);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 20.2  单元测试：空知识库问答返回提示语（属性 12）
    // Validates: Requirements 4.3
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// 属性 12：知识库为空时，AskAsync 返回非空 Answer 且 RetrievedChunks 为空列表。
    /// Validates: Requirements 4.3
    /// </summary>
    [Fact]
    public async Task AskAsync_EmptyKnowledgeBase_ReturnsHintAnswerAndEmptyChunks()
    {
        // 确保知识库为空
        _repo.ClearAll();
        Assert.Equal(0, _repo.GetChunkCount());

        var answer = await _sut.AskAsync("任意问题");

        // Answer 非空
        Assert.False(string.IsNullOrEmpty(answer.Answer),
            "空知识库时 Answer 不应为空");

        // RetrievedChunks 为空列表
        Assert.Empty(answer.RetrievedChunks);
    }

    /// <summary>
    /// 入库后清空，再次问答仍返回提示语。
    /// Validates: Requirements 4.3
    /// </summary>
    [Fact]
    public async Task AskAsync_AfterClearAll_ReturnsHintAnswerAndEmptyChunks()
    {
        // 先入库一些内容
        await _sut.IndexTextAsync("source1", "这是一段测试文本，用于验证清空后的行为。");
        Assert.True(_repo.GetChunkCount() > 0);

        // 清空
        _sut.ClearAll();
        Assert.Equal(0, _repo.GetChunkCount());

        var answer = await _sut.AskAsync("测试问题");

        Assert.False(string.IsNullOrEmpty(answer.Answer));
        Assert.Empty(answer.RetrievedChunks);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 辅助方法
    // ─────────────────────────────────────────────────────────────────────────

    private static SqliteConnection CreateMemoryConnection()
    {
        var cs = new SqliteConnectionStringBuilder
        {
            DataSource = $"file:ragtest_{Guid.NewGuid():N}?mode=memory&cache=shared",
            Mode = SqliteOpenMode.Memory,
            Cache = SqliteCacheMode.Shared,
        }.ToString();

        var conn = new SqliteConnection(cs);
        conn.Open();
        return conn;
    }
}
