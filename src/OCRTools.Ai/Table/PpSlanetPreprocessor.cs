using Microsoft.ML.OnnxRuntime.Tensors;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace OCRTools.Ai.Table;

/// <summary>与 Paddle <c>ResizeTableImage</c> + <c>NormalizeImage</c>(hwc) + <c>PaddingTableImage</c> + <c>ToCHWImage</c> 一致。</summary>
public static class PpSlanetPreprocessor
{
    public const int MaxLen = 488;

    private static readonly float[] Mean = [0.485f, 0.456f, 0.406f];
    private static readonly float[] Std = [0.229f, 0.224f, 0.225f];

    /// <summary>返回 NCHW 张量与 6 元 shape：[ori_h, ori_w, ratio, ratio, pad_h, pad_w]（与 TableLabelDecode._bbox_decode 一致）。</summary>
    public static (DenseTensor<float> Tensor, float[] Shape6) BuildTensor(ReadOnlySpan<byte> imagePngOrJpeg)
    {
        using var image = Image.Load<Rgb24>(imagePngOrJpeg);
        var origH = image.Height;
        var origW = image.Width;
        var ratio = MaxLen / (float)Math.Max(origH, origW);
        var resizeH = (int)(origH * ratio);
        var resizeW = (int)(origW * ratio);
        image.Mutate(x => x.Resize(resizeW, resizeH));

        var padH = MaxLen;
        var padW = MaxLen;
        var t = new DenseTensor<float>(new[] { 1, 3, padH, padW });
        for (var y = 0; y < padH; y++)
        {
            for (var x = 0; x < padW; x++)
            {
                var p = x < resizeW && y < resizeH ? image[x, y] : default;
                var r = p.R / 255f;
                var g = p.G / 255f;
                var b = p.B / 255f;
                t[0, 0, y, x] = (r - Mean[0]) / Std[0];
                t[0, 1, y, x] = (g - Mean[1]) / Std[1];
                t[0, 2, y, x] = (b - Mean[2]) / Std[2];
            }
        }

        var shape6 = new[] { (float)origH, origW, ratio, ratio, padH, padW };
        return (t, shape6);
    }
}
