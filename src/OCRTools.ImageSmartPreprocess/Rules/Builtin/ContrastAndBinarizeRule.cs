using OCRTools.ImageSmartPreprocess.Analysis;
using OCRTools.ImageSmartPreprocess.Planning;

namespace OCRTools.ImageSmartPreprocess.Rules.Builtin;

/// <summary>低对比：分位拉伸；极低对比才叠加 Otsu 二值化，避免对普通照片过度二值化。</summary>
public sealed class ContrastAndBinarizeRule : ISmartPreprocessRule
{
    public int Order => 20;

    public void Contribute(ImageQualityMetrics metrics, SmartPreprocessPlan plan, SmartPreprocessOptions options)
    {
        float lowTh = options.UserForceContrastBoost
            ? Math.Max(6f, options.LowContrastStdThreshold - 9f)
            : options.LowContrastStdThreshold;
        if (metrics.ContrastStdDev >= lowTh)
        {
            return;
        }

        plan.HistogramStretch = true;
        plan.StretchLowPercentile = options.StretchLowPercentile;
        plan.StretchHighPercentile = options.StretchHighPercentile;
        plan.AddTrace($"contrast:stretch p{plan.StretchLowPercentile:0}-{plan.StretchHighPercentile:0} (std={metrics.ContrastStdDev:0.#})");

        float veryLow = options.UserForceContrastBoost
            ? Math.Max(6f, options.VeryLowContrastStdThreshold - 3f)
            : options.VeryLowContrastStdThreshold;
        if (metrics.ContrastStdDev < veryLow && options.AllowOtsuWhenVeryFlat)
        {
            plan.BinarizeOtsu = true;
            plan.AddTrace("contrast:otsu (very low std)");
        }
    }
}
