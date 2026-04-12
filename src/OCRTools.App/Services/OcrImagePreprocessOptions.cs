namespace OCRTools_App.Services;

/// <summary>
/// OCR 前图片预处理选项。<see cref="FromAppSettings"/> 与单图试验场同步，经 <see cref="OcrImagePreprocessor"/> 映射为 ImageSharp 智能管线。
/// </summary>
public readonly record struct OcrImagePreprocessOptions(
    bool Enable,
    bool TrimMargins,
    bool Deskew,
    bool Binarize,
    bool NormalizeLongEdge,
    bool Denoise,
    bool ContrastClahe,
    bool PerspectiveCorrection)
{
    public bool HasWork => Enable && (
        TrimMargins
        || Deskew
        || Binarize
        || NormalizeLongEdge
        || Denoise
        || ContrastClahe
        || PerspectiveCorrection);

    public static OcrImagePreprocessOptions FromAppSettings() => new(
        AppSettings.Current.OcrPreprocessEnabled,
        AppSettings.Current.OcrPreprocessTrimMargins,
        AppSettings.Current.OcrPreprocessDeskew,
        AppSettings.Current.OcrPreprocessBinarize,
        AppSettings.Current.OcrPreprocessNormalize300Dpi,
        AppSettings.Current.OcrPreprocessDenoise,
        AppSettings.Current.OcrPreprocessContrastClahe,
        AppSettings.Current.OcrPreprocessPerspective);

    public void ApplyToAppSettings()
    {
        var s = AppSettings.Current;
        s.OcrPreprocessEnabled = Enable;
        s.OcrPreprocessTrimMargins = TrimMargins;
        s.OcrPreprocessDeskew = Deskew;
        s.OcrPreprocessBinarize = Binarize;
        s.OcrPreprocessNormalize300Dpi = NormalizeLongEdge;
        s.OcrPreprocessDenoise = Denoise;
        s.OcrPreprocessContrastClahe = ContrastClahe;
        s.OcrPreprocessPerspective = PerspectiveCorrection;
    }

    /// <summary>与 <see cref="OcrSmartImagePreprocessor"/> 批量预设等价的勾选项（供文档/对照）。</summary>
    public static OcrImagePreprocessOptions RecommendedForBatch() => new(
        Enable: true,
        TrimMargins: false,
        Deskew: true,
        Binarize: false,
        NormalizeLongEdge: true,
        Denoise: true,
        ContrastClahe: true,
        PerspectiveCorrection: false);
}
