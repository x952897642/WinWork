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
using OCRTools_App;
using OCRTools_App.Models;
using OCRTools_App.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace OCRTools_App.Pages.Tools;

public sealed partial class PdfToSearchablePage : Page
{
    private readonly ObservableCollection<PdfToSearchableItem> _items = new();
    private CancellationTokenSource? _runCts;
    private bool _isConverting;
    private string? _outputFolder; // 用户选择的输出文件夹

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

        return "umi-ocr-paddle";
    }

    public PdfToSearchablePage()
    {
        InitializeComponent();
        ItemList.ItemsSource = _items;
        _items.CollectionChanged += (_, _) => UpdateStats();

        // 设置拖放事件
        ItemList.Drop += ItemList_Drop;
        ItemList.DragOver += ItemList_DragOver;

        UpdateStats();
    }

    private async void PdfToSearchablePage_Loaded(object sender, RoutedEventArgs e)
    {
        // 初始化OCR引擎门禁
        OcrEngineGate.RequiredModelId = CurrentOcrEngineModelId;
        await OcrEngineGate.RefreshAsync();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Loaded += PdfToSearchablePage_Loaded;
        if (e.Parameter is HistoryBatchRestoreArgs hb)
        {
            _ = RestoreFromHistoryAsync(hb.OperationId);
        }
    }

    private void UpdateStats()
    {
        var count = _items.Count;
        var totalPages = _items.Where(i => !i.HasError && i.PageCount >= 0).Sum(i => i.PageCount);
        var totalSize = _items.Where(i => !i.HasError).Sum(i => i.FileSize);

        StatsTextBlock.Text = count == 0
            ? AppResources.Get("Code_PdfToSearchable_FileListHeader")
            : string.Format($"{count} 个文件 · {totalPages} 页 · {FormatFileSize(totalSize)}");

        // 更新占位符显示
        PlaceholderGrid.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ItemList.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;

        // 更新按钮状态
        ConvertButton.IsEnabled = count > 0 && !_isConverting && _items.Any(i => i.IsPending);
        ClearAllButton.IsEnabled = count > 0 && !_isConverting;
        AddFilesButton.IsEnabled = !_isConverting;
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
            
            // TODO: 获取PDF页数需要额外处理
            var item = new PdfToSearchableItem
            {
                FilePath = file.Path,
                FileSize = (long)props.Size,
                PageCount = -1 // 暂时未知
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
        if (sender is Button btn && btn.Tag is PdfToSearchableItem item)
        {
            _items.Remove(item);
            UpdateStats();
        }
    }

    private void ItemList_DragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "添加PDF文件";
        }
    }

    private async void ItemList_Drop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems))
            return;

        var items = await e.DataView.GetStorageItemsAsync();
        var pdfFiles = items.OfType<StorageFile>().Where(f => f.FileType.Equals(".pdf", StringComparison.OrdinalIgnoreCase)).ToList();

        if (pdfFiles.Count > 0)
        {
            await AddFilesAsync(pdfFiles);
        }
    }

    #endregion

    #region 设置

    private void OutputLocationRadioButtons_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // 如果选择自定义文件夹，弹出选择器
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
            // 用户取消，恢复到默认选项
            OutputLocationRadioButtons.SelectedIndex = 0;
        }
    }

    #endregion

    #region 转换逻辑

    private async void ConvertButton_Click(object sender, RoutedEventArgs e)
    {
        var pending = _items.Where(i => i.Status == PdfToSearchableStatus.Pending).ToList();
        if (pending.Count == 0)
        {
            StatusInfoTextBlock.Text = "没有待处理的文件";
            return;
        }

        // 检查OCR引擎
        var providerId = OcrProviderIds.Parse(AppSettings.Current.DefaultOcrProviderId);
        if (providerId != OcrProviderId.UmiOcr)
        {
            StatusInfoTextBlock.Text = "此功能需要使用 Umi-OCR 引擎";
            return;
        }

        var mgr = AiServices.Models;
        if (mgr is not null)
        {
            var paddleReadiness = await mgr.GetReadinessAsync("umi-ocr-paddle", CancellationToken.None);
            var rapidReadiness = await mgr.GetReadinessAsync("umi-ocr-rapid", CancellationToken.None);
            if (paddleReadiness.Kind != ModelReadinessKind.Ready && rapidReadiness.Kind != ModelReadinessKind.Ready)
            {
                StatusInfoTextBlock.Text = "OCR引擎未就绪，请先下载并安装";
                await OcrEngineGate.RefreshAsync();
                return;
            }
        }

        _isConverting = true;
        UpdateStats();
        ConvertProgressBar.Visibility = Visibility.Visible;
        _runCts = new CancellationTokenSource();

        var format = OutputFormatRadioButtons.SelectedIndex == 0 ? "pdfLayered" : "pdfOneLayer";

        try
        {
            StatusInfoTextBlock.Text = $"正在转换 {pending.Count} 个文件...";

            var service = new UmiOcrDocService();
            
            foreach (var item in pending)
            {
                if (_runCts.IsCancellationRequested)
                {
                    item.Status = PdfToSearchableStatus.Cancelled;
                    continue;
                }

                try
                {
                    var outputDir = _outputFolder ?? Path.GetDirectoryName(item.FilePath)!;
                    var outputName = Path.GetFileNameWithoutExtension(item.FileName) + "_searchable.pdf";
                    var outputPath = Path.Combine(outputDir, outputName);

                    // 确保输出路径唯一
                    outputPath = GetUniqueFilePath(outputPath);

                    await service.ConvertToSearchablePdfAsync(
                        item.FilePath,
                        outputPath,
                        format,
                        _runCts.Token,
                        status => item.Status = status);

                    item.OutputPath = outputPath;
                    item.Status = PdfToSearchableStatus.Completed;
                }
                catch (OperationCanceledException)
                {
                    item.Status = PdfToSearchableStatus.Cancelled;
                }
                catch (Exception ex)
                {
                    item.ErrorMessage = ex.Message;
                    item.Status = PdfToSearchableStatus.Failed;
                }
            }

            var completed = pending.Count(i => i.Status == PdfToSearchableStatus.Completed);
            var failed = pending.Count(i => i.Status == PdfToSearchableStatus.Failed);
            
            StatusInfoTextBlock.Text = $"完成！成功: {completed}, 失败: {failed}";

            // 记录历史
            await PdfToSearchableHistoryRecorder.TryRecordAsync(pending, format, _runCts.Token);
        }
        catch (Exception ex)
        {
            StatusInfoTextBlock.Text = $"转换失败: {ex.Message}";
        }
        finally
        {
            _isConverting = false;
            ConvertProgressBar.Visibility = Visibility.Collapsed;
            UpdateStats();
        }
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
            var item = new PdfToSearchableItem
            {
                FilePath = abs,
                FileSize = props.Length,
                PageCount = -1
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
