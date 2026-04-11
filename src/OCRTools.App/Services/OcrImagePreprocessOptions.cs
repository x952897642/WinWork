namespace OCRTools_App.Services;

/// <summary>
/// OCR 前图片预处理选项。<see cref="FromAppSettings"/> 与单图试验场同步；批量识别固定使用 <see cref="RecommendedForBatch"/>，无需用户配置。
/// 实现基于 OpenCvSharp（OpenCV），按像素长边缩放而非依赖可能错误的 DPI 元数据。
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

    /// <summary>
    /// 批量识别专用内置方案（用户不可选）：长边缩放到 OCR 常用范围、CLAHE 对比度、双边去噪、倾斜校正。
    /// 不做裁边/透视/二值化，避免误伤 UI 截图与深度学习检测对灰阶的依赖；与单图试验场勾选项完全独立。
    /// </summary>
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
