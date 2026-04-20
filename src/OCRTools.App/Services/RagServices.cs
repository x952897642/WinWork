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
    /// 初始化 RAG 服务。
    /// 模型路径由 ModelManager.GetVersionDirectory("minilm-l12-v2", "1.0.0") 决定。
    /// phi3/ 目录可选。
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

            // 尝试加载 Phi-3 mini（可选）
            var phi3Dir = mgr is not null
                ? mgr.GetVersionDirectory("phi3-mini-onnx", "1.0.0")
                : Path.Combine(AppDataSession.ModelsDirectoryPath, "phi3");
            if (Directory.Exists(phi3Dir))
            {
                rag.InitializeLlm(phi3Dir);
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
