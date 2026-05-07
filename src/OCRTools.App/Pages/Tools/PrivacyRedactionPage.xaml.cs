using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using OCRTools.Ai;
using OCRTools.Data.Ocr;
using OCRTools.OcrProviders;
using OCRTools_App.Models;
using OCRTools_App.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace OCRTools_App.Pages.Tools;

public sealed partial class PrivacyRedactionPage : Page
{
    private readonly ObservableCollection<PrivacyRedactionItem> _items = new();
    private readonly PrivacyRedactionService _redactionService = new();
    private CancellationTokenSource? _redactCts;
    private bool _isRedacting;
    private string? _outputFolder;

    private string CurrentOcrEngineModelId => GetOcrEngineModelId();

    private string GetOcrEngineModelId()
    {
        var providerId = OcrProviderIds.Parse(AppSettings.Current.DefaultOcrProviderId);
        if (providerId != OcrProviderId.UmiOcr)
            return null;

        var mgr = AiServices.Models;
        if (mgr is not null)
        {
            if (mgr.GetResolvedModelPath("umi-ocr-paddle") is not null)
                return "umi-ocr-paddle";
            if (mgr.GetResolvedModelPath("umi-ocr-rapid") is not null)
                return "umi-ocr-rapid";
        }

        return "umi-ocr-paddle";
    }

    public PrivacyRedactionPage()
    {
        InitializeComponent();
        ItemList.ItemsSource = _items;
        _items.CollectionChanged += (_, _) => UpdateStats();

        // 初始化脱敏选项
        RedactionOptionsItemsControl.ItemsSource = PrivacyRedactionService.GetAllRedactionOptions();

        // 设置拖放事件
        ItemList.Drop += ItemList_Drop;
        ItemList.DragOver += ItemList_DragOver;

        Loaded += PrivacyRedactionPage_Loaded;
        UpdateStats();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Loaded += PrivacyRedactionPage_Loaded;
        if (e.Parameter is HistoryBatchRestoreArgs hb)
        {
            _ = RestoreFromHistoryAsync(hb.OperationId);
        }
    }

    private async void PrivacyRedactionPage_Loaded(object sender, RoutedEventArgs e)
    {
        Loaded -= PrivacyRedactionPage_Loaded;
        // 初始化OCR引擎门禁
        OcrEngineGate.RequiredModelId = CurrentOcrEngineModelId;
        await OcrEngineGate.RefreshAsync();
    }

    private void UpdateStats()
    {
        var count = _items.Count;
        var totalSize = _items.Sum(i => i.FileSize);

        StatsTextBlock.Text = count == 0
            ? AppResources.Get("Code_PrivacyRedaction_FileListHeader")
            : AppResources.Format("Code_PrivacyRedaction_FilesCountFmt", count, FormatFileSize(totalSize));

        // 更新占位符显示
        PlaceholderText.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ItemList.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;

        // 更新按钮状态
        RedactButton.IsEnabled = count > 0 && !_isRedacting && _items.Any(i => i.IsPending);
        ClearAllButton.IsEnabled = count > 0 && !_isRedacting;
        AddFilesButton.IsEnabled = !_isRedacting;
    }

    private static string FormatFileSize(long bytes)
    {
        const long KB = 1024;
        const long MB = KB * 1024;
        const long GB = MB * 1024;

        if (bytes >= GB) return $"{bytes / (double)GB:F2} GB";
        if (bytes >= MB) return $"{bytes / (double)MB:F1} MB";
        if (bytes >= KB) return $"{bytes / (double)KB:F0} KB";
        return $"{bytes} B";
    }

    #region 文件操作

    private async void AddFilesButton_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        picker.ViewMode = PickerViewMode.List;
        picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
        picker.FileTypeFilter.Add(".pdf");
        picker.FileTypeFilter.Add(".jpg");
        picker.FileTypeFilter.Add(".jpeg");
        picker.FileTypeFilter.Add(".png");
        picker.FileTypeFilter.Add(".bmp");

        var hwnd = WindowNative.GetWindowHandle(App.MainWindowInstance);
        InitializeWithWindow.Initialize(picker, hwnd);

        var files = await picker.PickMultipleFilesAsync();
        if (files?.Count > 0)
        {
            await AddFilesAsync(files);
        }
    }

    private async Task AddFilesAsync(IEnumerable<StorageFile> files)
    {
        foreach (var file in files)
        {
            // 检查是否已存在
            if (_items.Any(i => i.FilePath.Equals(file.Path, StringComparison.OrdinalIgnoreCase)))
                continue;

            var props = await file.GetBasicPropertiesAsync();
            var item = new PrivacyRedactionItem
            {
                FilePath = file.Path,
                FileSize = (long)props.Size
            };

            _items.Add(item);
        }

        UpdateStats();
    }

    private void ClearAllButton_Click(object sender, RoutedEventArgs e)
    {
        _items.Clear();
        UpdateStats();
    }

    private void RemoveItemButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string filePath)
        {
            var item = _items.FirstOrDefault(i => i.FilePath == filePath);
            if (item != null)
            {
                _items.Remove(item);
                UpdateStats();
            }
        }
    }

    private void ItemList_DragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = AppResources.Get("Code_PrivacyRedaction_DropCaption");
        }
    }

    private async void ItemList_Drop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems))
            return;

        var items = await e.DataView.GetStorageItemsAsync();
        var supportedFiles = items.OfType<StorageFile>()
            .Where(f => IsSupportedFile(f.FileType))
            .ToList();

        if (supportedFiles.Count > 0)
        {
            await AddFilesAsync(supportedFiles);
        }
    }

    private static bool IsSupportedFile(string extension)
    {
        var ext = extension.ToLowerInvariant();
        return ext == ".pdf" || ext == ".jpg" || ext == ".jpeg" || 
               ext == ".png" || ext == ".bmp";
    }

    #endregion

    #region 设置

    private void OutputLocationRadioButtons_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (OutputLocationRadioButtons.SelectedIndex == 1)
        {
            _ = SelectOutputFolderAsync();
        }
        else
        {
            _outputFolder = null;
            OutputFolderTextBlock.Visibility = Visibility.Collapsed;
        }
    }

    private async Task SelectOutputFolderAsync()
    {
        var picker = new FolderPicker();
        picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
        picker.FileTypeFilter.Add("*");

        var hwnd = WindowNative.GetWindowHandle(App.MainWindowInstance);
        InitializeWithWindow.Initialize(picker, hwnd);

        var folder = await picker.PickSingleFolderAsync();
        if (folder != null)
        {
            _outputFolder = folder.Path;
            OutputFolderTextBlock.Text = _outputFolder;
            OutputFolderTextBlock.Visibility = Visibility.Visible;
        }
        else
        {
            OutputLocationRadioButtons.SelectedIndex = 0;
        }
    }

    #endregion

    #region 脱敏逻辑

    private async void RedactButton_Click(object sender, RoutedEventArgs e)
    {
        var pending = _items.Where(i => i.Status == PrivacyRedactionStatus.Pending).ToList();
        if (pending.Count == 0)
        {
            StatusInfoTextBlock.Text = AppResources.Get("Code_PrivacyRedaction_NoPending");
            return;
        }

        // 获取选中的脱敏类型
        var selectedTypes = GetSelectedRedactionTypes();
        if (selectedTypes.Count == 0)
        {
            StatusInfoTextBlock.Text = AppResources.Get("Code_PrivacyRedaction_SelectAtLeastOneType");
            return;
        }

        _isRedacting = true;
        UpdateStats();
        RedactProgressBar.Visibility = Visibility.Visible;
        _redactCts = new CancellationTokenSource();

        try
        {
            StatusInfoTextBlock.Text = AppResources.Format("Code_PrivacyRedaction_ProcessingN", pending.Count);

            foreach (var item in pending)
            {
                if (_redactCts.IsCancellationRequested)
                {
                    item.Status = PrivacyRedactionStatus.Cancelled;
                    continue;
                }

                try
                {
                    var outputDir = _outputFolder ?? Path.GetDirectoryName(item.FilePath)!;
                    var outputName = Path.GetFileNameWithoutExtension(item.FileName) + "_redacted" + Path.GetExtension(item.FileName);
                    var outputPath = Path.Combine(outputDir, outputName);
                    outputPath = GetUniqueFilePath(outputPath);

                    int redactionCount;
                    if (item.IsPdf)
                    {
                        redactionCount = await _redactionService.RedactPdfAsync(
                            item.FilePath,
                            outputPath,
                            selectedTypes,
                            status => item.Status = status,
                            _redactCts.Token);
                    }
                    else
                    {
                        redactionCount = await _redactionService.RedactImageAsync(
                            item.FilePath,
                            outputPath,
                            selectedTypes,
                            status => item.Status = status,
                            _redactCts.Token);
                    }

                    item.OutputPath = outputPath;
                    item.RedactionCount = redactionCount;
                    item.Status = PrivacyRedactionStatus.Completed;
                }
                catch (OperationCanceledException)
                {
                    item.Status = PrivacyRedactionStatus.Cancelled;
                }
                catch (Exception ex)
                {
                    var detailedError = $"{ex.Message}\n{ex.StackTrace}";
                    System.Diagnostics.Debug.WriteLine($"[PrivacyRedaction] Failed: {detailedError}");
                    item.ErrorMessage = ex.Message;
                    item.Status = PrivacyRedactionStatus.Failed;
                }
            }

            var completed = pending.Count(i => i.Status == PrivacyRedactionStatus.Completed);
            var failed = pending.Count(i => i.Status == PrivacyRedactionStatus.Failed);
            var totalRedactions = pending.Sum(i => i.RedactionCount);
            
            StatusInfoTextBlock.Text = AppResources.Format("Code_PrivacyRedaction_CompletedFmt", completed, failed, totalRedactions);

            // 记录历史
            var options = RedactionOptionsItemsControl.ItemsSource as IEnumerable<RedactionOption>;
            await PrivacyRedactionHistoryRecorder.TryRecordAsync(pending, options?.ToList() ?? new List<RedactionOption>(), _redactCts.Token);
        }
        catch (Exception ex)
        {
            var detailedError = $"{ex.Message}\n{ex.StackTrace}";
            System.Diagnostics.Debug.WriteLine($"[PrivacyRedaction] Global Failed: {detailedError}");
            StatusInfoTextBlock.Text = AppResources.Format("Code_PrivacyRedaction_Failed", ex.Message);
        }
        finally
        {
            _isRedacting = false;
            RedactProgressBar.Visibility = Visibility.Collapsed;
            UpdateStats();
        }
    }

    private HashSet<RedactionType> GetSelectedRedactionTypes()
    {
        var selectedTypes = new HashSet<RedactionType>();
        if (RedactionOptionsItemsControl.ItemsSource is IEnumerable<RedactionOption> options)
        {
            foreach (var option in options.Where(o => o.IsSelected))
            {
                selectedTypes.Add(option.Type);
            }
        }
        return selectedTypes;
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        _redactCts?.Cancel();
    }

    private static string GetUniqueFilePath(string path)
    {
        if (!File.Exists(path))
            return path;

        var dir = Path.GetDirectoryName(path)!;
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        var count = 1;

        while (File.Exists(path))
        {
            path = Path.Combine(dir, $"{name} ({count}){ext}");
            count++;
        }

        return path;
    }

    #endregion

    #region 历史恢复

    private async Task RestoreFromHistoryAsync(string operationId)
    {
        var repo = AppDataSession.HistoryRepository;
        if (repo is null) return;

        OcrOperationDetail? detail;
        try
        {
            detail = await repo.GetOperationWithFilesAsync(operationId);
        }
        catch
        {
            StatusInfoTextBlock.Text = AppResources.Get("Code_PdfMerge_HistoryLoadFailed");
            return;
        }

        if (detail is null)
        {
            StatusInfoTextBlock.Text = AppResources.Get("Code_PdfMerge_HistoryLoadFailed");
            return;
        }

        int skipped = 0;
        foreach (var f in detail.Files.OrderBy(x => x.SortOrder))
        {
            var abs = PickExistingAbsolutePath(f);
            if (abs is null)
            {
                skipped++;
                continue;
            }

            var props = new FileInfo(abs);
            var item = new PrivacyRedactionItem
            {
                FilePath = abs,
                FileSize = props.Length
            };
            _items.Add(item);
        }

        if (_items.Count == 0)
        {
            StatusInfoTextBlock.Text = AppResources.Get("Code_PdfMerge_AllFilesNotFound");
        }
        else if (skipped > 0)
        {
            StatusInfoTextBlock.Text = AppResources.Format("Code_PdfMerge_SomeFilesNotFound", skipped);
        }

        UpdateStats();
    }

    private static string? PickExistingAbsolutePath(OcrOperationFileRow f)
    {
        // 优先使用存储的副本
        if (!string.IsNullOrEmpty(f.SourceStoredRelativePath))
        {
            var stored = AppDataSession.AbsolutePathFromRelative(f.SourceStoredRelativePath);
            if (File.Exists(stored))
                return stored;
        }

        // 回退到原始路径
        if (!string.IsNullOrEmpty(f.SourceOriginalPath) && File.Exists(f.SourceOriginalPath))
            return f.SourceOriginalPath;

        return null;
    }

    #endregion
}
