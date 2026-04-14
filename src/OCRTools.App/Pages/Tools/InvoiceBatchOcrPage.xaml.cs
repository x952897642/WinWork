using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using OCRTools.Data.Ocr;
using OCRTools.OcrProviders;
using OCRTools_App.Models;
using OCRTools_App.Services;
using Windows.Data.Pdf;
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
    private InvoiceTemplate? _currentTemplate;
    private CancellationTokenSource? _runCts;
    private bool _running;
    private InvoiceBatchItem? _currentItem;
    private (uint Width, uint Height)? _currentImageSize;
    private string _lastProviderSettingsId = string.Empty;
    private string _lastProviderDisplayName = string.Empty;

    public InvoiceBatchOcrPage()
    {
        InitializeComponent();
        ItemList.ItemsSource = _items;
        _items.CollectionChanged += (_, _) => UpdateExportButtonState();
        PreviewHost.SizeChanged += (_, _) => RedrawRois();
        _ = LoadTemplatesAsync();
    }

    private async Task LoadTemplatesAsync()
    {
        var repo = AppDataSession.InvoiceTemplateRepository;
        if (repo is null)
        {
            TemplateHintTextBlock.Text = "模板：模板库未初始化";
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
        RedrawRois();
    }

    private void ApplyCurrentTemplate()
    {
        if (_currentTemplate is null)
        {
            TemplateHintTextBlock.Text = "模板：未选择";
            return;
        }

        TemplateHintTextBlock.Text = $"模板：{_currentTemplate.Name}";

        // 将当前条目的字段集合切换为模板字段（保留已有值时按 FieldKey 迁移）
        if (_currentItem is null)
        {
            return;
        }

        var existing = _currentItem.Fields.ToDictionary(f => f.FieldKey, f => f);
        _currentItem.Fields.Clear();
        foreach (var def in _currentTemplate.Fields)
        {
            if (existing.TryGetValue(def.FieldKey, out var old))
            {
                _currentItem.Fields.Add(new InvoiceFieldValue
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
                _currentItem.Fields.Add(new InvoiceFieldValue { FieldKey = def.FieldKey, DisplayName = def.DisplayName, Value = string.Empty });
            }
        }

        // 若模板为空，回退全文
        if (_currentItem.Fields.Count == 0)
        {
            _currentItem.Fields.Add(new InvoiceFieldValue { FieldKey = "_fulltext", DisplayName = "全文", Value = _currentItem.Result?.Text ?? string.Empty });
        }

        FieldList.ItemsSource = _currentItem.Fields;
    }

    private void UpdateExportButtonState()
    {
        ExportXlsxButton.IsEnabled = !_running && _items.Any(i => i.Status == BatchItemStatus.Succeeded);
    }

    private void SetRunningState(bool running)
    {
        _running = running;
        StartButton.IsEnabled = !running && _items.Count > 0;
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
            StartButton.IsEnabled = _items.Count > 0 && !_running;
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
    }

    private async Task AddPdfAsItemsAsync(StorageFile file)
    {
        PdfDocument pdf;
        try
        {
            pdf = await PdfDocument.LoadFromFileAsync(file);
        }
        catch (Exception ex)
        {
            var item = InvoiceBatchItem.FromPdfPlaceholder(file);
            item.Status = BatchItemStatus.Failed;
            item.ErrorMessage = "PDF 打开失败：" + ex.Message;
            _items.Add(item);
            return;
        }

        if (pdf.PageCount == 0)
        {
            var item = InvoiceBatchItem.FromPdfPlaceholder(file);
            item.Status = BatchItemStatus.Failed;
            item.ErrorMessage = "PDF 没有页面";
            _items.Add(item);
            return;
        }

        // 逐页渲染为 PNG 字节入队
        for (uint i = 0; i < pdf.PageCount; i++)
        {
            using var page = pdf.GetPage(i);
            var stream = new InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(stream);
            var bytes = await ReadAllBytesAsync(stream);

            var displayName = $"{file.Name} - p{(i + 1)}";
            var item = InvoiceBatchItem.FromPdfPage(file, (int)i, bytes, displayName);
            _items.Add(item);
            await LoadThumbnailAsync(item);
        }
    }

    private static async Task<byte[]> ReadAllBytesAsync(IRandomAccessStream stream)
    {
        stream.Seek(0);
        using var reader = new DataReader(stream.GetInputStreamAt(0));
        var size = (uint)stream.Size;
        await reader.LoadAsync(size);
        var bytes = new byte[size];
        reader.ReadBytes(bytes);
        return bytes;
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

        StartButton.IsEnabled = _items.Count > 0 && !_running;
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
        StartButton.IsEnabled = false;
        UpdateExportButtonState();
    }

    private async void StartButton_Click(object sender, RoutedEventArgs e)
    {
        if (_running || _items.Count == 0)
        {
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
        StatusTextBlock.Text = "正在识别…";

        var success = 0;
        var failed = 0;
        try
        {
            foreach (var item in _items)
            {
                ct.ThrowIfCancellationRequested();

                if (item.ImageBytes is not { Length: > 0 } bytes)
                {
                    item.Status = BatchItemStatus.Failed;
                    item.ErrorMessage = "图片数据为空";
                    failed++;
                    continue;
                }

                item.Status = BatchItemStatus.Running;
                item.ErrorMessage = null;

                OcrResult result;
                try
                {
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
            StatusTextBlock.Text = "已取消。";
        }
        finally
        {
            SetRunningState(false);
            StatusTextBlock.Text = $"完成：成功 {success}，失败 {failed}，总计 {_items.Count}";
            UpdateExportButtonState();
        }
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
            StatusTextBlock.Text = "已导出 Excel。";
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
            if (item.ImageBytes is not { Length: > 0 } bytes)
            {
                PreviewImage.Source = null;
                RoiCanvas.Children.Clear();
                FieldList.ItemsSource = null;
                _currentImageSize = null;
                return;
            }

            _currentImageSize = await TryGetImageSizeAsync(bytes);
            await using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            await bmp.SetSourceAsync(ms.AsRandomAccessStream());
            PreviewImage.Source = bmp;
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
        var imageRect = GetImageRenderedRect(size.Width, size.Height);
        if (imageRect.Width <= 1 || imageRect.Height <= 1)
        {
            return;
        }

        RoiCanvas.Width = PreviewHost.ActualWidth;
        RoiCanvas.Height = PreviewHost.ActualHeight;

        if (_currentTemplate is { Fields.Count: > 0 })
        {
            foreach (var def in _currentTemplate.Fields)
            {
                DrawRoi(imageRect, def.Rect, label: def.DisplayName, isSelected: selectedKey == def.FieldKey);
            }
        }
        else
        {
            var roi = new global::Windows.Foundation.Rect(0, 0, size.Width, size.Height);
            DrawRoi(imageRect, roi, label: fields[0].DisplayName, isSelected: selectedKey == fields[0].FieldKey);
        }
    }

    private global::Windows.Foundation.Rect GetImageRenderedRect(uint pixelWidth, uint pixelHeight)
    {
        var hostW = PreviewHost.ActualWidth;
        var hostH = PreviewHost.ActualHeight;
        if (hostW <= 1 || hostH <= 1 || pixelWidth == 0 || pixelHeight == 0)
        {
            return default;
        }

        var scale = System.Math.Min(hostW / pixelWidth, hostH / pixelHeight);
        var w = pixelWidth * scale;
        var h = pixelHeight * scale;
        var x = (hostW - w) / 2.0;
        var y = (hostH - h) / 2.0;
        return new global::Windows.Foundation.Rect(x, y, w, h);
    }

    private void DrawRoi(global::Windows.Foundation.Rect imageRect, global::Windows.Foundation.Rect roiPixels, string label, bool isSelected)
    {
        var scaleX = imageRect.Width / _currentImageSize!.Value.Width;
        var scaleY = imageRect.Height / _currentImageSize!.Value.Height;
        var x = imageRect.X + roiPixels.X * scaleX;
        var y = imageRect.Y + roiPixels.Y * scaleY;
        var w = roiPixels.Width * scaleX;
        var h = roiPixels.Height * scaleY;

        var border = new Border
        {
            Width = w,
            Height = h,
            BorderThickness = new Thickness(isSelected ? 2 : 1),
            CornerRadius = new CornerRadius(6),
            BorderBrush = isSelected
                ? (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemFillColorCautionBrush"]
                : (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemFillColorAttentionBrush"],
            Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["ControlFillColorSecondaryBrush"],
            Opacity = 0.28,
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
        Canvas.SetTop(tag, System.Math.Max(imageRect.Y, y - 18));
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
                Title = $"发票批量（{succeeded.Count}）",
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


