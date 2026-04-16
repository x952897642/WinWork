using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using OCRTools.Data.Invoice;
using OCRTools_App.Models;
using OCRTools_App.Services;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using WinRT.Interop;

namespace OCRTools_App.Pages.Tools;

public sealed partial class InvoiceTemplateConfigPage : Page
{
    private readonly ObservableCollection<InvoiceFieldDefinition> _fields = new();
    private readonly List<InvoiceTemplate> _templates = new();
    private InvoiceTemplate? _currentTemplate;

    private byte[]? _sampleImageBytes;
    private (uint W, uint H)? _sampleImageSize;

    private bool _isDrawing;
    private global::Windows.Foundation.Point _drawStart;
    private Border? _drawPreviewRect;

    private InvoiceFieldDefinition? _pendingField; // 点击“新增字段”后等待画框

    public InvoiceTemplateConfigPage()
    {
        InitializeComponent();
        FieldList.ItemsSource = _fields;
        _ = LoadTemplatesAsync();
    }

    private async Task LoadTemplatesAsync()
    {
        var repo = AppDataSession.InvoiceTemplateRepository;
        if (repo is null)
        {
            StatusTextBlock.Text = AppResources.Get("Code_InvoiceTemplate_RepoNotInitialized");
            return;
        }

        _templates.Clear();
        var rows = await repo.ListTemplatesAsync();
        foreach (var r in rows)
        {
            _templates.Add(DeserializeTemplate(r));
        }

        TemplateComboBox.ItemsSource = _templates.Select(t => t.Name).ToList();
        if (_templates.Count > 0)
        {
            TemplateComboBox.SelectedIndex = 0;
        }
        else
        {
            await CreateDefaultTemplateAsync();
        }
    }

    private static InvoiceTemplate DeserializeTemplate(InvoiceTemplateRow row)
    {
        try
        {
            var dto = JsonSerializer.Deserialize<InvoiceTemplateDto>(row.Json) ?? new InvoiceTemplateDto();
            var t = new InvoiceTemplate
            {
                Id = row.Id,
                Name = row.Name,
                Fields = dto.Fields
                    .Where(f => !string.IsNullOrWhiteSpace(f.FieldKey) && !string.IsNullOrWhiteSpace(f.DisplayName))
                    .Select(f => new InvoiceFieldDefinition
                    {
                        FieldKey = f.FieldKey!,
                        DisplayName = f.DisplayName!,
                        Rect = new global::Windows.Foundation.Rect(f.X, f.Y, f.W, f.H),
                    })
                    .ToList(),
                SampleImageBytes = row.SampleImageBytes,
            };
            return t;
        }
        catch
        {
            return new InvoiceTemplate
            {
                Id = row.Id,
                Name = row.Name,
                Fields = new List<InvoiceFieldDefinition>(),
                SampleImageBytes = row.SampleImageBytes,
            };
        }
    }

    private static string SerializeTemplate(InvoiceTemplate t)
    {
        var dto = new InvoiceTemplateDto
        {
            Fields = t.Fields.Select(f => new InvoiceFieldRectDto
            {
                FieldKey = f.FieldKey,
                DisplayName = f.DisplayName,
                X = f.Rect.X,
                Y = f.Rect.Y,
                W = f.Rect.Width,
                H = f.Rect.Height,
            }).ToList(),
        };
        return JsonSerializer.Serialize(dto);
    }

    private async Task CreateDefaultTemplateAsync()
    {
        var repo = AppDataSession.InvoiceTemplateRepository;
        if (repo is null)
        {
            return;
        }

        var id = Guid.NewGuid().ToString("N");
        var t = new InvoiceTemplate { Id = id, Name = AppResources.Get("Code_InvoiceTemplate_DefaultTemplateName"), Fields = new List<InvoiceFieldDefinition>() };
        await repo.UpsertTemplateAsync(new InvoiceTemplateUpsert
        {
            Id = t.Id,
            Name = t.Name,
            Json = SerializeTemplate(t),
            SampleImageBytes = null,
        });

        await LoadTemplatesAsync();
    }

    private void TemplateComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var idx = TemplateComboBox.SelectedIndex;
        if (idx < 0 || idx >= _templates.Count)
        {
            return;
        }

        _currentTemplate = _templates[idx];
        _fields.Clear();
        foreach (var f in _currentTemplate.Fields)
        {
            _fields.Add(f);
        }

        _sampleImageBytes = _currentTemplate.SampleImageBytes;
        _ = LoadSampleImageAsync(_sampleImageBytes);
    }

    private async Task LoadSampleImageAsync(byte[]? bytes)
    {
        RoiCanvas.Children.Clear();
        DrawCanvas.Children.Clear();
        _drawPreviewRect = null;
        _pendingField = null;
        _isDrawing = false;

        if (bytes is not { Length: > 0 })
        {
            PreviewImage.Source = null;
            _sampleImageSize = null;
            StatusTextBlock.Text = AppResources.Get("Code_InvoiceTemplate_PleaseSelectSample");
            return;
        }

        _sampleImageSize = await TryGetImageSizeAsync(bytes);
        if (_sampleImageSize is { } size)
        {
            // 坐标系=原图像素；缩放交给 ScrollViewer.ZoomFactor
            PreviewGrid.Width = size.W;
            PreviewGrid.Height = size.H;
            PreviewImage.Width = size.W;
            PreviewImage.Height = size.H;
            DrawCanvas.Width = size.W;
            DrawCanvas.Height = size.H;
            RoiCanvas.Width = size.W;
            RoiCanvas.Height = size.H;
        }
        await using var ms = new MemoryStream(bytes);
        var bmp = new BitmapImage();
        await bmp.SetSourceAsync(ms.AsRandomAccessStream());
        PreviewImage.Source = bmp;

        await Task.Yield();
        FitButton_Click(this, new RoutedEventArgs());
        RedrawRois();
        StatusTextBlock.Text = "";
    }

    private void PreviewScroll_ViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
    {
        ZoomTextBlock.Text = $"{PreviewScroll.ZoomFactor * 100:F0}%";
        RedrawRois();
    }

    private void PreviewImage_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // 缩放/布局变化后重绘 ROI，确保画框与图片一致
        RedrawRois();
    }

    private void ZoomOutButton_Click(object sender, RoutedEventArgs e) => PreviewScroll.ChangeView(null, null, Math.Max(PreviewScroll.MinZoomFactor, PreviewScroll.ZoomFactor - 0.2f));
    private void ZoomInButton_Click(object sender, RoutedEventArgs e) => PreviewScroll.ChangeView(null, null, Math.Min(PreviewScroll.MaxZoomFactor, PreviewScroll.ZoomFactor + 0.2f));
    private void FitButton_Click(object sender, RoutedEventArgs e)
    {
        if (_sampleImageSize is null)
        {
            PreviewScroll.ChangeView(null, null, 1.0f);
            return;
        }

        var vw = Math.Max(1.0, PreviewHost.ActualWidth);
        var vh = Math.Max(1.0, PreviewHost.ActualHeight);
        var iw = Math.Max(1.0, (double)_sampleImageSize.Value.W);
        var ih = Math.Max(1.0, (double)_sampleImageSize.Value.H);
        var fit = Math.Min(vw / iw, vh / ih);
        fit = Math.Clamp(fit, PreviewScroll.MinZoomFactor, PreviewScroll.MaxZoomFactor);
        PreviewScroll.ChangeView(null, null, (float)fit);
    }

    private async void PickSampleButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".png");
            picker.FileTypeFilter.Add(".jpg");
            picker.FileTypeFilter.Add(".jpeg");
            picker.FileTypeFilter.Add(".bmp");
            picker.FileTypeFilter.Add(".webp");

            if (App.MainWindowInstance is not null)
            {
                var hwnd = WindowNative.GetWindowHandle(App.MainWindowInstance);
                InitializeWithWindow.Initialize(picker, hwnd);
            }

            var file = await picker.PickSingleFileAsync();
            if (file is null)
            {
                return;
            }

            var bytes = await File.ReadAllBytesAsync(file.Path);
            _sampleImageBytes = bytes;
            if (_currentTemplate is not null)
            {
                _currentTemplate.SampleImageBytes = bytes;
            }

            await LoadSampleImageAsync(bytes);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = AppResources.Get("Code_InvoiceTemplate_PickImageFailed") + ex.Message;
        }
    }

    private async void CaptureSampleButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var cropped = await ScreenshotCaptureCoordinator.CaptureRegionPngAsync();
            if (cropped is not { Length: > 0 })
            {
                return;
            }

            _sampleImageBytes = cropped;
            if (_currentTemplate is not null)
            {
                _currentTemplate.SampleImageBytes = cropped;
            }

            await LoadSampleImageAsync(cropped);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = AppResources.Get("Code_InvoiceTemplate_CaptureFailed") + ex.Message;
        }
    }

    private void NewTemplateButton_Click(object sender, RoutedEventArgs e)
    {
        _ = CreateTemplateByDialogAsync();
    }

    private void RenameTemplateButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentTemplate is null)
        {
            return;
        }

        _ = RenameTemplateByDialogAsync();
    }

    private void DeleteTemplateButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentTemplate is null)
        {
            return;
        }

        _ = DeleteCurrentTemplateAsync();
    }

    private async Task DeleteCurrentTemplateAsync()
    {
        var repo = AppDataSession.InvoiceTemplateRepository;
        if (repo is null || _currentTemplate is null)
        {
            return;
        }

        try
        {
            await repo.DeleteTemplateAsync(_currentTemplate.Id);
        }
        catch
        {
            // ignore
        }

        await LoadTemplatesAsync();
    }

    private void AddFieldButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentTemplate is null)
        {
            StatusTextBlock.Text = "请先选择或新建模板。";
            return;
        }

        _ = CreateFieldByDialogAsync();
    }

    private void RemoveFieldButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string key })
        {
            var it = _fields.FirstOrDefault(x => x.FieldKey == key);
            if (it is not null)
            {
                _fields.Remove(it);
                RedrawRois();
            }
        }
    }

    private void FieldList_SelectionChanged(object sender, SelectionChangedEventArgs e) => RedrawRois();

    private void DrawCanvas_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_pendingField is null || _sampleImageSize is null)
        {
            return;
        }

        _isDrawing = true;
        _drawStart = e.GetCurrentPoint(DrawCanvas).Position;
        DrawCanvas.CapturePointer(e.Pointer);

        _drawPreviewRect ??= new Border
        {
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(6),
            BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemFillColorAttentionBrush"],
            Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["ControlFillColorSecondaryBrush"],
            Opacity = 0.35,
        };
        if (!DrawCanvas.Children.Contains(_drawPreviewRect))
        {
            DrawCanvas.Children.Add(_drawPreviewRect);
        }

        Canvas.SetLeft(_drawPreviewRect, _drawStart.X);
        Canvas.SetTop(_drawPreviewRect, _drawStart.Y);
        _drawPreviewRect.Width = 0;
        _drawPreviewRect.Height = 0;
    }

    private void DrawCanvas_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDrawing || _drawPreviewRect is null)
        {
            return;
        }

        var p = e.GetCurrentPoint(DrawCanvas).Position;
        var x = Math.Min(_drawStart.X, p.X);
        var y = Math.Min(_drawStart.Y, p.Y);
        var w = Math.Abs(p.X - _drawStart.X);
        var h = Math.Abs(p.Y - _drawStart.Y);

        Canvas.SetLeft(_drawPreviewRect, x);
        Canvas.SetTop(_drawPreviewRect, y);
        _drawPreviewRect.Width = w;
        _drawPreviewRect.Height = h;
    }

    private void DrawCanvas_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDrawing || _drawPreviewRect is null || _pendingField is null || _sampleImageSize is null)
        {
            return;
        }

        _isDrawing = false;
        DrawCanvas.ReleasePointerCapture(e.Pointer);

        var x = Canvas.GetLeft(_drawPreviewRect);
        var y = Canvas.GetTop(_drawPreviewRect);
        var w = _drawPreviewRect.Width;
        var h = _drawPreviewRect.Height;

        if (w < 6 || h < 6)
        {
            StatusTextBlock.Text = AppResources.Get("Code_InvoiceTemplate_BoxTooSmall");
            return;
        }

        // 坐标系=像素坐标（DrawCanvas.Width/Height = 原图像素宽高）
        var rw = DrawCanvas.Width;
        var rh = DrawCanvas.Height;
        if (rw <= 1 || rh <= 1)
        {
            return;
        }

        var px = x * _sampleImageSize.Value.W / rw;
        var py = y * _sampleImageSize.Value.H / rh;
        var pw = w * _sampleImageSize.Value.W / rw;
        var ph = h * _sampleImageSize.Value.H / rh;

        px = Math.Clamp(px, 0, _sampleImageSize.Value.W - 1);
        py = Math.Clamp(py, 0, _sampleImageSize.Value.H - 1);
        pw = Math.Clamp(pw, 1, _sampleImageSize.Value.W - px);
        ph = Math.Clamp(ph, 1, _sampleImageSize.Value.H - py);

        _pendingField.Rect = new global::Windows.Foundation.Rect(px, py, pw, ph);
        _fields.Add(_pendingField);
        _pendingField = null;
        StatusTextBlock.Text = AppResources.Get("Code_InvoiceTemplate_FieldAdded");

        RedrawRois();
    }

    private void RedrawRois()
    {
        RoiCanvas.Children.Clear();
        if (_sampleImageSize is null)
        {
            return;
        }

        var rw = DrawCanvas.Width;
        var rh = DrawCanvas.Height;
        if (rw <= 1 || rh <= 1)
        {
            return;
        }

        var selectedKey = (FieldList.SelectedItem as InvoiceFieldDefinition)?.FieldKey;
        foreach (var f in _fields)
        {
            var isSel = selectedKey is not null && string.Equals(selectedKey, f.FieldKey, StringComparison.Ordinal);
            DrawRoi(f.Rect, f.DisplayName, isSel);
        }
    }

    private void DrawRoi(global::Windows.Foundation.Rect roiPixels, string label, bool isSelected)
    {
        var x = roiPixels.X;
        var y = roiPixels.Y;
        var w = roiPixels.Width;
        var h = roiPixels.Height;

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
        Canvas.SetTop(tag, Math.Max(0, y - 18));
        RoiCanvas.Children.Add(tag);
    }

    private async void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        var repo = AppDataSession.InvoiceTemplateRepository;
        if (repo is null)
        {
            return;
        }

        if (_currentTemplate is null)
        {
            StatusTextBlock.Text = "请先选择或新建模板。";
            return;
        }

        try
        {
            _currentTemplate.Fields = _fields.ToList();
            var json = SerializeTemplate(_currentTemplate);
            await repo.UpsertTemplateAsync(new InvoiceTemplateUpsert
            {
                Id = _currentTemplate.Id,
                Name = _currentTemplate.Name,
                Json = json,
                SampleImageBytes = _sampleImageBytes,
            });

            StatusTextBlock.Text = "已保存。";
            await LoadTemplatesAsync();
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = AppResources.Get("Code_InvoiceTemplate_SaveFailed") + ex.Message;
        }
    }

    private void RefreshTemplateCombo()
    {
        TemplateComboBox.ItemsSource = _templates.Select(t => t.Name).ToList();
        var idx = _currentTemplate is null ? -1 : _templates.FindIndex(t => t.Id == _currentTemplate.Id);
        TemplateComboBox.SelectedIndex = idx >= 0 ? idx : 0;
    }

    private async Task CreateTemplateByDialogAsync()
    {
        var name = await PromptAsync(AppResources.Get("Code_InvoiceTemplate_NewTemplateTitle"), AppResources.Get("Code_InvoiceTemplate_TemplateNameLabel"), AppResources.Get("Code_InvoiceTemplate_NewTemplateDefault"));
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        var id = Guid.NewGuid().ToString("N");
        _templates.Insert(0, new InvoiceTemplate { Id = id, Name = name.Trim(), Fields = new List<InvoiceFieldDefinition>() });
        _currentTemplate = _templates[0];
        RefreshTemplateCombo();
        StatusTextBlock.Text = "已创建模板（请点保存写入数据库）。";
    }

    private async Task RenameTemplateByDialogAsync()
    {
        if (_currentTemplate is null)
        {
            return;
        }

        var name = await PromptAsync(AppResources.Get("Code_InvoiceTemplate_RenameTemplateTitle"), AppResources.Get("Code_InvoiceTemplate_TemplateNameLabel"), _currentTemplate.Name);
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        var renamed = _currentTemplate.WithName(name.Trim());
        var idx = _templates.FindIndex(t => t.Id == renamed.Id);
        if (idx >= 0)
        {
            _templates[idx] = renamed;
        }

        _currentTemplate = renamed;
        RefreshTemplateCombo();
        StatusTextBlock.Text = AppResources.Get("Code_InvoiceTemplate_TemplateRenamed");
    }

    private async Task CreateFieldByDialogAsync()
    {
        if (_currentTemplate is null)
        {
            return;
        }

        var defaultName = AppResources.Format("Code_InvoiceTemplate_FieldDefaultName", _fields.Count + 1);
        var displayName = await PromptAsync(AppResources.Get("Code_InvoiceTemplate_AddFieldTitle"), AppResources.Get("Code_InvoiceTemplate_FieldNameLabel"), defaultName);
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return;
        }

        var key = GenerateFieldKey(displayName.Trim(), _fields.Select(f => f.FieldKey));

        _pendingField = new InvoiceFieldDefinition
        {
            FieldKey = key,
            DisplayName = displayName.Trim(),
            Rect = default,
        };

        StatusTextBlock.Text = AppResources.Get("Code_InvoiceTemplate_DrawRoiHint");
    }

    private static string GenerateFieldKey(string displayName, IEnumerable<string> existingKeys)
    {
        var existing = new HashSet<string>(existingKeys.Where(k => !string.IsNullOrWhiteSpace(k)), StringComparer.Ordinal);

        // 简单 slug：字母数字 -> 小写，其它 -> '_'
        var chars = displayName.Trim().ToLowerInvariant()
            .Select(ch => char.IsLetterOrDigit(ch) ? ch : '_')
            .ToArray();
        var slug = new string(chars).Trim('_');
        while (slug.Contains("__", StringComparison.Ordinal))
        {
            slug = slug.Replace("__", "_", StringComparison.Ordinal);
        }

        if (string.IsNullOrWhiteSpace(slug))
        {
            slug = "field";
        }

        var baseKey = slug;
        var key = baseKey;
        var i = 2;
        while (existing.Contains(key))
        {
            key = $"{baseKey}_{i++}";
        }

        return key;
    }

    private async Task<string?> PromptAsync(string title, string placeholder, string defaultValue)
    {
        var tb = new TextBox
        {
            Text = defaultValue ?? string.Empty,
            PlaceholderText = placeholder,
            MinWidth = 320,
        };

        var dialog = new ContentDialog
        {
            Title = title,
            Content = tb,
            PrimaryButtonText = AppResources.Get("Code_InvoiceTemplate_Confirm"),
            CloseButtonText = AppResources.Get("Code_InvoiceTemplate_Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
        };

        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary)
        {
            return null;
        }

        return tb.Text;
    }

    private static async Task<(uint W, uint H)?> TryGetImageSizeAsync(byte[] bytes)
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
}

file static class InvoiceTemplateConfigPageHelpers
{
    public static int FindIndex<T>(this IReadOnlyList<T> list, Func<T, bool> predicate)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (predicate(list[i]))
            {
                return i;
            }
        }

        return -1;
    }
}

file sealed class InvoiceTemplateDto
{
    public List<InvoiceFieldRectDto> Fields { get; set; } = new();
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

file static class InvoiceTemplateExtensions
{
    public static InvoiceTemplate WithName(this InvoiceTemplate t, string name) =>
        new()
        {
            Id = t.Id,
            Name = name,
            Fields = t.Fields,
            SampleImageBytes = t.SampleImageBytes,
        };
}

