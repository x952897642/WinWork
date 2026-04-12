using Microsoft.ML.OnnxRuntime.Tensors;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace OCRTools.Ai.Layout;

/// <summary>与 RapidLayout PPPreProcess 一致：Resize 608×800（宽×高）、ImageNet 归一化、NCHW。</summary>
public static class PpLayoutCdlaPreprocessor
{
    private static readonly float[] Mean = [0.485f, 0.456f, 0.406f];
    private static readonly float[] Std = [0.229f, 0.224f, 0.225f];

    public const int InputHeight = 800;
    public const int InputWidth = 608;

    public static DenseTensor<float> BuildTensor(ReadOnlySpan<byte> imagePngOrJpeg)
    {
        using var image = Image.Load<Rgb24>(imagePngOrJpeg);
        image.Mutate(x => x.Resize(InputWidth, InputHeight));

        var t = new DenseTensor<float>(new[] { 1, 3, InputHeight, InputWidth });
        for (var y = 0; y < InputHeight; y++)
        {
            for (var x = 0; x < InputWidth; x++)
            {
                var p = image[x, y];
                var r = p.R / 255f;
                var g = p.G / 255f;
                var b = p.B / 255f;
                t[0, 0, y, x] = (r - Mean[0]) / Std[0];
                t[0, 1, y, x] = (g - Mean[1]) / Std[1];
                t[0, 2, y, x] = (b - Mean[2]) / Std[2];
            }
        }

        return t;
    }
}
