using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using OCRTools.Ai;
using OCRTools.Ai.BgRemoval;
using OCRTools.Ai.Enhancement;
using OCRTools.Data.Ocr;
using OCRTools_App.Models;
using OCRTools_App.Pages;
using OCRTools_App.Services;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using WinRT.Interop;

namespace OCRTools_App.Pages.Tools;

public sealed partial class BatchBgRemovePage : Page
{
    private readonly ObservableCollection<BgRemovalItem> _items = new();
    private CancellationTokenSource? _runCts;
    private bool _isRunning;

    private string CurrentModelId => AppSettings.Current.BgRemovalDefaultModelId;

    public BatchBgRemovePage()
    {
        InitializeComponent();
        ModelGate.RequiredModelId = CurrentModelId;
        ItemList.ItemsSource = _items;
        _items.CollectionChanged += (_, _) => UpdateUiState();
        UpdateUiState();
        Loaded += OnLoaded;
    }

    private static string LocalizedInferencePreferenceName(AiExecutionPreference p) =>
        p == AiExecutionPreference.CpuOnly
            ? AppResources.Get("Code_BgRemove_InferenceName_Cpu")
            : AppResources.Get("Code_BgRemove_InferenceName_Auto");

    private void UpdateBgRemoveInferenceSummary()
    {
        var name = LocalizedInferencePreferenceName(AppSettings.Current.AiExecutionPreference);
        BgRemoveInferenceSummaryText.Text = AppResources.Format("Code_BgRemove_InferenceCurrentFmt", name);
    }

    private void OpenInferenceSettings_Click(object sender, RoutedEventArgs e)
    {
        Frame?.Navigate(typeof(SettingsPage));
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateBgRemoveInferenceSummary();
        // 页面打开时预先把内置模型从 Assets 复制到用户目录，避免首次点击才报错
        var mgr = AiServices.Models;
        if (mgr is null) return;

        try
        {
            StatusInfoTextBlock.Text = AppResources.Get("Code_BgRemove_PreparingModel");
            StartButton.IsEnabled = false;
            ModelGate.RequiredModelId = CurrentModelId;
            // 内置模型可静默复制；远程模型由 ModelGate 提示用户手动下载安装
            await EnsureBundledModelIfNeededAsync(CancellationToken.None);
            await ModelGate.RefreshAsync();
            StatusInfoTextBlock.Text = AppResources.Get("Code_BgRemove_StatusIdleHint");
        }
        catch (Exception ex)
        {
            StatusInfoTextBlock.Text = AppResources.Format("Code_BgRemove_ModelLoadFailedFmt", ex.Message);
        }
        finally
        {
            UpdateUiState();
        }
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        UpdateBgRemoveInferenceSummary();
        if (e.Parameter is HistoryBatchRestoreArgs hb)
        {
            _ = RestoreFromHistoryAsync(hb.OperationId);
        }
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

    private static BgRemovalStatus MapHistoryToBgRemovalStatus(string s) =>
        s switch
        {
            OcrFileStatus.Succeeded => BgRemovalStatus.Succeeded,
            OcrFileStatus.Failed => BgRemovalStatus.Failed,
            OcrFileStatus.Cancelled => BgRemovalStatus.Cancelled,
            _ => BgRemovalStatus.Pending,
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
            StatusInfoTextBlock.Text = AppResources.Get("Code_BgRemove_HistoryLoadFailed");
            return;
        }

        if (detail is null)
        {
            StatusInfoTextBlock.Text = AppResources.Get("Code_BgRemove_HistoryLoadFailed");
            return;
        }

        _items.Clear();
        ModelGate.RequiredModelId = detail.Operation.ProviderId;
        try
        {
            await EnsureBundledModelIfNeededAsync(detail.Operation.ProviderId, CancellationToken.None);
            await ModelGate.RefreshAsync();
        }
        catch (Exception ex)
        {
            StatusInfoTextBlock.Text = AppResources.Format("Code_BgRemove_ModelLoadFailedFmt", ex.Message);
        }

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

            var item = new BgRemovalItem(sf, f.DisplayName);
            item.Status = MapHistoryToBgRemovalStatus(f.Status);
            item.ErrorMessage = f.ErrorMessage;

            // 如果有结果图片，加载结果
            if (f.Status == OcrFileStatus.Succeeded && !string.IsNullOrWhiteSpace(f.OcrImageRelativePath))
            {
                var resultPath = AppDataSession.AbsolutePathFromRelative(f.OcrImageRelativePath);
                if (File.Exists(resultPath))
                {
                    try
                    {
                        item.ResultBytes = await File.ReadAllBytesAsync(resultPath);
                        using var ms = new InMemoryRandomAccessStream();
                        using var writer = new DataWriter(ms.GetOutputStreamAt(0));
                        writer.WriteBytes(item.ResultBytes);
                        await writer.StoreAsync();
                        var bmp = new BitmapImage();
                        await bmp.SetSourceAsync(ms);
                        item.ResultPreview = bmp;
                    }
                    catch
                    {
                        // 忽略结果加载错误
                    }
                }
            }

            _items.Add(item);
            _ = LoadThumbnailAsync(item);
            loaded++;
        }

        StatusInfoTextBlock.Text = loaded > 0
            ? AppResources.Format("Code_BgRemove_RestoredFromHistoryFmt", loaded)
            : AppResources.Get("Code_BgRemove_NoImagesInHistory");
        UpdateUiState();
    }

    /// <summary>仅对 catalog 中 kind=bundled 的模型自动复制到用户目录；远程模型不自动下载。</summary>
    private static async Task EnsureBundledModelIfNeededAsync(string modelId, CancellationToken ct)
    {
        var mgr = AiServices.Models;
        if (mgr is null) return;

        var entry = mgr.Catalog.TryGet(modelId);
        if (entry is null) return;

        if (!string.Equals(entry.Source.Kind, "bundled", StringComparison.OrdinalIgnoreCase))
            return;

        var readiness = await mgr.GetReadinessAsync(modelId, ct).ConfigureAwait(true);
        if (readiness.Kind == ModelReadinessKind.Ready)
            return;

        await mgr.EnsureModelAsync(modelId, null, ct).ConfigureAwait(true);
    }

    private Task EnsureBundledModelIfNeededAsync(CancellationToken ct) =>
        EnsureBundledModelIfNeededAsync(CurrentModelId, ct);

    // ── UI 状态管理 ─────────────────────────────────────────────────────────

    private void UpdateUiState()
    {
        var count = _items.Count;
        ListHeaderText.Text = count == 0
            ? AppResources.Get("Code_BgRemove_ListHeaderEmpty")
            : AppResources.Format("Code_BgRemove_ListHeaderCountFmt", count);
        RemoveSelectedButton.IsEnabled = count > 0;
        ClearAllButton.IsEnabled = count > 0 && !_isRunning;
        StartButton.IsEnabled = count > 0 && !_isRunning;
        AddImagesButton.IsEnabled = !_isRunning;

        var doneCount = _items.Count(i => i.Status == BgRemovalStatus.Succeeded && i.ResultBytes != null);
        SaveAllButton.IsEnabled = doneCount > 0 && !_isRunning;
    }

    // ── 添加图片 ────────────────────────────────────────────────────────────

    private async void AddImagesButton_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".png");
        picker.FileTypeFilter.Add(".jpg");
        picker.FileTypeFilter.Add(".jpeg");
        picker.FileTypeFilter.Add(".bmp");
        picker.FileTypeFilter.Add(".webp");
        picker.SuggestedStartLocation = PickerLocationId.PicturesLibrary;
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.MainWindowInstance));

        var files = await picker.PickMultipleFilesAsync();
        if (files is null || files.Count == 0) return;

        foreach (var file in files)
        {
            var item = new BgRemovalItem(file, file.Name);
            _items.Add(item);
            _ = LoadThumbnailAsync(item);
        }

        StatusInfoTextBlock.Text = AppResources.Format("Code_BgRemove_AddedNImages", files.Count);
        UpdateUiState();
    }

    private static async Task LoadThumbnailAsync(BgRemovalItem item)
    {
        try
        {
            using var stream = await item.File.OpenReadAsync();
            var bmp = new BitmapImage { DecodePixelWidth = 80 };
            await bmp.SetSourceAsync(stream);
            item.Thumbnail = bmp;
        }
        catch { /* 忽略缩略图错误 */ }
    }

    // ── 移除 / 清空 ──────────────────────────────────────────────────────────

    private void RemoveSelectedButton_Click(object sender, RoutedEventArgs e)
    {
        if (ItemList.SelectedItem is BgRemovalItem item)
        {
            _items.Remove(item);
            OriginalImage.Source = null;
            ResultImage.Source = null;
            SaveSelectedButton.IsEnabled = false;
        }
        UpdateUiState();
    }

    private void ClearAllButton_Click(object sender, RoutedEventArgs e)
    {
        _items.Clear();
        OriginalImage.Source = null;
        ResultImage.Source = null;
        SaveSelectedButton.IsEnabled = false;
        StatusInfoTextBlock.Text = AppResources.Get("Code_BgRemove_ListCleared");
        UpdateUiState();
    }

    // ── 开始抠图 ────────────────────────────────────────────────────────────

    private async void StartButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isRunning || _items.Count == 0) return;

        var pending = _items.Where(i => i.Status == BgRemovalStatus.Pending).ToList();
        if (pending.Count == 0)
        {
            StatusInfoTextBlock.Text = AppResources.Get("Code_BgRemove_NoPendingImages");
            return;
        }

        // 确保模型已安装（首次或之前失败的情况）
        var mgr = AiServices.Models;
        if (mgr is null)
        {
            StatusInfoTextBlock.Text = AppResources.Get("Code_BgRemove_AiNotInitialized");
            return;
        }

        _runCts = new CancellationTokenSource();
        var token = _runCts.Token;
        _isRunning = true;
        StartButton.IsEnabled = false;
        CancelButton.IsEnabled = true;
        ProcessingProgressBar.Visibility = Visibility.Visible;
        StatusInfoTextBlock.Text = AppResources.Get("Code_BgRemove_PreparingModelShort");

        try
        {
            var readiness = await mgr.GetReadinessAsync(CurrentModelId, token);
            if (readiness.Kind != ModelReadinessKind.Ready)
            {
                StatusInfoTextBlock.Text = AppResources.Get("Code_BgRemove_ModelNotReadyUseGate");
                await ModelGate.RefreshAsync();
                _isRunning = false;
                _runCts?.Dispose();
                _runCts = null;
                StartButton.IsEnabled = true;
                CancelButton.IsEnabled = false;
                ProcessingProgressBar.Visibility = Visibility.Collapsed;
                UpdateUiState();
                return;
            }
        }
        catch (Exception ex)
        {
            StatusInfoTextBlock.Text = AppResources.Format("Code_BgRemove_ModelPrepareFailedFmt", ex.Message);
            _isRunning = false;
            _runCts?.Dispose();
            _runCts = null;
            StartButton.IsEnabled = true;
            CancelButton.IsEnabled = false;
            ProcessingProgressBar.Visibility = Visibility.Collapsed;
            return;
        }

        StatusInfoTextBlock.Text = AppResources.Format("Code_BgRemove_ProcessingN", pending.Count);
        var dq = DispatcherQueue;
        var sem = new SemaphoreSlim(1); // 抠图模型较重，串行处理防止 OOM
        var pendingForHistory = pending.ToList();

        try
        {
            var tasks = pending.Select(item => ProcessOneAsync(item, sem, dq, token));
            await Task.WhenAll(tasks);

            var doneCount = _items.Count(i => i.Status == BgRemovalStatus.Succeeded);
            var failCount = _items.Count(i => i.Status == BgRemovalStatus.Failed);
            StatusInfoTextBlock.Text = token.IsCancellationRequested
                ? AppResources.Get("Code_BgRemove_StatusCancelled")
                : failCount > 0
                    ? AppResources.Format("Code_BgRemove_CompleteWithFailuresFmt", doneCount, failCount)
                    : AppResources.Format("Code_BgRemove_CompleteAllSucceeded", doneCount);
        }
        finally
        {
            _isRunning = false;
            _runCts?.Dispose();
            _runCts = null;
            StartButton.IsEnabled = true;
            CancelButton.IsEnabled = false;
            ProcessingProgressBar.Visibility = Visibility.Collapsed;
            UpdateUiState();

            if (AppSettings.Current.HistoryEnabled && pendingForHistory.Count > 0 && XamlRoot is not null)
            {
                var copy = AppSettings.Current.HistorySourceFilePolicy switch
                {
                    HistorySourceFilePolicy.Always => true,
                    HistorySourceFilePolicy.Never => false,
                    _ => await HistoryDialogs.AskSaveSourceCopyAsync(XamlRoot),
                };

                var model = mgr?.Catalog.All.FirstOrDefault(m => m.Id == CurrentModelId);
                var modelDisplayName = model?.DisplayName ?? CurrentModelId;

                await BgRemovalHistoryRecorder.TryRecordBatchAsync(
                    pendingForHistory,
                    CurrentModelId,
                    modelDisplayName,
                    copy,
                    token.IsCancellationRequested);
            }
        }
    }

    private async Task ProcessOneAsync(
        BgRemovalItem item,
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
            dq.TryEnqueue(() => { if (item.Status == BgRemovalStatus.Pending) item.Status = BgRemovalStatus.Cancelled; });
            return;
        }

        try
        {
            if (token.IsCancellationRequested)
            {
                dq.TryEnqueue(() => item.Status = BgRemovalStatus.Cancelled);
                return;
            }

            dq.TryEnqueue(() => item.Status = BgRemovalStatus.Running);

            var bytes = await File.ReadAllBytesAsync(item.File.Path, token).ConfigureAwait(false);

            // 在线程池执行 ONNX 推理（避免阻塞 UI 线程）
            IBgRemovalRunner runner = string.Equals(CurrentModelId, "birefnet-lite", StringComparison.OrdinalIgnoreCase)
                ? AiServices.GetOrCreateBiRefNetRunner()
                : AiServices.GetOrCreateU2NetRunner();
            var resultPng = await Task.Run(() => runner.RemoveBackground(bytes), token).ConfigureAwait(false);

            dq.TryEnqueue(async () =>
            {
                item.ResultBytes = resultPng;
                item.OriginalBytes = bytes;
                item.Status = BgRemovalStatus.Succeeded;

                // 加载结果预览
                try
                {
                    using var ms = new InMemoryRandomAccessStream();
                    using var writer = new DataWriter(ms.GetOutputStreamAt(0));
                    writer.WriteBytes(resultPng);
                    await writer.StoreAsync();
                    var bmp = new BitmapImage();
                    await bmp.SetSourceAsync(ms);
                    item.ResultPreview = bmp;

                    // 如果当前选中的项就是刚刚处理完成的项，手动更新右侧预览
                    if (ItemList.SelectedItem == item)
                    {
                        ResultImage.Source = bmp;
                        SaveSelectedButton.IsEnabled = true;
                        BgReplacementPanel.SetApplyEnabled(true);
                        EnhancementPanel.SetApplyEnabled(true);
                    }
                }
                catch { /* 忽略预览加载错误 */ }
            });
        }
        catch (OperationCanceledException)
        {
            dq.TryEnqueue(() => { if (item.Status is BgRemovalStatus.Running or BgRemovalStatus.Pending) item.Status = BgRemovalStatus.Cancelled; });
        }
        catch (Exception ex)
        {
            dq.TryEnqueue(() =>
            {
                item.ErrorMessage = ex.Message;
                item.Status = BgRemovalStatus.Failed;
            });
        }
        finally
        {
            sem.Release();
        }
    }

    // ── 取消 ────────────────────────────────────────────────────────────────

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        try { _runCts?.Cancel(); } catch { }
        StatusInfoTextBlock.Text = AppResources.Get("Code_BgRemove_Cancelling");
    }

    // ── 列表选中：更新右侧预览 ───────────────────────────────────────────────

    private void ItemList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ItemList.SelectedItem is not BgRemovalItem item)
        {
            OriginalImage.Source = null;
            ResultImage.Source = null;
            SaveSelectedButton.IsEnabled = false;
            BgReplacementPanel.SetApplyEnabled(false);
            return;
        }

        OriginalImage.Source = item.Thumbnail;
        ResultImage.Source = item.ResultPreview;
        SaveSelectedButton.IsEnabled = item.Status == BgRemovalStatus.Succeeded && (item.EnhancedBytes ?? item.ResultBytes) != null;

        // 恢复该项目的背景设置
        BgReplacementPanel.SetOptions(item.AppliedBackground);
        BgReplacementPanel.SetApplyEnabled(item.HasResult);

        // 恢复该项目的增强设置
        EnhancementPanel.SetOptions(item.AppliedEnhancement);
        EnhancementPanel.SetApplyEnabled(item.HasResult);

        // 如果有原图（高清），异步加载
        _ = LoadFullOriginalAsync(item);
    }

    private async Task LoadFullOriginalAsync(BgRemovalItem item)
    {
        try
        {
            using var stream = await item.File.OpenReadAsync();
            var bmp = new BitmapImage();
            await bmp.SetSourceAsync(stream);
            if (ItemList.SelectedItem == item)
                OriginalImage.Source = bmp;
        }
        catch { /* 忽略 */ }
    }

    // ── 保存 ────────────────────────────────────────────────────────────────

    private async void SaveSelectedButton_Click(object sender, RoutedEventArgs e)
    {
        var item = ItemList.SelectedItem as BgRemovalItem;
        var bytesToSave = item?.EnhancedBytes ?? item?.ResultBytes;
        if (bytesToSave is null) return;
        await SaveSingleAsync(item!, bytesToSave);
    }

    private async void SaveAllButton_Click(object sender, RoutedEventArgs e)
    {
        var done = _items.Where(i => i.Status == BgRemovalStatus.Succeeded && (i.EnhancedBytes ?? i.ResultBytes) != null).ToList();
        if (done.Count == 0) return;

        // 选择输出目录
        var picker = new FolderPicker();
        picker.SuggestedStartLocation = PickerLocationId.PicturesLibrary;
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.MainWindowInstance));

        var folder = await picker.PickSingleFolderAsync();
        if (folder is null) return;

        var saved = 0;
        foreach (var item in done)
        {
            try
            {
                var bytes = item.EnhancedBytes ?? item.ResultBytes;
                var suffix = item.EnhancedBytes != null ? "_enhanced" : "_nobg";
                var outName = Path.GetFileNameWithoutExtension(item.DisplayName) + suffix + ".png";
                var outFile = await folder.CreateFileAsync(outName, CreationCollisionOption.GenerateUniqueName);
                await FileIO.WriteBytesAsync(outFile, bytes!);
                saved++;
            }
            catch { /* 跳过单文件失败 */ }
        }

        StatusInfoTextBlock.Text = AppResources.Format("Code_BgRemove_SavedNToFolderFmt", saved, folder.Path);
    }

    private async Task SaveSingleAsync(BgRemovalItem item, byte[] bytes)
    {
        var picker = new FileSavePicker();
        picker.SuggestedStartLocation = PickerLocationId.PicturesLibrary;
        var suffix = item.EnhancedBytes != null ? "_enhanced" : "_nobg";
        picker.SuggestedFileName = Path.GetFileNameWithoutExtension(item.DisplayName) + suffix;
        picker.FileTypeChoices.Add(AppResources.Get("Code_FileType_PngImage"), [".png"]);
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.MainWindowInstance));

        var file = await picker.PickSaveFileAsync();
        if (file is null) return;

        await FileIO.WriteBytesAsync(file, bytes);
        StatusInfoTextBlock.Text = AppResources.Format("Code_BgRemove_SavedSingleFmt", file.Name);
    }

    // ── 背景替换 ─────────────────────────────────────────────────────────────

    private void OnBackgroundOptionsChanged(object? sender, OCRTools_App.Models.BgReplacementOptions options)    {
        // 选项改变时实时预览（如果已有结果）
        if (ItemList.SelectedItem is BgRemovalItem item && item.HasResult)
        {
            _ = ApplyBackgroundPreviewAsync(item, options);
        }
    }

    private async void OnApplyBackgroundRequested(object? sender, EventArgs e)
    {
        if (ItemList.SelectedItem is not BgRemovalItem item) return;
        if (!item.HasResult) return;

        var options = BgReplacementPanel.CurrentOptions;
        await ApplyBackgroundAsync(item, options);
    }

    private async Task ApplyBackgroundPreviewAsync(BgRemovalItem item, OCRTools_App.Models.BgReplacementOptions options)
    {
        // 实时预览模式（轻量级，仅更新显示）
        try
        {
            using var foreground = SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgba32>(item.ResultBytes!);
            var aiOptions = options.ToAiOptions();
            var compositeBytes = BackgroundComposer.Composite(foreground, aiOptions, item.OriginalBytes);

            using var ms = new InMemoryRandomAccessStream();
            using var writer = new DataWriter(ms.GetOutputStreamAt(0));
            writer.WriteBytes(compositeBytes);
            await writer.StoreAsync();
            var bmp = new BitmapImage();
            await bmp.SetSourceAsync(ms);

            ResultImage.Source = bmp;
        }
        catch { /* 预览失败静默处理 */ }
    }

    private async Task ApplyBackgroundAsync(BgRemovalItem item, OCRTools_App.Models.BgReplacementOptions options)
    {
        StatusInfoTextBlock.Text = AppResources.Get("Code_BgReplacement_Applying");

        try
        {
            using var foreground = SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgba32>(item.ResultBytes!);
            var aiOptions = options.ToAiOptions();
            var compositeBytes = BackgroundComposer.Composite(foreground, aiOptions, item.OriginalBytes);

            // 存储增强结果
            item.EnhancedBytes = compositeBytes;
            item.AppliedBackground = options;

            // 更新预览
            using var ms = new InMemoryRandomAccessStream();
            using var writer = new DataWriter(ms.GetOutputStreamAt(0));
            writer.WriteBytes(compositeBytes);
            await writer.StoreAsync();
            var bmp = new BitmapImage();
            await bmp.SetSourceAsync(ms);
            item.EnhancedPreview = bmp;

            if (ItemList.SelectedItem == item)
            {
                ResultImage.Source = bmp;
            }

            StatusInfoTextBlock.Text = AppResources.Get("Code_BgReplacement_Applied");
        }
        catch (Exception ex)
        {
            StatusInfoTextBlock.Text = AppResources.Format("Code_BgReplacement_FailedFmt", ex.Message);
        }
    }

    // ── 图像增强 ─────────────────────────────────────────────────────────────

    private async void OnApplyEnhancementRequested(object? sender, EventArgs e)
    {
        if (ItemList.SelectedItem is not BgRemovalItem item) return;
        if (!item.HasResult) return;

        var options = EnhancementPanel.CurrentOptions;
        await ApplyEnhancementAsync(item, options);
    }

    private async Task ApplyEnhancementAsync(BgRemovalItem item, ImageEnhancementOptions options)
    {
        StatusInfoTextBlock.Text = AppResources.Get("Code_Enhancement_Applying");
        ProcessingProgressBar.Visibility = Visibility.Visible;

        // 增强的源：优先用背景合成后的结果，否则用抠图结果
        var sourceBytes = item.EnhancedBytes ?? item.ResultBytes;
        if (sourceBytes is null)
        {
            ProcessingProgressBar.Visibility = Visibility.Collapsed;
            return;
        }

        try
        {
            byte[] enhancedBytes;

            if (options.AiSuperResolution)
            {
                var mgr = AiServices.Models;
                if (mgr is null)
                {
                    StatusInfoTextBlock.Text = AppResources.Get("Code_BgRemove_AiNotInitialized");
                    return;
                }

                var readiness = await mgr.GetReadinessAsync("realesrgan-x2plus", CancellationToken.None);
                if (readiness.Kind != ModelReadinessKind.Ready)
                {
                    StatusInfoTextBlock.Text = AppResources.Get("Code_Enhancement_AiModelNotReady");
                    return;
                }

                var aiOpts = new ImageEnhanceOptions
                {
                    AiSuperResolution = true,
                    AutoEnhance = options.AutoEnhance,
                    Brightness  = options.Brightness,
                    Contrast    = options.Contrast,
                    Saturation  = options.Saturation,
                    Sharpness   = options.Sharpness,
                };

                var runner = AiServices.GetOrCreateEsrganRunner();
                enhancedBytes = await Task.Run(() => runner.Enhance(sourceBytes, aiOpts));
            }
            else
            {
                var aiOpts = new ImageEnhanceOptions
                {
                    AutoEnhance = options.AutoEnhance,
                    Brightness  = options.Brightness,
                    Contrast    = options.Contrast,
                    Saturation  = options.Saturation,
                    Sharpness   = options.Sharpness,
                };

                enhancedBytes = await Task.Run(() => ImageSharpEnhancer.Instance.Enhance(sourceBytes, aiOpts));
            }

            item.EnhancedBytes = enhancedBytes;
            item.AppliedEnhancement = options;

            using var ms = new InMemoryRandomAccessStream();
            using var writer = new DataWriter(ms.GetOutputStreamAt(0));
            writer.WriteBytes(enhancedBytes);
            await writer.StoreAsync();
            var bmp = new BitmapImage();
            await bmp.SetSourceAsync(ms);
            item.EnhancedPreview = bmp;

            if (ItemList.SelectedItem == item)
            {
                ResultImage.Source = bmp;
                SaveSelectedButton.IsEnabled = true;
            }

            StatusInfoTextBlock.Text = AppResources.Get("Code_Enhancement_Applied");
        }
        catch (Exception ex)
        {
            StatusInfoTextBlock.Text = AppResources.Format("Code_Enhancement_FailedFmt", ex.Message);
        }
        finally
        {
            ProcessingProgressBar.Visibility = Visibility.Collapsed;
        }
    }
}
