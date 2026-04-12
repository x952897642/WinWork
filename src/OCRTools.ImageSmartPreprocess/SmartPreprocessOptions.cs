using OCRTools.ImageSmartPreprocess.Rules;
using OCRTools.ImageSmartPreprocess.Rules.Builtin;

namespace OCRTools.ImageSmartPreprocess;

/// <summary>
/// 阈值、结构开关与扩展规则；批量场景请使用 <see cref="ForBatch"/> 以降低分析成本。
/// </summary>
public sealed class SmartPreprocessOptions
{
    public SmartPreprocessProfile Profile { get; init; } = SmartPreprocessProfile.Interactive;

    /// <summary>质量分析缩略长边上限；批量默认更小。</summary>
    public int MaxAnalysisSide { get; init; } = 640;

    /// <summary>全图统计采样目标像素量上限（用于步长）。</summary>
    public int AnalysisTargetSamples { get; init; } = 120_000;

    public int MinLongEdgePixels { get; init; } = 720;

    public int MaxLongEdgePixels { get; init; } = 2048;

    public bool NormalizeLongEdge { get; init; } = true;

    public bool TrimMargins { get; init; }

    public bool Deskew { get; init; }

    /// <summary>在自适应增强之后、二值化之前做一次轻高斯模糊（对应旧「去噪」勾选项）。</summary>
    public bool PostDenoiseGaussian { get; init; }

    public float PostDenoiseSigma { get; init; } = 0.65f;

    public bool UserForceBinarize { get; init; }

    /// <summary>更易触发分位拉伸（近似旧 CLAHE 意图）。</summary>
    public bool UserForceContrastBoost { get; init; }

    public bool PerspectiveCorrectionRequested { get; init; }

    /// <summary>仅长边归一化时跳过内置自适应规则，避免改变「只缩放」语义。</summary>
    public bool SuppressAdaptiveRules { get; init; }

    public float DarkMeanThreshold { get; init; } = 92f;

    public float BrightenStrength { get; init; } = 0.55f;

    public int MinBrightenDelta { get; init; } = 6;

    public int MaxBrightenDelta { get; init; } = 48;

    public float LowContrastStdThreshold { get; init; } = 26f;

    public float VeryLowContrastStdThreshold { get; init; } = 14f;

    public bool AllowOtsuWhenVeryFlat { get; init; } = true;

    public float StretchLowPercentile { get; init; } = 2f;

    public float StretchHighPercentile { get; init; } = 98f;

    public float BlurEdgeEnergyThreshold { get; init; } = 10.5f;

    public bool EnableLightSharpen { get; init; } = true;

    public float SharpenSigma { get; init; } = 0.65f;

    public IList<ISmartPreprocessRule> CustomRules { get; } = new List<ISmartPreprocessRule>();

    internal IEnumerable<ISmartPreprocessRule> EnumerateRules()
    {
        if (!SuppressAdaptiveRules)
        {
            foreach (var r in DefaultRuleSequence)
            {
                yield return r;
            }
        }

        foreach (var r in CustomRules.OrderBy(x => x.Order))
        {
            yield return r;
        }
    }

    private static readonly ISmartPreprocessRule[] DefaultRuleSequence =
    {
        new NoOpWhenHealthyRule(),
        new BrightnessAdjustRule(),
        new ContrastAndBinarizeRule(),
        new LightSharpenRule(),
    };

    public static SmartPreprocessOptions Default { get; } = new();

    /// <summary>批量 OCR：较小分析预算、较快纠偏步进、默认长边缩放 + 轻去噪 + 易触发对比度增强。</summary>
    public static SmartPreprocessOptions ForBatch() => new()
    {
        Profile = SmartPreprocessProfile.Batch,
        MaxAnalysisSide = 384,
        AnalysisTargetSamples = 56_000,
        NormalizeLongEdge = true,
        TrimMargins = false,
        Deskew = true,
        PostDenoiseGaussian = true,
        PostDenoiseSigma = 0.55f,
        UserForceContrastBoost = true,
        UserForceBinarize = false,
        PerspectiveCorrectionRequested = false,
        SuppressAdaptiveRules = false,
    };
}
