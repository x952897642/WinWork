using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using OCRTools.Data.Ocr;
using OCRTools.OcrProviders;
using OCRTools_App.Models;
using OCRTools_App.Pages.Tools;
using OCRTools_App.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace OCRTools_App.Pages;

public sealed class HistoryOperationViewModel
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string DateText { get; init; }
    public required string StatusText { get; init; }
    public required string FileCountText { get; init; }
    public required string IconGlyph { get; init; }
    public required Brush IconBackground { get; init; }
    public required Brush IconForeground { get; init; }
    public required Brush StatusBadgeBackground { get; init; }
    public required Brush StatusBadgeForeground { get; init; }
}

public sealed class HistoryFileViewModel
{
    public required string Id { get; init; }
    public required string DisplayName { get; init; }
    public required string StatusText { get; init; }
    public required string RawStatus { get; init; }
    public required Brush StatusIndicatorBackground { get; init; }
    public required Brush StatusIndicatorForeground { get; init; }
    public required string StatusIconGlyph { get; init; }
}

public sealed partial class HistoryPage : Page
{
    private OcrOperationDetail? _currentDetail;

    public HistoryPage()
    {
        InitializeComponent();
        // 勿在 XAML 里订阅 Tool/Provider 的 SelectionChanged：初始化 IsSelected 时会先于后续控件赋值触发，导致 ProviderFilterCombo 仍为 null。
        Loaded += HistoryPage_Loaded;
    }

    private void HistoryPage_Loaded(object sender, RoutedEventArgs e)
    {
        Loaded -= HistoryPage_Loaded;
        ToolFilterCombo.SelectionChanged += ToolFilterCombo_SelectionChanged;
        ProviderFilterCombo.SelectionChanged += ProviderFilterCombo_SelectionChanged;
        SearchTextBox.TextChanged += (_, _) => _ = RefreshListAsync();
        FilesExpanderHeader.Text = AppResources.Format("History_FilesExpanderFmt", 0);
        _ = RefreshListAsync();
    }

    private async Task RefreshListAsync()
    {
        var repo = AppDataSession.HistoryRepository;
        if (repo is null)
        {
            return;
        }

        try
        {
            var toolTag = (ToolFilterCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? string.Empty;
            var provTag = (ProviderFilterCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? string.Empty;
            var q = new OcrHistoryQuery
            {
                Keyword = string.IsNullOrWhiteSpace(SearchTextBox.Text) ? null : SearchTextBox.Text.Trim(),
                ToolId = string.IsNullOrEmpty(toolTag) ? null : toolTag,
                ProviderId = string.IsNullOrEmpty(provTag) ? null : provTag,
                Offset = 0,
                Limit = 200,
            };

            var rows = await repo.ListOperationsAsync(q).ConfigureAwait(true);
            var vms = rows.Select(r => CreateViewModel(r)).ToList();

            OperationListView.ItemsSource = vms;
            EmptyHintPanel.Visibility = vms.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            // 如果列表为空或当前选中项已被过滤掉，显示未选中状态
            if (vms.Count == 0)
            {
                ShowNoSelection();
            }
        }
        catch (Exception ex)
        {
            EmptyHintPanel.Visibility = Visibility.Visible;
        }
    }

    private static HistoryOperationViewModel CreateViewModel(OcrOperationListRow r)
    {
        var (iconGlyph, iconBg, iconFg) = GetToolIcon(r.ToolId);
        var (statusText, statusBg, statusFg) = GetStatusColors(r);
        var dt = DateTimeOffset.FromUnixTimeMilliseconds(r.CreatedAtUnixMs).ToLocalTime();
        var dateStr = dt.ToString("MM-dd HH:mm", CultureInfo.CurrentCulture);

        return new HistoryOperationViewModel
        {
            Id = r.Id,
            Title = r.Title,
            DateText = dateStr,
            StatusText = statusText,
            FileCountText = r.FileCount > 1 ? $"{r.FileCount} 项" : "",
            IconGlyph = iconGlyph,
            IconBackground = iconBg,
            IconForeground = iconFg,
            StatusBadgeBackground = statusBg,
            StatusBadgeForeground = statusFg,
        };
    }

    private static (string glyph, Brush bg, Brush fg) GetToolIcon(string toolId)
    {
        var brushGreen = new SolidColorBrush(Microsoft.UI.Colors.ForestGreen);
        var brushBlue = new SolidColorBrush(Microsoft.UI.Colors.DodgerBlue);
        var brushPurple = new SolidColorBrush(Microsoft.UI.Colors.MediumPurple);
        var brushOrange = new SolidColorBrush(Microsoft.UI.Colors.Orange);
        var brushTeal = new SolidColorBrush(Microsoft.UI.Colors.Teal);
        var brushGray = new SolidColorBrush(Microsoft.UI.Colors.Gray);
        var brushDark = new SolidColorBrush(Microsoft.UI.Colors.DarkSlateGray);

        return toolId switch
        {
            ToolIds.ImageOcr => ("\uE7C3", brushBlue, brushBlue),      // Photo
            ToolIds.BatchOcr => ("\uE8A9", brushBlue, brushBlue),      // Folder
            ToolIds.InvoiceBatchOcr => ("\uE7BF", brushGreen, brushGreen), // Receipt
            ToolIds.PdfMerge => ("\uE8A5", brushOrange, brushOrange),  // Combine
            ToolIds.PdfSplit => ("\uE8AB", brushOrange, brushOrange),  // Split
            ToolIds.PdfToImage => ("\uE7C3", brushOrange, brushOrange), // Photo
            ToolIds.PdfCompress => ("\uE7B8", brushOrange, brushOrange), // Zip
            ToolIds.ImageToPdf => ("\uEA90", brushTeal, brushTeal),   // PDF
            ToolIds.BgRemoval => ("\uE7C5", brushPurple, brushPurple), // Crop
            ToolIds.PdfToSearchable => ("\uE773", brushTeal, brushTeal), // Document
            _ => ("\uE8A9", brushGray, brushDark),
        };
    }

    private static (string text, Brush bg, Brush fg) GetStatusColors(OcrOperationListRow r)
    {
        var successBrush = new SolidColorBrush(Microsoft.UI.Colors.ForestGreen);
        var partialBrush = new SolidColorBrush(Microsoft.UI.Colors.Orange);
        var failBrush = new SolidColorBrush(Microsoft.UI.Colors.Crimson);
        var whiteBrush = new SolidColorBrush(Microsoft.UI.Colors.White);

        if (r.FailedCount == 0 && r.SuccessCount == r.FileCount && r.FileCount > 0)
        {
            return ("全部完成", successBrush, whiteBrush);
        }
        if (r.SuccessCount == 0)
        {
            return ("处理失败", failBrush, whiteBrush);
        }
        if (r.SuccessCount < r.FileCount)
        {
            return ($"完成 {r.SuccessCount}/{r.FileCount}", partialBrush, whiteBrush);
        }
        return ("处理中", partialBrush, whiteBrush);
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e) => await RefreshListAsync();

    private async void ToolFilterCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => await RefreshListAsync();

    private async void ProviderFilterCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => await RefreshListAsync();

    private async void OperationListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _currentDetail = null;
        DetailTitleText.Text = string.Empty;
        DetailMetaText.Text = string.Empty;
        DetailPreviewText.Text = string.Empty;
        FileListView.ItemsSource = null;
        FilesExpander.IsExpanded = false;
        FilesExpander.Visibility = Visibility.Collapsed;

        // 更新面板显示状态
        if (OperationListView.SelectedItem is not HistoryOperationViewModel vm)
        {
            ShowNoSelection();
            return;
        }

        // 显示详情内容，隐藏未选中面板
        NoSelectionPanel.Visibility = Visibility.Collapsed;
        DetailContentPanel.Visibility = Visibility.Visible;

        // 更新详情头部图标
        var (iconGlyph, iconBg, _) = GetToolIcon(_currentDetail?.Operation.ToolId ?? "");
        DetailIcon.Glyph = iconGlyph;
        DetailIcon.Foreground = iconBg;
        DetailIconBackground.Background = iconBg;

        // 更新继续按钮可用状态
        ContinueButton.IsEnabled = false;
        DeleteRecordButton.IsEnabled = false;

        var repo = AppDataSession.HistoryRepository;
        if (repo is null)
        {
            return;
        }

        try
        {
            var detail = await repo.GetOperationWithFilesAsync(vm.Id).ConfigureAwait(true);
            if (detail is null)
            {
                return;
            }

            _currentDetail = detail;

            // 更新图标
            var (toolGlyph, toolBg, _) = GetToolIcon(detail.Operation.ToolId);
            DetailIcon.Glyph = toolGlyph;
            DetailIcon.Foreground = toolBg;
            DetailIconBackground.Background = toolBg;

            DetailTitleText.Text = detail.Operation.Title;
            DetailMetaText.Text = FormatSubtitle(detail.Operation);
            DetailPreviewText.Text = string.IsNullOrWhiteSpace(detail.Operation.SummaryPlain)
                ? "暂无识别内容"
                : detail.Operation.SummaryPlain;

            var fvm = detail.Files.Select(f =>
            {
                var (bg, fg, icon) = GetFileStatusVisuals(f.Status);
                return new HistoryFileViewModel
                {
                    Id = f.Id,
                    DisplayName = f.DisplayName,
                    RawStatus = f.Status,
                    StatusText = MapFileStatus(f.Status),
                    StatusIndicatorBackground = bg,
                    StatusIndicatorForeground = fg,
                    StatusIconGlyph = icon,
                };
            }).ToList();

            FileListView.ItemsSource = fvm;
            FilesExpander.Visibility = fvm.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            FilesExpanderHeader.Text = AppResources.Format("History_FilesExpanderFmt", fvm.Count);
            FilesExpander.IsExpanded = false;

            DeleteRecordButton.IsEnabled = true;

            // 启用继续按钮（支持批量抠图、PDF分割、PDF压缩、票据识别等可恢复操作）
            var canContinue = !string.IsNullOrEmpty(_currentDetail?.Operation.ToolId) &&
                (_currentDetail.Operation.ToolId == ToolIds.BgRemoval ||
                 _currentDetail.Operation.ToolId == ToolIds.PdfSplit ||
                 _currentDetail.Operation.ToolId == ToolIds.PdfCompress ||
                 _currentDetail.Operation.ToolId == ToolIds.InvoiceBatchOcr);
            ContinueButton.IsEnabled = canContinue;
        }
        catch
        {
            // ignore
        }
    }

    private void ShowNoSelection()
    {
        NoSelectionPanel.Visibility = Visibility.Visible;
        DetailContentPanel.Visibility = Visibility.Collapsed;
    }

    private static (Brush bg, Brush fg, string icon) GetFileStatusVisuals(string status)
    {
        var successBg = new SolidColorBrush(Microsoft.UI.Colors.ForestGreen);
        var failBg = new SolidColorBrush(Microsoft.UI.Colors.Crimson);
        var pendingBg = new SolidColorBrush(Microsoft.UI.Colors.Gray);
        var whiteFg = new SolidColorBrush(Microsoft.UI.Colors.White);

        return status switch
        {
            OcrFileStatus.Succeeded => (successBg, whiteFg, "\uE73E"),  // CheckMark
            OcrFileStatus.Failed => (failBg, whiteFg, "\uE711"),          // Error
            OcrFileStatus.Cancelled => (pendingBg, whiteFg, "\uE711"),    // Error
            _ => (pendingBg, whiteFg, "\uE768"),                         // Clock
        };
    }

    private static string MapFileStatus(string s) =>
        s switch
        {
            OcrFileStatus.Succeeded => AppResources.Get("BatchStatus_Succeeded"),
            OcrFileStatus.Failed => AppResources.Get("BatchStatus_Failed"),
            OcrFileStatus.Cancelled => AppResources.Get("BatchStatus_Cancelled"),
            _ => s,
        };

    private static string FormatSubtitle(OcrOperationListRow op)
    {
        var dt = DateTimeOffset.FromUnixTimeMilliseconds(op.CreatedAtUnixMs).ToLocalTime();
        var dateStr = dt.ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture);
        var provider = HistoryUiStrings.LocalizeProviderSubtitle(op);
        return $"{dateStr} · {provider}";
    }

    private async void OpenInToolButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentDetail is null || Frame is null)
        {
            return;
        }

        if (string.Equals(_currentDetail.Operation.ToolId, ToolIds.BatchOcr, StringComparison.Ordinal))
        {
            Frame.Navigate(typeof(BatchImageOcrPage), new HistoryBatchRestoreArgs
            {
                OperationId = _currentDetail.Operation.Id,
            });
            return;
        }

        if (string.Equals(_currentDetail.Operation.ToolId, ToolIds.InvoiceBatchOcr, StringComparison.Ordinal))
        {
            Frame.Navigate(typeof(InvoiceBatchOcrPage), new HistoryBatchRestoreArgs
            {
                OperationId = _currentDetail.Operation.Id,
            });
            return;
        }

        if (string.Equals(_currentDetail.Operation.ToolId, ToolIds.PdfMerge, StringComparison.Ordinal))
        {
            // 检查是否至少有一个文件可以恢复
            bool canRestore = _currentDetail.Files.Any(f =>
                (!string.IsNullOrEmpty(f.SourceStoredRelativePath) &&
                 File.Exists(AppDataSession.AbsolutePathFromRelative(f.SourceStoredRelativePath)))
                ||
                (!string.IsNullOrEmpty(f.SourceOriginalPath) &&
                 File.Exists(f.SourceOriginalPath)));

            if (!canRestore)
            {
                var dialog = new ContentDialog
                {
                    Title = AppResources.Get("History_CannotReopenTitle"),
                    Content = AppResources.Get("History_CannotReopenPdfMergeBody"),
                    CloseButtonText = AppResources.Get("History_DialogOk"),
                    XamlRoot = XamlRoot!,
                };
                await dialog.ShowAsyncTask();
                return;
            }

            Frame.Navigate(typeof(PdfMergePage), new HistoryBatchRestoreArgs
            {
                OperationId = _currentDetail.Operation.Id,
            });
            return;
        }

        if (string.Equals(_currentDetail.Operation.ToolId, ToolIds.PdfToImage, StringComparison.Ordinal))
        {
            bool canRestore = _currentDetail.Files.Any(f =>
                (!string.IsNullOrEmpty(f.SourceStoredRelativePath) &&
                 File.Exists(AppDataSession.AbsolutePathFromRelative(f.SourceStoredRelativePath)))
                ||
                (!string.IsNullOrEmpty(f.SourceOriginalPath) &&
                 File.Exists(f.SourceOriginalPath)));

            if (!canRestore)
            {
                var dialog = new ContentDialog
                {
                    Title = AppResources.Get("History_CannotReopenTitle"),
                    Content = AppResources.Get("History_CannotReopenPdfToImageBody"),
                    CloseButtonText = AppResources.Get("History_DialogOk"),
                    XamlRoot = XamlRoot!,
                };
                await dialog.ShowAsyncTask();
                return;
            }

            Frame.Navigate(typeof(PdfToImagePage), new HistoryBatchRestoreArgs
            {
                OperationId = _currentDetail.Operation.Id,
            });
            return;
        }

        if (string.Equals(_currentDetail.Operation.ToolId, ToolIds.BgRemoval, StringComparison.Ordinal))
        {
            bool canRestore = _currentDetail.Files.Any(f =>
                (!string.IsNullOrEmpty(f.SourceStoredRelativePath) &&
                 File.Exists(AppDataSession.AbsolutePathFromRelative(f.SourceStoredRelativePath)))
                ||
                (!string.IsNullOrEmpty(f.SourceOriginalPath) &&
                 File.Exists(f.SourceOriginalPath)));

            if (!canRestore)
            {
                var dialog = new ContentDialog
                {
                    Title = AppResources.Get("History_CannotReopenTitle"),
                    Content = AppResources.Get("History_CannotReopenBgRemoveBody"),
                    CloseButtonText = AppResources.Get("History_DialogOk"),
                    XamlRoot = XamlRoot!,
                };
                await dialog.ShowAsyncTask();
                return;
            }

            Frame.Navigate(typeof(BatchBgRemovePage), new HistoryBatchRestoreArgs
            {
                OperationId = _currentDetail.Operation.Id,
            });
            return;
        }

        if (string.Equals(_currentDetail.Operation.ToolId, ToolIds.PdfSplit, StringComparison.Ordinal))
        {
            bool canRestore = _currentDetail.Files.Any(f =>
                (!string.IsNullOrEmpty(f.SourceStoredRelativePath) &&
                 File.Exists(AppDataSession.AbsolutePathFromRelative(f.SourceStoredRelativePath)))
                ||
                (!string.IsNullOrEmpty(f.SourceOriginalPath) &&
                 File.Exists(f.SourceOriginalPath)));

            if (!canRestore)
            {
                var dialog = new ContentDialog
                {
                    Title = AppResources.Get("History_CannotReopenTitle"),
                    Content = "源文件不存在，无法重新打开此操作",
                    CloseButtonText = AppResources.Get("History_DialogOk"),
                    XamlRoot = XamlRoot!,
                };
                await dialog.ShowAsyncTask();
                return;
            }

            Frame.Navigate(typeof(PdfSplitPage), new HistoryBatchRestoreArgs
            {
                OperationId = _currentDetail.Operation.Id,
            });
            return;
        }

        if (string.Equals(_currentDetail.Operation.ToolId, ToolIds.PdfCompress, StringComparison.Ordinal))
        {
            bool canRestore = _currentDetail.Files.Any(f =>
                (!string.IsNullOrEmpty(f.SourceStoredRelativePath) &&
                 File.Exists(AppDataSession.AbsolutePathFromRelative(f.SourceStoredRelativePath)))
                ||
                (!string.IsNullOrEmpty(f.SourceOriginalPath) &&
                 File.Exists(f.SourceOriginalPath)));

            if (!canRestore)
            {
                var dialog = new ContentDialog
                {
                    Title = AppResources.Get("History_CannotReopenTitle"),
                    Content = "源文件不存在，无法重新打开此操作",
                    CloseButtonText = AppResources.Get("History_DialogOk"),
                    XamlRoot = XamlRoot!,
                };
                await dialog.ShowAsyncTask();
                return;
            }

            Frame.Navigate(typeof(PdfCompressPage), new HistoryBatchRestoreArgs
            {
                OperationId = _currentDetail.Operation.Id,
            });
            return;
        }

        if (string.Equals(_currentDetail.Operation.ToolId, ToolIds.ImageToPdf, StringComparison.Ordinal))
        {
            bool canRestore = _currentDetail.Files.Any(f =>
                (!string.IsNullOrEmpty(f.SourceStoredRelativePath) &&
                 File.Exists(AppDataSession.AbsolutePathFromRelative(f.SourceStoredRelativePath)))
                ||
                (!string.IsNullOrEmpty(f.SourceOriginalPath) &&
                 File.Exists(f.SourceOriginalPath)));

            if (!canRestore)
            {
                var dialog = new ContentDialog
                {
                    Title = AppResources.Get("History_CannotReopenTitle"),
                    Content = "源文件不存在，无法重新打开此操作",
                    CloseButtonText = AppResources.Get("History_DialogOk"),
                    XamlRoot = XamlRoot!,
                };
                await dialog.ShowAsyncTask();
                return;
            }

            Frame.Navigate(typeof(ImageToPdfPage), new HistoryBatchRestoreArgs
            {
                OperationId = _currentDetail.Operation.Id,
            });
            return;
        }

        string? fileId = null;
        if (FileListView.SelectedItem is HistoryFileViewModel sel)
        {
            fileId = sel.Id;
        }
        else
        {
            var firstOk = _currentDetail.Files.FirstOrDefault(f => f.Status == OcrFileStatus.Succeeded)
                ?? _currentDetail.Files.FirstOrDefault();
            fileId = firstOk?.Id;
        }

        if (fileId is null)
        {
            return;
        }

        Frame.Navigate(typeof(ImageOcrToolPage), new HistoryRestoreArgs
        {
            OperationId = _currentDetail.Operation.Id,
            FileId = fileId,
        });
    }

    private async void ExportWordButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentDetail is null)
        {
            return;
        }

        var sections = new List<(string Title, OcrResult Result)>();
        foreach (var f in _currentDetail.Files.OrderBy(x => x.SortOrder))
        {
            if (f.Status != OcrFileStatus.Succeeded || string.IsNullOrEmpty(f.ResultJson))
            {
                continue;
            }

            var pid = OcrProviderIds.Parse(_currentDetail.Operation.ProviderId);
            var result = OcrPersistMapper.FromResultJson(f.ResultJson, pid);
            sections.Add((f.DisplayName, result));
        }

        if (sections.Count == 0)
        {
            return;
        }

        try
        {
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);
            var savePicker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = AppResources.Format("History_ExportSuggestedFileName", stamp),
            };
            savePicker.FileTypeChoices.Add(AppResources.Get("Code_FileType_Word"), new[] { ".docx" });

            if (App.MainWindowInstance is not null)
            {
                var hwnd = WindowNative.GetWindowHandle(App.MainWindowInstance);
                InitializeWithWindow.Initialize(savePicker, hwnd);
            }

            var file = await savePicker.PickSaveFileAsync();
            if (file is null)
            {
                return;
            }

            await using var stream = await file.OpenStreamForWriteAsync();
            stream.SetLength(0);
            BatchWordDocumentExporter.Export(sections, stream);
        }
        catch (Exception ex)
        {
            var d = new ContentDialog
            {
                Title = AppResources.Get("Code_Format_BatchExportFailed"),
                Content = ex.Message,
                CloseButtonText = AppResources.Get("History_DialogOk"),
                XamlRoot = XamlRoot!,
            };
            await d.ShowAsyncTask();
        }
    }

    private void CopyTextButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentDetail is null || string.IsNullOrWhiteSpace(_currentDetail.Operation.SummaryPlain))
        {
            return;
        }

        var p = new DataPackage();
        p.SetText(_currentDetail.Operation.SummaryPlain);
        Clipboard.SetContent(p);
    }

    private async void DeleteRecordButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentDetail is null)
        {
            return;
        }

        var confirm = new ContentDialog
        {
            Title = AppResources.Get("History_DeleteDialogTitle"),
            Content = AppResources.Format("History_DeleteDialogBody", _currentDetail.Operation.Title),
            PrimaryButtonText = AppResources.Get("History_DeleteDialogPrimary"),
            CloseButtonText = AppResources.Get("HistoryDialogCancel"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot!,
        };

        var r = await confirm.ShowAsyncTask();
        if (r != ContentDialogResult.Primary)
        {
            return;
        }

        var id = _currentDetail.Operation.Id;
        await OcrHistoryRecorder.DeleteOperationWithFilesAsync(id);
        await RefreshListAsync();
        OperationListView.SelectedItem = null;
        _currentDetail = null;
    }

    private void NewTaskButton_Click(object sender, RoutedEventArgs e)
    {
        // 导航到主页以创建新任务
        if (Frame?.Parent is NavigationView navView)
        {
            navView.SelectedItem = navView.MenuItems.FirstOrDefault(x => x is NavigationViewItem { Tag: "home" });
        }
    }
}
