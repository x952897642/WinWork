using OCRTools.ImageSmartPreprocess.Analysis;
using OCRTools.ImageSmartPreprocess.Planning;

namespace OCRTools.ImageSmartPreprocess.Rules.Builtin;

/// <summary>指标正常时显式记录「少处理」，便于调试与后续规则扩展时的可读性。</summary>
public sealed class NoOpWhenHealthyRule : ISmartPreprocessRule
{
    public int Order => 5;

    public void Contribute(ImageQualityMetrics metrics, SmartPreprocessPlan plan, SmartPreprocessOptions options)
    {
        bool healthy = metrics.MeanBrightness >= options.DarkMeanThreshold
            && metrics.ContrastStdDev >= options.LowContrastStdThreshold
            && metrics.EdgeEnergy >= options.BlurEdgeEnergyThreshold;

        if (healthy)
        {
            plan.AddTrace("base:metrics healthy → minimal processing");
        }
    }
}
