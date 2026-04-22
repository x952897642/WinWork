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
    /// 加载指定的 LLM 模型
    /// </summary>
    public async Task LoadModelAsync(AiModelCatalogEntry entry, string modelsBasePath, CancellationToken ct = default)
    {
        if (entry.LlmConfig == null)
        {
            throw new ArgumentException($"模型 {entry.Id} 不是有效的 LLM 模型");
        }

        var ggufPath = Path.Combine(modelsBasePath, entry.LlmConfig.GgufRelativePath);
        
        if (!File.Exists(ggufPath))
        {
            throw new FileNotFoundException($"模型文件不存在: {ggufPath}，请先下载模型");
        }

        await LlmService.LoadModelAsync(ggufPath, entry.LlmConfig, ct);
    }

    /// <summary>
    /// 卸载当前模型
    /// </summary>
    public void UnloadModel()
    {
        LlmService.UnloadModel();
    }

    /// <summary>
    /// 检查模型是否已安装（文件存在）
    /// </summary>
    public bool IsModelInstalled(AiModelCatalogEntry entry, string modelsBasePath)
    {
        if (entry.LlmConfig == null) return false;
        
        var ggufPath = Path.Combine(modelsBasePath, entry.LlmConfig.GgufRelativePath);
        return File.Exists(ggufPath);
    }

    /// <summary>
    /// 获取模型安装路径
    /// </summary>
    public string GetModelPath(AiModelCatalogEntry entry, string modelsBasePath)
    {
        if (entry.LlmConfig == null) return "";
        return Path.Combine(modelsBasePath, entry.LlmConfig.GgufRelativePath);
    }

    public void Dispose()
    {
        if (_llmService.IsValueCreated)
        {
            _llmService.Value.Dispose();
        }
    }
}
