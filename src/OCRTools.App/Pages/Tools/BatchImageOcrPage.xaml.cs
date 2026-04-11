using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using OCRTools.OcrProviders;
using OCRTools_App;
using OCRTools_App.Models;
using OCRTools_App.Services;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace OCRTools_App.Pages.Tools;

public sealed partial class BatchImageOcrPage : Page
{
    private readonly ObservableCollection<BatchOcrItem> _items = new();
    private CancellationTokenSource? _runCts;
    private bool _batchRunning;

    public BatchImageOcrPage()
    {
        InitializeComponent();
        ItemList.ItemsSource = _items;
        OcrProviderUiHelper.FillOcrProviderComboBox(OcrProviderComboBox);
        _items.CollectionChanged += (_, _) => UpdateExportButtonState();
    }

    private void UpdateExportButtonState()
    {
        var any = false;
        foreach (var i in _items)
        {
            if (i.Status == BatchItemStatus.Succeeded && i.Result is not null)
            {
                any = true;
                break;
            }
        }

        ExportWordButton.IsEnabled = any && !_batchRunning;
    }

    private static bool IsImageFile(string fileType)
    {
        var imageExtensions = new[] { ".png", ".jpg", ".jpeg", ".bmp", ".webp" };
        return Array.Exists(imageExtensions, ext => ext.Equals(fileType, StringComparison.OrdinalIgnoreCase));
    }

    private async void AddImagesButton_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".png");
            picker.FileTypeFilter.Add(".jpg");
            picker.FileTypeFilter.Add(".jpeg");
            picker.FileTypeFilter.Add(".bmp");
            picker.FileTypeFilter.Add(".webp");
            picker.SuggestedStartLocation = PickerLocationId.PicturesLibrary;

            if (App.MainWindowInstance is not null)
            {
                var hwnd = WindowNative.GetWindowHandle(App.MainWindowInstance);
                InitializeWithWindow.Initialize(picker, hwnd);
            }

            var files = await picker.PickMultipleFilesAsync();
            if (files is null || files.Count == 0)
            {
                return;
            }

            foreach (var file in files)
            {
                if (!IsImageFile(file.FileType))
                {
                    continue;
                }

                var item = new BatchOcrItem(file, file.Name);
                _items.Add(item);
                _ = LoadThumbnailAsync(item);
            }

            StatusInfoTextBlock.Text = $"已添加 {files.Count} 个文件";
            UpdateExportButtonState();
        }
        catch (Exception ex)
        {
            StatusInfoTextBlock.Text = $"添加失败：{ex.Message}";
        }
    }

    private static async Task LoadThumbnailAsync(BatchOcrItem item)
    {
        try
        {
            using var stream = await item.File.OpenReadAsync();
            var bmp = new BitmapImage();
            await bmp.SetSourceAsync(stream);
            item.Thumbnail = bmp;
        }
        catch
        {
            // ignore thumbnail errors
        }
    }

    private void RemoveSelectedButton_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        var selected = ItemList.SelectedItems.Cast<BatchOcrItem>().ToList();
        foreach (var item in selected)
        {
            _items.Remove(item);
        }

        StatusInfoTextBlock.Text = selected.Count > 0 ? $"已移除 {selected.Count} 项" : "请先选择要移除的项";
        UpdateExportButtonState();
    }

    private void ClearAllButton_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        _items.Clear();
        DetailImage.Source = null;
        DetailResultTextBox.Text = string.Empty;
        DetailErrorTextBlock.Visibility = Microsoft.UI.Xaml.Visibility.Collapsed;
        StatusInfoTextBlock.Text = "已清空列表";
        UpdateExportButtonState();
    }

    private async void StartBatchButton_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        if (_batchRunning)
        {
            return;
        }

        if (_items.Count == 0)
        {
            StatusInfoTextBlock.Text = "请先添加图片";
            return;
        }

        var pending = _items.Where(i => i.Status == BatchItemStatus.Pending).ToList();
        if (pending.Count == 0)
        {
            StatusInfoTextBlock.Text = "没有待处理任务（仅处理「待处理」项）";
            return;
        }

        var providerId = OcrProviderUiHelper.GetSelectedProviderId(OcrProviderComboBox);
        if (!App.OcrProviders.TryGet(providerId, out var provider))
        {
            StatusInfoTextBlock.Text = "所选 OCR 引擎未注册";
            return;
        }

        _runCts = new CancellationTokenSource();
        var token = _runCts.Token;
        _batchRunning = true;
        StartBatchButton.IsEnabled = false;
        CancelBatchButton.IsEnabled = true;
        AddImagesButton.IsEnabled = false;
        ClearAllButton.IsEnabled = false;
        RemoveSelectedButton.IsEnabled = false;
        ExportWordButton.IsEnabled = false;
        OcrProviderComboBox.IsEnabled = false;

        var dq = DispatcherQueue;
        var sem = new SemaphoreSlim(2);
        StatusInfoTextBlock.Text = $"识别中…（{pending.Count} 张）";

        try
        {
            var tasks = pending.Select(item => ProcessOneItemAsync(item, provider, sem, dq, token));
            await Task.WhenAll(tasks);
            StatusInfoTextBlock.Text = token.IsCancellationRequested ? "已取消" : "批量识别完成";
        }
        finally
        {
            _batchRunning = false;
            _runCts?.Dispose();
            _runCts = null;
            StartBatchButton.IsEnabled = true;
            CancelBatchButton.IsEnabled = false;
            AddImagesButton.IsEnabled = true;
            ClearAllButton.IsEnabled = true;
            RemoveSelectedButton.IsEnabled = true;
            OcrProviderComboBox.IsEnabled = true;
            UpdateExportButtonState();
        }
    }

    private static async Task ProcessOneItemAsync(
        BatchOcrItem item,
        IOcrProvider provider,
        SemaphoreSlim sem,
        Microsoft.UI.Dispatching.DispatcherQueue dq,
        CancellationToken token)
    {
        try
        {
            await sem.WaitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            dq.TryEnqueue(() =>
            {
                if (item.Status == BatchItemStatus.Pending)
                {
                    item.Status = BatchItemStatus.Cancelled;
                }
            });
            return;
        }

        try
        {
            if (token.IsCancellationRequested)
            {
                dq.TryEnqueue(() => item.Status = BatchItemStatus.Cancelled);
                return;
            }

            dq.TryEnqueue(() => item.Status = BatchItemStatus.Running);

            var bytes = await File.ReadAllBytesAsync(item.File.Path, token).ConfigureAwait(false);
            var result = await provider.RecognizeAsync(new OcrRequest(bytes), token).ConfigureAwait(false);
            var metrics = OcrConfidenceHelper.ComputeMetrics(result.Lines);

            dq.TryEnqueue(() =>
            {
                item.Result = result;
                item.Metrics = metrics;
                item.Status = BatchItemStatus.Succeeded;
            });
        }
        catch (OperationCanceledException)
        {
            dq.TryEnqueue(() =>
            {
                if (item.Status == BatchItemStatus.Running || item.Status == BatchItemStatus.Pending)
                {
                    item.Status = BatchItemStatus.Cancelled;
                }
            });
        }
        catch (Exception ex)
        {
            dq.TryEnqueue(() =>
            {
                item.ErrorMessage = ex.Message;
                item.Status = BatchItemStatus.Failed;
            });
        }
        finally
        {
            sem.Release();
        }
    }

    private void CancelBatchButton_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        if (_runCts is null)
        {
            return;
        }

        try
        {
            _runCts.Cancel();
        }
        catch
        {
            // ignore
        }

        StatusInfoTextBlock.Text = "正在取消…";
    }

    private async void ExportWordButton_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        var sections = new List<(string Title, OcrResult Result)>();
        foreach (var item in _items)
        {
            if (item.Status == BatchItemStatus.Succeeded && item.Result is { } r)
            {
                sections.Add((item.DisplayName, r));
            }
        }

        if (sections.Count == 0)
        {
            StatusInfoTextBlock.Text = "没有可导出的识别结果";
            return;
        }

        try
        {
            var savePicker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = $"OCRTools-批量-{DateTime.Now:yyyyMMdd-HHmm}.docx",
            };
            savePicker.FileTypeChoices.Add("Word 文档", new[] { ".docx" });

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

            // 使用内存缓冲 + FileIO 写入，避免 MSIX/虚拟化下 StorageFile.Path 为空或 FileStream 路径不可用导致失败。
            using var buffer = new MemoryStream();
            BatchWordDocumentExporter.Export(sections, buffer);
            await FileIO.WriteBytesAsync(file, buffer.ToArray());
            StatusInfoTextBlock.Text = $"已导出：{file.Name}";
        }
        catch (Exception ex)
        {
            var detail = ex.InnerException is { } inner ? $"{ex.Message}（{inner.Message}）" : ex.Message;
            StatusInfoTextBlock.Text = $"导出失败：{detail}";
        }
    }

    private void ItemList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ItemList.SelectedItem is not BatchOcrItem item)
        {
            DetailImage.Source = null;
            DetailResultTextBox.Text = string.Empty;
            DetailErrorTextBlock.Visibility = Microsoft.UI.Xaml.Visibility.Collapsed;
            return;
        }

        DetailImage.Source = item.Thumbnail;
        DetailErrorTextBlock.Visibility = string.IsNullOrEmpty(item.ErrorMessage)
            ? Microsoft.UI.Xaml.Visibility.Collapsed
            : Microsoft.UI.Xaml.Visibility.Visible;
        DetailErrorTextBlock.Text = item.ErrorMessage ?? string.Empty;

        if (item.Result is { } r)
        {
            DetailResultTextBox.Text = r.Text ?? string.Empty;
        }
        else
        {
            DetailResultTextBox.Text = item.Status switch
            {
                BatchItemStatus.Pending => "尚未识别",
                BatchItemStatus.Running => "识别中…",
                BatchItemStatus.Failed => "识别失败（见下方错误）",
                BatchItemStatus.Cancelled => "已取消",
                _ => string.Empty,
            };
        }
    }
}
