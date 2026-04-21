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
using OCRTools.Data.Ocr;
using OCRTools_App.Models;
using OCRTools_App.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace OCRTools_App.Pages.Tools;

public sealed partial class PdfCompressPage : Page
{
    private readonly ObservableCollection<PdfCompressItem> _items = new();
    private readonly PdfCompressService _compressService = new();
    private bool _isCompressing;
    private CancellationTokenSource? _cancellationTokenSource;
    private string? _outputFolder; // 用户选择的输出文件夹

    public PdfCompressPage()
    {
        InitializeComponent();
        ItemList.ItemsSource = _items;
        _items.CollectionChanged += (_, _) => UpdateStats();

        // 设置拖放事件
        ItemList.Drop += ItemList_Drop;
        ItemList.DragOver += ItemList_DragOver;

        UpdateStats();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is HistoryBatchRestoreArgs hb)
        {
            _ = RestoreFromHistoryAsync(hb.OperationId);
        }
    }

    private void UpdateStats()
    {
        var count = _items.Count;
        var totalPages = _items.Where(i => !i.HasError && i.PageCount >= 0).Sum(i => i.PageCount);
        var totalOriginalSize = _items.Where(i => !i.HasError).Sum(i => i.OriginalSize);

        StatsTextBlock.Text = count == 0
            ? AppResources.Get("Code_PdfCompress_FileListHeader")
            : AppResources.Format("Code_PdfCompress_StatsFmt", count, totalPages, FormatFileSize(totalOriginalSize));

        // 更新占位符显示
        PlaceholderTextBlock.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;

        // 更新按钮状态
        CompressButton.IsEnabled = count > 0 && !_isCompressing && _items.Any(i => !i.HasError);
        ClearAllButton.IsEnabled = count > 0 && !_isCompressing;
        AddFilesButton.IsEnabled = !_isCompressing;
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

    private async void AddFilesButton_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.MainWindowInstance));
        picker.FileTypeFilter.Add(".pdf");
        picker.ViewMode = PickerViewMode.List;

        var files = await picker.PickMultipleFilesAsync();
        if (files is null || files.Count == 0) return;

        await AddFilesAsync(files.Select(f => f.Path));
    }

    private async Task AddFilesAsync(IEnumerable<string> filePaths)
    {
        var existingPaths = _items.Select(i => i.FilePath).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var path in filePaths)
        {
            if (existingPaths.Contains(path)) continue;

            var pageCount = _compressService.TryGetPageCount(path);
            var fileSize = _compressService.GetFileSize(path);

            string? errorMessage = null;
            if (pageCount < 0)
            {
                errorMessage = AppResources.Get("Code_PdfCompress_CannotReadPageCount");
            }
            else if (fileSize <= 0)
            {
                errorMessage = AppResources.Get("Code_PdfCompress_CannotReadFileSize");
            }

            _items.Add(new PdfCompressItem(path, fileSize, pageCount, errorMessage));
            existingPaths.Add(path);
        }

        UpdateStats();
    }

    private void DeleteItemButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string filePath)
        {
            var item = _items.FirstOrDefault(i => i.FilePath == filePath);
            if (item is not null) _items.Remove(item);
        }
    }

    private void ClearAllButton_Click(object sender, RoutedEventArgs e)
    {
        _items.Clear();
    }

    private void ItemList_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        UpdateStats();
    }

    private void CustomModeRadio_Checked(object sender, RoutedEventArgs e)
    {
        CustomSizePanel.Visibility = Visibility.Visible;
    }

    private void CustomModeRadio_Unchecked(object sender, RoutedEventArgs e)
    {
        CustomSizePanel.Visibility = Visibility.Collapsed;
    }

    private void SelectFolderRadio_Checked(object sender, RoutedEventArgs e)
    {
        SelectFolderPanel.Visibility = Visibility.Visible;
    }

    private void SelectFolderRadio_Unchecked(object sender, RoutedEventArgs e)
    {
        SelectFolderPanel.Visibility = Visibility.Collapsed;
    }

    private async void BrowseOutputFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker();
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.MainWindowInstance));
        picker.FileTypeFilter.Add("*");

        var folder = await picker.PickSingleFolderAsync();
        if (folder != null)
        {
            _outputFolder = folder.Path;
            OutputFolderTextBox.Text = _outputFolder;
        }
    }

    private (PdfCompressMode Mode, long? TargetSize) GetCompressSettings()
    {
        if (LightModeRadio.IsChecked == true) return (PdfCompressMode.Light, null);
        if (DeepModeRadio.IsChecked == true) return (PdfCompressMode.Deep, null);
        if (CustomModeRadio.IsChecked == true)
        {
            // 自定义模式：目标大小为输入的MB值转换为字节
            var targetMb = CustomTargetSizeBox.Value;
            if (targetMb <= 0) targetMb = 5;
            var targetBytes = (long)(targetMb * 1024 * 1024);
            return (PdfCompressMode.Custom, targetBytes);
        }
        return (PdfCompressMode.Standard, null); // Default to Standard
    }

    private async void CompressButton_Click(object sender, RoutedEventArgs e)
    {
        var validItems = _items.Where(i => !i.HasError && !i.IsProcessing && !i.IsCompleted).ToList();
        if (validItems.Count == 0)
        {
            StatusInfoTextBlock.Text = AppResources.Get("Code_PdfCompress_NoValidFiles");
            return;
        }

        // 确定输出文件夹
        string outputFolder;
        if (SelectFolderRadio.IsChecked == true)
        {
            // 用户选择了自定义文件夹
            if (string.IsNullOrEmpty(_outputFolder))
            {
                StatusInfoTextBlock.Text = "请先选择输出文件夹";
                return;
            }
            outputFolder = _outputFolder;
        }
        else
        {
            // 使用第一个文件所在文件夹
            var firstFile = validItems.First().FilePath;
            outputFolder = Path.GetDirectoryName(firstFile)!;
        }

        // 获取压缩模式和自定义目标大小
        var (mode, targetSize) = GetCompressSettings();

        // 开始压缩
        _isCompressing = true;
        _cancellationTokenSource = new CancellationTokenSource();
        UpdateStats();
        CompressProgressBar.Visibility = Visibility.Visible;
        StatusInfoTextBlock.Text = AppResources.Format("Code_PdfCompress_Starting", validItems.Count);

        try
        {
            for (int i = 0; i < validItems.Count; i++)
            {
                var item = validItems[i];

                // 更新状态
                item.IsProcessing = true;
                StatusInfoTextBlock.Text = AppResources.Format("Code_PdfCompress_ProcessingFmt", i + 1, validItems.Count, item.DisplayName);

                // 生成输出路径
                var outputPath = GenerateOutputPath(item.FilePath, outputFolder, i);

                // 执行压缩
                var progress = new Progress<double>(p =>
                {
                    // 可以在这里更新单个文件的进度
                });

                var result = await _compressService.CompressAsync(
                    item.FilePath,
                    outputPath,
                    mode,
                    targetSize,
                    progress,
                    _cancellationTokenSource.Token);

                // 更新结果
                item.IsProcessing = false;
                if (result.Success)
                {
                    item.CompressedSize = result.CompressedSize;
                    item.CompressedFilePath = outputPath;
                    item.IsCompleted = true;
                }
                else
                {
                    item.HasError = true;
                    item.ErrorMessage = result.Error ?? AppResources.Get("Code_PdfCompress_UnknownError");
                }
            }

            // 完成统计
            var completedCount = validItems.Count(i => i.IsCompleted);
            var totalSaved = validItems.Where(i => i.IsCompleted).Sum(i => i.OriginalSize - i.CompressedSize);

            StatusInfoTextBlock.Text = AppResources.Format("Code_PdfCompress_CompletedFmt", completedCount, validItems.Count, FormatFileSize(totalSaved));

            // 记录历史
            if (AppSettings.Current.HistoryEnabled && completedCount > 0)
            {
                var (modehty, targetSizehty) = GetCompressSettings();
                await PdfCompressHistoryRecorder.TryRecordAsync(validItems, modehty, targetSizehty);
            }
        }
        catch (OperationCanceledException)
        {
            StatusInfoTextBlock.Text = AppResources.Get("Code_PdfCompress_Cancelled");
        }
        catch (Exception ex)
        {
            StatusInfoTextBlock.Text = AppResources.Format("Code_PdfCompress_ErrorFmt", ex.Message);
        }
        finally
        {
            _isCompressing = false;
            _cancellationTokenSource?.Dispose();
            _cancellationTokenSource = null;
            CompressProgressBar.Visibility = Visibility.Collapsed;
            UpdateStats();
        }
    }

    private static string GenerateOutputPath(string inputPath, string outputFolder, int index)
    {
        var fileName = Path.GetFileNameWithoutExtension(inputPath);
        var extension = Path.GetExtension(inputPath);

        // 生成输出文件名：原文件名_compressed.pdf
        var outputPath = Path.Combine(outputFolder, $"{fileName}_compressed{extension}");

        // 如果文件已存在，添加序号
        int suffix = 1;
        while (File.Exists(outputPath))
        {
            outputPath = Path.Combine(outputFolder, $"{fileName}_compressed({suffix}){extension}");
            suffix++;
        }

        return outputPath;
    }

    private void ItemList_DragOver(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = AppResources.Get("Code_PdfCompress_DragDropCaption");
        e.DragUIOverride.IsCaptionVisible = true;
        e.DragUIOverride.IsContentVisible = true;
        e.DragUIOverride.IsGlyphVisible = true;
    }

    private async void ItemList_Drop(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            var items = await e.DataView.GetStorageItemsAsync();
            var filePaths = new List<string>();

            foreach (var item in items)
            {
                if (item is StorageFile file)
                {
                    var ext = Path.GetExtension(file.Name).ToLowerInvariant();
                    if (ext == ".pdf")
                    {
                        filePaths.Add(file.Path);
                    }
                }
                else if (item is StorageFolder folder)
                {
                    // 递归获取文件夹中的PDF文件
                    await GetPdfFilesFromFolderAsync(folder, filePaths);
                }
            }

            if (filePaths.Count > 0)
            {
                await AddFilesAsync(filePaths);
            }
        }
    }

    private async Task GetPdfFilesFromFolderAsync(StorageFolder folder, List<string> filePaths)
    {
        try
        {
            var files = await folder.GetFilesAsync();
            foreach (var file in files)
            {
                var ext = Path.GetExtension(file.Name).ToLowerInvariant();
                if (ext == ".pdf")
                {
                    filePaths.Add(file.Path);
                }
            }

            // 递归处理子文件夹
            var subFolders = await folder.GetFoldersAsync();
            foreach (var subFolder in subFolders)
            {
                await GetPdfFilesFromFolderAsync(subFolder, filePaths);
            }
        }
        catch
        {
            // 忽略访问失败的文件夹
        }
    }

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

            var pageCount = _compressService.TryGetPageCount(abs);
            var fileSize = _compressService.GetFileSize(abs);

            string? errorMessage = null;
            if (pageCount < 0)
            {
                errorMessage = AppResources.Get("Code_PdfCompress_CannotReadPageCount");
            }
            else if (fileSize <= 0)
            {
                errorMessage = AppResources.Get("Code_PdfCompress_CannotReadFileSize");
            }

            _items.Add(new PdfCompressItem(abs, fileSize, pageCount, errorMessage));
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
        if (!string.IsNullOrEmpty(f.SourceStoredRelativePath))
        {
            var abs = AppDataSession.AbsolutePathFromRelative(f.SourceStoredRelativePath);
            if (File.Exists(abs)) return abs;
        }

        if (!string.IsNullOrEmpty(f.SourceOriginalPath) && File.Exists(f.SourceOriginalPath))
        {
            return f.SourceOriginalPath;
        }

        return null;
    }
}
