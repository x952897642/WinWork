using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml;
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
    public required string Subtitle { get; init; }
}

public sealed class HistoryFileViewModel
{
    public required string Id { get; init; }
    public required string DisplayName { get; init; }
    public required string StatusText { get; init; }
    public required string RawStatus { get; init; }
}

public sealed partial class HistoryPage : Page
{
    private OcrOperationDetail? _currentDetail;

    public HistoryPage()
    {
        InitializeComponent();
        // 勿在 XAML 里订阅 Tool 的 SelectionChanged：初始化 IsSelected 时会先于后续控件赋值触发。
        Loaded += HistoryPage_Loaded;
    }

    private void HistoryPage_Loaded(object sender, RoutedEventArgs e)
    {
        Loaded -= HistoryPage_Loaded;
        ToolFilterCombo.SelectionChanged += ToolFilterCombo_SelectionChanged;
        SearchTextBox.TextChanged += (_, _) => _ = RefreshListAsync();
        OpenInToolButton.Label = AppResources.Get("History_OpenToolSingle");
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
            var q = new OcrHistoryQuery
            {
                Keyword = string.IsNullOrWhiteSpace(SearchTextBox.Text) ? null : SearchTextBox.Text.Trim(),
                ToolId = string.IsNullOrEmpty(toolTag) ? null : toolTag,
                Offset = 0,
                Limit = 200,
            };

            var rows = await repo.ListOperationsAsync(q).ConfigureAwait(true);
            var vms = rows.Select(r => new HistoryOperationViewModel
            {
                Id = r.Id,
                Title = r.Title,
                Subtitle = FormatSubtitle(r),
            }).ToList();

            OperationListView.ItemsSource = vms;
            EmptyHintText.Visibility = vms.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            EmptyHintText.Visibility = Visibility.Visible;
            EmptyHintText.Text = AppResources.Format("History_LoadFailed", ex.Message);
        }
    }

    private static string FormatSubtitle(OcrOperationListRow r)
    {
        var dt = DateTimeOffset.FromUnixTimeMilliseconds(r.CreatedAtUnixMs).ToLocalTime();
        var dateStr = dt.ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture);
        return AppResources.Format(
            "History_ListRowSubtitleFmt",
            dateStr,
            HistoryUiStrings.LocalizeProviderSubtitle(r),
            r.SuccessCount,
            r.FileCount);
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e) => await RefreshListAsync();

    private async void ToolFilterCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => await RefreshListAsync();

    private async void OperationListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _currentDetail = null;
        DetailTitleText.Text = string.Empty;
        DetailMetaText.Text = string.Empty;
        DetailPreviewText.Text = string.Empty;
        FileListView.ItemsSource = null;
        FilesExpander.IsExpanded = false;
        FilesExpander.Visibility = Visibility.Collapsed;
        OpenInToolButton.IsEnabled = false;
        ExportWordButton.IsEnabled = false;
        CopyTextButton.IsEnabled = false;
        DeleteRecordButton.IsEnabled = false;

        if (OperationListView.SelectedItem is not HistoryOperationViewModel vm)
        {
            return;
        }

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
            DetailTitleText.Text = detail.Operation.Title;
            DetailMetaText.Text = FormatSubtitle(detail.Operation);
            DetailPreviewText.Text = detail.Operation.SummaryPlain;

            var fvm = detail.Files.Select(f => new HistoryFileViewModel
            {
                Id = f.Id,
                DisplayName = f.DisplayName,
                RawStatus = f.Status,
                StatusText = MapFileStatus(f.Status),
            }).ToList();

            FileListView.ItemsSource = fvm;
            FilesExpander.Visibility = fvm.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            FilesExpanderHeader.Text = AppResources.Format("History_FilesExpanderFmt", fvm.Count);
            FilesExpander.IsExpanded = false;

            // 统一显示"重新打开"
            OpenInToolButton.IsEnabled = fvm.Count > 0;
            OpenInToolButton.Label = AppResources.Get("History_ReopenLabel");

            ExportWordButton.IsEnabled = detail.Files.Any(f => f.Status == OcrFileStatus.Succeeded && !string.IsNullOrEmpty(f.ResultJson));
            CopyTextButton.IsEnabled = !string.IsNullOrWhiteSpace(detail.Operation.SummaryPlain);
            DeleteRecordButton.IsEnabled = true;
        }
        catch
        {
            // ignore
        }
    }

    private static string MapFileStatus(string s) =>
        s switch
        {
            OcrFileStatus.Succeeded => AppResources.Get("BatchStatus_Succeeded"),
            OcrFileStatus.Failed => AppResources.Get("BatchStatus_Failed"),
            OcrFileStatus.Cancelled => AppResources.Get("BatchStatus_Cancelled"),
            _ => s,
        };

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

        if (string.Equals(_currentDetail.Operation.ToolId, ToolIds.PdfToSearchable, StringComparison.Ordinal))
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

            Frame.Navigate(typeof(PdfToSearchablePage), new HistoryBatchRestoreArgs
            {
                OperationId = _currentDetail.Operation.Id,
            });
            return;
        }

        if (string.Equals(_currentDetail.Operation.ToolId, ToolIds.PrivacyRedaction, StringComparison.Ordinal))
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

            Frame.Navigate(typeof(PrivacyRedactionPage), new HistoryBatchRestoreArgs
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
}
