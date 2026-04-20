using OCRTools.Ai;
using OCRTools.Rag;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace OCRTools_App.Services;

/// <summary>
/// RAG 知识库服务的全局访问点，在 AiServices.Initialize() 之后调用。
/// </summary>
public static class RagServices
{
    private const string MiniLmModelId = "minilm-l12-v2";
    private const string MiniLmVersion = "1.0.0";

    public static RagService? Rag { get; private set; }

    /// <summary>
    /// 是否在初始化时尝试加载 Phi-3 mini LLM。
    /// 默认关闭——检索模式已满足日常使用需求。
    /// 在性能足够的机器上可设为 true 以启用 AI 生成回答。
    /// </summary>
    public static bool EnableLlm { get; set; } = false;

    /// <summary>
    /// 初始化 RAG 服务。
    /// 模型路径由 ModelManager.GetVersionDirectory("minilm-l12-v2", "1.0.0") 决定。
    /// Phi-3 仅在 <see cref="EnableLlm"/> 为 true 时才会尝试加载。
    /// </summary>
    public static void Initialize()
    {
        try
        {
            var mgr = AiServices.Models;
            string miniLmDir;
            if (mgr is not null)
            {
                miniLmDir = mgr.GetVersionDirectory(MiniLmModelId, MiniLmVersion);
            }
            else
            {
                // AiServices 未初始化时回退到约定路径
                miniLmDir = Path.Combine(AppDataSession.ModelsDirectoryPath, MiniLmModelId, MiniLmVersion);
            }

            var modelPath = Path.Combine(miniLmDir, "model.onnx");
            var vocabPath = Path.Combine(miniLmDir, "vocab.txt");

            if (!File.Exists(modelPath) || !File.Exists(vocabPath))
            {
                // 模型未下载，服务不可用（UI 会提示用户下载）
                return;
            }

            var embedder = new EmbeddingService(modelPath, vocabPath);
            var repo = new KnowledgeBaseRepository(AppDataSession.DatabasePath);
            var rag = new RagService(embedder, repo);

            // 仅在明确开启时才加载 Phi-3 mini（需要独立 GPU 才有实用速度）
            if (EnableLlm)
            {
                var phi3Dir = ResolvePhi3Dir(mgr);
                if (phi3Dir is not null && Directory.Exists(phi3Dir))
                {
                    rag.InitializeLlm(phi3Dir);
                    System.Diagnostics.Debug.WriteLine($"[RagServices] Phi-3 loaded from: {phi3Dir}");
                }
                else
                {
                    System.Diagnostics.Debug.WriteLine("[RagServices] Phi-3 dir not found, running in retrieval-only mode.");
                }
            }

            Rag = rag;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[RagServices] Init failed: {ex.Message}");
        }
    }

    /// <summary>
    /// 通过 ModelManager 检查并触发 MiniLM 模型下载。
    /// Phi-3 为可选模型，不强制下载。
    /// </summary>
    public static async Task EnsureModelsAsync(
        IProgress<ModelDownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        var mgr = AiServices.Models
            ?? throw new InvalidOperationException("AiServices 未初始化，无法下载模型。");

        await mgr.EnsureModelAsync(MiniLmModelId, progress, ct).ConfigureAwait(false);
        // phi3 为可选，不强制下载
    }

    public static void Shutdown()
    {
        try { Rag?.Dispose(); } catch { }
        Rag = null;
    }
}
