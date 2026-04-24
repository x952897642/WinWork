using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace OCRTools.Ai.BgRemoval;

/// <summary>背景替换类型</summary>
public enum BgReplacementType
{
    Transparent = 0,
    SolidColor = 1,
    BlurOriginal = 2,
    CustomImage = 3,
    Gradient = 4,
}

/// <summary>渐变方向</summary>
public enum GradientDirection
{
    TopToBottom,
    LeftToRight,
    TopLeftToBottomRight,
}

/// <summary>背景替换选项</summary>
public sealed class BgReplacementOptions
{
    public BgReplacementType Type { get; set; } = BgReplacementType.Transparent;

    // 纯色背景
    public Color SolidColor { get; set; } = Color.White;

    // 模糊背景
    public float BlurSigma { get; set; } = 15f;

    // 自定义图片路径
    public string? CustomImagePath { get; set; }
    public byte[]? CustomImageBytes { get; set; }

    // 渐变背景
    public Color GradientStart { get; set; } = Color.FromRgb(100, 149, 237);
    public Color GradientEnd { get; set; } = Color.FromRgb(25, 25, 112);
    public GradientDirection GradientDirection { get; set; } = GradientDirection.TopToBottom;

    // 预设颜色快速创建
    public static BgReplacementOptions Transparent => new() { Type = BgReplacementType.Transparent };
    public static BgReplacementOptions White => new() { Type = BgReplacementType.SolidColor, SolidColor = Color.White };
    public static BgReplacementOptions Black => new() { Type = BgReplacementType.SolidColor, SolidColor = Color.Black };
    public static BgReplacementOptions Blue => new() { Type = BgReplacementType.SolidColor, SolidColor = Color.FromRgb(59, 130, 246) };
    public static BgReplacementOptions Red => new() { Type = BgReplacementType.SolidColor, SolidColor = Color.FromRgb(239, 68, 68) };
    public static BgReplacementOptions Green => new() { Type = BgReplacementType.SolidColor, SolidColor = Color.FromRgb(34, 197, 94) };
    public static BgReplacementOptions Gray => new() { Type = BgReplacementType.SolidColor, SolidColor = Color.FromRgb(156, 163, 175) };
}

/// <summary>背景合成器 - 将透明前景图与各种背景合成</summary>
public static class BackgroundComposer
{
    /// <summary>
    /// 将透明前景图与指定背景合成
    /// </summary>
    /// <param name="foregroundRgba">透明前景图 (RGBA)</param>
    /// <param name="options">背景选项</param>
    /// <param name="originalImageBytes">原始图片字节（用于模糊背景）</param>
    /// <returns>合成后的 PNG 字节数组</returns>
    public static byte[] Composite(Image<Rgba32> foregroundRgba, BgReplacementOptions options, byte[]? originalImageBytes = null)
    {
        var (width, height) = (foregroundRgba.Width, foregroundRgba.Height);

        using var result = options.Type switch
        {
            BgReplacementType.Transparent => CloneWithOpaqueBackground(foregroundRgba, Color.Transparent, width, height),
            BgReplacementType.SolidColor => CloneWithOpaqueBackground(foregroundRgba, options.SolidColor, width, height),
            BgReplacementType.BlurOriginal => CompositeWithBlurBackground(foregroundRgba, originalImageBytes, options.BlurSigma, width, height),
            BgReplacementType.CustomImage => CompositeWithCustomImage(foregroundRgba, options.CustomImageBytes, options.CustomImagePath, width, height),
            BgReplacementType.Gradient => CompositeWithGradient(foregroundRgba, options, width, height),
            _ => CloneWithOpaqueBackground(foregroundRgba, Color.Transparent, width, height)
        };

        using var ms = new MemoryStream();
        result.SaveAsPng(ms, new PngEncoder { ColorType = PngColorType.RgbWithAlpha });
        return ms.ToArray();
    }

    /// <summary>从字节数组合成（透明PNG）</summary>
    public static byte[] Composite(byte[] foregroundPngBytes, BgReplacementOptions options, byte[]? originalImageBytes = null)
    {
        using var foreground = Image.Load<Rgba32>(foregroundPngBytes);
        return Composite(foreground, options, originalImageBytes);
    }

    /// <summary>纯色背景合成</summary>
    private static Image<Rgba32> CloneWithOpaqueBackground(Image<Rgba32> foreground, Color backgroundColor, int width, int height)
    {
        var result = new Image<Rgba32>(width, height);
        var bgPixel = backgroundColor.ToPixel<Rgba32>();

        if (bgPixel.A == 0)
        {
            // 透明背景：整行复制
            foreground.ProcessPixelRows(result, (fgAccessor, resultAccessor) =>
            {
                for (var y = 0; y < height && y < foreground.Height; y++)
                {
                    var fgRow     = fgAccessor.GetRowSpan(y);
                    var resultRow = resultAccessor.GetRowSpan(y);
                    fgRow[..Math.Min(width, foreground.Width)].CopyTo(resultRow);
                }
            });
            return result;
        }

        foreground.ProcessPixelRows(result, (fgAccessor, resultAccessor) =>
        {
            for (var y = 0; y < height; y++)
            {
                var fgRow     = fgAccessor.GetRowSpan(y);
                var resultRow = resultAccessor.GetRowSpan(y);
                for (var x = 0; x < width; x++)
                {
                    var fg = fgRow[x];
                    if (fg.A == 0)
                    {
                        resultRow[x] = new Rgba32(bgPixel.R, bgPixel.G, bgPixel.B, 255);
                    }
                    else if (fg.A == 255)
                    {
                        resultRow[x] = fg;
                    }
                    else
                    {
                        var alpha = fg.A / 255f;
                        resultRow[x] = new Rgba32(
                            (byte)(fg.R * alpha + bgPixel.R * (1 - alpha)),
                            (byte)(fg.G * alpha + bgPixel.G * (1 - alpha)),
                            (byte)(fg.B * alpha + bgPixel.B * (1 - alpha)), 255);
                    }
                }
            }
        });

        return result;
    }

    /// <summary>模糊原图作为背景</summary>
    private static Image<Rgba32> CompositeWithBlurBackground(Image<Rgba32> foreground, byte[]? originalImageBytes, float blurSigma, int width, int height)
    {
        using var background = originalImageBytes is not null
            ? Image.Load<Rgb24>(originalImageBytes)
            : new Image<Rgb24>(width, height, Color.White);

        // 调整背景尺寸并模糊
        background.Mutate(op =>
        {
            op.Resize(width, height);
            op.GaussianBlur(blurSigma);
        });

        var result = new Image<Rgba32>(width, height);

        foreground.ProcessPixelRows(result, (fgAccessor, resultAccessor) =>
        {
            for (var y = 0; y < height; y++)
            {
                var fgRow     = fgAccessor.GetRowSpan(y);
                var resultRow = resultAccessor.GetRowSpan(y);
                for (var x = 0; x < width; x++)
                {
                    var fg = fgRow[x];
                    var bg = background[x, y];
                    if (fg.A == 0)
                    {
                        resultRow[x] = new Rgba32(bg.R, bg.G, bg.B, 255);
                    }
                    else if (fg.A == 255)
                    {
                        resultRow[x] = fg;
                    }
                    else
                    {
                        var alpha = fg.A / 255f;
                        resultRow[x] = new Rgba32(
                            (byte)(fg.R * alpha + bg.R * (1 - alpha)),
                            (byte)(fg.G * alpha + bg.G * (1 - alpha)),
                            (byte)(fg.B * alpha + bg.B * (1 - alpha)), 255);
                    }
                }
            }
        });

        return result;
    }

    /// <summary>自定义图片作为背景</summary>
    private static Image<Rgba32> CompositeWithCustomImage(Image<Rgba32> foreground, byte[]? imageBytes, string? imagePath, int width, int height)
    {
        Image<Rgb24>? background = null;

        try
        {
            if (imageBytes is not null)
            {
                background = Image.Load<Rgb24>(imageBytes);
            }
            else if (!string.IsNullOrEmpty(imagePath) && File.Exists(imagePath))
            {
                background = Image.Load<Rgb24>(imagePath);
            }
            else
            {
                background = new Image<Rgb24>(width, height, Color.LightGray);
            }
        }
        catch
        {
            background?.Dispose();
            background = new Image<Rgb24>(width, height, Color.LightGray);
        }

        // 调整背景尺寸（保持宽高比填充）
        background.Mutate(op => op.Resize(new ResizeOptions
        {
            Size = new Size(width, height),
            Mode = ResizeMode.Crop
        }));

        var result = new Image<Rgba32>(width, height);

        foreground.ProcessPixelRows(result, (fgAccessor, resultAccessor) =>
        {
            for (var y = 0; y < height; y++)
            {
                var fgRow     = fgAccessor.GetRowSpan(y);
                var resultRow = resultAccessor.GetRowSpan(y);
                for (var x = 0; x < width; x++)
                {
                    var fg = fgRow[x];
                    var bg = background[x, y];
                    if (fg.A == 0)
                    {
                        resultRow[x] = new Rgba32(bg.R, bg.G, bg.B, 255);
                    }
                    else if (fg.A == 255)
                    {
                        resultRow[x] = fg;
                    }
                    else
                    {
                        var alpha = fg.A / 255f;
                        resultRow[x] = new Rgba32(
                            (byte)(fg.R * alpha + bg.R * (1 - alpha)),
                            (byte)(fg.G * alpha + bg.G * (1 - alpha)),
                            (byte)(fg.B * alpha + bg.B * (1 - alpha)), 255);
                    }
                }
            }
        });

        background.Dispose();
        return result;
    }

    /// <summary>渐变背景合成</summary>
    private static Image<Rgba32> CompositeWithGradient(Image<Rgba32> foreground, BgReplacementOptions options, int width, int height)
    {
        var result = new Image<Rgba32>(width, height);
        var start = options.GradientStart.ToPixel<Rgba32>();
        var end = options.GradientEnd.ToPixel<Rgba32>();
        var direction = options.GradientDirection;

        foreground.ProcessPixelRows(result, (fgAccessor, resultAccessor) =>
        {
            for (var y = 0; y < height; y++)
            {
                var fgRow     = fgAccessor.GetRowSpan(y);
                var resultRow = resultAccessor.GetRowSpan(y);
                for (var x = 0; x < width; x++)
                {
                    float ratio = direction switch
                    {
                        GradientDirection.TopToBottom => y / (float)height,
                        GradientDirection.LeftToRight => x / (float)width,
                        GradientDirection.TopLeftToBottomRight => (x + y) / (float)(width + height),
                        _ => y / (float)height
                    };

                    ratio = Math.Clamp(ratio, 0f, 1f);
                    var bgR = (byte)(start.R + (end.R - start.R) * ratio);
                    var bgG = (byte)(start.G + (end.G - start.G) * ratio);
                    var bgB = (byte)(start.B + (end.B - start.B) * ratio);

                    var fg = fgRow[x];
                    if (fg.A == 0)
                    {
                        resultRow[x] = new Rgba32(bgR, bgG, bgB, 255);
                    }
                    else if (fg.A == 255)
                    {
                        resultRow[x] = fg;
                    }
                    else
                    {
                        var alpha = fg.A / 255f;
                        resultRow[x] = new Rgba32(
                            (byte)(fg.R * alpha + bgR * (1 - alpha)),
                            (byte)(fg.G * alpha + bgG * (1 - alpha)),
                            (byte)(fg.B * alpha + bgB * (1 - alpha)), 255);
                    }
                }
            }
        });

        return result;
    }
}
