using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using WinRT.Interop;
using Windows.System;
using Windows.UI.Core;
using OCRTools.OcrProviders;
using OCRTools_App.Services;
using OCRTools_App.Windows;
using Windows.UI;

namespace OCRTools_App.Pages.Tools;

public sealed partial class ImageOcrToolPage : Page
{
    private const int SwMinimize = 6;
    private const int SwRestore = 9;

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    private byte[]? _imageBytes;
    private IReadOnlyList<OCRTools.OcrProviders.OcrLine>? _lastOcrLines;
    private double _lastTextAngle;
    private double _previewZoomScale = 1.0;

    /// <summary>最近一次识别成功时的纯文本快照，用于在「纯文本 / Markdown」间切换且未手工改动时同步内容。</summary>
    private string? _lastOcrPlainSnapshot;

    /// <summary>最近一次识别由行结构生成的 Markdown 快照。</summary>
    private string? _lastOcrMarkdownSnapshot;

    public ImageOcrToolPage()
    {
        InitializeComponent();
        ResultTextFormatComboBox.SelectedIndex = 0;
        ApplyResultFormatPlaceholder();
        InitializeOcrProviders();
        PreviewGrid.SizeChanged += PreviewGrid_SizeChanged;
        PreviewGrid.PointerWheelChanged += PreviewGrid_PointerWheelChanged;
        PreviewZoomRoot.SizeChanged += (_, _) => ApplyPreviewZoom();
        Loaded += ImageOcrToolPage_Loaded;
    }

    private void ImageOcrToolPage_Loaded(object sender, RoutedEventArgs e)
    {
        if (!ScreenshotHotkeyService.PendingCaptureAfterNavigate)
        {
            return;
        }

        ScreenshotHotkeyService.PendingCaptureAfterNavigate = false;
        RequestScreenshotCapture();
    }

    /// <summary>供全局快捷键调用，与「截图」按钮同一流程。</summary>
    public void RequestScreenshotCapture()
    {
        _ = RunScreenshotCaptureAsync(manageButtonState: false);
    }

    private bool IsMarkdownResultFormat()
    {
        if (ResultTextFormatComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag)
        {
            return tag == "md";
        }

        return false;
    }

    private void ApplyResultFormatPlaceholder()
    {
        ResultTextBox.PlaceholderText = IsMarkdownResultFormat()
            ? "支持 Markdown；可将标题、列表等写入此处，保存为 .md 文件"
            : "识别结果将在此处显示，可直接编辑";
    }

    private static string LinesToMarkdown(IReadOnlyList<OcrLine>? lines, string fallbackPlain)
    {
        if (lines is { Count: > 0 })
        {
            return string.Join("\n\n", lines.Select(l => l.Text.Trim()));
        }

        return fallbackPlain ?? string.Empty;
    }

    private void TrySyncResultTextOnFormatSwitch()
    {
        if (_lastOcrPlainSnapshot is null)
        {
            return;
        }

        var wantMd = IsMarkdownResultFormat();
        var current = ResultTextBox.Text ?? string.Empty;
        var plain = _lastOcrPlainSnapshot ?? string.Empty;

        if (wantMd)
        {
            if (_lastOcrMarkdownSnapshot is not null
                && string.Equals(current.Trim(), plain.Trim(), StringComparison.Ordinal))
            {
                ResultTextBox.Text = _lastOcrMarkdownSnapshot;
            }
        }
        else
        {
            if (_lastOcrMarkdownSnapshot is not null
                && string.Equals(current.Trim(), _lastOcrMarkdownSnapshot.Trim(), StringComparison.Ordinal))
            {
                ResultTextBox.Text = plain;
            }
        }
    }

    private void ResultTextFormatComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ApplyResultFormatPlaceholder();
        TrySyncResultTextOnFormatSwitch();
    }

    private void PreviewGrid_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (PreviewZoomRoot.Visibility != Visibility.Visible || PreviewImage.Visibility != Visibility.Visible)
        {
            return;
        }

        var ctrlState = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control);
        if ((ctrlState & CoreVirtualKeyStates.Down) != CoreVirtualKeyStates.Down)
        {
            return;
        }

        e.Handled = true;
        var delta = e.GetCurrentPoint(PreviewGrid).Properties.MouseWheelDelta;
        var factor = delta > 0 ? 1.08 : 1.0 / 1.08;
        _previewZoomScale = Math.Clamp(_previewZoomScale * factor, 0.25, 4.0);
        ApplyPreviewZoom();
    }

    private void ApplyPreviewZoom()
    {
        if (PreviewZoomRoot.ActualWidth <= 0 || PreviewZoomRoot.ActualHeight <= 0)
        {
            return;
        }

        PreviewZoomTransform.CenterX = PreviewZoomRoot.ActualWidth * 0.5;
        PreviewZoomTransform.CenterY = PreviewZoomRoot.ActualHeight * 0.5;
        PreviewZoomTransform.ScaleX = _previewZoomScale;
        PreviewZoomTransform.ScaleY = _previewZoomScale;
    }

    private void PreviewGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_lastOcrLines is null || e.NewSize.Width <= 0 || e.NewSize.Height <= 0)
        {
            return;
        }

        DisplayRecognitionResults(_lastOcrLines, _lastTextAngle);
    }

    private void InitializeOcrProviders()
    {
        OcrProviderComboBox.Items.Add(new ComboBoxItem { Content = "Umi OCR", Tag = "umi-ocr" });
        OcrProviderComboBox.Items.Add(new ComboBoxItem { Content = "Microsoft OCR", Tag = "microsoft" });
        OcrProviderComboBox.Items.Add(new ComboBoxItem { Content = "Tencent OCR", Tag = "tencent" });

        var defaultProvider = AppSettings.Current.DefaultOcrProviderId;
        foreach (ComboBoxItem item in OcrProviderComboBox.Items)
        {
            if (item.Tag.ToString() == defaultProvider)
            {
                OcrProviderComboBox.SelectedItem = item;
                break;
            }
        }

        if (OcrProviderComboBox.SelectedItem == null && OcrProviderComboBox.Items.Count > 0)
        {
            OcrProviderComboBox.SelectedIndex = 0;
        }
    }

    private void PreviewGrid_DragOver(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = "放置图片以加载";
    }

    private async void PreviewGrid_Drop(object sender, DragEventArgs e)
    {
        try
        {
            if (e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                var items = await e.DataView.GetStorageItemsAsync();
                if (items.Count > 0 && items[0] is StorageFile file && IsImageFile(file.FileType))
                {
                    await LoadImageFromFile(file);
                }
            }
        }
        catch (Exception ex)
        {
            RecognitionInfo.Text = $"错误：{ex.Message}";
        }
    }



    private bool IsImageFile(string fileType)
    {
        var imageExtensions = new[] { ".png", ".jpg", ".jpeg", ".bmp", ".webp" };
        return Array.Exists(imageExtensions, ext => ext.Equals(fileType, StringComparison.OrdinalIgnoreCase));
    }

    private async void PickImageButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".png");
            picker.FileTypeFilter.Add(".jpg");
            picker.FileTypeFilter.Add(".jpeg");
            picker.FileTypeFilter.Add(".bmp");
            picker.FileTypeFilter.Add(".webp");

            if (App.MainWindowInstance is not null)
            {
                var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindowInstance);
                WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
            }

            var file = await picker.PickSingleFileAsync();
            if (file is null)
            {
                return;
            }

            await LoadImageFromFile(file);
        }
        catch (Exception ex)
        {
            RecognitionInfo.Text = $"错误：{ex.Message}";
        }
    }

    private async void PasteImageButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dataPackageView = Clipboard.GetContent();
            if (dataPackageView.Contains(StandardDataFormats.Bitmap))
            {
                var bitmapRef = await dataPackageView.GetBitmapAsync();
                using var stream = await bitmapRef.OpenReadAsync();
                var reader = new DataReader(stream);
                var size = (uint)stream.Size;
                await reader.LoadAsync(size);
                var bytes = new byte[size];
                reader.ReadBytes(bytes);
                await LoadImageFromBytesAsync(bytes, "剪贴板图片");
            }
            else if (dataPackageView.Contains(StandardDataFormats.StorageItems))
            {
                var items = await dataPackageView.GetStorageItemsAsync();
                if (items.Count > 0)
                {
                    var file = items[0] as StorageFile;
                    if (file != null && IsImageFile(file.FileType))
                    {
                        await LoadImageFromFile(file);
                    }
                }
            }
            else
            {
                RecognitionInfo.Text = "剪贴板中没有图片或文件";
            }
        }
        catch (Exception ex)
        {
            RecognitionInfo.Text = $"错误：{ex.Message}";
        }
    }

    private async void CaptureScreenButton_Click(object sender, RoutedEventArgs e)
    {
        await RunScreenshotCaptureAsync(manageButtonState: true);
    }

    private async Task RunScreenshotCaptureAsync(bool manageButtonState)
    {
        if (manageButtonState)
        {
            CaptureScreenButton.IsEnabled = false;
        }

        RecognitionInfo.Text = "正在截取屏幕…";

        var mainHwnd = IntPtr.Zero;
        var minimizedMain = false;
        try
        {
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

            // 整屏抓图与 PNG 编码较重，放后台线程避免长时间卡死 UI；失败则回退到 UI 线程（GDI+ 在部分环境需 STA）
            byte[] fullPng;
            try
            {
                fullPng = await Task.Run(ScreenCaptureService.CaptureVirtualScreenToPngBytes);
            }
            catch
            {
                fullPng = ScreenCaptureService.CaptureVirtualScreenToPngBytes();
            }

            RecognitionInfo.Text = "拖动鼠标框选识别区域";

            var tcs = new TaskCompletionSource<byte[]?>();
            var overlay = new ScreenshotRegionWindow(fullPng, tcs);
            overlay.Activate();

            var cropped = await tcs.Task;

            if (minimizedMain && mainHwnd != IntPtr.Zero)
            {
                ShowWindow(mainHwnd, SwRestore);
                minimizedMain = false;
            }

            if (cropped is { Length: > 0 })
            {
                await LoadImageFromBytesAsync(cropped, "框选截图");
                await CopyPngBytesToClipboardAsync(cropped);
                RecognitionInfo.Text = "已加载：框选截图 · 已复制到剪贴板 · 点击「开始识别」，或在右侧重新打开图片";
            }
            else
            {
                RecognitionInfo.Text = "已取消截图";
            }
        }
        catch (Exception ex)
        {
            RecognitionInfo.Text = $"截图失败：{ex.Message}";
        }
        finally
        {
            if (minimizedMain && mainHwnd != IntPtr.Zero)
            {
                ShowWindow(mainHwnd, SwRestore);
            }

            if (manageButtonState)
            {
                CaptureScreenButton.IsEnabled = true;
            }
        }
    }

    private static async Task CopyPngBytesToClipboardAsync(byte[] pngBytes)
    {
        var stream = new InMemoryRandomAccessStream();
        using (var outputStream = stream.GetOutputStreamAt(0))
        {
            var writer = new DataWriter(outputStream);
            writer.WriteBytes(pngBytes);
            await writer.StoreAsync();
            await outputStream.FlushAsync();
        }

        stream.Seek(0);
        var package = new DataPackage();
        package.SetBitmap(RandomAccessStreamReference.CreateFromStream(stream));
        Clipboard.SetContent(package);
    }

    private async Task LoadImageFromFile(StorageFile file)
    {
        try
        {
            var bytes = await File.ReadAllBytesAsync(file.Path);
            await LoadImageFromBytesAsync(bytes, file.Name);
        }
        catch (Exception ex)
        {
            RecognitionInfo.Text = $"错误：{ex.Message}";
        }
    }

    private async Task LoadImageFromBytesAsync(byte[] bytes, string displayNameForStatus)
    {
        try
        {
            _imageBytes = bytes;
            await UpdatePreviewImage(_imageBytes);

            EmptyState.Visibility = Visibility.Collapsed;
            PreviewZoomRoot.Visibility = Visibility.Visible;
            PreviewImage.Visibility = Visibility.Visible;
            ResultCanvas.Visibility = Visibility.Visible;
            PreviewImage.RenderTransform = null;
            _previewZoomScale = 1.0;
            ApplyPreviewZoom();
            ResultCanvas.Children.Clear();
            _lastOcrLines = null;
            _overlayEditableTexts.Clear();
            ResultTextBox.Text = string.Empty;
            RunOcrButton.IsEnabled = true;
            RecognitionInfo.Text = $"已加载：{displayNameForStatus} · 点击「开始识别」，或在右侧重新打开图片";
        }
        catch (Exception ex)
        {
            RecognitionInfo.Text = $"错误：{ex.Message}";
        }
    }

    private async Task UpdatePreviewImage(byte[] imageBytes)
    {
        using var stream = new MemoryStream(imageBytes);
        var bitmap = new BitmapImage();
        await bitmap.SetSourceAsync(stream.AsRandomAccessStream());
        PreviewImage.Source = bitmap;
    }

    private async void RunOcrButton_Click(object sender, RoutedEventArgs e)
    {
        if (_imageBytes == null)
        {
            RecognitionInfo.Text = "请先选择图片";
            return;
        }

        try
        {
            RunOcrButton.IsEnabled = false;
            LoadingOverlay.Visibility = Visibility.Visible;
            RecognitionInfo.Text = "正在识别...";

            string providerId = "umi-ocr";
            if (OcrProviderComboBox.SelectedItem is ComboBoxItem selectedItem && selectedItem.Tag != null)
            {
                providerId = selectedItem.Tag.ToString() ?? "umi-ocr";
            }

            var ocrProviderId = OcrProviderIds.Parse(providerId);
            if (!App.OcrProviders.TryGet(ocrProviderId, out var provider))
            {
                RecognitionInfo.Text = "所选 OCR 引擎未注册";
                RunOcrButton.IsEnabled = true;
                return;
            }

            var startTime = DateTime.Now;
            var result = await provider.RecognizeAsync(new OcrRequest(_imageBytes));
            var endTime = DateTime.Now;
            var duration = endTime - startTime;

            // 同一次识别结果：引擎返回的整段文本（Umi 为 dict 按 text+end 拼接）+ 按行段落化的 Markdown；切换格式只换展示，不重复请求。
            _lastOcrPlainSnapshot = result.Text ?? string.Empty;
            _lastOcrMarkdownSnapshot = LinesToMarkdown(result.Lines, _lastOcrPlainSnapshot);
            ResultTextBox.Text = IsMarkdownResultFormat() ? _lastOcrMarkdownSnapshot : _lastOcrPlainSnapshot;

            _lastOcrLines = result.Lines;
            _lastTextAngle = result.TextAngle;
            if (result.Lines is { Count: > 0 })
            {
                DisplayRecognitionResults(result.Lines, result.TextAngle);
            }
            else
            {
                ResultCanvas.Children.Clear();
            }

            RecognitionInfo.Text = $"识别完成，耗时：{duration.TotalSeconds:F2} 秒，共 {result.Lines?.Count ?? 0} 行";
        }
        catch (Exception ex)
        {
            RecognitionInfo.Text = $"识别错误：{ex.Message}";
            _lastOcrPlainSnapshot = null;
            _lastOcrMarkdownSnapshot = null;
            ResultTextBox.Text = ex.ToString();
        }
        finally
        {
            RunOcrButton.IsEnabled = true;
            LoadingOverlay.Visibility = Visibility.Collapsed;
        }
    }

    private async void CopyResultButton_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(ResultTextBox.Text))
        {
            var dataPackage = new DataPackage();
            dataPackage.SetText(ResultTextBox.Text);
            Clipboard.SetContent(dataPackage);
            RecognitionInfo.Text = "结果已复制到剪贴板";
        }
    }

    private async void SaveResultButton_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(ResultTextBox.Text))
        {
            try
            {
                var savePicker = new FileSavePicker();
                savePicker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
                if (IsMarkdownResultFormat())
                {
                    savePicker.FileTypeChoices.Add("Markdown", new[] { ".md" });
                    savePicker.FileTypeChoices.Add("纯文本", new[] { ".txt" });
                    savePicker.SuggestedFileName = "OCR_Result.md";
                }
                else
                {
                    savePicker.FileTypeChoices.Add("纯文本", new[] { ".txt" });
                    savePicker.FileTypeChoices.Add("Markdown", new[] { ".md" });
                    savePicker.SuggestedFileName = "OCR_Result.txt";
                }

                if (App.MainWindowInstance is not null)
                {
                    var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindowInstance);
                    WinRT.Interop.InitializeWithWindow.Initialize(savePicker, hwnd);
                }

                var file = await savePicker.PickSaveFileAsync();
                if (file != null)
                {
                    await File.WriteAllTextAsync(file.Path, ResultTextBox.Text);
                    RecognitionInfo.Text = $"结果已保存到：{file.Path}";
                }
            }
            catch (Exception ex)
            {
                RecognitionInfo.Text = $"保存错误：{ex.Message}";
            }
        }
    }

    private void ClearResultButton_Click(object sender, RoutedEventArgs e)
    {
        ResultTextBox.Text = string.Empty;
        ResultCanvas.Children.Clear();
        _lastOcrLines = null;
        _lastOcrPlainSnapshot = null;
        _lastOcrMarkdownSnapshot = null;
        _overlayEditableTexts.Clear();
        RecognitionInfo.Text = "结果已清空";
    }

    private readonly List<string> _overlayEditableTexts = new();

    private void RebuildResultTextFromOverlay()
    {
        if (_lastOcrLines is null || _overlayEditableTexts.Count == 0)
        {
            return;
        }

        var sb = new StringBuilder();
        var k = 0;
        for (var i = 0; i < _lastOcrLines.Count; i++)
        {
            if (i > 0)
            {
                sb.AppendLine();
            }

            var line = _lastOcrLines[i];
            for (var j = 0; j < line.Words.Count; j++)
            {
                if (k >= _overlayEditableTexts.Count)
                {
                    break;
                }

                sb.Append(_overlayEditableTexts[k]);
                k++;
            }
        }

        var newText = sb.ToString();
        if (ResultTextBox.Text != newText)
        {
            ResultTextBox.Text = newText;
        }
    }

    /// <summary>
    /// 点击色块边框弹出 Flyout 编辑器；关闭后更新对应的文本记录并刷新右侧文本框。
    /// </summary>
    private void ShowWordEditFlyout(FrameworkElement placementTarget, int wordIndex, string initialText)
    {
        var editBox = new TextBox
        {
            Text = initialText,
            FontSize = 18,
            MinWidth = 300,
            MinHeight = 100,
            Padding = new Thickness(12, 10, 12, 10),
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap
        };

        var hint = new TextBlock
        {
            Text = "修改识别文字（关闭浮层后自动保存）",
            Opacity = 0.65,
            FontSize = 12
        };

        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(hint);
        panel.Children.Add(editBox);

        var flyout = new Flyout
        {
            Content = panel,
            Placement = FlyoutPlacementMode.Bottom,
            AreOpenCloseAnimationsEnabled = true
        };

        // 用平行数组记录可编辑文本（避免依赖 TextBlock 的时机问题）
        flyout.Closed += (_, _) =>
        {
            _overlayEditableTexts[wordIndex] = editBox.Text;
            RebuildResultTextFromOverlay();
        };

        editBox.Loaded += OnEditLoaded;

        void OnEditLoaded(object s, RoutedEventArgs e)
        {
            editBox.Loaded -= OnEditLoaded;
            _ = editBox.Focus(FocusState.Programmatic);
            try { editBox.SelectAll(); } catch { /* ignore */ }
        }

        flyout.ShowAt(placementTarget);
    }

    private void DisplayRecognitionResults(IReadOnlyList<OCRTools.OcrProviders.OcrLine> lines, double textAngle)
    {
        _lastOcrLines = lines;
        _lastTextAngle = textAngle;
        ResultCanvas.Children.Clear();
        _overlayEditableTexts.Clear();

        // 叠加层画在铺满容器的 Canvas 上，必须与「位图在预览区里如何 Uniform 居中」用同一套参考矩形。
        // Image 在极端宽高比下有时会按内容测量并居中，ActualWidth/Height 会小于父级，若仍用 Image 尺寸算 letterbox，
        // offset 会变成 0，而 Canvas 仍铺满父级，窄条图会表现为框线整体偏上/偏一侧。
        var containerW = PreviewZoomRoot.ActualWidth;
        var containerH = PreviewZoomRoot.ActualHeight;
        if (containerW <= 0 || containerH <= 0)
        {
            return;
        }

        if (PreviewImage.Source is not BitmapImage bitmapSource
            || bitmapSource.PixelWidth <= 0
            || bitmapSource.PixelHeight <= 0)
        {
            return;
        }

        // 与 Stretch=Uniform 一致：在「预览容器」内等比缩放，位图居中（矮条图上下留白、宽条图左右留白）
        var scaleX = containerW / bitmapSource.PixelWidth;
        var scaleY = containerH / bitmapSource.PixelHeight;
        var uniformScale = Math.Min(scaleX, scaleY);

        var displayedW = bitmapSource.PixelWidth * uniformScale;
        var displayedH = bitmapSource.PixelHeight * uniformScale;
        var offsetX = (containerW - displayedW) * 0.5;
        var offsetY = (containerH - displayedH) * 0.5;

        if (Math.Abs(textAngle) > 0.001)
        {
            ResultCanvas.RenderTransform = new RotateTransform
            {
                Angle = textAngle,
                CenterX = offsetX + displayedW * 0.5,
                CenterY = offsetY + displayedH * 0.5
            };
        }
        else
        {
            ResultCanvas.RenderTransform = null;
        }

        var wordIndex = 0;
        foreach (var line in lines)
        {
            foreach (var word in line.Words)
            {
                var boundingRect = word.BoundingRect;
                var boxW = Math.Max(1, boundingRect.Width * uniformScale);
                var boxH = Math.Max(1, boundingRect.Height * uniformScale);

                // 置信度阈值：< 0 低 / 0–0.6 低 / 0.6–0.85 中 / > 0.85 高；微软 OCR 用 -1 哨兵值，统一灰色
                var conf = word.Confidence;
                var borderBrush = conf < 0
                    ? new SolidColorBrush(Color.FromArgb(180, 158, 158, 158))
                    : conf < 0.6
                        ? new SolidColorBrush(Color.FromArgb(180, 220, 38, 38))
                        : conf < 0.85
                            ? new SolidColorBrush(Color.FromArgb(180, 220, 160, 30))
                            : new SolidColorBrush(Color.FromArgb(180, 38, 180, 80));

                // 记录原始文本，供 Flyout 编辑时使用
                _overlayEditableTexts.Add(word.Text);

                var border = new Border
                {
                    Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                    BorderBrush = borderBrush,
                    BorderThickness = new Thickness(1)
                };

                ToolTipService.SetToolTip(border, $"点击修改「{word.Text}」");

                var capturedIndex = wordIndex;
                border.Tapped += (sender, e) =>
                {
                    e.Handled = true;
                    ShowWordEditFlyout(border, capturedIndex, _overlayEditableTexts[capturedIndex]);
                };

                Canvas.SetLeft(border, boundingRect.X * uniformScale + offsetX);
                Canvas.SetTop(border, boundingRect.Y * uniformScale + offsetY);
                border.Width = boxW;
                border.Height = boxH;

                ResultCanvas.Children.Add(border);
                wordIndex++;
            }
        }
    }
}

