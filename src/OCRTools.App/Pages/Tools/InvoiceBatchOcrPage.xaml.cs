using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using OCRTools.Ai;
using OCRTools.Data.Ocr;
using OCRTools.OcrProviders;
using OCRTools_App.Models;
using OCRTools_App.Services;
using OCRTools.ImageSmartPreprocess.RoiMasking;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using WinRT.Interop;

namespace OCRTools_App.Pages.Tools;

public sealed partial class InvoiceBatchOcrPage : Page
{
    private readonly ObservableCollection<InvoiceBatchItem> _items = new();
    private readonly System.Collections.Generic.List<InvoiceTemplate> _templates = new();
    private readonly PdfToImageService _pdfToImage = new();
    private InvoiceTemplate? _currentTemplate;
    private CancellationTokenSource? _runCts;
    private bool _running;
    private InvoiceBatchItem? _currentItem;
    private (uint Width, uint Height)? _currentImageSize;
    private (uint Width, uint Height)? _currentTemplateImageSize;
    private string _lastProviderSettingsId = string.Empty;
    private string _lastProviderDisplayName = string.Empty;
    private bool _isOcrReady = true;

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

    public InvoiceBatchOcrPage()
    {
        InitializeComponent();
        ItemList.ItemsSource = _items;
        _items.CollectionChanged += (_, _) => UpdateExportButtonState();
        PreviewHost.SizeChanged += (_, _) => RedrawRois();
        Loaded += InvoiceBatchOcrPage_Loaded;
        _ = LoadTemplatesAsync();
    }

    private async void InvoiceBatchOcrPage_Loaded(object sender, RoutedEventArgs e)
    {
        // 初始化OCR引擎门禁
        OcrEngineGate.RequiredModelId = CurrentOcrEngineModelId;
        await OcrEngineGate.RefreshAsync();

        // 检查OCR组件就绪状态并缓存
        _isOcrReady = await CheckOcrReadyAsync();

        // 根据模型就绪状态设置初始按钮状态
        UpdateStartButtonState();
    }

    /// <summary>检查OCR组件是否就绪</summary>
    private async Task<bool> CheckOcrReadyAsync()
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

    /// <summary>更新开始识别按钮状态（基于缓存的OCR就绪状态）</summary>
    private void UpdateStartButtonState()
    {
        StartButton.IsEnabled = _isOcrReady && _items.Count > 0 && !_running;
    }

    protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is HistoryBatchRestoreArgs hb)
        {
            _ = RestoreFromHistoryAsync(hb.OperationId);
        }
    }

    private async Task LoadTemplatesAsync()
    {
        var repo = AppDataSession.InvoiceTemplateRepository;
        if (repo is null)
        {
            TemplateHintTextBlock.Text = AppResources.Get("Code_InvoiceBatch_TemplateNotInitialized");
            return;
        }

        _templates.Clear();
        var rows = await repo.ListTemplatesAsync();
        foreach (var r in rows)
        {
            // 与模板页使用同一 JSON 结构：字段在 Json 中，样例图在 SampleImageBytes
            try
            {
                var dto = System.Text.Json.JsonSerializer.Deserialize<InvoiceTemplateDto>(r.Json) ?? new InvoiceTemplateDto();
                _templates.Add(new InvoiceTemplate
                {
                    Id = r.Id,
                    Name = r.Name,
                    Fields = dto.Fields.Select(f => new InvoiceFieldDefinition
                    {
                        FieldKey = f.FieldKey ?? string.Empty,
                        DisplayName = f.DisplayName ?? string.Empty,
                        Rect = new global::Windows.Foundation.Rect(f.X, f.Y, f.W, f.H),
                    }).Where(f => !string.IsNullOrWhiteSpace(f.FieldKey)).ToList(),
                    SampleImageBytes = r.SampleImageBytes,
                });
            }
            catch
            {
                _templates.Add(new InvoiceTemplate { Id = r.Id, Name = r.Name, Fields = new System.Collections.Generic.List<InvoiceFieldDefinition>(), SampleImageBytes = r.SampleImageBytes });
            }
        }

        TemplateComboBox.ItemsSource = _templates.Select(t => t.Name).ToList();

        var preferred = AppSettings.Current.InvoiceDefaultTemplateId;
        var idx = !string.IsNullOrWhiteSpace(preferred) ? _templates.FindIndex(t => t.Id == preferred) : -1;
        TemplateComboBox.SelectedIndex = idx >= 0 ? idx : (_templates.Count > 0 ? 0 : -1);
        ApplyCurrentTemplate();
    }

    private void TemplateComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var idx = TemplateComboBox.SelectedIndex;
        _currentTemplate = idx >= 0 && idx < _templates.Count ? _templates[idx] : null;
        if (_currentTemplate is not null)
        {
            AppSettings.Current.InvoiceDefaultTemplateId = _currentTemplate.Id;
        }

        ApplyCurrentTemplate();
        _ = PrepareAllItemsForCurrentTemplateAsync();
        RedrawRois();
    }

    private void ApplyCurrentTemplate()
    {
        if (_currentTemplate is null)
        {
            TemplateHintTextBlock.Text = AppResources.Get("Code_InvoiceBatch_TemplateNotSelected");
            _currentTemplateImageSize = null;
            return;
        }

        TemplateHintTextBlock.Text = AppResources.Format("Code_InvoiceBatch_TemplateWithName", _currentTemplate.Name);

        // 将当前条目的字段集合切换为模板字段（保留已有值时按 FieldKey 迁移）
        if (_currentItem is null)
        {
            return;
        }

        ApplyTemplateFieldsToItem(_currentItem);
        FieldList.ItemsSource = _currentItem.Fields;
    }

    /// <summary>
    /// 按当前模板重建 <paramref name="item"/> 的字段行（按 FieldKey 保留已有值）。
    /// 若用户未在列表中选中过任何文件就点「开始识别」，也必须调用此方法，否则 <see cref="ApplyOcrResultToFields"/> 无法在首次识别时按模板键匹配。
    /// </summary>
    private void ApplyTemplateFieldsToItem(InvoiceBatchItem item)
    {
        if (_currentTemplate is null)
        {
            return;
        }

        var existing = item.Fields.ToDictionary(f => f.FieldKey, f => f);
        item.Fields.Clear();
        foreach (var def in _currentTemplate.Fields)
        {
            if (existing.TryGetValue(def.FieldKey, out var old))
            {
                item.Fields.Add(new InvoiceFieldValue
                {
                    FieldKey = def.FieldKey,
                    DisplayName = def.DisplayName,
                    Value = old.Value,
                    IsEdited = old.IsEdited,
                    Confidence = old.Confidence,
                });
            }
            else
            {
                item.Fields.Add(new InvoiceFieldValue { FieldKey = def.FieldKey, DisplayName = def.DisplayName, Value = string.Empty });
            }
        }

        // 若模板为空，回退全文
        if (item.Fields.Count == 0)
        {
            item.Fields.Add(new InvoiceFieldValue { FieldKey = "_fulltext", DisplayName = AppResources.Get("Code_InvoiceBatch_FulltextField"), Value = item.Result?.Text ?? string.Empty });
        }
    }

    private void UpdateExportButtonState()
    {
        ExportXlsxButton.IsEnabled = !_running && _items.Any(i => i.Status == BatchItemStatus.Succeeded);
    }

    private void SetRunningState(bool running)
    {
        _running = running;
        UpdateStartButtonState();
        CancelButton.IsEnabled = running;
        AddFilesButton.IsEnabled = !running;
        RemoveSelectedButton.IsEnabled = !running;
        ClearAllButton.IsEnabled = !running;
        UpdateExportButtonState();
    }

    private async void AddFilesButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".png");
            picker.FileTypeFilter.Add(".jpg");
            picker.FileTypeFilter.Add(".jpeg");
            picker.FileTypeFilter.Add(".bmp");
            picker.FileTypeFilter.Add(".webp");
            picker.FileTypeFilter.Add(".pdf");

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
                await AddFileAsItemsAsync(file);
            }

            StatusTextBlock.Text = AppResources.Format("Code_Batch_AddedN", files.Count);
            UpdateStartButtonState();
            UpdateExportButtonState();
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = AppResources.Format("Code_Format_Error", ex.Message);
        }
    }

    private async Task AddFileAsItemsAsync(StorageFile file)
    {
        if (string.Equals(file.FileType, ".pdf", StringComparison.OrdinalIgnoreCase))
        {
            await AddPdfAsItemsAsync(file);
            return;
        }

        if (!InvoiceBatchItem.IsSupportedImageFile(file.FileType))
        {
            return;
        }

        var bytes = await File.ReadAllBytesAsync(file.Path);
        var imgItem = InvoiceBatchItem.FromImageFile(file, bytes);
        _items.Add(imgItem);
        await LoadThumbnailAsync(imgItem);

        // 若已选择带样例图的模板，导入时立即按模板尺寸预处理，保证预览与 ROI 坐标一致
        if (_currentTemplateImageSize is { } target)
        {
            try
            {
                imgItem.PreparedImageBytes = await ResizeToPngAsync(bytes, target.Width, target.Height).ConfigureAwait(true);
            }
            catch
            {
                imgItem.PreparedImageBytes = null;
            }
        }
    }

    private async Task AddPdfAsItemsAsync(StorageFile file)
    {
        try
        {
            // 临时策略：只取第一页，先转成图片 bytes，让后续 OCR 流程复用图片路径。
            var options = new ConversionOptions
            {
                Dpi = 300,
                Format = ImageOutputFormat.Png,
                ColorMode = ColorMode.Rgb,
                PageMode = PageConversionMode.SeparatePages,
                JpegQuality = 90,
                FileNameTemplate = "{name}_page{page}",
            };

            var (pngBytes, _, _) = await _pdfToImage.RenderPageEncodedAsync(file.Path, 0, options);
            var displayName = $"{file.Name} - p1";
            var item = InvoiceBatchItem.FromPdfPage(file, 0, pngBytes, displayName);
            _items.Add(item);
            await LoadThumbnailAsync(item);

            if (_currentTemplateImageSize is { } target)
            {
                try
                {
                    item.PreparedImageBytes = await ResizeToPngAsync(pngBytes, target.Width, target.Height).ConfigureAwait(true);
                }
                catch
                {
                    item.PreparedImageBytes = null;
                }
            }
        }
        catch (Exception ex)
        {
            var item = InvoiceBatchItem.FromPdfPlaceholder(file);
            item.Status = BatchItemStatus.Failed;
            item.ErrorMessage = AppResources.Get("Code_InvoiceBatch_PdfConvertFailed") + ex.Message;
            _items.Add(item);
        }
    }

    private static async Task LoadThumbnailAsync(InvoiceBatchItem item)
    {
        try
        {
            if (item.ImageBytes is not { Length: > 0 } bytes)
            {
                return;
            }

            await using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            await bmp.SetSourceAsync(ms.AsRandomAccessStream());
            item.Thumbnail = bmp;
        }
        catch
        {
            // ignore thumbnail errors
        }
    }

    private void RemoveSelectedButton_Click(object sender, RoutedEventArgs e)
    {
        if (_running)
        {
            return;
        }

        var selected = ItemList.SelectedItems.Cast<InvoiceBatchItem>().ToList();
        foreach (var it in selected)
        {
            _items.Remove(it);
        }

        UpdateStartButtonState();
        UpdateExportButtonState();
    }

    private void ClearAllButton_Click(object sender, RoutedEventArgs e)
    {
        if (_running)
        {
            return;
        }

        _items.Clear();
        PreviewImage.Source = null;
        RoiCanvas.Children.Clear();
        FieldList.ItemsSource = null;
        UpdateStartButtonState();
        UpdateExportButtonState();
    }

    private async void StartButton_Click(object sender, RoutedEventArgs e)
    {
        if (_running || _items.Count == 0)
        {
            return;
        }

        if (_currentTemplate is null)
        {
            StatusTextBlock.Text = AppResources.Get("Code_InvoiceTemplate_SelectTemplateFirst");
            return;
        }

        var providerId = OcrProviderIds.Parse(AppSettings.Current.DefaultOcrProviderId);
        if (!App.OcrProviders.TryGet(providerId, out var provider))
        {
            StatusTextBlock.Text = AppResources.Get("Code_ImageOcr_ProviderNotRegistered");
            return;
        }

        _lastProviderSettingsId = AppSettings.Current.DefaultOcrProviderId;
        _lastProviderDisplayName = provider.DisplayName;

        _runCts?.Cancel();
        _runCts = new CancellationTokenSource();
        var ct = _runCts.Token;

        SetRunningState(true);
        StatusTextBlock.Text = AppResources.Get("Code_InvoiceBatch_Recognizing");

        var success = 0;
        var failed = 0;
        var wasCancelled = false;
        try
        {
            foreach (var item in _items)
            {
                ct.ThrowIfCancellationRequested();

                var bytes = item.PreparedImageBytes ?? item.ImageBytes;
                if (bytes is not { Length: > 0 })
                {
                    item.Status = BatchItemStatus.Failed;
                    item.ErrorMessage = AppResources.Get("Code_InvoiceBatch_ImageEmpty");
                    failed++;
                    continue;
                }

                item.Status = BatchItemStatus.Running;
                item.ErrorMessage = null;

                OcrResult result;
                try
                {
                    // umi-ocr：当模板 ROI 仅覆盖值区时，先将 ROI 外区域涂白再识别，可显著减少“键:值”粘连导致的误回填。
                    // 仍然保持“一图一次 OCR”，坐标不变，批量性能影响很小。
                    if (providerId == OcrProviderId.UmiOcr && _currentTemplate is { Fields.Count: > 0 })
                    {
                        try
                        {
                            var rois = _currentTemplate.Fields
                                .Select(f => (f.Rect.X, f.Rect.Y, f.Rect.Width, f.Rect.Height))
                                .Where(r => r.Width > 1 && r.Height > 1)
                                .ToList();

                            // 外扩像素：避免框得太紧截断字符；数值不宜过大，以免相邻 ROI 融合带入标签文字。
                            const int padPx = 1;
                            var masked = RoiOutsideWhiteMasker.MaskOutsideToWhitePng(bytes, rois, paddingPx: padPx);
                            if (masked is { Length: > 0 })
                            {
                                bytes = masked;
                            }
                        }
                        catch
                        {
                            // 遮罩失败不阻断 OCR，回退原图
                        }
                    }

                    result = await provider.RecognizeAsync(new OcrRequest(bytes), ct).ConfigureAwait(true);
                }
                catch (OperationCanceledException)
                {
                    item.Status = BatchItemStatus.Cancelled;
                    item.ErrorMessage = null;
                    throw;
                }
                catch (Exception ex)
                {
                    item.Status = BatchItemStatus.Failed;
                    item.ErrorMessage = ex.Message;
                    failed++;
                    continue;
                }

                item.Result = result;
                ApplyOcrResultToFields(item, result, providerId);
                item.Status = BatchItemStatus.Succeeded;
                item.ErrorMessage = null;
                success++;
            }
        }
        catch (OperationCanceledException)
        {
            StatusTextBlock.Text = AppResources.Get("Code_InvoiceBatch_Cancelled");
            wasCancelled = true;
        }
        finally
        {
            SetRunningState(false);
            StatusTextBlock.Text = AppResources.Format("Code_InvoiceBatch_CompleteSummary", success, failed, _items.Count);
            UpdateExportButtonState();

            // 写入历史记录（不影响主流程）
            if (AppSettings.Current.HistoryEnabled && XamlRoot is not null)
            {
                var copy = AppSettings.Current.HistorySourceFilePolicy switch
                {
                    HistorySourceFilePolicy.Always => true,
                    HistorySourceFilePolicy.Never => false,
                    _ => await HistoryDialogs.AskSaveSourceCopyAsync(XamlRoot),
                };

                await OcrHistoryRecorder.TryRecordInvoiceBatchAsync(
                    _items.ToList(),
                    _lastProviderSettingsId.Length > 0 ? _lastProviderSettingsId : AppSettings.Current.DefaultOcrProviderId,
                    _lastProviderDisplayName.Length > 0 ? _lastProviderDisplayName : provider.DisplayName,
                    _currentTemplate?.Id,
                    _currentTemplate?.Name,
                    copy,
                    wasCancelled,
                    engineDetailJson: null,
                    cancellationToken: default).ConfigureAwait(true);
            }
        }
    }

    private static string? PickExistingAbsolutePath(OCRTools.Data.Ocr.OcrOperationFileRow f)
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

        if (!string.IsNullOrWhiteSpace(f.SourceOriginalPath) && File.Exists(f.SourceOriginalPath))
        {
            return f.SourceOriginalPath;
        }

        return null;
    }

    private async Task RestoreFromHistoryAsync(string operationId)
    {
        var repo = AppDataSession.HistoryRepository;
        if (repo is null)
        {
            return;
        }

        OCRTools.Data.Ocr.OcrOperationDetail? detail;
        try
        {
            detail = await repo.GetOperationWithFilesAsync(operationId).ConfigureAwait(true);
        }
        catch
        {
            return;
        }

        if (detail is null)
        {
            return;
        }

        _items.Clear();
        _currentItem = null;
        _currentImageSize = null;
        PreviewImage.Source = null;
        RoiCanvas.Children.Clear();

        // 恢复模板下拉框（尽量按历史时的默认模板回填；若找不到也不阻塞恢复）
        if (!string.IsNullOrWhiteSpace(AppSettings.Current.InvoiceDefaultTemplateId))
        {
            var idx = _templates.FindIndex(t => t.Id == AppSettings.Current.InvoiceDefaultTemplateId);
            if (idx >= 0)
            {
                TemplateComboBox.SelectedIndex = idx;
            }
        }

        foreach (var f in detail.Files.OrderBy(x => x.SortOrder))
        {
            var abs = PickExistingAbsolutePath(f);
            if (abs is null)
            {
                continue;
            }

            byte[] bytes;
            try
            {
                bytes = await File.ReadAllBytesAsync(abs).ConfigureAwait(true);
            }
            catch
            {
                continue;
            }

            var item = InvoiceBatchItem.FromHistoryImageBytes(f.DisplayName, bytes);
            item.Status = f.Status switch
            {
                OcrFileStatus.Succeeded => BatchItemStatus.Succeeded,
                OcrFileStatus.Failed => BatchItemStatus.Failed,
                OcrFileStatus.Cancelled => BatchItemStatus.Cancelled,
                _ => BatchItemStatus.Pending,
            };
            item.ErrorMessage = f.ErrorMessage;

            // OCR 结果
            if (!string.IsNullOrWhiteSpace(f.ResultJson))
            {
                var pid = OcrProviderIds.Parse(detail.Operation.ProviderId);
                item.Result = OcrPersistMapper.FromResultJson(f.ResultJson, pid);
            }

            // 字段值（ResultPlain 里存的是 JSON）
            if (!string.IsNullOrWhiteSpace(f.ResultPlain))
            {
                try
                {
                    var dtos = System.Text.Json.JsonSerializer.Deserialize<List<HistoryInvoiceFieldDto>>(f.ResultPlain);
                    if (dtos is { Count: > 0 })
                    {
                        item.Fields.Clear();
                        foreach (var d in dtos)
                        {
                            item.Fields.Add(new InvoiceFieldValue
                            {
                                FieldKey = d.FieldKey ?? string.Empty,
                                DisplayName = d.DisplayName ?? string.Empty,
                                Value = d.Value ?? string.Empty,
                                IsEdited = d.IsEdited,
                                Confidence = d.Confidence,
                            });
                        }
                        // 刷新待复核统计
                        item.RefreshReviewStats();
                    }
                }
                catch
                {
                    // ignore
                }
            }

            _items.Add(item);
        }

        if (_items.Count > 0)
        {
            ItemList.SelectedIndex = 0;
        }
    }

    private sealed class HistoryInvoiceFieldDto
    {
        public string? FieldKey { get; set; }
        public string? DisplayName { get; set; }
        public string? Value { get; set; }
        public bool IsEdited { get; set; }
        public double? Confidence { get; set; }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        _runCts?.Cancel();
    }

    private void ApplyOcrResultToFields(InvoiceBatchItem item, OcrResult result, OcrProviderId providerId)
    {
        // 不覆盖用户手改字段
        if (_currentTemplate is { Fields.Count: > 0 } template)
        {
            // 与列表选中项无关：每条队列项在回填前都必须具备与模板一致的 FieldKey，否则仅含初始 _fulltext 时无法匹配
            ApplyTemplateFieldsToItem(item);

            foreach (var def in template.Fields)
            {
                var fv = item.Fields.FirstOrDefault(x => string.Equals(x.FieldKey, def.FieldKey, StringComparison.Ordinal));
                if (fv is null || fv.IsEdited)
                {
                    continue;
                }

                if (providerId == OcrProviderId.UmiOcr && result.Lines is { Count: > 0 })
                {
                    var (text, conf) = InvoiceRoiTextExtractor.ExtractByWords(result, def.Rect);
                    fv.IsEdited = false;
                    fv.Value = text;
                    fv.IsEdited = false;
                    fv.Confidence = conf;
                }
                else
                {
                    // 其它引擎：先填空（后续可加“裁剪 ROI 再 OCR”兜底）
                    fv.IsEdited = false;
                    fv.Value = fv.Value ?? string.Empty;
                    fv.IsEdited = false;
                    fv.Confidence = null;
                }
            }

            return;
        }

        // 无模板：回退全文字段
        var full = item.Fields.FirstOrDefault(f => string.Equals(f.FieldKey, "_fulltext", StringComparison.Ordinal));
        if (full is not null && !full.IsEdited)
        {
            full.IsEdited = false;
            full.Value = result.Text ?? string.Empty;
            full.IsEdited = false;
            full.Confidence = null;
        }

        // 刷新待复核统计
        item.RefreshReviewStats();
    }

    private async void ExportXlsxButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileSavePicker();
            picker.FileTypeChoices.Add("Excel", new[] { ".xlsx" });
            picker.SuggestedFileName = "invoice_export";

            if (App.MainWindowInstance is not null)
            {
                var hwnd = WindowNative.GetWindowHandle(App.MainWindowInstance);
                InitializeWithWindow.Initialize(picker, hwnd);
            }

            var file = await picker.PickSaveFileAsync();
            if (file is null)
            {
                return;
            }

            await using var stream = await file.OpenStreamForWriteAsync();
            stream.SetLength(0);

            InvoiceXlsxExporter.Export(_items.Where(x => x.Status == BatchItemStatus.Succeeded).ToList(), stream);
            await TryPersistOperationAsync().ConfigureAwait(true);
            StatusTextBlock.Text = AppResources.Get("Code_InvoiceBatch_Exported");
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = AppResources.Format("Code_Format_Error", ex.Message);
        }
    }

    private void TemplateButton_Click(object sender, RoutedEventArgs e)
    {
        Frame.Navigate(typeof(InvoiceTemplateConfigPage));
    }

    private void ItemList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ItemList.SelectedItem is not InvoiceBatchItem item)
        {
            PreviewImage.Source = null;
            RoiCanvas.Children.Clear();
            FieldList.ItemsSource = null;
            _currentItem = null;
            _currentImageSize = null;
            return;
        }

        _ = ShowItemAsync(item);
    }

    private async Task ShowItemAsync(InvoiceBatchItem item)
    {
        try
        {
            _currentItem = item;
            var bytes = item.PreparedImageBytes ?? item.ImageBytes;
            if (bytes is not { Length: > 0 })
            {
                PreviewImage.Source = null;
                RoiCanvas.Children.Clear();
                FieldList.ItemsSource = null;
                _currentImageSize = null;
                return;
            }

            await using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            await bmp.SetSourceAsync(ms.AsRandomAccessStream());
            PreviewImage.Source = bmp;

            // ROI 映射必须以「实际显示的位图像素尺寸」为基准，而不是 BitmapDecoder 的 PixelWidth/Height。
            // 否则在某些图片（例如带 EXIF 方向信息）上，decoder 尺寸与显示尺寸不一致，会导致 ROI 反显整体错位。
            _currentImageSize = bmp.PixelWidth > 0 && bmp.PixelHeight > 0
                ? ((uint)bmp.PixelWidth, (uint)bmp.PixelHeight)
                : await TryGetImageSizeAsync(bytes);

            // 预览坐标系=像素坐标（与模板页一致）
            if (_currentImageSize is { } size)
            {
                PreviewGrid.Width = size.Width;
                PreviewGrid.Height = size.Height;
                PreviewImage.Width = size.Width;
                PreviewImage.Height = size.Height;
                RoiCanvas.Width = size.Width;
                RoiCanvas.Height = size.Height;
            }

            await Task.Yield();
            FitPreviewToHost();
            ApplyCurrentTemplate();
            FieldList.SelectedIndex = item.Fields.Count > 0 ? 0 : -1;
            RedrawRois();
        }
        catch
        {
            // ignore
        }
    }

    private void FieldList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        RedrawRois();
    }

    private void PreviewScroll_ViewChanged(object sender, ScrollViewerViewChangedEventArgs e) => RedrawRois();

    private void PreviewImage_SizeChanged(object sender, SizeChangedEventArgs e) => RedrawRois();

    // 图片拖拽平移相关
    private bool _isDragging;
    private global::Windows.Foundation.Point _lastPointerPosition;
    private double _dragStartHorizontalOffset;
    private double _dragStartVerticalOffset;

    private void PreviewScroll_PointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse)
        {
            var properties = e.GetCurrentPoint(PreviewScroll).Properties;
            if (!properties.IsLeftButtonPressed)
            {
                return;
            }
        }

        _isDragging = true;
        _lastPointerPosition = e.GetCurrentPoint(PreviewScroll).Position;
        _dragStartHorizontalOffset = PreviewScroll.HorizontalOffset;
        _dragStartVerticalOffset = PreviewScroll.VerticalOffset;
        PreviewScroll.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void PreviewScroll_PointerMoved(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (!_isDragging)
        {
            return;
        }

        var currentPosition = e.GetCurrentPoint(PreviewScroll).Position;
        var deltaX = _lastPointerPosition.X - currentPosition.X;
        var deltaY = _lastPointerPosition.Y - currentPosition.Y;

        PreviewScroll.ChangeView(
            _dragStartHorizontalOffset + deltaX,
            _dragStartVerticalOffset + deltaY,
            null,
            true);

        e.Handled = true;
    }

    private void PreviewScroll_PointerReleased(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (!_isDragging)
        {
            return;
        }

        _isDragging = false;
        PreviewScroll.ReleasePointerCapture(e.Pointer);
        e.Handled = true;
    }

    private void FitPreviewToHost()
    {
        if (_currentImageSize is not { } size)
        {
            PreviewScroll.ChangeView(null, null, 1.0f);
            return;
        }

        var vw = Math.Max(1.0, PreviewHost.ActualWidth);
        var vh = Math.Max(1.0, PreviewHost.ActualHeight);
        var iw = Math.Max(1.0, (double)size.Width);
        var ih = Math.Max(1.0, (double)size.Height);
        var fit = Math.Min(vw / iw, vh / ih);
        fit = Math.Clamp(fit, PreviewScroll.MinZoomFactor, PreviewScroll.MaxZoomFactor);
        PreviewScroll.ChangeView(null, null, (float)fit);
    }

    private void RedrawRois()
    {
        RoiCanvas.Children.Clear();

        if (_currentItem is null || _currentImageSize is not { } size)
        {
            return;
        }

        var fields = _currentItem.Fields;
        if (fields.Count == 0)
        {
            return;
        }

        var selectedKey = (FieldList.SelectedItem as InvoiceFieldValue)?.FieldKey;
        RoiCanvas.Width = size.Width;
        RoiCanvas.Height = size.Height;

        if (_currentTemplate is { Fields.Count: > 0 })
        {
            foreach (var def in _currentTemplate.Fields)
            {
                DrawRoi(def.Rect, label: def.DisplayName, isSelected: selectedKey == def.FieldKey);
            }
        }
        else
        {
            var roi = new global::Windows.Foundation.Rect(0, 0, size.Width, size.Height);
            DrawRoi(roi, label: fields[0].DisplayName, isSelected: selectedKey == fields[0].FieldKey);
        }
    }

    private void DrawRoi(global::Windows.Foundation.Rect roiPixels, string label, bool isSelected)
    {
        var x = roiPixels.X;
        var y = roiPixels.Y;
        var w = roiPixels.Width;
        var h = roiPixels.Height;

        // 与模板页保持一致：选中橙色，未选中绿色
        var border = new Border
        {
            Width = w,
            Height = h,
            BorderThickness = new Thickness(isSelected ? 2 : 1),
            CornerRadius = new CornerRadius(6),
            BorderBrush = isSelected
                ? (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemFillColorCautionBrush"]
                : (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemFillColorSuccessBrush"],
            Background = isSelected
                ? (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemFillColorCautionBrush"]
                : (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemFillColorSuccessBrush"],
            Opacity = 0.18,
        };
        Canvas.SetLeft(border, x);
        Canvas.SetTop(border, y);
        RoiCanvas.Children.Add(border);

        var tag = new TextBlock
        {
            Text = label,
            FontSize = 11,
            Opacity = 0.9,
        };
        Canvas.SetLeft(tag, x + 6);
        Canvas.SetTop(tag, System.Math.Max(0, y - 18));
        RoiCanvas.Children.Add(tag);
    }

    private static async Task<(uint Width, uint Height)?> TryGetImageSizeAsync(byte[] bytes)
    {
        try
        {
            await using var ms = new MemoryStream(bytes);
            var ras = ms.AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(ras);
            return (decoder.PixelWidth, decoder.PixelHeight);
        }
        catch
        {
            return null;
        }
    }

    private async Task PrepareAllItemsForCurrentTemplateAsync()
    {
        var target = await TryGetTemplateImageSizeAsync().ConfigureAwait(true);
        _currentTemplateImageSize = target;
        if (target is null)
        {
            foreach (var it in _items)
            {
                it.PreparedImageBytes = null;
            }

            if (_currentItem is not null)
            {
                _ = ShowItemAsync(_currentItem);
            }
            return;
        }

        foreach (var it in _items)
        {
            if (it.ImageBytes is not { Length: > 0 } src)
            {
                it.PreparedImageBytes = null;
                continue;
            }

            try
            {
                it.PreparedImageBytes = await ResizeToPngAsync(src, target.Value.Width, target.Value.Height).ConfigureAwait(true);
            }
            catch
            {
                it.PreparedImageBytes = null;
            }
        }

        if (_currentItem is not null)
        {
            _ = ShowItemAsync(_currentItem);
        }
    }

    private async Task<(uint Width, uint Height)?> TryGetTemplateImageSizeAsync()
    {
        if (_currentTemplate?.SampleImageBytes is not { Length: > 0 } bytes)
        {
            return null;
        }

        return await TryGetImageSizeAsync(bytes).ConfigureAwait(true);
    }

    private static async Task<byte[]> ResizeToPngAsync(byte[] srcBytes, uint targetW, uint targetH)
    {
        await using var ms = new MemoryStream(srcBytes);
        var ras = ms.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(ras);

        var transform = new BitmapTransform
        {
            ScaledWidth = targetW,
            ScaledHeight = targetH,
            InterpolationMode = BitmapInterpolationMode.Fant,
        };

        var pixelData = await decoder.GetPixelDataAsync(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Premultiplied,
            transform,
            ExifOrientationMode.RespectExifOrientation,
            ColorManagementMode.DoNotColorManage);

        var outStream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, outStream);
        encoder.SetPixelData(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Premultiplied,
            targetW,
            targetH,
            decoder.DpiX,
            decoder.DpiY,
            pixelData.DetachPixelData());
        await encoder.FlushAsync();

        outStream.Seek(0);
        using var reader = new DataReader(outStream);
        var size = (uint)outStream.Size;
        await reader.LoadAsync(size);
        var bytes = new byte[size];
        reader.ReadBytes(bytes);
        return bytes;
    }

    private async Task TryPersistOperationAsync()
    {
        var repo = AppDataSession.InvoiceBatchRepository;
        if (repo is null)
        {
            return;
        }

        // 只持久化成功项（含原图 bytes 与字段值），避免无意义膨胀
        var succeeded = _items.Where(i => i.Status == BatchItemStatus.Succeeded).ToList();
        if (succeeded.Count == 0)
        {
            return;
        }

        try
        {
            var opId = Guid.NewGuid().ToString("N");
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var op = new OCRTools.Data.Invoice.InvoiceBatchOperationInsert
            {
                Id = opId,
                CreatedAtUnixMs = now,
                TemplateId = null,
                ProviderId = string.IsNullOrWhiteSpace(_lastProviderSettingsId) ? AppSettings.Current.DefaultOcrProviderId : _lastProviderSettingsId,
                ProviderDisplayName = string.IsNullOrWhiteSpace(_lastProviderDisplayName) ? "-" : _lastProviderDisplayName,
                Title = AppResources.Format("Code_InvoiceBatch_HistoryTitle", succeeded.Count),
                Status = "exported",
                FileCount = _items.Count,
                SuccessCount = succeeded.Count,
                FailedCount = _items.Count - succeeded.Count,
            };

            var files = succeeded.Select((item, idx) =>
            {
                var fieldValuesJson = System.Text.Json.JsonSerializer.Serialize(
                    item.Fields.Select(f => new
                    {
                        f.FieldKey,
                        f.DisplayName,
                        f.Value,
                        f.IsEdited,
                        f.Confidence,
                    }));

                var resultJson = item.Result is { } r ? OcrPersistMapper.ToResultJson(r) : null;

                return new OCRTools.Data.Invoice.InvoiceBatchFileInsert
                {
                    Id = Guid.NewGuid().ToString("N"),
                    OperationId = opId,
                    SortOrder = idx,
                    DisplayName = item.DisplayName,
                    SourceType = item.SourceType.ToString().ToLowerInvariant(),
                    SourceName = item.SourceFile?.Path,
                    PageIndex = item.PageIndex,
                    ImageBytes = item.ImageBytes,
                    ThumbnailBytes = null,
                    OcrResultJson = resultJson,
                    FieldValuesJson = fieldValuesJson,
                    Status = "succeeded",
                    ErrorMessage = null,
                };
            }).ToList();

            await repo.InsertOperationWithFilesAsync(op, files).ConfigureAwait(false);
        }
        catch
        {
            // 持久化失败不影响导出
        }
    }
}

file sealed class InvoiceTemplateDto
{
    public System.Collections.Generic.List<InvoiceFieldRectDto> Fields { get; set; } = new();
}

file sealed class InvoiceFieldRectDto
{
    public string? FieldKey { get; set; }
    public string? DisplayName { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; set; }
    public double H { get; set; }
}


