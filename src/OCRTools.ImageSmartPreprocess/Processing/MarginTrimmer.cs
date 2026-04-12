using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace OCRTools.ImageSmartPreprocess.Processing;

internal static class MarginTrimmer
{
    private const byte WhiteThreshold = 250;
    private const int MinForegroundPixels = 120;
    private const int MinCropSide = 24;
    private const int Pad = 6;

    /// <summary>裁掉近似白边（文档/截图）；失败或过小则保持原图。</summary>
    public static void TryTrimNearWhiteMargins(Image<Rgba32> image)
    {
        int w = image.Width;
        int h = image.Height;
        if (w < 32 || h < 32)
        {
            return;
        }

        int minX = w, minY = h, maxX = 0, maxY = 0;
        long fg = 0;
        image.ProcessPixelRows(accessor =>
        {
            for (int y = 0; y < accessor.Height; y++)
            {
                var row = accessor.GetRowSpan(y);
                for (int x = 0; x < row.Length; x++)
                {
                    ref var p = ref row[x];
                    byte lum = (byte)((p.R * 299 + p.G * 587 + p.B * 114) / 1000);
                    if (lum < WhiteThreshold)
                    {
                        fg++;
                        if (x < minX)
                        {
                            minX = x;
                        }

                        if (y < minY)
                        {
                            minY = y;
                        }

                        if (x > maxX)
                        {
                            maxX = x;
                        }

                        if (y > maxY)
                        {
                            maxY = y;
                        }
                    }
                }
            }
        });

        if (fg < MinForegroundPixels || maxX <= minX || maxY <= minY)
        {
            return;
        }

        minX = Math.Max(0, minX - Pad);
        minY = Math.Max(0, minY - Pad);
        maxX = Math.Min(w - 1, maxX + Pad);
        maxY = Math.Min(h - 1, maxY + Pad);
        int cw = maxX - minX + 1;
        int ch = maxY - minY + 1;
        if (cw < MinCropSide || ch < MinCropSide)
        {
            return;
        }

        var rect = new Rectangle(minX, minY, cw, ch);
        image.Mutate(ctx => ctx.Crop(rect));
    }
}
