using OCRTools.ImageSmartPreprocess.Analysis;
using OCRTools.ImageSmartPreprocess.Planning;

namespace OCRTools.ImageSmartPreprocess.Rules.Builtin;

/// <summary>整体偏暗时线性提亮，幅度受选项约束，避免过曝。</summary>
public sealed class BrightnessAdjustRule : ISmartPreprocessRule
{
    public int Order => 10;

    public void Contribute(ImageQualityMetrics metrics, SmartPreprocessPlan plan, SmartPreprocessOptions options)
    {
        if (metrics.MeanBrightness > options.DarkMeanThreshold)
        {
            return;
        }

        float gap = options.DarkMeanThreshold - metrics.MeanBrightness;
        int delta = (int)Math.Round(gap * options.BrightenStrength);
        delta = Math.Clamp(delta, options.MinBrightenDelta, options.MaxBrightenDelta);
        if (delta <= 0)
        {
            return;
        }

        plan.Brighten = true;
        plan.BrightenDelta = (byte)delta;
        plan.AddTrace($"brightness:+{delta} (mean={metrics.MeanBrightness:0.#})");
    }
}
