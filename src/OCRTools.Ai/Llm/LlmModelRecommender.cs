namespace OCRTools.Ai.Llm;

/// <summary>
/// 根据硬件配置和系统区域推荐合适的 LLM 模型
/// </summary>
public sealed class LlmModelRecommender
{
    private readonly SystemHardwareInfo _hardware;

    public LlmModelRecommender(SystemHardwareInfo hardware)
    {
        _hardware = hardware;
    }

    /// <summary>
    /// 从候选模型中选择最合适的推荐
    /// </summary>
    public LlmRecommendation GetRecommendation(IEnumerable<AiModelCatalogEntry> llmEntries)
    {
        var entries = llmEntries.Where(e => e.LlmConfig != null).ToList();
        
        if (entries.Count == 0)
        {
            return new LlmRecommendation { Reason = "暂无可用模型" };
        }

        // 根据系统区域确定首选模型系列
        var preferredFamily = _hardware.IsChineseSystem ? "qwen" : "gemma";
        
        // 过滤出首选系列的模型
        var preferredModels = entries
            .Where(e => e.LlmConfig?.ModelFamily?.Equals(preferredFamily, StringComparison.OrdinalIgnoreCase) == true)
            .ToList();

        // 如果没有首选系列，使用所有可用模型
        var candidateModels = preferredModels.Count > 0 ? preferredModels : entries;

        // 按模型大小排序（从小到大）
        var sortedModels = candidateModels
            .OrderBy(e => e.LlmConfig!.ModelSizeGb)
            .ToList();

        // 找到硬件能运行的最大模型
        AiModelCatalogEntry? recommendedModel = null;
        AiModelCatalogEntry? fallbackModel = null;

        foreach (var model in sortedModels)
        {
            var config = model.LlmConfig!;
            
            if (_hardware.CanRunLlm(config))
            {
                recommendedModel = model;
            }
            else if (fallbackModel == null)
            {
                fallbackModel = model; // 最小的那个作为备选
            }
        }

        // 如果没有能运行的，推荐最小的那个作为备选
        if (recommendedModel == null)
        {
            recommendedModel = fallbackModel ?? sortedModels.First();
        }

        var canRun = _hardware.CanRunLlm(recommendedModel.LlmConfig!);
        var reason = BuildRecommendationReason(recommendedModel, canRun, preferredFamily);

        // 查找更大的备选模型（如果当前推荐不是最大且能运行）
        string? alternativeId = null;
        if (canRun)
        {
            var largerModel = sortedModels
                .FirstOrDefault(m => m.LlmConfig!.ModelSizeGb > recommendedModel.LlmConfig!.ModelSizeGb 
                                    && _hardware.CanRunLlm(m.LlmConfig));
            if (largerModel != null)
            {
                alternativeId = largerModel.Id;
            }
        }

        return new LlmRecommendation
        {
            RecommendedModelId = recommendedModel.Id,
            Reason = reason,
            IsHardwareSufficient = canRun,
            AlternativeModelId = alternativeId
        };
    }

    private string BuildRecommendationReason(AiModelCatalogEntry model, bool canRun, string preferredFamily)
    {
        var config = model.LlmConfig!;
        var familyName = preferredFamily == "qwen" ? "千问" : "Gemma";
        
        if (canRun)
        {
            return $"根据您的硬件配置({_hardware.GetSummary()})，推荐 {familyName} 系列 {model.DisplayName}。模型大小 {config.ModelSizeGb:F1}GB，可流畅运行。";
        }
        else
        {
            var requiredMemory = config.ModelSizeGb * 1.3;
            return $"您的配置({_hardware.GetSummary()})可能不足以流畅运行 {model.DisplayName}(需约 {requiredMemory:F1}GB 内存)。建议关闭其他应用或选择更小模型。";
        }
    }

    /// <summary>
    /// 获取所有可用的 LLM 模型条目
    /// </summary>
    public static List<AiModelCatalogEntry> GetLlmEntries(AiModelCatalogDocument catalog)
    {
        return catalog.Models
            .Where(m => m.Runtime.Equals("llama", StringComparison.OrdinalIgnoreCase) 
                     && m.LlmConfig != null)
            .ToList();
    }
}
