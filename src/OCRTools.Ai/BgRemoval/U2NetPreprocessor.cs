using Microsoft.ML.OnnxRuntime.Tensors;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace OCRTools.Ai.BgRemoval;

/// <summary>
/// U2Netp 输入预处理：Resize 320×320，ImageNet 归一化，NCHW float32。
/// </summary>
public static class U2NetPreprocessor
{
    // U2Net 官方训练超参（与 Python 参考实现一致）
    private static readonly float[] Mean = [0.485f, 0.456f, 0.406f];
    private static readonly float[] Std  = [0.229f, 0.224f, 0.225f];

    public const int InputSize = 320;

    /// <param name="imagePngOrJpeg">原始图像字节（PNG/JPG/BMP/WebP）</param>
    /// <param name="originalWidth">原图宽度（像素）</param>
    /// <param name="originalHeight">原图高度（像素）</param>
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
        for (var y = 0; y < InputSize; y++)
        {
            for (var x = 0; x < InputSize; x++)
            {
                var p = image[x, y];
                t[0, 0, y, x] = (p.R / 255f - Mean[0]) / Std[0];
                t[0, 1, y, x] = (p.G / 255f - Mean[1]) / Std[1];
                t[0, 2, y, x] = (p.B / 255f - Mean[2]) / Std[2];
            }
        }

        return t;
    }
}
