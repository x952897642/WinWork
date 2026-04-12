using OCRTools.ImageSmartPreprocess.Analysis;
using OCRTools.ImageSmartPreprocess.Planning;

namespace OCRTools.ImageSmartPreprocess.Rules.Builtin;

/// <summary>边缘能量偏低时做一次轻量锐化；若已计划二值化则跳过，以免噪声被放大。</summary>
public sealed class LightSharpenRule : ISmartPreprocessRule
{
    public int Order => 30;

    public void Contribute(ImageQualityMetrics metrics, SmartPreprocessPlan plan, SmartPreprocessOptions options)
    {
        if (!options.EnableLightSharpen || plan.BinarizeOtsu)
        {
            return;
        }

        if (metrics.EdgeEnergy >= options.BlurEdgeEnergyThreshold)
        {
            return;
        }

        plan.LightSharpen = true;
        plan.SharpenSigma = options.SharpenSigma;
        plan.AddTrace($"sharpen:sigma={plan.SharpenSigma:0.##} (edge={metrics.EdgeEnergy:0.#})");
    }
}
