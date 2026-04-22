namespace OCRTools.Ai.Llm;

/// <summary>
/// LLM 服务管理器 - 统一管理模型加载、推荐和推理
/// </summary>
public sealed class LlmServiceManager : IDisposable
{
    private readonly Lazy<LlamaCppService> _llmService;
    private readonly AiModelCatalogDocument _catalog;
    private SystemHardwareInfo? _hardwareInfo;
    private LlmRecommendation? _recommendation;

    public LlamaCppService LlmService => _llmService.Value;

    /// <summary>硬件信息</summary>
    public SystemHardwareInfo? HardwareInfo => _hardwareInfo;

    /// <summary>推荐结果</summary>
    public LlmRecommendation? Recommendation => _recommendation;

    public LlmServiceManager(AiModelCatalogDocument catalog)
    {
        _catalog = catalog;
        _llmService = new Lazy<LlamaCppService>(() => new LlamaCppService());
    }

    /// <summary>
    /// 检测硬件并生成模型推荐
    /// </summary>
    public void DetectHardwareAndRecommend()
    {
        _hardwareInfo = SystemHardwareInfo.Detect();

        var llmEntries = LlmModelRecommender.GetLlmEntries(_catalog);
        if (llmEntries.Count > 0)
        {
            var recommender = new LlmModelRecommender(_hardwareInfo);
            _recommendation = recommender.GetRecommendation(llmEntries);
        }
    }

    /// <summary>
    /// 获取所有可用的 LLM 模型
    /// </summary>
    public List<AiModelCatalogEntry> GetAvailableLlmModels()
    {
        return LlmModelRecommender.GetLlmEntries(_catalog);
    }

    /// <summary>
    /// 确保指定 LLM 模型已安装并加载（通过 ModelManager）。
    /// </summary>
    public async Task EnsureAndLoadModelAsync(
        AiModelCatalogEntry entry,
        ModelManager modelManager,
        IProgress<ModelDownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (entry.LlmConfig == null)
        {
            throw new ArgumentException($"模型 {entry.Id} 不是有效的 LLM 模型");
        }

        // 走统一安装链路（含下载、解压、复制等）
        await modelManager.EnsureModelAsync(entry.Id, progress, ct).ConfigureAwait(false);

        // 以 catalog 的 primaryFileRelativePath 作为最终加载文件（对 GGUF 即 .gguf）
        var resolved = modelManager.GetResolvedModelPath(entry.Id);
        if (string.IsNullOrWhiteSpace(resolved) || !File.Exists(resolved))
        {
            throw new FileNotFoundException($"模型安装后未找到主文件: modelId={entry.Id}");
        }

        await LlmService.LoadModelAsync(resolved, entry.LlmConfig, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 卸载当前模型
    /// </summary>
    public void UnloadModel()
    {
        LlmService.UnloadModel();
    }

    public void Dispose()
    {
        if (_llmService.IsValueCreated)
        {
            _llmService.Value.Dispose();
        }
    }
}

