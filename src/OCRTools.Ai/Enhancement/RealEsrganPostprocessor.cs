using Microsoft.ML.OnnxRuntime.Tensors;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace OCRTools.Ai.Enhancement;

/// <summary>
/// RealESRGAN 输出后处理：将 [1,3,H*scale,W*scale] 张量转为 Image&lt;Rgb24&gt;。
/// </summary>
public static class RealEsrganPostprocessor
{
    /// <summary>将输出张量转为 Rgb24 图像</summary>
    public static Image<Rgb24> TensorToImage(DenseTensor<float> output)
    {
        var d = output.Dimensions;
        // 期望 [1, 3, H, W]
        if (d.Length != 4 || d[0] != 1 || d[1] != 3)
            throw new InvalidOperationException($"RealESRGAN 输出形状不符合预期: [{string.Join(',', d.ToArray())}]");

        var h = d[2];
        var w = d[3];
        var img = new Image<Rgb24>(w, h);

        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var r = (byte)Math.Clamp(output[0, 0, y, x] * 255f, 0f, 255f);
            var g = (byte)Math.Clamp(output[0, 1, y, x] * 255f, 0f, 255f);
            var b = (byte)Math.Clamp(output[0, 2, y, x] * 255f, 0f, 255f);
            img[x, y] = new Rgb24(r, g, b);
        }

        return img;
    }

    /// <summary>
    /// 将多个分块结果拼接回完整图像（带重叠区域的加权混合，消除拼接缝）。
    /// </summary>
    public static Image<Rgb24> MergeTiles(
        List<(Image<Rgb24> TileResult, int SrcX, int SrcY, int SrcW, int SrcH)> tiles,
        int originalWidth,
        int originalHeight,
        int scale)
    {
        var outW = originalWidth * scale;
        var outH = originalHeight * scale;
        var result = new Image<Rgb24>(outW, outH);

        // 使用累加权重图做混合（float 精度）
        var accR = new float[outH, outW];
        var accG = new float[outH, outW];
        var accB = new float[outH, outW];
        var accW = new float[outH, outW];

        var overlap = RealEsrganPreprocessor.TileOverlap * scale;

        foreach (var (tile, srcX, srcY, srcW, srcH) in tiles)
        {
            var dstX = srcX * scale;
            var dstY = srcY * scale;
            var dstW = srcW * scale;
            var dstH = srcH * scale;

            for (var ty = 0; ty < tile.Height && ty < dstH; ty++)
            for (var tx = 0; tx < tile.Width && tx < dstW; tx++)
            {
                var gx = dstX + tx;
                var gy = dstY + ty;
                if (gx >= outW || gy >= outH) continue;

                // 边缘权重渐变（避免拼接缝）
                var wx = tiles.Count == 1 ? 1f : EdgeWeight(tx, tile.Width, overlap);
                var wy = tiles.Count == 1 ? 1f : EdgeWeight(ty, tile.Height, overlap);
                var w = wx * wy;

                var p = tile[tx, ty];
                accR[gy, gx] += p.R * w;
                accG[gy, gx] += p.G * w;
                accB[gy, gx] += p.B * w;
                accW[gy, gx] += w;
            }

            tile.Dispose();
        }

        for (var y = 0; y < outH; y++)
        for (var x = 0; x < outW; x++)
        {
            var w = accW[y, x];
            if (w < 1e-6f) continue;
            result[x, y] = new Rgb24(
                (byte)Math.Clamp(accR[y, x] / w, 0f, 255f),
                (byte)Math.Clamp(accG[y, x] / w, 0f, 255f),
                (byte)Math.Clamp(accB[y, x] / w, 0f, 255f));
        }

        return result;
    }

    private static float EdgeWeight(int pos, int size, int fadeLen)
    {
        if (fadeLen <= 0 || size <= fadeLen * 2) return 1f;
        if (pos < fadeLen) return (pos + 1f) / (fadeLen + 1f);
        if (pos >= size - fadeLen) return (size - pos) / (float)(fadeLen + 1f);
        return 1f;
    }
}
