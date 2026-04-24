using DocumentFormat.OpenXml.Vml;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using OCRTools.Ai;
using OCRTools.Ai.Invoice;
using OCRTools.Ai.Table;
using OCRTools.Data.Ocr;
using OCRTools.ImageSmartPreprocess;
using OCRTools.OcrProviders;
using OCRTools_App.Models;
using OCRTools_App.Services;
using OCRTools_App.Windows;
using System;
using System.Collections.Generic;
using System.Threading;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Drawing;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;
using WinRT.Interop;
using TextBox = Microsoft.UI.Xaml.Controls.TextBox;

namespace OCRTools_App.Pages.Tools;

public sealed partial class ImageOcrToolPage : Page
{
    // 截图流程已统一到 ScreenshotCaptureCoordinator（负责最小化/恢复主窗与框选裁剪）。

    private byte[]? _sourceImageBytes;
    private byte[]? _cachedPreparedBytes;
    private string? _preparedFingerprint;
    private int _preprocessRebuildSeq;
    private bool _suppressPreprocessEvents;

    private ToggleSwitch _preprocessMasterToggle = null!;
    private StackPanel _preprocessOptionsPanel = null!;
    private CheckBox _preprocessTrimCheck = null!;
    private CheckBox _preprocessLongEdgeCheck = null!;
    private CheckBox _preprocessClaheCheck = null!;
    private CheckBox _preprocessDenoiseCheck = null!;
    private CheckBox _preprocessDeskewCheck = null!;
    private CheckBox _preprocessBinarizeCheck = null!;
    private CheckBox _preprocessPerspectiveCheck = null!;
    private IReadOnlyList<OCRTools.OcrProviders.OcrLine>? _lastOcrLines;
    private double _lastTextAngle;
    private double _previewZoomScale = 1.0;

    /// <summary>最近一次识别成功时的纯文本快照，用于在「纯文本 / Markdown」间切换且未手工改动时同步内容。</summary>
    private string? _lastOcrPlainSnapshot;

    /// <summary>最近一次识别由行结构生成的 Markdown 快照。</summary>
    private string? _lastOcrMarkdownSnapshot;

    private string? _loadedSourcePath;
    private string _lastImageTitle = "";

    /// <summary>与最后一次成功 OCR 对应的图像字节（可能与原图不同，含预处理），用于 PP 版面模型。</summary>
    private byte[]? _lastLayoutImageBytes;

    private int _lastLayoutImageWidth;
    private int _lastLayoutImageHeight;

    private string CurrentOcrEngineModelId => GetOcrEngineModelId();

    private string GetOcrEngineModelId()
    {
        var providerId = OcrProviderIds.Parse(AppSettings.Current.DefaultOcrProviderId);
        if (providerId != OcrProviderId.UmiOcr)
            return null;

        // 检查已安装的 Umi-OCR 版本（paddle 优先，其次 rapid）
        var mgr = AiServices.Models;
        if (mgr is not null)
        {
            if (mgr.GetResolvedModelPath("umi-ocr-paddle") is not null)
                return "umi-ocr-paddle";
            if (mgr.GetResolvedModelPath("umi-ocr-rapid") is not null)
                return "umi-ocr-rapid";
        }

        // 默认返回 paddle，让门禁提示下载
        return "umi-ocr-paddle";
    }

    public ImageOcrToolPage()
    {
        InitializeComponent();
        BuildOcrPreprocessSectionUi();
        LoadPreprocessUiFromSettings();
        ResultTextFormatComboBox.SelectedIndex = 0;
        ApplyResultFormatPlaceholder();
        PreviewGrid.SizeChanged += PreviewGrid_SizeChanged;
        PreviewGrid.PointerWheelChanged += PreviewGrid_PointerWheelChanged;
        PreviewZoomRoot.SizeChanged += (_, _) => ApplyPreviewZoom();
        Loaded += ImageOcrToolPage_Loaded;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is HistoryRestoreArgs ha)
        {
            _ = LoadFromHistoryAsync(ha);
        }
    }

    private async Task LoadFromHistoryAsync(HistoryRestoreArgs args)
    {
        var repo = AppDataSession.HistoryRepository;
        if (repo is null)
        {
            return;
        }

        try
        {
            var detail = await repo.GetOperationWithFilesAsync(args.OperationId);
            if (detail is null)
            {
                return;
            }

            var file = !string.IsNullOrEmpty(args.FileId)
                ? detail.Files.FirstOrDefault(f => f.Id == args.FileId)
                : detail.Files.FirstOrDefault(f => f.Status == OcrFileStatus.Succeeded) ?? detail.Files.FirstOrDefault();
            if (file is null)
            {
                return;
            }

            byte[]? bytes = null;
            if (!string.IsNullOrEmpty(file.OcrImageRelativePath))
            {
                var p = AppDataSession.AbsolutePathFromRelative(file.OcrImageRelativePath);
                if (File.Exists(p))
                {
                    bytes = await File.ReadAllBytesAsync(p);
                }
            }

            if ((bytes is null || bytes.Length == 0) && !string.IsNullOrEmpty(file.SourceStoredRelativePath))
            {
                var p2 = AppDataSession.AbsolutePathFromRelative(file.SourceStoredRelativePath);
                if (File.Exists(p2))
                {
                    bytes = await File.ReadAllBytesAsync(p2);
                }
            }

            if (bytes is null || bytes.Length == 0)
            {
                RecognitionInfo.Text = AppResources.Get("History_RestoreFailed");
                return;
            }

            _loadedSourcePath = null;
            await LoadImageFromBytesAsync(bytes, file.DisplayName);

            // 使用历史记录中的引擎ID，如果需要使用默认引擎则不修改历史记录
            var pid = OcrProviderIds.Parse(detail.Operation.ProviderId);
            var result = OcrPersistMapper.FromResultJson(file.ResultJson, pid);
            _lastOcrPlainSnapshot = result.Text ?? string.Empty;
            _lastOcrMarkdownSnapshot = LinesToMarkdown(result.Lines, _lastOcrPlainSnapshot);
            ResultTextBox.Text = IsMarkdownResultFormat() ? _lastOcrMarkdownSnapshot : _lastOcrPlainSnapshot;
            _lastOcrLines = result.Lines;
            _lastTextAngle = result.TextAngle;
            ResultCanvas.Children.Clear();
            _overlayEditableTexts.Clear();
            // 作废 LoadImageFromBytesAsync 里触发的预处理后台任务，防止它完成后调用
            // InvalidateOverlayAfterPreprocessVisualChanged 清掉下面即将绘制的叠加层。
            ++_preprocessRebuildSeq;

            if (result.Lines is { Count: > 0 })
            {
                DisplayRecognitionResults(result.Lines, result.TextAngle);
            }

            RecognitionInfo.Text = AppResources.Get("History_FromHistoryHint");
        }
        catch (Exception ex)
        {
            RecognitionInfo.Text = AppResources.Format("History_LoadFailed", ex.Message);
        }
    }

    private static string BuildHistoryEngineDetailJson()
    {
        var s = AppSettings.Current;
        return JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["preprocess"] = new Dictionary<string, object?>
            {
                ["enabled"] = s.OcrPreprocessEnabled,
                ["trim"] = s.OcrPreprocessTrimMargins,
                ["longEdge"] = s.OcrPreprocessNormalize300Dpi,
                ["pipeline"] = "ImageSharp.Lab",
                ["contrastBoost"] = s.OcrPreprocessContrastClahe,
                ["clahe"] = s.OcrPreprocessContrastClahe,
                ["denoise"] = s.OcrPreprocessDenoise,
                ["deskew"] = s.OcrPreprocessDeskew,
                ["binarize"] = s.OcrPreprocessBinarize,
                ["perspective"] = s.OcrPreprocessPerspective,
            },
        });
    }

    private async void ImageOcrToolPage_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyLocalizedToolTips();

        // 初始化OCR引擎门禁
        OcrEngineGate.RequiredModelId = CurrentOcrEngineModelId;
        await OcrEngineGate.RefreshAsync();

        // 根据模型就绪状态启用/禁用识别按钮
        await UpdateRunOcrButtonStateAsync();

        if (!ScreenshotHotkeyService.PendingCaptureAfterNavigate)
        {
            return;
        }

        ScreenshotHotkeyService.PendingCaptureAfterNavigate = false;
        RequestScreenshotCapture();
    }

    /// <summary>检查OCR组件是否可以运行（微软OCR直接可用，umi-ocr需要模型就绪）</summary>
    private async Task<bool> CanRunOcrAsync()
    {
        var modelId = CurrentOcrEngineModelId;
        if (string.IsNullOrWhiteSpace(modelId))
        {
            // 微软OCR不需要下载，直接可用
            return true;
        }

        // umi-ocr需要检查模型是否就绪
        var mgr = AiServices.Models;
        if (mgr is not null)
        {
            var readiness = await mgr.GetReadinessAsync(modelId, CancellationToken.None);
            return readiness.Kind == ModelReadinessKind.Ready;
        }

        return false;
    }

    private async Task UpdateRunOcrButtonStateAsync()
    {
        RunOcrButton.IsEnabled = await CanRunOcrAsync();
    }

    private void ApplyLocalizedToolTips()
    {
        ToolTipService.SetToolTip(ImageOcrSourceHeaderBlock, AppResources.Get("Code_ImageOcrTt_SourceSection"));
        ToolTipService.SetToolTip(ToolbarOpenImageButton, AppResources.Get("Code_ImageOcrTt_OpenFile"));
        ToolTipService.SetToolTip(PasteImageButton, AppResources.Get("Code_ImageOcrTt_Paste"));
        ToolTipService.SetToolTip(CaptureScreenButton, AppResources.Get("Code_ImageOcrTt_Capture"));
        ToolTipService.SetToolTip(ImageOcrRecognizeSectionBlock, AppResources.Get("Code_ImageOcrTt_EngineSection"));
        ToolTipService.SetToolTip(RunOcrButton, AppResources.Get("Code_ImageOcrTt_RunOcr"));
        ToolTipService.SetToolTip(ResultTextFormatComboBox, AppResources.Get("Code_ImageOcrTt_ResultFormat"));
        ToolTipService.SetToolTip(ClearResultButton, AppResources.Get("Code_ImageOcrTt_ClearResult"));
        ToolTipService.SetToolTip(CopyResultButton, AppResources.Get("Code_ImageOcrTt_Copy"));
        ToolTipService.SetToolTip(SaveResultButton, AppResources.Get("Code_ImageOcrTt_Save"));
        ToolTipService.SetToolTip(TableStructureButton, AppResources.Get("Code_ImageOcrTt_TableStructure"));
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
            ? AppResources.Get("Code_ImageOcr_ResultPlaceholderMd")
            : AppResources.Get("Code_ImageOcr_ResultPlaceholderPlain");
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


    private void BuildOcrPreprocessSectionUi()
    {
        var root = new StackPanel { Spacing = 8 };
        var title = new TextBlock
        {
            Text = AppResources.Get("Code_ImageOcr_PreprocessTitle"),
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        };
        ToolTipService.SetToolTip(title, AppResources.Get("Code_ImageOcr_PreprocessIntro"));
        root.Children.Add(title);

        root.Children.Add(new TextBlock
        {
            Text = AppResources.Get("Code_ImageOcr_PreprocessSmartLine"),
            FontSize = 12,
            Opacity = 0.72,
            TextWrapping = TextWrapping.Wrap,
        });

        root.Children.Add(new TextBlock
        {
            Text = AppResources.Get("Code_ImageOcr_PreprocessOrderHint"),
            FontSize = 11,
            Opacity = 0.48,
            TextWrapping = TextWrapping.Wrap,
        });

        _preprocessMasterToggle = new ToggleSwitch
        {
            MinWidth = 0,
            OffContent = AppResources.Get("Code_ImageOcr_PreprocessOff"),
            OnContent = AppResources.Get("Code_ImageOcr_PreprocessOn"),
        };
        _preprocessMasterToggle.Toggled += PreprocessMasterToggle_Toggled;
        root.Children.Add(_preprocessMasterToggle);

        _preprocessOptionsPanel = new StackPanel { Spacing = 4 };
        _preprocessTrimCheck = CreatePreprocessCheckBox(AppResources.Get("Code_ImageOcr_PreprocessTrim"));
        _preprocessLongEdgeCheck = CreatePreprocessCheckBox(AppResources.Get("Code_ImageOcr_PreprocessLongEdge"));
        _preprocessDeskewCheck = CreatePreprocessCheckBox(AppResources.Get("Code_ImageOcr_PreprocessDeskew"));
        _preprocessClaheCheck = CreatePreprocessCheckBox(AppResources.Get("Code_ImageOcr_PreprocessClahe"));
        _preprocessDenoiseCheck = CreatePreprocessCheckBox(AppResources.Get("Code_ImageOcr_PreprocessDenoise"));
        _preprocessBinarizeCheck = CreatePreprocessCheckBox(AppResources.Get("Code_ImageOcr_PreprocessBinarize"));
        _preprocessPerspectiveCheck = CreatePreprocessCheckBox(AppResources.Get("Code_ImageOcr_PreprocessPerspective"));
        _preprocessOptionsPanel.Children.Add(_preprocessTrimCheck);
        _preprocessOptionsPanel.Children.Add(_preprocessLongEdgeCheck);
        _preprocessOptionsPanel.Children.Add(_preprocessDeskewCheck);
        _preprocessOptionsPanel.Children.Add(_preprocessClaheCheck);
        _preprocessOptionsPanel.Children.Add(_preprocessDenoiseCheck);
        _preprocessOptionsPanel.Children.Add(_preprocessBinarizeCheck);
        _preprocessOptionsPanel.Children.Add(_preprocessPerspectiveCheck);
        root.Children.Add(_preprocessOptionsPanel);

        OcrPreprocessSectionHost.Child = root;
    }

    private CheckBox CreatePreprocessCheckBox(string label)
    {
        var cb = new CheckBox { Content = label };
        cb.Checked += PreprocessSubOption_Changed;
        cb.Unchecked += PreprocessSubOption_Changed;
        return cb;
    }

    private void LoadPreprocessUiFromSettings()
    {
        _suppressPreprocessEvents = true;
        var s = AppSettings.Current;
        _preprocessMasterToggle.IsOn = s.OcrPreprocessEnabled;
        _preprocessTrimCheck.IsChecked = s.OcrPreprocessTrimMargins;
        _preprocessLongEdgeCheck.IsChecked = s.OcrPreprocessNormalize300Dpi;
        _preprocessClaheCheck.IsChecked = s.OcrPreprocessContrastClahe;
        _preprocessDenoiseCheck.IsChecked = s.OcrPreprocessDenoise;
        _preprocessDeskewCheck.IsChecked = s.OcrPreprocessDeskew;
        _preprocessBinarizeCheck.IsChecked = s.OcrPreprocessBinarize;
        _preprocessPerspectiveCheck.IsChecked = s.OcrPreprocessPerspective;
        SetPreprocessSubOptionsInteractive(_preprocessMasterToggle.IsOn);
        _suppressPreprocessEvents = false;
    }

    private void SetPreprocessSubOptionsInteractive(bool preprocessOn)
    {
        _preprocessLongEdgeCheck.IsEnabled = preprocessOn;
        _preprocessTrimCheck.IsEnabled = preprocessOn;
        _preprocessClaheCheck.IsEnabled = preprocessOn;
        _preprocessDenoiseCheck.IsEnabled = preprocessOn;
        _preprocessDeskewCheck.IsEnabled = preprocessOn;
        _preprocessBinarizeCheck.IsEnabled = preprocessOn;
        _preprocessPerspectiveCheck.IsEnabled = preprocessOn;
    }

    private OcrImagePreprocessOptions ReadPreprocessOptionsFromUi() => new(
        _preprocessMasterToggle.IsOn,
        _preprocessTrimCheck.IsChecked == true,
        _preprocessDeskewCheck.IsChecked == true,
        _preprocessBinarizeCheck.IsChecked == true,
        _preprocessLongEdgeCheck.IsChecked == true,
        _preprocessDenoiseCheck.IsChecked == true,
        _preprocessClaheCheck.IsChecked == true,
        _preprocessPerspectiveCheck.IsChecked == true);

    private void SavePreprocessSettingsFromUi() => ReadPreprocessOptionsFromUi().ApplyToAppSettings();

    private static string BuildPreprocessFingerprint(byte[] src, OcrImagePreprocessOptions o) =>
        $"{src.Length}\u001f{o.Enable}\u001f{o.TrimMargins}\u001f{o.Deskew}\u001f{o.Binarize}\u001f{o.NormalizeLongEdge}\u001f{o.Denoise}\u001f{o.ContrastClahe}\u001f{o.PerspectiveCorrection}\u001f{LabImagePreprocessor.PipelineRevision}";

    private void PreprocessMasterToggle_Toggled(object sender, RoutedEventArgs e)
    {
        SetPreprocessSubOptionsInteractive(_preprocessMasterToggle.IsOn);
        if (_suppressPreprocessEvents)
        {
            return;
        }

        AppSettings.Current.OcrPreprocessEnabled = _preprocessMasterToggle.IsOn;
        SchedulePreprocessRebuild();
    }

    private void PreprocessSubOption_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressPreprocessEvents)
        {
            return;
        }

        SavePreprocessSettingsFromUi();
        SchedulePreprocessRebuild();
    }

    private void SchedulePreprocessRebuild()
    {
        if (_suppressPreprocessEvents)
        {
            return;
        }

        var dq = global::Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        if (dq is null)
        {
            return;
        }

        var src = _sourceImageBytes;
        if (src is null)
        {
            return;
        }

        var seq = ++_preprocessRebuildSeq;
        var opts = ReadPreprocessOptionsFromUi();
        SavePreprocessSettingsFromUi();

        _ = Task.Run(() =>
        {
            byte[] preview;
            try
            {
                preview = opts.HasWork ? OcrImagePreprocessor.PrepareForOcr(src, opts) : src;
            }
            catch
            {
                preview = src;
            }

            dq.TryEnqueue(() =>
            {
                if (seq != _preprocessRebuildSeq)
                {
                    return;
                }

                _cachedPreparedBytes = opts.HasWork ? preview : null;
                _preparedFingerprint = BuildPreprocessFingerprint(src, opts);
                _ = ApplyPreprocessedPreviewAsync(preview);
            });
        });
    }

    private async Task ApplyPreprocessedPreviewAsync(byte[] previewBytes)
    {
        await UpdatePreviewImage(previewBytes);
        InvalidateOverlayAfterPreprocessVisualChanged();
    }

    private void InvalidateOverlayAfterPreprocessVisualChanged()
    {
        if (_lastOcrLines is null)
        {
            return;
        }

        _lastOcrLines = null;
        _lastTextAngle = 0;
        _lastOcrPlainSnapshot = null;
        _lastOcrMarkdownSnapshot = null;
        ResultCanvas.Children.Clear();
        _overlayEditableTexts.Clear();
        InvoiceStructureButton.IsEnabled = false;
        TableStructureButton.IsEnabled = false;
        InvoiceStructureExpander.Visibility = Visibility.Collapsed;
        TableStructureExpander.Visibility = Visibility.Collapsed;
        RecognitionInfo.Text = AppResources.Get("Code_ImageOcr_PreprocessPreviewStale");
    }

    private async Task EnsurePreparedForOcrAsync()
    {
        if (_sourceImageBytes is null)
        {
            return;
        }

        var opts = ReadPreprocessOptionsFromUi();
        SavePreprocessSettingsFromUi();
        if (!opts.HasWork)
        {
            _cachedPreparedBytes = null;
            _preparedFingerprint = null;
            return;
        }

        var fp = BuildPreprocessFingerprint(_sourceImageBytes, opts);
        if (_cachedPreparedBytes is not null && fp == _preparedFingerprint)
        {
            return;
        }

        var src = _sourceImageBytes;
        _cachedPreparedBytes = await Task.Run(() => OcrImagePreprocessor.PrepareForOcr(src, opts));
        _preparedFingerprint = fp;
    }

    private byte[]? GetBytesForOcr()
    {
        if (_sourceImageBytes is null)
        {
            return null;
        }

        var o = ReadPreprocessOptionsFromUi();
        return o.HasWork ? (_cachedPreparedBytes ?? _sourceImageBytes) : _sourceImageBytes;
    }

    private void PreviewGrid_DragOver(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = AppResources.Get("Code_ImageOcr_DragDropCaption");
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
            RecognitionInfo.Text = AppResources.Format("Code_Format_Error", ex.Message);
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
            RecognitionInfo.Text = AppResources.Format("Code_Format_Error", ex.Message);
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
                await LoadImageFromBytesAsync(bytes, AppResources.Get("Code_ImageOcr_DisplayName_Clipboard"));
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
                RecognitionInfo.Text = AppResources.Get("Code_ImageOcr_ClipboardEmpty");
            }
        }
        catch (Exception ex)
        {
            RecognitionInfo.Text = AppResources.Format("Code_Format_Error", ex.Message);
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

        RecognitionInfo.Text = AppResources.Get("Code_ImageOcr_ScreenshotWorking");

        try
        {
            RecognitionInfo.Text = AppResources.Get("Code_ImageOcr_ScreenshotSelectRegion");
            var cropped = await ScreenshotCaptureCoordinator.CaptureRegionPngAsync();

            if (cropped is { Length: > 0 })
            {
                var regionName = AppResources.Get("Code_ImageOcr_DisplayName_Region");
                await LoadImageFromBytesAsync(cropped, regionName);
                await CopyPngBytesToClipboardAsync(cropped);
                RecognitionInfo.Text = AppResources.Format("Code_ImageOcr_LoadedRegionClipboard", regionName);
            }
            else
            {
                RecognitionInfo.Text = AppResources.Get("Code_ImageOcr_ScreenshotCancelled");
            }
        }
        catch (Exception ex)
        {
            RecognitionInfo.Text = AppResources.Format("Code_Format_ScreenshotFailed", ex.Message);
        }
        finally
        {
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
            _loadedSourcePath = file.Path;
            var bytes = await File.ReadAllBytesAsync(file.Path);
            await LoadImageFromBytesAsync(bytes, file.Name, keepLoadedSourcePath: true);
        }
        catch (Exception ex)
        {
            RecognitionInfo.Text = AppResources.Format("Code_Format_Error", ex.Message);
        }
    }

    private async Task LoadImageFromBytesAsync(byte[] bytes, string displayNameForStatus, bool keepLoadedSourcePath = false)
    {
        try
        {
            if (!keepLoadedSourcePath)
            {
                _loadedSourcePath = null;
            }

            _lastImageTitle = displayNameForStatus;
            _sourceImageBytes = bytes;
            _cachedPreparedBytes = null;
            _preparedFingerprint = null;
            await UpdatePreviewImage(_sourceImageBytes);
            SchedulePreprocessRebuild();

            EmptyState.Visibility = Visibility.Collapsed;
            PreviewZoomRoot.Visibility = Visibility.Visible;
            PreviewImage.Visibility = Visibility.Visible;
            ResultCanvas.Visibility = Visibility.Visible;
            PreviewImage.RenderTransform = null;
            _previewZoomScale = 1.0;
            ApplyPreviewZoom();
            ResultCanvas.Children.Clear();
            _lastOcrLines = null;
            _lastLayoutImageBytes = null;
            InvoiceStructureButton.IsEnabled = false;
            TableStructureButton.IsEnabled = false;
            InvoiceStructureExpander.Visibility = Visibility.Collapsed;
            TableStructureExpander.Visibility = Visibility.Collapsed;
            InvoiceStructureHintText.Visibility = Visibility.Collapsed;
            _overlayEditableTexts.Clear();
            ResultTextBox.Text = string.Empty;
            // 启用识别按钮（如果OCR组件就绪）
            RunOcrButton.IsEnabled = await CanRunOcrAsync();
            RecognitionInfo.Text = AppResources.Format("Code_Format_LoadedHint", displayNameForStatus);
        }
        catch (Exception ex)
        {
            RecognitionInfo.Text = AppResources.Format("Code_Format_Error", ex.Message);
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
        if (_sourceImageBytes == null)
        {
            RecognitionInfo.Text = AppResources.Get("Code_ImageOcr_PickImageFirst");
            return;
        }

        try
        {
            RunOcrButton.IsEnabled = false;
            LoadingOverlay.Visibility = Visibility.Visible;
            RecognitionInfo.Text = AppResources.Get("Code_ImageOcr_Recognizing");

            var ocrProviderId = OcrProviderIds.Parse(AppSettings.Current.DefaultOcrProviderId);

            // 检查umi-ocr模型是否就绪（paddle 或 rapid 任意一个就绪即可）
            if (ocrProviderId == OcrProviderId.UmiOcr)
            {
                var mgr = AiServices.Models;
                if (mgr is not null)
                {
                    var paddleReadiness = await mgr.GetReadinessAsync("umi-ocr-paddle", CancellationToken.None);
                    var rapidReadiness = await mgr.GetReadinessAsync("umi-ocr-rapid", CancellationToken.None);
                    if (paddleReadiness.Kind != ModelReadinessKind.Ready && rapidReadiness.Kind != ModelReadinessKind.Ready)
                    {
                        RecognitionInfo.Text = AppResources.Get("Code_ImageOcr_ModelNotReady");
                        await OcrEngineGate.RefreshAsync();
                        RunOcrButton.IsEnabled = true;
                        LoadingOverlay.Visibility = Visibility.Collapsed;
                        return;
                    }
                }
            }

            if (!App.OcrProviders.TryGet(ocrProviderId, out var provider))
            {
                RecognitionInfo.Text = AppResources.Get("Code_ImageOcr_ProviderNotRegistered");
                RunOcrButton.IsEnabled = true;
                return;
            }

            await EnsurePreparedForOcrAsync();
            if (ReadPreprocessOptionsFromUi().HasWork && _cachedPreparedBytes is not null)
            {
                await UpdatePreviewImage(_cachedPreparedBytes);
            }

            var bytesForOcr = GetBytesForOcr();
            if (bytesForOcr is null || bytesForOcr.Length == 0)
            {
                RecognitionInfo.Text = AppResources.Get("Code_ImageOcr_CannotPrepareImage");
                RunOcrButton.IsEnabled = true;
                LoadingOverlay.Visibility = Visibility.Collapsed;
                return;
            }
            // 将字节数组写入文件
            //File.WriteAllBytes("F:\\赵雄\\WorkData\\OCRTools\\aa.png", bytesForOcr);

            var startTime = DateTime.Now;
            var result = await provider.RecognizeAsync(new OcrRequest(bytesForOcr));
            var endTime = DateTime.Now;
            var duration = endTime - startTime;

            _lastLayoutImageBytes = bytesForOcr;
            using (var ms = new MemoryStream(bytesForOcr))
            using (var bmp = new Bitmap(ms))
            {
                _lastLayoutImageWidth = bmp.Width;
                _lastLayoutImageHeight = bmp.Height;
            }

            var canAiStructure = ocrProviderId == OcrProviderId.UmiOcr
                && result.Lines is { Count: > 0 };
            InvoiceStructureButton.IsEnabled = canAiStructure;
            TableStructureButton.IsEnabled = canAiStructure;
            InvoiceStructureHintText.Visibility = canAiStructure ? Visibility.Collapsed : Visibility.Visible;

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

            if (AppSettings.Current.HistoryEnabled && XamlRoot is not null)
            {
                var copy = AppSettings.Current.HistorySourceFilePolicy switch
                {
                    HistorySourceFilePolicy.Always => true,
                    HistorySourceFilePolicy.Never => false,
                    _ => await HistoryDialogs.AskSaveSourceCopyAsync(XamlRoot),
                };

                await OcrHistoryRecorder.TryRecordSingleImageAsync(
                    _lastImageTitle.Length > 0 ? _lastImageTitle : AppResources.Get("History_UntitledImage"),
                    ToolIds.ImageOcr,
                    OcrProviderIds.ToSettingsId(ocrProviderId),
                    provider.DisplayName,
                    result,
                    bytesForOcr,
                    _loadedSourcePath,
                    copy,
                    BuildHistoryEngineDetailJson());
            }

            RecognitionInfo.Text = AppResources.Format("Code_Format_RecognizeDone", duration.TotalSeconds, result.Lines?.Count ?? 0);
        }
        catch (Exception ex)
        {
            RecognitionInfo.Text = AppResources.Format("Code_Format_RecognizeError", ex.Message);
            _lastOcrPlainSnapshot = null;
            _lastOcrMarkdownSnapshot = null;
            _lastLayoutImageBytes = null;
            InvoiceStructureButton.IsEnabled = false;
            TableStructureButton.IsEnabled = false;
            InvoiceStructureHintText.Visibility = Visibility.Collapsed;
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
            RecognitionInfo.Text = AppResources.Get("Code_ImageOcr_Copied");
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
                    savePicker.FileTypeChoices.Add(AppResources.Get("Code_FileType_Markdown"), new[] { ".md" });
                    savePicker.FileTypeChoices.Add(AppResources.Get("Code_FileType_PlainText"), new[] { ".txt" });
                    savePicker.SuggestedFileName = "OCR_Result.md";
                }
                else
                {
                    savePicker.FileTypeChoices.Add(AppResources.Get("Code_FileType_PlainText"), new[] { ".txt" });
                    savePicker.FileTypeChoices.Add(AppResources.Get("Code_FileType_Markdown"), new[] { ".md" });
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
                    RecognitionInfo.Text = AppResources.Format("Code_Format_SavedTo", file.Path);
                }
            }
            catch (Exception ex)
            {
                RecognitionInfo.Text = AppResources.Format("Code_Format_SaveError", ex.Message);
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
        InvoiceStructureButton.IsEnabled = false;
        TableStructureButton.IsEnabled = false;
        InvoiceStructureExpander.Visibility = Visibility.Collapsed;
        TableStructureExpander.Visibility = Visibility.Collapsed;
        RecognitionInfo.Text = AppResources.Get("Code_ImageOcr_ResultCleared");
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
            Text = AppResources.Get("Code_ImageOcr_WordEditHint"),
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

                var conf = word.Confidence;
                var borderBrush = new SolidColorBrush(OcrConfidenceHelper.GetOverlayColor(conf));

                // 记录原始文本，供 Flyout 编辑时使用
                _overlayEditableTexts.Add(word.Text);

                var border = new Border
                {
                    Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                    BorderBrush = borderBrush,
                    BorderThickness = new Thickness(1)
                };

                ToolTipService.SetToolTip(border, AppResources.Format("Code_Format_WordTooltip", word.Text));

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

    private static List<OcrLineGeom> ToInvoiceLineGeoms(IReadOnlyList<OcrLine> lines)
    {
        var list = new List<OcrLineGeom>();
        foreach (var line in lines)
        {
            if (line.Words.Count == 0)
            {
                continue;
            }

            var minX = double.MaxValue;
            var minY = double.MaxValue;
            var maxX = double.MinValue;
            var maxY = double.MinValue;
            var any = false;
            foreach (var w in line.Words)
            {
                var r = w.BoundingRect;
                if (r.Width < 2 || r.Height < 2)
                {
                    continue;
                }

                any = true;
                if (r.X < minX)
                {
                    minX = r.X;
                }

                if (r.Y < minY)
                {
                    minY = r.Y;
                }

                if (r.X + r.Width > maxX)
                {
                    maxX = r.X + r.Width;
                }

                if (r.Y + r.Height > maxY)
                {
                    maxY = r.Y + r.Height;
                }
            }

            if (any)
            {
                list.Add(new OcrLineGeom(line.Text, (float)minX, (float)minY, (float)maxX, (float)maxY));
            }
        }

        return list;
    }

    private async void InvoiceStructureButton_Click(object sender, RoutedEventArgs e)
    {
        if (_lastLayoutImageBytes is null || _lastOcrLines is null || AiServices.Models is null)
        {
            return;
        }

        try
        {
            InvoiceStructureButton.IsEnabled = false;
            TableStructureButton.IsEnabled = false;
            RecognitionInfo.Text = AppResources.Get("Code_ImageOcr_InvoiceStructureRunning");
            await AiServices.Models.EnsureModelAsync("pp-layout-cdla", null, default).ConfigureAwait(true);
            var runner = AiServices.GetOrCreateLayoutCdlaRunner();
            var geoms = ToInvoiceLineGeoms(_lastOcrLines);
            var doc = InvoiceOcrPostProcess.Run(
                _lastLayoutImageBytes,
                _lastLayoutImageWidth,
                _lastLayoutImageHeight,
                geoms,
                runner);
            var payload = doc.Regions.Select(r => new
            {
                r.Label,
                r.Score,
                box = new { x1 = r.X1, y1 = r.Y1, x2 = r.X2, y2 = r.Y2 },
                r.MergedText,
            });
            var json = JsonSerializer.Serialize(
                payload,
                new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                });
            InvoiceStructureJsonTextBox.Text = json;
            InvoiceStructureExpander.Visibility = Visibility.Visible;
            InvoiceStructureExpander.IsExpanded = true;
            RecognitionInfo.Text = AppResources.Get("Code_ImageOcr_InvoiceStructureDone");
        }
        catch (Exception ex)
        {
            RecognitionInfo.Text = AppResources.Format("Code_ImageOcr_InvoiceStructureError", ex.Message);
        }
        finally
        {
            var can = OcrProviderIds.Parse(AppSettings.Current.DefaultOcrProviderId) == OcrProviderId.UmiOcr
                && _lastOcrLines is { Count: > 0 };
            InvoiceStructureButton.IsEnabled = can;
            TableStructureButton.IsEnabled = can;
        }
    }

    private static List<OcrLine> SortLinesReadingOrder(IReadOnlyList<OcrLine> lines) =>
        lines.OrderBy(line =>
        {
            if (line.Words is not { Count: > 0 })
            {
                return (0.0, 0.0);
            }

            var minY = line.Words.Min(w => w.BoundingRect.Y);
            var minX = line.Words.Min(w => w.BoundingRect.X);
            return (minY, minX);
        }).ToList();

    private async void TableStructureButton_Click(object sender, RoutedEventArgs e)
    {
        if (_lastLayoutImageBytes is null || _lastOcrLines is null || AiServices.Models is null)
        {
            return;
        }

        try
        {
            TableStructureButton.IsEnabled = false;
            RecognitionInfo.Text = AppResources.Get("Code_ImageOcr_TableStructureRunning");
            await AiServices.Models.EnsureModelAsync("pp-slanet-mobile-v2", null, default).ConfigureAwait(true);
            var runner = AiServices.GetOrCreateSlanetRunner();
            var decode = runner.RunDecode(_lastLayoutImageBytes);
            var wrapped = PpSlanetTableRunner.WrapStructureTags(decode.StructureTags);
            var sortedLines = SortLinesReadingOrder(_lastOcrLines);
            var geoms = ToInvoiceLineGeoms(sortedLines);
            var dtBoxes = geoms.Select(g => (g.X1, g.Y1, g.X2, g.Y2)).ToList();
            var recTexts = sortedLines.Select(l => l.Text.Trim()).ToList();
            var html = PaddleTableHtmlBuilder.BuildHtml(
                wrapped,
                decode.CellBboxes,
                decode.ClosingTdPredIndices,
                dtBoxes,
                recTexts);
            TableStructureHtmlTextBox.Text = html;
            TableStructureExpander.Visibility = Visibility.Visible;
            TableStructureExpander.IsExpanded = true;
            RecognitionInfo.Text = AppResources.Get("Code_ImageOcr_TableStructureDone");
        }
        catch (Exception ex)
        {
            RecognitionInfo.Text = AppResources.Format("Code_ImageOcr_TableStructureError", ex.Message);
        }
        finally
        {
            var can = OcrProviderIds.Parse(AppSettings.Current.DefaultOcrProviderId) == OcrProviderId.UmiOcr
                && _lastOcrLines is { Count: > 0 };
            InvoiceStructureButton.IsEnabled = can;
            TableStructureButton.IsEnabled = can;
        }
    }

    private void OpenInEditorButton_Click(object sender, RoutedEventArgs e)
    {
        var text = ResultTextBox.Text ?? string.Empty;
        var args = new OCRTools_App.Models.RichTextEditorArgs
        {
            Title = _lastImageTitle,
            InitialText = text,
        };
        var editorWindow = new OCRTools_App.Windows.RichTextEditorWindow(args);
        editorWindow.Activate();
    }
}

