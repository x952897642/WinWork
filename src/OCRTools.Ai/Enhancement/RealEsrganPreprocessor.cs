using Microsoft.ML.OnnxRuntime.Tensors;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace OCRTools.Ai.Enhancement;

/// <summary>
/// RealESRGAN 输入预处理：分块 + 归一化到 [0,1]，NCHW float32。
/// 支持任意尺寸输入（分块处理避免 OOM）。
/// </summary>
public static class RealEsrganPreprocessor
{
    /// <summary>动态尺寸模型的默认分块大小</summary>
    public const int DefaultTileSize = 512;

    /// <summary>分块重叠像素（避免拼接边缘伪影）</summary>
    public const int TileOverlap = 16;

    /// <summary>构建单块输入张量 [1,3,H,W]，像素值归一化到 [0,1]</summary>
    public static DenseTensor<float> BuildTileTensor(Image<Rgb24> tile)
    {
        var h = tile.Height;
        var w = tile.Width;
        var t = new DenseTensor<float>([1, 3, h, w]);
        // Buffer.Span 在普通 for 循环中可以直接使用（无 lambda 捕获限制）
        var tSpan = t.Buffer.Span;
        var stride = h * w;

        for (var y = 0; y < h; y++)
        {
            var row = tile.DangerousGetPixelRowMemory(y).Span;
            var rowOffset = y * w;
            for (var x = 0; x < w; x++)
            {
                var p = row[x];
                tSpan[rowOffset + x]              = p.R / 255f;
                tSpan[stride + rowOffset + x]     = p.G / 255f;
                tSpan[stride * 2 + rowOffset + x] = p.B / 255f;
            }
        }

        return t;
    }

    /// <summary>将原图切分为带重叠的分块列表，返回 (tile, srcX, srcY, srcW, srcH)</summary>
    public static List<(Image<Rgb24> Tile, int SrcX, int SrcY, int SrcW, int SrcH)> SplitTiles(
        Image<Rgb24> src, int tileSize = DefaultTileSize)
    {
        var result = new List<(Image<Rgb24>, int, int, int, int)>();
        var w = src.Width;
        var h = src.Height;

        if (w <= tileSize && h <= tileSize)
        {
            var clone = src.Clone();
            result.Add((clone, 0, 0, w, h));
            return result;
        }

        var step = tileSize - TileOverlap;
        for (var y = 0; y < h; y += step)
        {
            for (var x = 0; x < w; x += step)
            {
                var tileX = Math.Max(0, x);
                var tileY = Math.Max(0, y);
                var tileW = Math.Min(tileSize, w - tileX);
                var tileH = Math.Min(tileSize, h - tileY);

                var t2 = src.Clone(op => op.Crop(new Rectangle(tileX, tileY, tileW, tileH)));
                result.Add((t2, tileX, tileY, tileW, tileH));
            }
        }

        return result;
    }
}
