using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace OCRTools_App.Services;

/// <summary>
/// 截取虚拟屏幕（多显示器合成区域）为 PNG。须在 STA 线程调用（WinUI UI 线程满足）。
/// </summary>
public static class ScreenCaptureService
{
    private const int SmXVirtualScreen = 76;
    private const int SmYVirtualScreen = 77;
    private const int SmCxVirtualScreen = 78;
    private const int SmCyVirtualScreen = 79;

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    public static byte[] CaptureVirtualScreenToPngBytes()
    {
        var x = GetSystemMetrics(SmXVirtualScreen);
        var y = GetSystemMetrics(SmYVirtualScreen);
        var w = GetSystemMetrics(SmCxVirtualScreen);
        var h = GetSystemMetrics(SmCyVirtualScreen);

        if (w <= 0 || h <= 0)
        {
            throw new InvalidOperationException("无法获取屏幕尺寸。");
        }

        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.CopyFromScreen(x, y, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy);
        }

        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    /// <summary>
    /// 从完整 PNG 中裁剪矩形区域（像素坐标）。
    /// </summary>
    public static byte[] CropPngToBytes(byte[] pngBytes, int x, int y, int width, int height)
    {
        using var ms = new MemoryStream(pngBytes);
        using var src = new Bitmap(ms);
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        x = Math.Clamp(x, 0, Math.Max(0, src.Width - 1));
        y = Math.Clamp(y, 0, Math.Max(0, src.Height - 1));
        width = Math.Min(width, src.Width - x);
        height = Math.Min(height, src.Height - y);
        if (width <= 0 || height <= 0)
        {
            throw new InvalidOperationException("裁剪区域无效。");
        }

        var rect = new Rectangle(x, y, width, height);
        using var dst = src.Clone(rect, src.PixelFormat);
        using var outMs = new MemoryStream();
        dst.Save(outMs, ImageFormat.Png);
        return outMs.ToArray();
    }
}
