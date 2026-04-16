using System;
using System.IO;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using OCRTools_App.Services;
using Windows.Foundation;
using Windows.Graphics;
using WinRT.Interop;

namespace OCRTools_App.Windows;

public sealed partial class ScreenshotRegionWindow : Window
{
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpShowWindow = 0x0040;
    private static readonly IntPtr HwndTopMost = new(-1);

    private readonly byte[] _fullPng;
    private readonly TaskCompletionSource<byte[]?> _completion;
    private int _pixelW;
    private int _pixelH;
    private bool _isDragging;
    private Point _start;
    private Point _current;
    private bool _completed;

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    public ScreenshotRegionWindow(byte[] fullScreenPng, TaskCompletionSource<byte[]?> completion)
    {
        InitializeComponent();
        _fullPng = fullScreenPng;
        _completion = completion;
        // Window.Title 不适合用 x:Uid 本地化（会触发 XamlParseException），改为代码设置
        Title = AppResources.Get("ScreenshotRegionTitle");
        Closed += (_, _) => TryComplete(null);
        RootGrid.Loaded += Window_Loaded;
        TryEnsurePositionAndTopmost();
    }

    private void TryComplete(byte[]? result)
    {
        if (_completed)
        {
            return;
        }

        _completed = true;
        _completion.TrySetResult(result);
    }

    /// <summary>
    /// 尽快铺满虚拟屏并置顶，避免在 PNG 解码完成前主窗口仍在上层，用户误以为未响应而重复点击。
    /// </summary>
    private void TryEnsurePositionAndTopmost()
    {
        try
        {
            PositionOverVirtualScreen();
            var hwnd = WindowNative.GetWindowHandle(this);
            if (hwnd != IntPtr.Zero)
            {
                _ = SetWindowPos(hwnd, HwndTopMost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpShowWindow);
            }
        }
        catch
        {
            // Loaded 中会再试
        }
    }

    private void TryActivateAndFocus()
    {
        try
        {
            Activate();
            var hwnd = WindowNative.GetWindowHandle(this);
            if (hwnd != IntPtr.Zero)
            {
                _ = SetForegroundWindow(hwnd);
            }

            RootGrid.Focus(FocusState.Programmatic);
        }
        catch
        {
            // ignore
        }
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        RootGrid.Loaded -= Window_Loaded;
        try
        {
            // 解码前再次保证位置与置顶（构造函数里句柄可能尚未就绪）
            TryEnsurePositionAndTopmost();

            using var stream = new MemoryStream(_fullPng);
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(stream.AsRandomAccessStream());
            BackdropImage.Source = bitmap;
            _pixelW = bitmap.PixelWidth;
            _pixelH = bitmap.PixelHeight;

            TryEnsurePositionAndTopmost();

            RootGrid.SizeChanged += RootGrid_SizeChanged;
            RootGrid.UpdateLayout();
            SyncOverlaySize();

            // 延后一帧再抢焦点，避免与 Activate/布局竞态导致首次点击落在主窗上
            var dq = DispatcherQueue.GetForCurrentThread();
            dq.TryEnqueue(DispatcherQueuePriority.High, () => TryActivateAndFocus());
        }
        catch
        {
            TryComplete(null);
            Close();
        }
    }

    private void RootGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        SyncOverlaySize();
        if (_isDragging || SelectionBorder.Visibility == Visibility.Visible)
        {
            UpdateSelectionVisual();
        }
    }

    private void SyncOverlaySize()
    {
        OverlayCanvas.Width = RootGrid.ActualWidth;
        OverlayCanvas.Height = RootGrid.ActualHeight;
    }

    private void PositionOverVirtualScreen()
    {
        var vx = GetSystemMetrics(76);
        var vy = GetSystemMetrics(77);
        var vw = GetSystemMetrics(78);
        var vh = GetSystemMetrics(79);
        AppWindow.MoveAndResize(new RectInt32(vx, vy, vw, vh));
        if (AppWindow.Presenter is OverlappedPresenter op)
        {
            op.SetBorderAndTitleBar(false, false);
            op.IsResizable = false;
            op.IsMaximizable = false;
            op.IsMinimizable = false;
        }

        AppWindow.IsShownInSwitchers = false;
    }

    private void RootGrid_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var props = e.GetCurrentPoint(RootGrid).Properties;
        if (props.IsRightButtonPressed)
        {
            CancelAndClose();
            return;
        }

        if (!props.IsLeftButtonPressed)
        {
            return;
        }

        _isDragging = true;
        _start = e.GetCurrentPoint(RootGrid).Position;
        _current = _start;
        SelectionBorder.Visibility = Visibility.Visible;
        _ = RootGrid.CapturePointer(e.Pointer);
        UpdateSelectionVisual();
    }

    private void RootGrid_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDragging)
        {
            return;
        }

        _current = e.GetCurrentPoint(RootGrid).Position;
        UpdateSelectionVisual();
    }

    private void RootGrid_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDragging)
        {
            return;
        }

        _isDragging = false;
        RootGrid.ReleasePointerCapture(e.Pointer);
        _current = e.GetCurrentPoint(RootGrid).Position;

        try
        {
            var left = Math.Min(_start.X, _current.X);
            var top = Math.Min(_start.Y, _current.Y);
            var right = Math.Max(_start.X, _current.X);
            var bottom = Math.Max(_start.Y, _current.Y);
            var wDip = right - left;
            var hDip = bottom - top;

            const double minDip = 8;
            if (wDip < minDip || hDip < minDip)
            {
                CancelAndClose();
                return;
            }

            var gridW = RootGrid.ActualWidth;
            var gridH = RootGrid.ActualHeight;
            if (gridW <= 0 || gridH <= 0 || _pixelW <= 0 || _pixelH <= 0)
            {
                CancelAndClose();
                return;
            }

            var scaleX = _pixelW / gridW;
            var scaleY = _pixelH / gridH;

            var px = (int)Math.Floor(left * scaleX);
            var py = (int)Math.Floor(top * scaleY);
            var pw = (int)Math.Ceiling(wDip * scaleX);
            var ph = (int)Math.Ceiling(hDip * scaleY);

            px = Math.Clamp(px, 0, _pixelW - 1);
            py = Math.Clamp(py, 0, _pixelH - 1);
            pw = Math.Clamp(pw, 1, _pixelW - px);
            ph = Math.Clamp(ph, 1, _pixelH - py);

            var cropped = ScreenCaptureService.CropPngToBytes(_fullPng, px, py, pw, ph);
            TryComplete(cropped);
            Close();
        }
        catch
        {
            CancelAndClose();
        }
    }

    private void RootGrid_PointerCanceled(object sender, PointerRoutedEventArgs e)
    {
        // 从主窗点「截图」后，覆盖窗刚出现时系统常对本窗口派发 PointerCanceled（上一指针会话被系统收回），
        // 若此处无条件关闭，会表现为一点击截图就立刻取消。
        var wasDragging = _isDragging;
        _isDragging = false;
        try
        {
            RootGrid.ReleasePointerCapture(e.Pointer);
        }
        catch
        {
            // ignore
        }

        if (!wasDragging)
        {
            return;
        }

        CancelAndClose();
    }

    private void EscapeAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        CancelAndClose();
    }

    private void CancelAndClose()
    {
        if (_completed)
        {
            return;
        }

        TryComplete(null);
        Close();
    }

    private void UpdateSelectionVisual()
    {
        var left = Math.Min(_start.X, _current.X);
        var top = Math.Min(_start.Y, _current.Y);
        var right = Math.Max(_start.X, _current.X);
        var bottom = Math.Max(_start.Y, _current.Y);
        var canvasW = OverlayCanvas.ActualWidth;
        var canvasH = OverlayCanvas.ActualHeight;
        if (canvasW <= 0 || canvasH <= 0)
        {
            return;
        }

        Canvas.SetLeft(DimTop, 0);
        Canvas.SetTop(DimTop, 0);
        DimTop.Width = canvasW;
        DimTop.Height = Math.Max(0, top);

        Canvas.SetLeft(DimLeft, 0);
        Canvas.SetTop(DimLeft, top);
        DimLeft.Width = Math.Max(0, left);
        DimLeft.Height = Math.Max(0, bottom - top);

        Canvas.SetLeft(DimRight, right);
        Canvas.SetTop(DimRight, top);
        DimRight.Width = Math.Max(0, canvasW - right);
        DimRight.Height = Math.Max(0, bottom - top);

        Canvas.SetLeft(DimBottom, 0);
        Canvas.SetTop(DimBottom, bottom);
        DimBottom.Width = canvasW;
        DimBottom.Height = Math.Max(0, canvasH - bottom);

        Canvas.SetLeft(SelectionBorder, left);
        Canvas.SetTop(SelectionBorder, top);
        SelectionBorder.Width = Math.Max(0, right - left);
        SelectionBorder.Height = Math.Max(0, bottom - top);
        SelectionBorder.Visibility = Visibility.Visible;
    }
}
