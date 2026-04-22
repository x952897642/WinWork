namespace OCRTools.Ai.Enhancement;

/// <summary>图像增强选项（AI层，与UI层解耦）</summary>
public sealed class ImageEnhanceOptions
{
    /// <summary>启用自动增强（自适应亮度/对比度/锐化）</summary>
    public bool AutoEnhance { get; set; }

    /// <summary>亮度调整 -1.0 ~ 1.0，0 = 不变</summary>
    public float Brightness { get; set; }

    /// <summary>对比度调整 -1.0 ~ 1.0，0 = 不变</summary>
    public float Contrast { get; set; }

    /// <summary>饱和度调整 -1.0 ~ 1.0，0 = 不变</summary>
    public float Saturation { get; set; }

    /// <summary>锐化强度 0.0 ~ 2.0，1.0 = 不变</summary>
    public float Sharpness { get; set; } = 1f;

    /// <summary>是否启用 AI 超分辨率（需要模型）</summary>
    public bool AiSuperResolution { get; set; }
}

/// <summary>图像增强器接口</summary>
public interface IImageEnhancer
{
    /// <summary>对图像执行增强，返回增强后的 PNG 字节数组</summary>
    byte[] Enhance(ReadOnlySpan<byte> imageBytes, ImageEnhanceOptions options);
}
