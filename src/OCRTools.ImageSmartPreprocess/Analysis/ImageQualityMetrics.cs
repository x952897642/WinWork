namespace OCRTools.ImageSmartPreprocess.Analysis;

/// <summary>
/// 在灰度域上对「当前将送给 OCR 的尺度」测得的图像质量指标（用于策略选择，不做展示刻度校准）。
/// </summary>
public readonly record struct ImageQualityMetrics(
    /// <summary>平均亮度，0–255。</summary>
    float MeanBrightness,
    /// <summary>对比度：灰度标准差。</summary>
    float ContrastStdDev,
    /// <summary>清晰度代理：邻域亮度差分能量（越大通常越清晰）。</summary>
    float EdgeEnergy);
