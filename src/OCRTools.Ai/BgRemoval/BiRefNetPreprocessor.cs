using Microsoft.ML.OnnxRuntime.Tensors;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace OCRTools.Ai.BgRemoval;

/// <summary>
/// BiRefNet-lite 输入预处理：Resize 1024×1024，ImageNet 归一化，NCHW float32。
/// </summary>
public static class BiRefNetPreprocessor
{
    private static readonly float[] Mean = [0.485f, 0.456f, 0.406f];
    private static readonly float[] Std  = [0.229f, 0.224f, 0.225f];

    public const int InputSize = 1024;

    public static DenseTensor<float> BuildTensor(
        ReadOnlySpan<byte> imagePngOrJpeg,
        out int originalWidth,
        out int originalHeight)
    {
        using var image = Image.Load<Rgb24>(imagePngOrJpeg);
        originalWidth  = image.Width;
        originalHeight = image.Height;

        image.Mutate(x => x.Resize(InputSize, InputSize));

        var t = new DenseTensor<float>([1, 3, InputSize, InputSize]);
        // Buffer.Span 在普通 for 循环中可以直接使用（无 lambda 捕获限制）
        var tSpan = t.Buffer.Span;
        var stride = InputSize * InputSize;

        for (var y = 0; y < InputSize; y++)
        {
            var row = image.DangerousGetPixelRowMemory(y).Span;
            var rowOffset = y * InputSize;
            for (var x = 0; x < InputSize; x++)
            {
                var p = row[x];
                tSpan[rowOffset + x]              = (p.R / 255f - Mean[0]) / Std[0];
                tSpan[stride + rowOffset + x]     = (p.G / 255f - Mean[1]) / Std[1];
                tSpan[stride * 2 + rowOffset + x] = (p.B / 255f - Mean[2]) / Std[2];
            }
        }

        return t;
    }
}
