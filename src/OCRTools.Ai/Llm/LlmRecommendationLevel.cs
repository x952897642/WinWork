namespace OCRTools.Ai.Llm;

/// <summary>
/// LLM 推荐等级 - 面向用户的友好描述
/// </summary>
public enum LlmRecommendationLevel
{
    /// <summary>无法运行</summary>
    Unsupported,
    /// <summary>可运行但较慢（兼容模式）</summary>
    Compatible,
    /// <summary>运行流畅（推荐配置）</summary>
    Smooth,
    /// <summary>高性能体验（最佳配置）</summary>
    Smart
}

/// <summary>
/// 推荐等级详细信息
/// </summary>
public sealed class LlmRecommendationInfo
{
    /// <summary>推荐等级</summary>
    public LlmRecommendationLevel Level { get; set; }

    /// <summary>等级显示名称（如"流畅运行"）</summary>
    public string DisplayName { get; set; } = "";

    /// <summary>等级描述（解释该等级的含义）</summary>
    public string Description { get; set; } = "";

    /// <summary>该等级对应的性能提示</summary>
    public string PerformanceHint { get; set; } = "";

    /// <summary>是否推荐下载</summary>
    public bool IsRecommended { get; set; }

    /// <summary>等级颜色标识（用于UI）</summary>
    public string ColorTag { get; set; } = "";
}

/// <summary>
/// 基于硬件配置的智能推荐器
/// </summary>
public sealed class SmartLlmRecommender
{
    private readonly SystemHardwareInfo _hardware;

    public SmartLlmRecommender(SystemHardwareInfo hardware)
    {
        _hardware = hardware;
    }

    /// <summary>
    /// 获取当前硬件对应的推荐等级
    /// </summary>
    public LlmRecommendationInfo GetRecommendation()
    {
        var memoryGb = _hardware.TotalMemoryGb;
        var hasGpu = _hardware.HasGpu;

        return memoryGb switch
        {
            < 4 => new LlmRecommendationInfo
            {
                Level = LlmRecommendationLevel.Unsupported,
                DisplayName = GetLevelName(LlmRecommendationLevel.Unsupported),
                Description = "您的设备内存较低，暂不支持本地大语言模型功能",
                PerformanceHint = "建议升级内存至 8GB 以上，或使用云端 AI 服务",
                IsRecommended = false,
                ColorTag = "Error"
            },
            < 8 => new LlmRecommendationInfo
            {
                Level = LlmRecommendationLevel.Compatible,
                DisplayName = GetLevelName(LlmRecommendationLevel.Compatible),
                Description = "您的设备可以运行轻量级智能助手，响应速度较慢但可用",
                PerformanceHint = "适合简单对话和短文本处理，长文本生成可能需要等待",
                IsRecommended = true,
                ColorTag = "Caution"
            },
            < 16 => new LlmRecommendationInfo
            {
                Level = LlmRecommendationLevel.Smooth,
                DisplayName = GetLevelName(LlmRecommendationLevel.Smooth),
                Description = "您的设备可以流畅运行智能助手，体验良好",
                PerformanceHint = "支持连续对话、文档分析和中等长度文本生成",
                IsRecommended = true,
                ColorTag = "Success"
            },
            _ => new LlmRecommendationInfo
            {
                Level = LlmRecommendationLevel.Smart,
                DisplayName = GetLevelName(LlmRecommendationLevel.Smart),
                Description = "您的设备性能优秀，可以充分发挥智能助手的全部能力",
                PerformanceHint = "支持长文档分析、复杂推理和高质量文本生成",
                IsRecommended = true,
                ColorTag = "Accent"
            }
        };
    }

    /// <summary>
    /// 获取推荐等级对应的模型配置建议
    /// </summary>
    public LlmModelConfigSuggestion GetModelSuggestion()
    {
        var recommendation = GetRecommendation();
        var isChinese = _hardware.IsChineseSystem;

        return recommendation.Level switch
        {
            LlmRecommendationLevel.Unsupported => new LlmModelConfigSuggestion
            {
                CanRun = false,
                SuggestedModelSizeGb = 0,
                SuggestedContextSize = 0,
                Reason = "内存不足"
            },

            LlmRecommendationLevel.Compatible => new LlmModelConfigSuggestion
            {
                CanRun = true,
                SuggestedModelSizeGb = 2.0, // 3B 参数级别
                SuggestedContextSize = 4096,
                Reason = isChinese 
                    ? "推荐使用「轻量模式」，可使用基础中文对话能力"
                    : "Recommended to use 'Light Mode' for basic chat",
                RecommendedModelIds = isChinese 
                    ? new[] { "qwen2.5-3b-instruct" }
                    : new[] { "gemma-3-4b-it" }
            },

            LlmRecommendationLevel.Smooth => new LlmModelConfigSuggestion
            {
                CanRun = true,
                SuggestedModelSizeGb = 4.0, // 7B 参数级别
                SuggestedContextSize = 8192,
                Reason = isChinese
                    ? "推荐使用「标准模式」，体验流畅的智能对话"
                    : "Recommended to use 'Standard Mode' for smooth experience",
                RecommendedModelIds = isChinese
                    ? new[] { "qwen2.5-7b-instruct", "qwen2.5-3b-instruct" }
                    : new[] { "gemma-3-4b-it" }
            },

            LlmRecommendationLevel.Smart => new LlmModelConfigSuggestion
            {
                CanRun = true,
                SuggestedModelSizeGb = 7.0, // 14B 或更大的 7B 级别
                SuggestedContextSize = 32768,
                Reason = isChinese
                    ? "推荐使用「增强模式」，享受高质量 AI 体验"
                    : "Recommended to use 'Enhanced Mode' for best quality",
                RecommendedModelIds = isChinese
                    ? new[] { "qwen2.5-7b-instruct" } // 可以扩展更大的模型
                    : new[] { "gemma-3-4b-it" }
            },

            _ => new LlmModelConfigSuggestion { CanRun = false }
        };
    }

    /// <summary>
    /// 获取等级的本地化名称
    /// </summary>
    public static string GetLevelName(LlmRecommendationLevel level)
    {
        // 这些字符串会在资源文件中定义
        return level switch
        {
            LlmRecommendationLevel.Unsupported => "Code_LlmLevel_Unsupported",
            LlmRecommendationLevel.Compatible => "Code_LlmLevel_Compatible",
            LlmRecommendationLevel.Smooth => "Code_LlmLevel_Smooth",
            LlmRecommendationLevel.Smart => "Code_LlmLevel_Smart",
            _ => "Code_LlmLevel_Unknown"
        };
    }

    /// <summary>
    /// 获取硬件状态摘要（用于显示）
    /// </summary>
    public string GetHardwareSummary()
    {
        var memoryText = $"内存 {_hardware.TotalMemoryGb:F0}GB";
        var gpuText = _hardware.HasGpu ? " | 支持 GPU 加速" : "";
        return memoryText + gpuText;
    }
}

/// <summary>
/// 模型配置建议
/// </summary>
public sealed class LlmModelConfigSuggestion
{
    /// <summary>是否可以运行</summary>
    public bool CanRun { get; set; }

    /// <summary>建议的模型大小（GB）</summary>
    public double SuggestedModelSizeGb { get; set; }

    /// <summary>建议的上下文长度</summary>
    public int SuggestedContextSize { get; set; }

    /// <summary>推荐原因/说明</summary>
    public string Reason { get; set; } = "";

    /// <summary>推荐的具体模型 ID 列表</summary>
    public string[] RecommendedModelIds { get; set; } = Array.Empty<string>();
}
