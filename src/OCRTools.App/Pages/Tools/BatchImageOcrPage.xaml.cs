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
using Microsoft.UI.Xaml.Media.Imaging;
using OCRTools.Ai;
using OCRTools.Data.Ocr;
using OCRTools.ImageSmartPreprocess;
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

    public BatchImageOcrPage()
    {
        InitializeComponent();
        ItemList.ItemsSource = _items;
        _items.CollectionChanged += (_, _) => UpdateExportButtonState();
        Loaded += BatchImageOcrPage_Loaded;
    }

    private async void BatchImageOcrPage_Loaded(object sender, RoutedEventArgs e)
    {
        // 初始化OCR引擎门禁
        OcrEngineGate.RequiredModelId = CurrentOcrEngineModelId;
        await OcrEngineGate.RefreshAsync();

        // 根据模型就绪状态启用/禁用开始识别按钮
        await UpdateStartButtonStateAsync();
    }

    private async Task UpdateStartButtonStateAsync()
    {
        var modelId = CurrentOcrEngineModelId;
        if (string.IsNullOrWhiteSpace(modelId))
        {
            // 微软OCR不需要下载，直接启用
            return;
        }

        // umi-ocr需要检查模型是否就绪
        var mgr = AiServices.Models;
        if (mgr is not null)
        {
            var readiness = await mgr.GetReadinessAsync(modelId, CancellationToken.None);
            if (readiness.Kind != ModelReadinessKind.Ready)
            {
                StartBatchButton.IsEnabled = false;
            }
        }
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is HistoryBatchRestoreArgs hb)
        {
            _ = RestoreFromHistoryAsync(hb.OperationId);
        }
    }

    private static string? PickExistingAbsolutePath(OcrOperationFileRow f)
    {
        foreach (var rel in new[] { f.OcrImageRelativePath, f.SourceStoredRelativePath })
        {
            if (string.IsNullOrWhiteSpace(rel))
            {
                continue;
            }

            var abs = AppDataSession.AbsolutePathFromRelative(rel);
            if (File.Exists(abs))
            {
                return abs;
            }
        }

        return null;
    }

    private static BatchItemStatus MapHistoryToBatchStatus(string s) =>
        s switch
        {
            OcrFileStatus.Succeeded => BatchItemStatus.Succeeded,
            OcrFileStatus.Failed => BatchItemStatus.Failed,
            OcrFileStatus.Cancelled => BatchItemStatus.Cancelled,
            _ => BatchItemStatus.Pending,
        };

    private async Task RestoreFromHistoryAsync(string operationId)
    {
        var repo = AppDataSession.HistoryRepository;
        if (repo is null)
        {
            return;
        }

        OcrOperationDetail? detail;
        try
        {
            detail = await repo.GetOperationWithFilesAsync(operationId);
        }
        catch
        {
            StatusInfoTextBlock.Text = AppResources.Get("History_BatchRestoreFailed");
            return;
        }

        if (detail is null)
        {
            StatusInfoTextBlock.Text = AppResources.Get("History_BatchRestoreFailed");
            return;
        }

        _items.Clear();
        // 使用历史记录中的引擎ID
        var pid = OcrProviderIds.Parse(detail.Operation.ProviderId);
        var loaded = 0;
        foreach (var f in detail.Files.OrderBy(x => x.SortOrder))
        {
            var abs = PickExistingAbsolutePath(f);
            if (abs is null)
            {
                continue;
            }

            StorageFile sf;
            try
            {
                sf = await StorageFile.GetFileFromPathAsync(abs);
            }
            catch
            {
                continue;
            }

            var item = new BatchOcrItem(sf, f.DisplayName);
            item.Status = MapHistoryToBatchStatus(f.Status);
            item.ErrorMessage = f.ErrorMessage;
            if (f.Status == OcrFileStatus.Succeeded && !string.IsNullOrWhiteSpace(f.ResultJson))
            {
                var result = OcrPersistMapper.FromResultJson(f.ResultJson, pid);
                item.Result = result;
                item.Metrics = OcrConfidenceHelper.ComputeMetrics(result.Lines);
            }

            _items.Add(item);
            _ = LoadThumbnailAsync(item);
            loaded++;
        }

        StatusInfoTextBlock.Text = loaded > 0
            ? AppResources.Format("History_BatchRestoredFmt", loaded, detail.Files.Count)
            : AppResources.Get("History_BatchRestoreZeroFiles");
        UpdateExportButtonState();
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

            StatusInfoTextBlock.Text = AppResources.Format("Code_Batch_AddedN", files.Count);
            UpdateExportButtonState();
        }
        catch (Exception ex)
        {
            StatusInfoTextBlock.Text = AppResources.Format("Code_Format_BatchAddFailed", ex.Message);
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

        StatusInfoTextBlock.Text = selected.Count > 0
            ? AppResources.Format("Code_Format_BatchRemovedN", selected.Count)
            : AppResources.Get("Code_Batch_SelectToRemove");
        UpdateExportButtonState();
    }

    private void ClearAllButton_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        _items.Clear();
        DetailImage.Source = null;
        DetailResultTextBox.Text = string.Empty;
        DetailErrorTextBlock.Visibility = Microsoft.UI.Xaml.Visibility.Collapsed;
        StatusInfoTextBlock.Text = AppResources.Get("Code_Batch_ListCleared");
        UpdateExportButtonState();
    }

    private async void StartBatchButton_Click(object sender, RoutedEventArgs e)
    {
        if (_batchRunning)
        {
            return;
        }

        if (_items.Count == 0)
        {
            StatusInfoTextBlock.Text = AppResources.Get("Code_Batch_AddImagesFirst");
            return;
        }

        var pending = _items.Where(i => i.Status == BatchItemStatus.Pending).ToList();
        if (pending.Count == 0)
        {
            StatusInfoTextBlock.Text = AppResources.Get("Code_Batch_NoPendingTasks");
            return;
        }

        var providerIdEnum = OcrProviderIds.Parse(AppSettings.Current.DefaultOcrProviderId);

        // 检查umi-ocr模型是否就绪（paddle 或 rapid 任意一个就绪即可）
        if (providerIdEnum == OcrProviderId.UmiOcr)
        {
            var mgr = AiServices.Models;
            if (mgr is not null)
            {
                var paddleReadiness = await mgr.GetReadinessAsync("umi-ocr-paddle", CancellationToken.None);
                var rapidReadiness = await mgr.GetReadinessAsync("umi-ocr-rapid", CancellationToken.None);
                if (paddleReadiness.Kind != ModelReadinessKind.Ready && rapidReadiness.Kind != ModelReadinessKind.Ready)
                {
                    StatusInfoTextBlock.Text = AppResources.Get("Code_ImageOcr_ModelNotReady");
                    await OcrEngineGate.RefreshAsync();
                    return;
                }
            }
        }

        if (!App.OcrProviders.TryGet(providerIdEnum, out var provider))
        {
            StatusInfoTextBlock.Text = AppResources.Get("Code_ImageOcr_ProviderNotRegistered");
            return;
        }

        var batchProvSid = OcrProviderIds.ToSettingsId(providerIdEnum);
        var batchProvName = provider.DisplayName;
        var pendingForHistory = pending.ToList();

        _runCts = new CancellationTokenSource();
        var token = _runCts.Token;
        _batchRunning = true;
        StartBatchButton.IsEnabled = false;
        CancelBatchButton.IsEnabled = true;
        AddImagesButton.IsEnabled = false;
        ClearAllButton.IsEnabled = false;
        RemoveSelectedButton.IsEnabled = false;
        ExportWordButton.IsEnabled = false;

        var dq = DispatcherQueue;
        var sem = new SemaphoreSlim(2);
        StatusInfoTextBlock.Text = AppResources.Format("Code_Batch_RecognizingN", pending.Count);

        var batchCancelled = false;
        try
        {
            var tasks = pending.Select(item => ProcessOneItemAsync(item, provider, sem, dq, token));
            await Task.WhenAll(tasks);
            batchCancelled = token.IsCancellationRequested;
            StatusInfoTextBlock.Text = batchCancelled
                ? AppResources.Get("Code_Batch_Cancelled")
                : AppResources.Get("Code_Batch_DoneOrCancelled");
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
            UpdateExportButtonState();

            if (AppSettings.Current.HistoryEnabled && pendingForHistory.Count > 0 && XamlRoot is not null)
            {
                var copy = AppSettings.Current.HistorySourceFilePolicy switch
                {
                    HistorySourceFilePolicy.Always => true,
                    HistorySourceFilePolicy.Never => false,
                    _ => await HistoryDialogs.AskSaveSourceCopyAsync(XamlRoot),
                };

                await OcrHistoryRecorder.TryRecordBatchAsync(
                    pendingForHistory,
                    batchProvSid,
                    batchProvName,
                    copy,
                    batchCancelled,
                    "{\"preprocess\":\"batch_recommended\"}");
            }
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
            bytes = OcrSmartImagePreprocessor.PrepareForOcr(bytes, SmartPreprocessOptions.ForBatch());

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

        StatusInfoTextBlock.Text = AppResources.Get("Code_Batch_Cancelling");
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
            StatusInfoTextBlock.Text = AppResources.Get("Code_Batch_NoExportable");
            return;
        }

        try
        {
            var savePicker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = $"OCRTools-批量-{DateTime.Now:yyyyMMdd-HHmm}.docx",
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

            // 使用内存缓冲 + FileIO 写入，避免 MSIX/虚拟化下 StorageFile.Path 为空或 FileStream 路径不可用导致失败。
            using var buffer = new MemoryStream();
            BatchWordDocumentExporter.Export(sections, buffer);
            await FileIO.WriteBytesAsync(file, buffer.ToArray());
            StatusInfoTextBlock.Text = AppResources.Format("Code_Format_BatchExported", file.Name);
        }
        catch (Exception ex)
        {
            var detail = ex.InnerException is { } inner ? $"{ex.Message}（{inner.Message}）" : ex.Message;
            StatusInfoTextBlock.Text = AppResources.Format("Code_Format_BatchExportFailed", detail);
        }
    }

    private void ItemList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ItemList.SelectedItem is not BatchOcrItem item)
        {
            DetailImage.Source = null;
            DetailResultTextBox.Text = string.Empty;
            DetailErrorTextBlock.Visibility = Microsoft.UI.Xaml.Visibility.Collapsed;
            BatchOpenInEditorButton.IsEnabled = false;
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
            BatchOpenInEditorButton.IsEnabled = !string.IsNullOrWhiteSpace(r.Text);
        }
        else
        {
            DetailResultTextBox.Text = item.Status switch
            {
                BatchItemStatus.Pending => AppResources.Get("Code_BatchDetail_Pending"),
                BatchItemStatus.Running => AppResources.Get("Code_BatchDetail_Running"),
                BatchItemStatus.Failed => AppResources.Get("Code_BatchDetail_Failed"),
                BatchItemStatus.Cancelled => AppResources.Get("Code_BatchDetail_Cancelled"),
                _ => string.Empty,
            };
            BatchOpenInEditorButton.IsEnabled = false;
        }
    }

    private void BatchOpenInEditorButton_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        if (ItemList.SelectedItem is not BatchOcrItem item || item.Result is null)
        {
            return;
        }

        var args = new OCRTools_App.Models.RichTextEditorArgs
        {
            Title = item.DisplayName,
            InitialText = item.Result.Text ?? string.Empty,
        };
        var editorWindow = new OCRTools_App.Windows.RichTextEditorWindow(args);
        editorWindow.Activate();
    }
}
