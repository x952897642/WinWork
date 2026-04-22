using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using SixLabors.ImageSharp.Processing.Processors.Transforms;

namespace OCRTools.Ai.Enhancement;

/// <summary>
/// 基于 ImageSharp 的参数化图像增强器（无需 AI 模型）。
/// 支持：亮度、对比度、饱和度、锐化、自动增强。
/// 保留输入图像的 Alpha 通道（透明背景抠图结果可直接增强）。
/// </summary>
public sealed class ImageSharpEnhancer : IImageEnhancer
{
    public static readonly ImageSharpEnhancer Instance = new();

    public byte[] Enhance(ReadOnlySpan<byte> imageBytes, ImageEnhanceOptions options)
    {
        using var img = Image.Load<Rgba32>(imageBytes);
        Apply(img, options);

        using var ms = new MemoryStream();
        img.SaveAsPng(ms, new PngEncoder { ColorType = PngColorType.RgbWithAlpha });
        return ms.ToArray();
    }

    /// <summary>对已加载的 Rgba32 图像原地应用增强（供 RealEsrganEnhancer 复用）</summary>
    public static void Apply(Image<Rgba32> img, ImageEnhanceOptions options)
    {
        // 自动增强：分析图像，自适应调整
        if (options.AutoEnhance)
        {
            var autoOpts = AnalyzeAndBuildAutoOptions(img, options);
            ApplyManual(img, autoOpts);
        }
        else
        {
            ApplyManual(img, options);
        }
    }

    private static void ApplyManual(Image<Rgba32> img, ImageEnhanceOptions opts)
    {
        img.Mutate(ctx =>
        {
            // 亮度：ImageSharp Brightness 参数范围 0~2（1=原图），我们映射 -1~1 → 0~2
            if (opts.Brightness != 0f)
                ctx.Brightness(1f + opts.Brightness);

            // 对比度：同上
            if (opts.Contrast != 0f)
                ctx.Contrast(1f + opts.Contrast);

            // 饱和度：Saturate 参数 0~2（1=原图）
            if (opts.Saturation != 0f)
                ctx.Saturate(1f + opts.Saturation);

            // 锐化：Sharpness 1.0=不变，>1 锐化，<1 模糊
            if (opts.Sharpness > 1.05f)
            {
                // sigma 越小锐化越强，映射 1~2 → sigma 1.5~0.5
                var sigma = Math.Max(0.5f, 1.5f - (opts.Sharpness - 1f));
                ctx.GaussianSharpen(sigma);
            }
            else if (opts.Sharpness < 0.95f)
            {
                // 轻微模糊
                var sigma = (1f - opts.Sharpness) * 3f;
                ctx.GaussianBlur(sigma);
            }
        });
    }

    /// <summary>分析图像亮度/对比度，生成自动增强参数</summary>
    private static ImageEnhanceOptions AnalyzeAndBuildAutoOptions(Image<Rgba32> img, ImageEnhanceOptions baseOpts)
    {
        // 采样计算亮度均值和标准差（每隔4像素采样，速度快）
        double sumL = 0;
        double sumL2 = 0;
        long count = 0;

        var step = Math.Max(1, Math.Min(img.Width, img.Height) / 64);
        for (var y = 0; y < img.Height; y += step)
        for (var x = 0; x < img.Width; x += step)
        {
            var p = img[x, y];
            if (p.A < 32) continue; // 跳过透明像素
            var l = (p.R * 0.299 + p.G * 0.587 + p.B * 0.114) / 255.0;
            sumL += l;
            sumL2 += l * l;
            count++;
        }

        if (count == 0)
            return new ImageEnhanceOptions
            {
                AutoEnhance = false,
                Brightness  = baseOpts.Brightness,
                Contrast    = baseOpts.Contrast,
                Saturation  = baseOpts.Saturation,
                Sharpness   = baseOpts.Sharpness,
            };

        var mean = sumL / count;
        var variance = sumL2 / count - mean * mean;
        var stdDev = Math.Sqrt(Math.Max(0, variance));

        // 根据分析结果决定调整量
        float brightness = 0f;
        float contrast = 0f;
        float sharpness = baseOpts.Sharpness;

        // 图像偏暗：提亮
        if (mean < 0.35) brightness = (float)Math.Min(0.3, (0.45 - mean) * 0.8);
        // 图像偏亮：压暗
        else if (mean > 0.75) brightness = (float)Math.Max(-0.2, (0.65 - mean) * 0.5);

        // 对比度不足：增强
        if (stdDev < 0.12) contrast = (float)Math.Min(0.3, (0.18 - stdDev) * 2.0);

        // 默认加一点锐化
        if (sharpness <= 1.0f) sharpness = 1.25f;

        return new ImageEnhanceOptions
        {
            AutoEnhance = false, // 已展开，避免递归
            Brightness = baseOpts.Brightness + brightness,
            Contrast = baseOpts.Contrast + contrast,
            Saturation = baseOpts.Saturation,
            Sharpness = sharpness,
        };
    }
}
