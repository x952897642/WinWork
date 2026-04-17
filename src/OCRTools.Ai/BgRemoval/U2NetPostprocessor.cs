using Microsoft.ML.OnnxRuntime.Tensors;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace OCRTools.Ai.BgRemoval;

/// <summary>
/// 将 U2Net 输出的 mask 张量（1×1×320×320）还原为 RGBA PNG 字节数组。
/// </summary>
public static class U2NetPostprocessor
{
    /// <param name="maskTensor">模型输出张量 [1,1,H,W]，值域约 [0,1]</param>
    /// <param name="originalPngOrJpeg">原始图像字节，用于合成 alpha</param>
    /// <param name="originalWidth">原图宽度</param>
    /// <param name="originalHeight">原图高度</param>
    /// <returns>RGBA PNG 字节数组（背景透明）</returns>
    public static byte[] BuildRgbaPng(
        DenseTensor<float> maskTensor,
        ReadOnlySpan<byte> originalPngOrJpeg,
        int originalWidth,
        int originalHeight)
    {
        var mH = maskTensor.Dimensions[2];
        var mW = maskTensor.Dimensions[3];

        // --- 归一化 mask（min-max） ---
        float min = float.MaxValue, max = float.MinValue;
        for (var y = 0; y < mH; y++)
        for (var x = 0; x < mW; x++)
        {
            var v = maskTensor[0, 0, y, x];
            if (v < min) min = v;
            if (v > max) max = v;
        }
        var range = max - min < 1e-6f ? 1f : max - min;

        // --- 生成灰度 mask 图（mW × mH） ---
        using var maskImg = new Image<L8>(mW, mH);
        for (var y = 0; y < mH; y++)
        for (var x = 0; x < mW; x++)
        {
            var norm = (maskTensor[0, 0, y, x] - min) / range;
            maskImg[x, y] = new L8((byte)(norm * 255f));
        }

        // 将 mask 缩放到原图尺寸
        maskImg.Mutate(op => op.Resize(originalWidth, originalHeight));

        // --- 加载原图（RGB），合成 RGBA ---
        using var srcImg = Image.Load<Rgb24>(originalPngOrJpeg);
        using var result = new Image<Rgba32>(originalWidth, originalHeight);

        for (var y = 0; y < originalHeight; y++)
        for (var x = 0; x < originalWidth; x++)
        {
            var src   = srcImg[x, y];
            var alpha = maskImg[x, y].PackedValue; // L8.PackedValue == byte
            result[x, y] = new Rgba32(src.R, src.G, src.B, alpha);
        }

        using var ms = new MemoryStream();
        result.SaveAsPng(ms);
        return ms.ToArray();
    }
}
