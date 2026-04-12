using OCRTools.ImageSmartPreprocess;

namespace OCRTools_App.Services;

internal static class SmartPreprocessOptionsMapper
{
    /// <summary>
    /// 将单图页的 legacy 勾选项映射为智能管线参数；仅勾选「长边归一化」时抑制自适应规则以贴近旧语义。
    /// </summary>
    public static SmartPreprocessOptions FromUiOptions(OcrImagePreprocessOptions o, SmartPreprocessProfile profile)
    {
        bool onlyLongEdge = o.Enable
            && o.NormalizeLongEdge
            && !o.TrimMargins
            && !o.Deskew
            && !o.Binarize
            && !o.Denoise
            && !o.ContrastClahe
            && !o.PerspectiveCorrection;

        int maxSide = profile == SmartPreprocessProfile.Batch ? 384 : 640;
        int samples = profile == SmartPreprocessProfile.Batch ? 56_000 : 120_000;
        float denoiseSigma = profile == SmartPreprocessProfile.Batch ? 0.55f : 0.65f;

        return new SmartPreprocessOptions
        {
            Profile = profile,
            MaxAnalysisSide = maxSide,
            AnalysisTargetSamples = samples,
            TrimMargins = o.TrimMargins,
            Deskew = o.Deskew,
            NormalizeLongEdge = o.NormalizeLongEdge,
            PostDenoiseGaussian = o.Denoise,
            PostDenoiseSigma = denoiseSigma,
            UserForceBinarize = o.Binarize,
            UserForceContrastBoost = o.ContrastClahe,
            PerspectiveCorrectionRequested = o.PerspectiveCorrection,
            SuppressAdaptiveRules = onlyLongEdge,
        };
    }
}
