using System;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using OCRTools_App.Pages.Tools;
using WinRT.Interop;

namespace OCRTools_App.Services;

/// <summary>
/// 全局 RegisterHotKey + WM_HOTKEY，将截图识别路由到单图 OCR 页。
/// </summary>
public static class ScreenshotHotkeyService
{
    private const int WmHotkey = 0x0312;
    private const int HotKeyId = 0x4f43;

    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModWin = 0x0008;

    private static IntPtr _hwnd = IntPtr.Zero;
    private static SubclassProc? _subclassProc;
    private static bool _subclassInstalled;
    private static bool _attachCompleted;

    /// <summary>导航后若需自动开始截图，由 ImageOcrToolPage Loaded 消费。</summary>
    public static bool PendingCaptureAfterNavigate { get; set; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool SetWindowSubclass(IntPtr hWnd, SubclassProc pfnSubclass, uint uIdSubclass, uint dwRefData);

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool RemoveWindowSubclass(IntPtr hWnd, SubclassProc pfnSubclass, uint uIdSubclass);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, uint uIdSubclass, uint dwRefData);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate IntPtr SubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, uint uIdSubclass, uint dwRefData);

    public static void Attach(Window window)
    {
        if (_attachCompleted)
        {
            return;
        }

        _hwnd = WindowNative.GetWindowHandle(window);
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        _attachCompleted = true;
        _subclassProc ??= SubclassHook;
        if (!_subclassInstalled)
        {
            _ = SetWindowSubclass(_hwnd, _subclassProc, 1, 0);
            _subclassInstalled = true;
        }

        window.Closed += (_, _) => Detach();
        ApplyFromSettings();
    }

    public static void Detach()
    {
        TryUnregister();
        if (_subclassInstalled && _hwnd != IntPtr.Zero && _subclassProc != null)
        {
            _ = RemoveWindowSubclass(_hwnd, _subclassProc, 1);
            _subclassInstalled = false;
        }

        _hwnd = IntPtr.Zero;
        _attachCompleted = false;
    }

    public static void ApplyFromSettings()
    {
        TryUnregister();
        var s = AppSettings.Current;
        if (!s.ScreenshotHotkeyEnabled || _hwnd == IntPtr.Zero)
        {
            return;
        }

        _ = RegisterHotKey(_hwnd, HotKeyId, s.ScreenshotHotkeyModifiers, s.ScreenshotHotkeyVirtualKey);
    }

    private static void TryUnregister()
    {
        if (_hwnd != IntPtr.Zero)
        {
            _ = UnregisterHotKey(_hwnd, HotKeyId);
        }
    }

    private static IntPtr SubclassHook(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, uint uIdSubclass, uint dwRefData)
    {
        if (uMsg == WmHotkey && wParam.ToInt32() == HotKeyId)
        {
            DispatcherQueue.GetForCurrentThread()?.TryEnqueue(() => OnHotkeyPressed());
            return (IntPtr)1;
        }

        return DefSubclassProc(hWnd, uMsg, wParam, lParam, uIdSubclass, dwRefData);
    }

    private static void OnHotkeyPressed()
    {
        if (App.MainWindowInstance is not OCRTools_App.MainWindow mw)
        {
            return;
        }

        if (mw.RootFrame.Content is ImageOcrToolPage page)
        {
            page.RequestScreenshotCapture();
            return;
        }

        PendingCaptureAfterNavigate = true;
        ToolNavigation.TryNavigate(mw.RootFrame, "basic.ocr.image");
    }
}
