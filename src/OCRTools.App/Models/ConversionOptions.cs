namespace OCRTools_App.Models;

/// <summary>输出图片格式。</summary>
public enum ImageOutputFormat
{
    Jpg,
    Png,
    Bmp,
}

/// <summary>色彩模式。</summary>
public enum ColorMode
{
    Rgb,
    Grayscale,
    Cmyk,
}

/// <summary>转换模式：每页独立图片 or 多页合并为一张长图。</summary>
public enum PageConversionMode
{
    SeparatePages,
    MergedLongImage,
}

/// <summary>PDF 转图片的转换参数。</summary>
public sealed class ConversionOptions
{
    /// <summary>输出图片格式，默认 JPG。</summary>
    public ImageOutputFormat Format { get; set; } = ImageOutputFormat.Jpg;

    /// <summary>渲染分辨率（DPI），影响输出图片尺寸和清晰度。有效范围：72 ~ 600，默认 300。</summary>
    public int Dpi { get; set; } = 300;

    /// <summary>色彩模式，默认 RGB。</summary>
    public ColorMode ColorMode { get; set; } = ColorMode.Rgb;

    /// <summary>转换模式：每页独立图片 or 多页合并为一张长图，默认每页独立。</summary>
    public PageConversionMode PageMode { get; set; } = PageConversionMode.SeparatePages;

    /// <summary>JPG 质量（仅 Format == Jpg 时有效），范围 1~100，默认 90。</summary>
    public int JpegQuality { get; set; } = 90;

    /// <summary>
    /// 输出文件名模板（不含扩展名）。
    /// 支持占位符：{name}=原文件名, {page}=页码, {total}=总页数。
    /// 默认："{name}_page{page}"。
    /// </summary>
    public string FileNameTemplate { get; set; } = "{name}_page{page}";
}
