using OCRTools.ImageSmartPreprocess.Analysis;
using OCRTools.ImageSmartPreprocess.Planning;

namespace OCRTools.ImageSmartPreprocess.Rules;

/// <summary>
/// 可插拔规则：根据质量指标向 <see cref="SmartPreprocessPlan"/> 写入处理意图。
/// 后续可新增「表格线增强」等规则，只需实现本接口并加入 <see cref="SmartPreprocessOptions.CustomRules"/>。
/// </summary>
public interface ISmartPreprocessRule
{
    /// <summary>数值越小越先执行规划（仅排序用；真正图像处理顺序由执行器固定）。</summary>
    int Order { get; }

    void Contribute(ImageQualityMetrics metrics, SmartPreprocessPlan plan, SmartPreprocessOptions options);
}
