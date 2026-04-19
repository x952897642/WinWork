using Microsoft.ML.OnnxRuntime.Tensors;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace OCRTools.Ai.BgRemoval;

/// <summary>将显著性 / matting 模型的 mask 张量合成为 RGBA PNG。</summary>
public static class U2NetPostprocessor
{
    /// <summary>U2Net：mask 约在 [0,1]，用 min-max 拉开对比度。</summary>
    public static byte[] BuildRgbaPng(
        DenseTensor<float> maskTensor,
        ReadOnlySpan<byte> originalPngOrJpeg,
        int originalWidth,
        int originalHeight) =>
        BuildRgbaPng(maskTensor, originalPngOrJpeg, originalWidth, originalHeight, MattingMaskMode.U2NetMinMax);

    /// <param name="mode"><see cref="MattingMaskMode.U2NetMinMax"/> 或 BiRefNet 用的 <see cref="MattingMaskMode.BiRefNetLogitsSigmoid"/>。</param>
    public static byte[] BuildRgbaPng(
        DenseTensor<float> maskTensor,
        ReadOnlySpan<byte> originalPngOrJpeg,
        int originalWidth,
        int originalHeight,
        MattingMaskMode mode)
    {
        ResolveMaskLayout(maskTensor, out var mH, out var mW, out var readMask);

        // --- 生成灰度 mask 图（mW × mH） ---
        using var maskImg = new Image<L8>(mW, mH);
        if (mode == MattingMaskMode.BiRefNetLogitsSigmoid)
        {
            for (var y = 0; y < mH; y++)
            for (var x = 0; x < mW; x++)
            {
                var p = Sigmoid(readMask(y, x));
                maskImg[x, y] = new L8((byte)float.Clamp(p * 255f, 0f, 255f));
            }
        }
        else
        {
            float min = float.MaxValue, max = float.MinValue;
            for (var y = 0; y < mH; y++)
            for (var x = 0; x < mW; x++)
            {
                var v = readMask(y, x);
                if (v < min) min = v;
                if (v > max) max = v;
            }

            var range = max - min < 1e-6f ? 1f : max - min;
            for (var y = 0; y < mH; y++)
            for (var x = 0; x < mW; x++)
            {
                var norm = (readMask(y, x) - min) / range;
                maskImg[x, y] = new L8((byte)float.Clamp(norm * 255f, 0f, 255f));
            }
        }

        maskImg.Mutate(op => op.Resize(originalWidth, originalHeight));

        using var srcImg = Image.Load<Rgb24>(originalPngOrJpeg);
        using var result = new Image<Rgba32>(originalWidth, originalHeight);

        for (var y = 0; y < originalHeight; y++)
        for (var x = 0; x < originalWidth; x++)
        {
            var src = srcImg[x, y];
            var alpha = maskImg[x, y].PackedValue;
            result[x, y] = new Rgba32(src.R, src.G, src.B, alpha);
        }

        using var ms = new MemoryStream();
        var pngEncoder = new PngEncoder { ColorType = PngColorType.RgbWithAlpha };
        result.SaveAsPng(ms, pngEncoder);
        return ms.ToArray();
    }

    private static void ResolveMaskLayout(
        DenseTensor<float> maskTensor,
        out int mH,
        out int mW,
        out Func<int, int, float> readMask)
    {
        var d = maskTensor.Dimensions;
        switch (d.Length)
        {
            case 4 when d[1] == 1:
                mH = d[2];
                mW = d[3];
                readMask = (y, x) => maskTensor[0, 0, y, x];
                return;
            case 4 when d[3] == 1:
                mH = d[1];
                mW = d[2];
                readMask = (y, x) => maskTensor[0, y, x, 0];
                return;
            case 3:
                mH = d[1];
                mW = d[2];
                readMask = (y, x) => maskTensor[0, y, x];
                return;
            default:
                throw new InvalidOperationException(
                    $"不支持的 mask 张量形状: [{string.Join(',', d.ToArray())}]，期望 [1,1,H,W] 或 [1,H,W]。");
        }
    }

    private static float Sigmoid(float x)
    {
        if (x >= 0f)
        {
            var z = MathF.Exp(-x);
            return 1f / (1f + z);
        }

        var ez = MathF.Exp(x);
        return ez / (1f + ez);
    }
}

/// <summary>不同抠图模型对 ONNX mask 输出的数值约定。</summary>
public enum MattingMaskMode
{
    /// <summary>U2Net：约 [0,1]，用 min-max 归一化。</summary>
    U2NetMinMax,

    /// <summary>BiRefNet ONNX：原始输出为 logits，需 sigmoid 后作为前景 alpha（与 onnx-community 文档一致）。</summary>
    BiRefNetLogitsSigmoid,
}
