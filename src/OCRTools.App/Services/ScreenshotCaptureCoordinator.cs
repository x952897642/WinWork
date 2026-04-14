using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using OCRTools_App.Windows;
using WinRT.Interop;

namespace OCRTools_App.Services;

public static class ScreenshotCaptureCoordinator
{
    private const int SwMinimize = 6;
    private const int SwRestore = 9;

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    /// <summary>
    /// 统一截图流程：最小化主窗 -> 截全屏 PNG -> 覆盖层框选裁剪 -> 恢复主窗。
    /// 返回裁剪后的 PNG 字节；取消则返回 null。
    /// </summary>
    public static async Task<byte[]?> CaptureRegionPngAsync()
    {
        var mainHwnd = IntPtr.Zero;
        var minimizedMain = false;

        try
        {
            // 让点击事件先出栈，避免主窗残影被截入
            await Task.Yield();

            if (App.MainWindowInstance is not null)
            {
                mainHwnd = WindowNative.GetWindowHandle(App.MainWindowInstance);
                if (mainHwnd != IntPtr.Zero)
                {
                    ShowWindow(mainHwnd, SwMinimize);
                    minimizedMain = true;
                    await Task.Delay(320);
                }
            }

            byte[] fullPng;
            try
            {
                fullPng = await Task.Run(ScreenCaptureService.CaptureVirtualScreenToPngBytes);
            }
            catch
            {
                // 部分环境 GDI+ 需 STA，回退到 UI 线程
                fullPng = ScreenCaptureService.CaptureVirtualScreenToPngBytes();
            }

            var tcs = new TaskCompletionSource<byte[]?>();
            var overlay = new ScreenshotRegionWindow(fullPng, tcs);
            overlay.Activate();

            var cropped = await tcs.Task;

            if (minimizedMain && mainHwnd != IntPtr.Zero)
            {
                ShowWindow(mainHwnd, SwRestore);
                minimizedMain = false;
            }

            return cropped is { Length: > 0 } ? cropped : null;
        }
        finally
        {
            if (minimizedMain && mainHwnd != IntPtr.Zero)
            {
                ShowWindow(mainHwnd, SwRestore);
            }
        }
    }
}

