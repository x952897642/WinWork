using System.Buffers;
using Microsoft.ML.OnnxRuntime.Tensors;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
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
        if (d.Length != 4 || d[0] != 1 || d[1] != 3)
            throw new InvalidOperationException($"RealESRGAN 输出形状不符合预期: [{string.Join(',', d.ToArray())}]");

        var h = d[2];
        var w = d[3];
        var img = new Image<Rgb24>(w, h);
        // Buffer.Span 在普通 for 循环中可以直接使用
        var tSpan = output.Buffer.Span;
        var stride = h * w;

        for (var y = 0; y < h; y++)
        {
            var row = img.DangerousGetPixelRowMemory(y).Span;
            var rowOffset = y * w;
            for (var x = 0; x < w; x++)
            {
                row[x] = new Rgb24(
                    (byte)Math.Clamp(tSpan[rowOffset + x]              * 255f, 0f, 255f),
                    (byte)Math.Clamp(tSpan[stride + rowOffset + x]     * 255f, 0f, 255f),
                    (byte)Math.Clamp(tSpan[stride * 2 + rowOffset + x] * 255f, 0f, 255f));
            }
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
        var size = outH * outW;

        var accR = ArrayPool<float>.Shared.Rent(size);
        var accG = ArrayPool<float>.Shared.Rent(size);
        var accB = ArrayPool<float>.Shared.Rent(size);
        var accW = ArrayPool<float>.Shared.Rent(size);

        try
        {
            Array.Clear(accR, 0, size);
            Array.Clear(accG, 0, size);
            Array.Clear(accB, 0, size);
            Array.Clear(accW, 0, size);

            var overlap = RealEsrganPreprocessor.TileOverlap * scale;
            var isSingleTile = tiles.Count == 1;

            foreach (var (tile, srcX, srcY, srcW, srcH) in tiles)
            {
                var dstX = srcX * scale;
                var dstY = srcY * scale;
                var dstW = srcW * scale;
                var dstH = srcH * scale;

                for (var ty = 0; ty < tile.Height && ty < dstH; ty++)
                {
                    var row = tile.DangerousGetPixelRowMemory(ty).Span;
                    var gy = dstY + ty;
                    if (gy >= outH) continue;

                    var wy = isSingleTile ? 1f : EdgeWeight(ty, tile.Height, overlap);

                    for (var tx = 0; tx < tile.Width && tx < dstW; tx++)
                    {
                        var gx = dstX + tx;
                        if (gx >= outW) continue;

                        var wx = isSingleTile ? 1f : EdgeWeight(tx, tile.Width, overlap);
                        var w = wx * wy;
                        var idx = gy * outW + gx;

                        var p = row[tx];
                        accR[idx] += p.R * w;
                        accG[idx] += p.G * w;
                        accB[idx] += p.B * w;
                        accW[idx] += w;
                    }
                }

                tile.Dispose();
            }

            for (var y = 0; y < outH; y++)
            {
                var row = result.DangerousGetPixelRowMemory(y).Span;
                var rowOffset = y * outW;
                for (var x = 0; x < outW; x++)
                {
                    var idx = rowOffset + x;
                    var w = accW[idx];
                    if (w < 1e-6f) continue;
                    row[x] = new Rgb24(
                        (byte)Math.Clamp(accR[idx] / w, 0f, 255f),
                        (byte)Math.Clamp(accG[idx] / w, 0f, 255f),
                        (byte)Math.Clamp(accB[idx] / w, 0f, 255f));
                }
            }
        }
        finally
        {
            ArrayPool<float>.Shared.Return(accR);
            ArrayPool<float>.Shared.Return(accG);
            ArrayPool<float>.Shared.Return(accB);
            ArrayPool<float>.Shared.Return(accW);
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
