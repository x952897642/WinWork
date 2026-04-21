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

public sealed partial class ImageToPdfPage : Page
{
    private readonly ObservableCollection<ImageToPdfItem> _items = new();
    private readonly ImageToPdfService _service = new();
    private bool _isConverting;
    private CancellationTokenSource? _cts;

    // 支持的图片格式
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tiff", ".tif", ".webp", ".heic", ".heif"
    };

    public ImageToPdfPage()
    {
        InitializeComponent();
        ItemList.ItemsSource = _items;
        _items.CollectionChanged += (_, _) => UpdateStats();

        // 绑定滑块事件
        MarginSlider.ValueChanged += MarginSlider_ValueChanged;
        SpacingSlider.ValueChanged += SpacingSlider_ValueChanged;
        WatermarkOpacitySlider.ValueChanged += WatermarkOpacitySlider_ValueChanged;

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

    // ── UI 更新 ────────────────────────────────────────────────────────────

    private void UpdateStats()
    {
        var count = _items.Count;
        var landscapeCount = _items.Count(i => i.IsLandscape);
        var portraitCount = count - landscapeCount;

        StatsTextBlock.Text = count == 0
            ? AppResources.Get("Code_ImageToPdf_FileListHeader")
            : AppResources.Format("Code_ImageToPdf_StatsFmt", count, portraitCount, landscapeCount);

        PlaceholderGrid.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ConvertButton.IsEnabled = count > 0 && !_isConverting;
        ClearAllButton.IsEnabled = count > 0 && !_isConverting;
        SortByNameButton.IsEnabled = count > 0 && !_isConverting;
    }

    // ── 文件操作 ─────────────────────────────────────────────────────────────

    private async void AddFilesButton_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.MainWindowInstance));

        // 添加支持的图片格式
        foreach (var ext in SupportedExtensions)
        {
            picker.FileTypeFilter.Add(ext);
        }

        picker.ViewMode = PickerViewMode.Thumbnail;
        picker.SuggestedStartLocation = PickerLocationId.PicturesLibrary;

        var files = await picker.PickMultipleFilesAsync();
        if (files is null || files.Count == 0) return;

        await AddFilesAsync(files.Select(f => f.Path).ToList());
    }

    private async Task AddFilesAsync(IReadOnlyList<string> filePaths)
    {
        var existingPaths = _items.Select(i => i.FilePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int added = 0;

        foreach (var path in filePaths)
        {
            var ext = Path.GetExtension(path);
            if (!SupportedExtensions.Contains(ext)) continue;
            if (existingPaths.Contains(path)) continue;

            var item = new ImageToPdfItem(path);
            _items.Add(item);
            existingPaths.Add(path);
            added++;

            // 异步加载图片信息
            _ = Task.Run(async () =>
            {
                var (width, height, fileSize) = await _service.GetImageInfoAsync(path);
                DispatcherQueue.TryEnqueue(() =>
                {
                    item.Width = width;
                    item.Height = height;
                    item.FileSize = fileSize;
                });

                // 加载缩略图
                var thumbnail = await _service.LoadThumbnailAsync(path, 120);
                DispatcherQueue.TryEnqueue(() =>
                {
                    item.PreviewThumbnail = thumbnail;
                });
            });
        }

        if (added > 0)
        {
            StatusInfoTextBlock.Text = AppResources.Format("Code_ImageToPdf_AddedN", added);
        }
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
        StatusInfoTextBlock.Text = AppResources.Get("Code_ImageToPdf_ListCleared");
    }

    private void SortByNameButton_Click(object sender, RoutedEventArgs e)
    {
        var sorted = _items.OrderBy(i => i.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
        _items.Clear();
        foreach (var item in sorted)
        {
            _items.Add(item);
        }
        StatusInfoTextBlock.Text = AppResources.Get("Code_ImageToPdf_SortedByName");
    }

    private void ItemList_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        UpdateStats();
    }

    private void ItemList_DragOver(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = AppResources.Get("Code_ImageToPdf_DragDropCaption");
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
                    filePaths.Add(file.Path);
                }
                else if (item is StorageFolder folder)
                {
                    // 递归获取文件夹中的图片
                    await GetImagesFromFolderAsync(folder, filePaths);
                }
            }

            if (filePaths.Count > 0)
            {
                await AddFilesAsync(filePaths);
            }
        }
    }

    private async Task GetImagesFromFolderAsync(StorageFolder folder, List<string> filePaths)
    {
        try
        {
            var files = await folder.GetFilesAsync();
            foreach (var file in files)
            {
                var ext = Path.GetExtension(file.Name);
                if (SupportedExtensions.Contains(ext))
                {
                    filePaths.Add(file.Path);
                }
            }

            // 递归处理子文件夹
            var subFolders = await folder.GetFoldersAsync();
            foreach (var subFolder in subFolders)
            {
                await GetImagesFromFolderAsync(subFolder, filePaths);
            }
        }
        catch
        {
            // 忽略访问失败的文件夹
        }
    }

    // ── 设置滑块事件 ───────────────────────────────────────────────────────

    private void MarginSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        MarginValueText.Text = $"{(int)e.NewValue} mm";
    }

    private void SpacingSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        SpacingValueText.Text = $"{(int)e.NewValue} mm";
    }

    private void WatermarkOpacitySlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        WatermarkOpacityValueText.Text = $"{(int)(e.NewValue * 100)}%";
    }

    // ── 转换操作 ───────────────────────────────────────────────────────────

    private async void ConvertButton_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileSavePicker();
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.MainWindowInstance));
        picker.FileTypeChoices.Add("PDF Document", new List<string> { ".pdf" });
        picker.SuggestedFileName = "converted";
        picker.DefaultFileExtension = ".pdf";

        var file = await picker.PickSaveFileAsync();
        if (file is null) return;

        // 构建选项
        var options = BuildOptions();

        _isConverting = true;
        _cts = new CancellationTokenSource();
        UpdateButtonStates();
        ConvertProgressBar.Visibility = Visibility.Visible;
        StatusInfoTextBlock.Text = AppResources.Get("Code_ImageToPdf_Converting");

        try
        {
            var progress = new Progress<int>(p =>
            {
                StatusInfoTextBlock.Text = AppResources.Format("Code_ImageToPdf_ConvertingProgress", p, _items.Count);
            });

            var success = await _service.ConvertAsync(_items.ToList(), file.Path, options, progress, _cts.Token);

            if (success)
            {
                StatusInfoTextBlock.Text = AppResources.Format("Code_ImageToPdf_ConvertSuccess", _items.Count, file.Name);

                // 记录历史
                if (AppSettings.Current.HistoryEnabled)
                {
                    await ImageToPdfHistoryRecorder.TryRecordAsync(_items.ToList(), file.Path, options);
                }
            }
            else
            {
                StatusInfoTextBlock.Text = AppResources.Get("Code_ImageToPdf_ConvertFailed");
            }
        }
        catch (OperationCanceledException)
        {
            StatusInfoTextBlock.Text = AppResources.Get("Code_ImageToPdf_ConvertCancelled");
        }
        catch (Exception ex)
        {
            StatusInfoTextBlock.Text = AppResources.Format("Code_ImageToPdf_ConvertError", ex.Message);
        }
        finally
        {
            _isConverting = false;
            _cts = null;
            UpdateButtonStates();
            ConvertProgressBar.Visibility = Visibility.Collapsed;
        }
    }

    private ImageToPdfOptions BuildOptions()
    {
        var options = new ImageToPdfOptions
        {
            MarginMm = MarginSlider.Value,
            SpacingMm = SpacingSlider.Value,
            AutoRotate = AutoRotateCheckBox.IsChecked ?? true,
            StretchToFit = StretchToFitCheckBox.IsChecked ?? false,
            WatermarkText = WatermarkTextBox.Text,
            WatermarkOpacity = WatermarkOpacitySlider.Value,
            EncryptPdf = EncryptCheckBox.IsChecked ?? false,
            OpenPassword = OpenPasswordBox.Password,
            PermissionPassword = PermissionPasswordBox.Password,
            AllowPrinting = AllowPrintingCheckBox.IsChecked ?? true,
            AllowCopying = AllowCopyingCheckBox.IsChecked ?? true
        };

        // 纸张大小
        if (PaperSizeComboBox.SelectedItem is ComboBoxItem paperItem && paperItem.Tag is string paperTag)
        {
            options.PaperSize = paperTag switch
            {
                "A4" => PdfPaperSize.A4,
                "A3" => PdfPaperSize.A3,
                "Letter" => PdfPaperSize.Letter,
                "Legal" => PdfPaperSize.Legal,
                _ => PdfPaperSize.A4
            };
        }

        // 页面方向
        if (OrientationComboBox.SelectedItem is ComboBoxItem orientItem && orientItem.Tag is string orientTag)
        {
            options.Orientation = orientTag switch
            {
                "Portrait" => PdfPageOrientation.Portrait,
                "Landscape" => PdfPageOrientation.Landscape,
                _ => PdfPageOrientation.Auto
            };
        }

        // 排版模式
        if (LayoutModeComboBox.SelectedItem is ComboBoxItem layoutItem && layoutItem.Tag is string layoutTag)
        {
            options.LayoutMode = layoutTag switch
            {
                "TwoPerPage" => PdfLayoutMode.TwoPerPage,
                "FourPerPage" => PdfLayoutMode.FourPerPage,
                "SixPerPage" => PdfLayoutMode.SixPerPage,
                _ => PdfLayoutMode.OnePerPage
            };
        }

        return options;
    }

    private void UpdateButtonStates()
    {
        ConvertButton.IsEnabled = _items.Count > 0 && !_isConverting;
        ClearAllButton.IsEnabled = _items.Count > 0 && !_isConverting;
        AddFilesButton.IsEnabled = !_isConverting;
        SortByNameButton.IsEnabled = _items.Count > 0 && !_isConverting;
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
        var filePaths = new List<string>();

        foreach (var f in detail.Files.OrderBy(x => x.SortOrder))
        {
            var abs = PickExistingAbsolutePath(f);
            if (abs is null)
            {
                skipped++;
                continue;
            }

            filePaths.Add(abs);
        }

        if (filePaths.Count > 0)
        {
            await AddFilesAsync(filePaths);
        }

        if (filePaths.Count == 0)
        {
            StatusInfoTextBlock.Text = AppResources.Get("Code_PdfMerge_AllFilesNotFound");
        }
        else if (skipped > 0)
        {
            StatusInfoTextBlock.Text = AppResources.Format("Code_PdfMerge_SomeFilesNotFound", skipped);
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
}
