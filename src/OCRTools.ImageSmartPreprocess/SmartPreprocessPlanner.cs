using OCRTools.ImageSmartPreprocess.Analysis;
using OCRTools.ImageSmartPreprocess.Planning;

namespace OCRTools.ImageSmartPreprocess;

internal static class SmartPreprocessPlanner
{
    public static SmartPreprocessPlan Build(ImageQualityMetrics metrics, SmartPreprocessOptions options)
    {
        var plan = new SmartPreprocessPlan();
        plan.AddTrace($"analyze: mean={metrics.MeanBrightness:0.#} std={metrics.ContrastStdDev:0.#} edge={metrics.EdgeEnergy:0.#}");

        if (options.SuppressAdaptiveRules)
        {
            plan.AddTrace("auto:suppressed (long-edge-only mode)");
        }

        foreach (var rule in options.EnumerateRules())
        {
            rule.Contribute(metrics, plan, options);
        }

        if (options.UserForceBinarize)
        {
            plan.BinarizeOtsu = true;
            plan.AddTrace("user:force otsu");
        }

        if (options.PerspectiveCorrectionRequested)
        {
            plan.AddTrace("perspective:not implemented (skipped)");
        }

        return plan;
    }
}
