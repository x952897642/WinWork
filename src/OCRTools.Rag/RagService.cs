using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using System.Runtime.CompilerServices;

namespace OCRTools.Rag;

/// <summary>
/// RAG 核心服务：负责文档入库（embed + store）和问答（retrieve + generate）。
/// </summary>
public sealed class RagService : IDisposable
{
    private readonly EmbeddingService? _embedder;
    private readonly Func<string, float[]>? _embedFunc;
    private readonly KnowledgeBaseRepository _repo;
    private Kernel? _kernel;
    private IChatCompletionService? _chat;

    public bool IsLlmReady => _chat is not null;

    public RagService(EmbeddingService embedder, KnowledgeBaseRepository repo)
    {
        _embedder = embedder;
        _repo = repo;
    }

    /// <summary>
    /// 测试用构造函数：接受自定义 embedding 函数，无需真实模型文件。
    /// </summary>
    internal RagService(Func<string, float[]> embedFunc, KnowledgeBaseRepository repo)
    {
        _embedFunc = embedFunc;
        _repo = repo;
    }

    private float[] EmbedText(string text) =>
        _embedFunc is not null ? _embedFunc(text) : _embedder!.Embed(text);

    /// <summary>
    /// 初始化 Phi-3 mini ONNX 语言模型（可选，不调用则只能检索不能生成）。
    /// </summary>
    public void InitializeLlm(string modelPath, string modelId = "phi3")
    {
        try
        {
            var builder = Kernel.CreateBuilder();
#pragma warning disable SKEXP0070
            builder.AddOnnxRuntimeGenAIChatCompletion(modelId, modelPath);
#pragma warning restore SKEXP0070
            _kernel = builder.Build();
            _chat = _kernel.GetRequiredService<IChatCompletionService>();
        }
        catch (Exception ex)
        {
            // LLM 加载失败不影响检索功能
            System.Diagnostics.Debug.WriteLine($"[RagService] LLM init failed: {ex.Message}");
        }
    }

    /// <summary>
    /// 将 OCR 文本入库：切块 → embedding → 存储。
    /// </summary>
    /// <param name="sourceName">来源名称（如文件名）</param>
    /// <param name="text">OCR 识别的全文</param>
    /// <param name="progress">进度回调（0-1）</param>
    public async Task IndexTextAsync(string sourceName, string text,
        IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var chunks = TextChunker.Chunk(text);
        if (chunks.Count == 0) return;

        for (int i = 0; i < chunks.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var chunk = chunks[i];
            var docId = $"{sourceName}::{i}";
            var embedding = await Task.Run(() => EmbedText(chunk), ct);
            _repo.InsertChunk(docId, sourceName, i, chunk, embedding);
            progress?.Report((double)(i + 1) / chunks.Count);
        }
    }

    /// <summary>
    /// 问答：检索相关片段 → 构建 prompt → 调用 Phi-3 生成回答。
    /// 若 LLM 未加载，则直接返回检索到的片段。
    /// </summary>
    public async Task<RagAnswer> AskAsync(string question,
        int topK = 5, CancellationToken ct = default)
    {
        var queryEmb = await Task.Run(() => EmbedText(question), ct);
        var chunks = _repo.Search(queryEmb, topK, question);

        if (chunks.Count == 0)
        {
            return new RagAnswer(
                Answer: "知识库中暂无相关内容，请先通过 OCR 将文档入库。",
                Sources: [],
                RetrievedChunks: []
            );
        }

        var sources = chunks.Select(c => c.SourceName).Distinct().ToList();

        if (_chat is null)
        {
            // 无 LLM：直接拼接检索结果
            var joined = string.Join("\n\n---\n\n", chunks.Select(c => c.Content));
            return new RagAnswer(
                Answer: $"[检索结果，未启用 AI 生成]\n\n{joined}",
                Sources: sources,
                RetrievedChunks: chunks
            );
        }

        // 构建 RAG prompt
        var context = string.Join("\n\n", chunks.Select((c, i) =>
            $"[片段 {i + 1}，来源：{c.SourceName}]\n{c.Content}"));

        var systemPrompt = """
            你是一个基于文档的问答助手。请根据下方提供的文档片段回答用户问题。
            如果文档中没有相关信息，请如实说明，不要编造内容。
            回答请简洁、准确，使用中文。
            """;

        var userPrompt = $"""
            文档片段：
            {context}

            用户问题：{question}
            """;

        var history = new ChatHistory(systemPrompt);
        history.AddUserMessage(userPrompt);

        try
        {
            var response = await _chat.GetChatMessageContentAsync(history, cancellationToken: ct);
            return new RagAnswer(
                Answer: response.Content ?? "（无回答）",
                Sources: sources,
                RetrievedChunks: chunks
            );
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // LLM inference failed (e.g. DML not supported). Disable LLM so
            // subsequent calls fall back to retrieval-only mode automatically.
            System.Diagnostics.Debug.WriteLine($"[RagService] Inference failed: {ex.Message}");
            _chat = null;
            var joined = string.Join("\n\n---\n\n", chunks.Select(c => c.Content));
            return new RagAnswer(
                Answer: $"[AI 生成失败，已切换为检索模式]\n\n{joined}",
                Sources: sources,
                RetrievedChunks: chunks
            );
        }
    }

    public int GetChunkCount() => _repo.GetChunkCount();
    public List<string> GetSources() => _repo.GetSources();
    public void DeleteSource(string sourceName) => _repo.DeleteBySource(sourceName);
    public void ClearAll() => _repo.ClearAll();

    /// <summary>
    /// 流式问答：检索相关片段 → 构建 prompt → 流式调用 Phi-3 生成回答。
    /// 若 LLM 未加载，则 yield return 整个检索结果字符串后结束。
    /// </summary>
    public async IAsyncEnumerable<string> AskStreamAsync(
        string question,
        int topK = 5,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var queryEmb = await Task.Run(() => EmbedText(question), ct);
        var chunks = _repo.Search(queryEmb, topK, question);

        if (chunks.Count == 0)
        {
            yield return "知识库中暂无相关内容，请先通过 OCR 将文档入库。";
            yield break;
        }

        if (_chat is null)
        {
            var joined = string.Join("\n\n---\n\n", chunks.Select(c => c.Content));
            yield return $"[检索结果，未启用 AI 生成]\n\n{joined}";
            yield break;
        }

        var context = string.Join("\n\n", chunks.Select((c, i) =>
            $"[片段 {i + 1}，来源：{c.SourceName}]\n{c.Content}"));

        var systemPrompt = """
            你是一个基于文档的问答助手。请根据下方提供的文档片段回答用户问题。
            如果文档中没有相关信息，请如实说明，不要编造内容。
            回答请简洁、准确，使用中文。
            """;

        var userPrompt = $"""
            文档片段：
            {context}

            用户问题：{question}
            """;

        var history = new ChatHistory(systemPrompt);
        history.AddUserMessage(userPrompt);

        // IAsyncEnumerable iterators cannot use try/catch around yield, so we
        // materialise tokens into a channel and catch inference errors outside.
        var tokens = new System.Collections.Generic.Queue<string>();
        string? errorMessage = null;

        try
        {
            await foreach (var streamChunk in _chat.GetStreamingChatMessageContentsAsync(history, cancellationToken: ct))
            {
                if (streamChunk.Content is { Length: > 0 } token)
                    tokens.Enqueue(token);
            }
        }
        catch (OperationCanceledException)
        {
            yield break;
        }
        catch (Exception ex)
        {
            // LLM inference failed (e.g. DML not supported). Disable LLM and
            // fall back to returning the retrieved chunks as plain text.
            System.Diagnostics.Debug.WriteLine($"[RagService] Streaming inference failed: {ex.Message}");
            _chat = null;
            errorMessage = $"[AI 生成失败，已切换为检索模式]\n\n{string.Join("\n\n---\n\n", chunks.Select(c => c.Content))}";
        }

        if (errorMessage is not null)
        {
            yield return errorMessage;
            yield break;
        }

        while (tokens.Count > 0)
            yield return tokens.Dequeue();
    }

    /// <summary>
    /// 获取流式问答中检索到的片段（用于来源显示）。
    /// </summary>
    public async Task<(List<string> Sources, List<RagChunk> RetrievedChunks)> RetrieveAsync(
        string question, int topK = 5, CancellationToken ct = default)
    {
        var queryEmb = await Task.Run(() => EmbedText(question), ct);
        var chunks = _repo.Search(queryEmb, topK, question);
        var sources = chunks.Select(c => c.SourceName).Distinct().ToList();
        return (sources, chunks);
    }

    public void Dispose()
    {
        _embedder?.Dispose();
        _repo.Dispose();
    }
}

public sealed record RagAnswer(
    string Answer,
    List<string> Sources,
    List<RagChunk> RetrievedChunks
);
