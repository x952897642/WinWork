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
using OCRTools_App.Models;
using OCRTools_App.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace OCRTools_App.Pages.Tools;

public sealed partial class PdfToImagePage : Page
{
    private readonly ObservableCollection<PdfToImageItem> _items = new();
    private readonly PdfToImageService _service = new();
    private ConversionOptions _options = new();
    private bool _isConverting;
    private CancellationTokenSource? _cts;
    private string? _outputDirectory;

    public PdfToImagePage()
    {
        InitializeComponent();
        ItemList.ItemsSource = _items;
        _items.CollectionChanged += (_, _) => UpdateStats();

        // Wire up option-binding events
        FormatComboBox.SelectionChanged += FormatComboBox_SelectionChanged;
        ColorModeComboBox.SelectionChanged += ColorModeComboBox_SelectionChanged;
        SeparatePagesRadio.Checked += SeparatePagesRadio_Checked;
        MergedLongImageRadio.Checked += MergedLongImageRadio_Checked;
        DpiNumberBox.ValueChanged += DpiNumberBox_ValueChanged;

        UpdateStats();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        // Initialize ConversionOptions with defaults (Requirement 4.1–4.6)
        _options = new ConversionOptions
        {
            Format = ImageOutputFormat.Jpg,
            Dpi = 300,
            ColorMode = ColorMode.Rgb,
            PageMode = PageConversionMode.SeparatePages,
            JpegQuality = 90,
            FileNameTemplate = "{name}_page{page}",
        };

        // Sync UI controls to defaults
        FormatComboBox.SelectedIndex = 0;    // JPG
        ColorModeComboBox.SelectedIndex = 0; // RGB
        SeparatePagesRadio.IsChecked = true;
        DpiNumberBox.Value = _options.Dpi;

        // History restore — full implementation in Task 7.5
        if (e.Parameter is HistoryBatchRestoreArgs hb)
        {
            _ = RestoreFromHistoryAsync(hb.OperationId);
        }
    }

    // ── Stats & Button State ──────────────────────────────────────────────────

    private void UpdateStats()
    {
        var count = _items.Count;
        var totalPages = _items.Where(i => i.PageCount > 0).Sum(i => i.PageCount);

        StatsTextBlock.Text = count == 0
            ? AppResources.Get("Code_PdfToImage_FileListHeader")
            : AppResources.Format("Code_PdfToImage_StatsFmt", count, totalPages);

        PlaceholderText.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateButtonStates();
    }

    private void UpdateButtonStates()
    {
        ClearAllButton.IsEnabled = _items.Count > 0 && !_isConverting;
        ConvertButton.IsEnabled = _items.Count > 0 && !_isConverting;
    }

    // ── Add Files ─────────────────────────────────────────────────────────────

    private async void AddFilesButton_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.MainWindowInstance));
        picker.FileTypeFilter.Add(".pdf");
        picker.ViewMode = PickerViewMode.List;

        var files = await picker.PickMultipleFilesAsync();
        if (files is null || files.Count == 0) return;

        await AddFilesAsync(files);
    }

    private async Task AddFilesAsync(IReadOnlyList<StorageFile> files)
    {
        foreach (var file in files)
        {
            // Deduplication (Requirement 2.5)
            if (_items.Any(x => string.Equals(x.FilePath, file.Path, StringComparison.OrdinalIgnoreCase)))
                continue;

            var item = new PdfToImageItem(file.Path);
            _items.Add(item);

            // Read page count on background thread (Requirement 2.3, 2.4)
            var capturedItem = item;
            var capturedPath = file.Path;
            _ = Task.Run(() =>
            {
                var pageCount = _service.TryGetPageCount(capturedPath);
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (pageCount < 0)
                    {
                        capturedItem.PageCount = -1;
                        capturedItem.Status = PdfToImageItemStatus.Failed;
                        capturedItem.ErrorMessage = AppResources.Get("Code_PdfToImage_CannotReadPageCount");
                    }
                    else
                    {
                        capturedItem.PageCount = pageCount;
                    }
                    UpdateStats();
                });
            });

            // Load thumbnail asynchronously (Requirement 5.1)
            _ = LoadThumbnailAsync(item);
        }
    }

    private async Task LoadThumbnailAsync(PdfToImageItem item)
    {
        try
        {
            var jpegBytes = await _service.RenderThumbnailAsync(item.FilePath);
            if (jpegBytes is null || jpegBytes.Length == 0) return;

            await using var ms = new System.IO.MemoryStream(jpegBytes);
            var bmp = new BitmapImage();
            await bmp.SetSourceAsync(ms.AsRandomAccessStream());
            item.PreviewThumbnail = bmp;
        }
        catch
        {
            // Ignore thumbnail errors — fallback PDF icon shown in XAML
        }
    }

    // ── Drag & Drop (Requirement 2.6) ─────────────────────────────────────────

    private void ItemList_DragOver(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = AppResources.Get("Code_PdfToImage_DragDropCaption");
        e.DragUIOverride.IsGlyphVisible = true;
        e.Handled = true;
    }

    private async void ItemList_Drop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;

        var storageItems = await e.DataView.GetStorageItemsAsync();
        var pdfFiles = storageItems
            .OfType<StorageFile>()
            .Where(f => string.Equals(Path.GetExtension(f.Path), ".pdf", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (pdfFiles.Count == 0) return;
        await AddFilesAsync(pdfFiles);
    }

    // ── Clear & Delete (Requirement 5.3, 5.6) ────────────────────────────────

    private void ClearAllButton_Click(object sender, RoutedEventArgs e)
    {
        _items.Clear();
        StatusInfoTextBlock.Text = string.Empty;
    }

    private void DeleteItemButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string filePath)
        {
            var item = _items.FirstOrDefault(i =>
                string.Equals(i.FilePath, filePath, StringComparison.OrdinalIgnoreCase));
            if (item is not null)
            {
                _items.Remove(item);
            }
        }
    }

    // ── DPI NumberBox Clamping (Requirement 3.3, 3.4) ────────────────────────

    private void DpiNumberBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (double.IsNaN(args.NewValue)) return;

        double clamped = Math.Clamp(args.NewValue, 72, 600);
        _options.Dpi = (int)clamped;

        if (Math.Abs(args.NewValue - clamped) > 0.001)
        {
            sender.Value = clamped;
        }
    }

    // ── ComboBox / RadioButton Option Bindings ────────────────────────────────

    private void FormatComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (FormatComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag)
        {
            _options.Format = tag switch
            {
                "Png" => ImageOutputFormat.Png,
                "Bmp" => ImageOutputFormat.Bmp,
                _     => ImageOutputFormat.Jpg,
            };
        }
    }

    private void ColorModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ColorModeComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag)
        {
            _options.ColorMode = tag switch
            {
                "Grayscale" => ColorMode.Grayscale,
                "Cmyk"      => ColorMode.Cmyk,
                _           => ColorMode.Rgb,
            };
        }
    }

    private void SeparatePagesRadio_Checked(object sender, RoutedEventArgs e)
        => _options.PageMode = PageConversionMode.SeparatePages;

    private void MergedLongImageRadio_Checked(object sender, RoutedEventArgs e)
        => _options.PageMode = PageConversionMode.MergedLongImage;

    // ── Convert & Cancel (Task 6.1/6.2) ──────────────────────────────────────

    private async void ConvertButton_Click(object sender, RoutedEventArgs e)
    {
        // 1. Open FolderPicker to select output directory
        var picker = new FolderPicker();
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.MainWindowInstance));
        picker.SuggestedStartLocation = PickerLocationId.Desktop;
        picker.FileTypeFilter.Add("*");

        var folder = await picker.PickSingleFolderAsync();
        if (folder is null) return; // User cancelled — do nothing

        _outputDirectory = folder.Path;

        // 2. Disable UI, show progress bar
        _isConverting = true;
        AddFilesButton.IsEnabled = false;
        ClearAllButton.IsEnabled = false;
        ConvertButton.IsEnabled = false;
        CancelButton.Visibility = Visibility.Visible;

        ConvertProgressBar.Maximum = _items.Count;
        ConvertProgressBar.Value = 0;
        ConvertProgressBar.Visibility = Visibility.Visible;

        // 3. Create cancellation token source
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        var startTime = DateTime.UtcNow;
        int completed = 0;
        int succeeded = 0;
        int failed = 0;
        bool terminatedEarly = false;
        string? earlyTerminationMessage = null;

        var itemsSnapshot = _items.ToList();
        int total = itemsSnapshot.Count;

        // 4. Loop through items in order
        for (int i = 0; i < itemsSnapshot.Count; i++)
        {
            var item = itemsSnapshot[i];

            // Check for cancellation before starting each item
            if (token.IsCancellationRequested)
            {
                item.Status = PdfToImageItemStatus.Cancelled;
                continue;
            }

            item.Status = PdfToImageItemStatus.Converting;

            try
            {
                var result = await _service.ConvertAsync(item, _options, _outputDirectory, null, token);

                if (result.Success)
                {
                    item.Status = PdfToImageItemStatus.Succeeded;
                    succeeded++;
                }
                else
                {
                    item.Status = PdfToImageItemStatus.Failed;
                    item.ErrorMessage = result.ErrorMessage;
                    failed++;
                }
            }
            catch (OperationCanceledException)
            {
                item.Status = PdfToImageItemStatus.Cancelled;
                // Mark remaining items as cancelled
                for (int j = i + 1; j < itemsSnapshot.Count; j++)
                    itemsSnapshot[j].Status = PdfToImageItemStatus.Cancelled;
                break;
            }
            catch (UnauthorizedAccessException ex)
            {
                earlyTerminationMessage = AppResources.Get("Code_PdfToImage_NoWritePermission") + ex.Message;
                terminatedEarly = true;
                item.Status = PdfToImageItemStatus.Failed;
                item.ErrorMessage = earlyTerminationMessage;
                // Mark remaining items as cancelled
                for (int j = i + 1; j < itemsSnapshot.Count; j++)
                    itemsSnapshot[j].Status = PdfToImageItemStatus.Cancelled;
                break;
            }
            catch (IOException ex)
            {
                earlyTerminationMessage = AppResources.Get("Code_PdfToImage_DiskWriteFailed") + ex.Message;
                terminatedEarly = true;
                item.Status = PdfToImageItemStatus.Failed;
                item.ErrorMessage = earlyTerminationMessage;
                // Mark remaining items as cancelled
                for (int j = i + 1; j < itemsSnapshot.Count; j++)
                    itemsSnapshot[j].Status = PdfToImageItemStatus.Cancelled;
                break;
            }

            completed++;
            ConvertProgressBar.Value = completed;

            // Update status bar with estimated remaining time
            if (completed > 0 && !terminatedEarly)
            {
                var elapsed = DateTime.UtcNow - startTime;
                var remaining = itemsSnapshot.Count - completed;
                var estimatedRemaining = remaining > 0
                    ? TimeSpan.FromSeconds(elapsed.TotalSeconds / completed * remaining)
                    : TimeSpan.Zero;

                int mm = (int)estimatedRemaining.TotalMinutes;
                int ss = estimatedRemaining.Seconds;
                StatusInfoTextBlock.Text = AppResources.Format("Code_PdfToImage_Converting", completed, total, mm, ss);
            }
        }

        // 5. Restore UI
        ConvertProgressBar.Visibility = Visibility.Collapsed;
        CancelButton.Visibility = Visibility.Collapsed;
        _isConverting = false;
        _cts.Dispose();
        _cts = null;

        AddFilesButton.IsEnabled = true;
        ClearAllButton.IsEnabled = _items.Count > 0;
        ConvertButton.IsEnabled = _items.Count > 0;

        // 6. Record history (Requirements 9.1, 9.2)
        if (AppSettings.Current.HistoryEnabled)
        {
            await PdfToImageHistoryRecorder.TryRecordAsync(_items.ToList(), _options, _service);
        }

        // 7. Show summary
        if (terminatedEarly)
        {
            StatusInfoTextBlock.Text = earlyTerminationMessage;
        }
        else if (token.IsCancellationRequested)
        {
            int cancelled = itemsSnapshot.Count(x => x.Status == PdfToImageItemStatus.Cancelled);
            StatusInfoTextBlock.Text = AppResources.Format("Code_PdfToImage_ConvertCancelled", succeeded, cancelled);
        }
        else
        {
            StatusInfoTextBlock.Text = AppResources.Format("Code_PdfToImage_ConvertComplete", succeeded, failed, _outputDirectory);
        }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
    }

    // ── History Restore (Task 7.5) ───────────────────────────────────────────

    private async Task RestoreFromHistoryAsync(string operationId)
    {
        // Step 1: Get repository — if null, return
        var repo = AppDataSession.HistoryRepository;
        if (repo is null) return;

        // Step 2: Load operation detail
        OCRTools.Data.Ocr.OcrOperationDetail? detail;
        try
        {
            detail = await repo.GetOperationWithFilesAsync(operationId);
        }
        catch
        {
            return;
        }

        if (detail is null) return;

        // Step 3–5: Sort by SortOrder, resolve paths, add items
        int skippedCount = 0;
        foreach (var f in detail.Files.OrderBy(x => x.SortOrder))
        {
            var resolvedPath = PickExistingAbsolutePath(f);
            if (resolvedPath is null)
            {
                skippedCount++;
                continue;
            }

            // Deduplication check (Requirement 2.5)
            if (_items.Any(x => string.Equals(x.FilePath, resolvedPath, StringComparison.OrdinalIgnoreCase)))
                continue;

            var item = new PdfToImageItem(resolvedPath);
            _items.Add(item);

            // Trigger page count reading (same as AddFilesAsync)
            var capturedItem = item;
            var capturedPath = resolvedPath;
            _ = Task.Run(() =>
            {
                var pageCount = _service.TryGetPageCount(capturedPath);
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (pageCount < 0)
                    {
                        capturedItem.PageCount = -1;
                        capturedItem.Status = PdfToImageItemStatus.Failed;
                        capturedItem.ErrorMessage = AppResources.Get("Code_PdfToImage_CannotReadPageCount");
                    }
                    else
                    {
                        capturedItem.PageCount = pageCount;
                    }
                    UpdateStats();
                });
            });

            // Trigger thumbnail loading (same as AddFilesAsync)
            _ = LoadThumbnailAsync(item);
        }

        // Step 6: Status messages
        if (_items.Count == 0)
        {
            // Requirement 9.14: all files unavailable
            StatusInfoTextBlock.Text = AppResources.Get("Code_PdfToImage_AllFilesNotFound");
        }
        else if (skippedCount > 0)
        {
            StatusInfoTextBlock.Text = AppResources.Format("Code_PdfToImage_SomeFilesNotFound", skippedCount);
        }

        // Step 7: Deserialize ConversionOptions from ResultJson (Requirement 9.13)
        // ResultJson is stored at the file level for succeeded files
        var resultJsonSource = detail.Files
            .OrderBy(x => x.SortOrder)
            .FirstOrDefault(f => !string.IsNullOrWhiteSpace(f.ResultJson));

        if (resultJsonSource?.ResultJson is { } json)
        {
            try
            {
                var restored = System.Text.Json.JsonSerializer.Deserialize<ConversionOptions>(json);
                if (restored is not null)
                {
                    _options = restored;

                    // Sync UI controls — suppress event-driven writes by setting fields first
                    FormatComboBox.SelectedIndex = _options.Format switch
                    {
                        ImageOutputFormat.Png => 1,
                        ImageOutputFormat.Bmp => 2,
                        _                    => 0,
                    };

                    ColorModeComboBox.SelectedIndex = _options.ColorMode switch
                    {
                        ColorMode.Grayscale => 1,
                        ColorMode.Cmyk      => 2,
                        _                  => 0,
                    };

                    SeparatePagesRadio.IsChecked = _options.PageMode == PageConversionMode.SeparatePages;
                    MergedLongImageRadio.IsChecked = _options.PageMode == PageConversionMode.MergedLongImage;

                    DpiNumberBox.Value = _options.Dpi;
                }
            }
            catch
            {
                // Requirement 9.13: deserialization failure → keep current defaults
            }
        }
    }

    private static string? PickExistingAbsolutePath(OCRTools.Data.Ocr.OcrOperationFileRow f)
    {
        if (!string.IsNullOrEmpty(f.SourceStoredRelativePath))
        {
            var abs = AppDataSession.AbsolutePathFromRelative(f.SourceStoredRelativePath);
            if (File.Exists(abs)) return abs;
        }

        if (!string.IsNullOrEmpty(f.SourceOriginalPath) && File.Exists(f.SourceOriginalPath))
            return f.SourceOriginalPath;

        return null;
    }
}
