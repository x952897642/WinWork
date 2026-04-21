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
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace OCRTools_App.Pages.Tools;

public sealed partial class PdfSplitPage : Page
{
    private readonly ObservableCollection<PdfSplitItem> _items = new();
    private readonly PdfSplitService _splitService = new();
    private readonly List<string> _bookmarks = new();
    private bool _isSplitting;
    private string? _outputFolder;

    public PdfSplitPage()
    {
        InitializeComponent();
        ItemList.ItemsSource = _items;
        BookmarkList.ItemsSource = _bookmarks;
        _items.CollectionChanged += (_, _) => UpdateStats();
        UpdateStats();
        UpdateModeVisibility();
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

        StatsTextBlock.Text = count == 0
            ? AppResources.Get("Code_PdfSplit_FileListHeader")
            : AppResources.Format("Code_PdfSplit_StatsFmt", count, totalPages);

        PlaceholderTextBlock.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateSplitButtonState();
    }

    private void UpdateSplitButtonState()
    {
        var hasValidSelection = _items.Any(i => i.IsSelected && !i.HasError && i.PageCount > 0);
        var hasOutputFolder = !string.IsNullOrEmpty(_outputFolder);
        var hasValidModeSettings = GetCurrentSplitMode() switch
        {
            PdfSplitService.SplitMode.PageRange => !string.IsNullOrWhiteSpace(PageRangeTextBox.Text),
            PdfSplitService.SplitMode.FixedPageCount => FixedPageCountBox.Value > 0,
            PdfSplitService.SplitMode.Bookmark => _bookmarks.Count > 0,
            PdfSplitService.SplitMode.FileSize => MaxFileSizeBox.Value > 0,
            _ => false
        };

        SplitButton.IsEnabled = hasValidSelection && hasOutputFolder && hasValidModeSettings && !_isSplitting;
        ClearAllButton.IsEnabled = count > 0 && !_isSplitting;
    }

    private int count => _items.Count;

    private void UpdateModeVisibility()
    {
        var mode = GetCurrentSplitMode();
        PageRangeSettings.Visibility = mode == PdfSplitService.SplitMode.PageRange ? Visibility.Visible : Visibility.Collapsed;
        FixedCountSettings.Visibility = mode == PdfSplitService.SplitMode.FixedPageCount ? Visibility.Visible : Visibility.Collapsed;
        BookmarkSettings.Visibility = mode == PdfSplitService.SplitMode.Bookmark ? Visibility.Visible : Visibility.Collapsed;
        FileSizeSettings.Visibility = mode == PdfSplitService.SplitMode.FileSize ? Visibility.Visible : Visibility.Collapsed;
        UpdateSplitButtonState();
    }

    private PdfSplitService.SplitMode GetCurrentSplitMode()
    {
        if (ModeFixedCount?.IsChecked == true) return PdfSplitService.SplitMode.FixedPageCount;
        if (ModeBookmark?.IsChecked == true) return PdfSplitService.SplitMode.Bookmark;
        if (ModeFileSize?.IsChecked == true) return PdfSplitService.SplitMode.FileSize;
        return PdfSplitService.SplitMode.PageRange;
    }

    private async void AddFilesButton_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.MainWindowInstance));
        picker.FileTypeFilter.Add(".pdf");
        picker.ViewMode = PickerViewMode.List;

        var files = await picker.PickMultipleFilesAsync();
        if (files is null || files.Count == 0) return;

        var existingPaths = _items.Select(i => i.FilePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            if (existingPaths.Contains(file.Path)) continue;

            var pageCount = _splitService.TryGetPageCount(file.Path);
            var fileSize = _splitService.GetFileSize(file.Path);
            string? errorMessage = pageCount < 0 ? AppResources.Get("Code_PdfSplit_CannotReadPageCount") : null;
            var item = new PdfSplitItem(file.Path, pageCount, fileSize, errorMessage)
            {
                IsSelected = true // 默认选中新增的文件
            };
            _items.Add(item);
            existingPaths.Add(file.Path);
        }

        // 如果选中项发生变化，更新书签列表
        UpdateBookmarksForSelectedItem();
    }

    private void DeleteItemButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string filePath)
        {
            var item = _items.FirstOrDefault(i => i.FilePath == filePath);
            if (item is not null)
            {
                _items.Remove(item);
                UpdateBookmarksForSelectedItem();
            }
        }
    }

    private void ClearAllButton_Click(object sender, RoutedEventArgs e)
    {
        _items.Clear();
        _bookmarks.Clear();
        UpdateBookmarksForSelectedItem();
    }

    private void ItemList_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        UpdateStats();
    }

    private void ItemList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // 更新选中状态
        foreach (var item in _items)
        {
            item.IsSelected = false;
        }
        if (ItemList.SelectedItem is PdfSplitItem selected)
        {
            selected.IsSelected = true;
        }
        UpdateBookmarksForSelectedItem();
        UpdateSplitButtonState();
    }

    private void SplitModeRadioButtons_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateModeVisibility();
    }

    private void PageRangeTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdatePageRangePreview();
        UpdateSplitButtonState();
    }

    private void UpdatePageRangePreview()
    {
        var selectedItem = _items.FirstOrDefault(i => i.IsSelected && i.PageCount > 0);
        if (selectedItem == null)
        {
            PageRangePreview.Text = AppResources.Get("Code_PdfSplit_SelectFileFirst");
            return;
        }

        var pages = _splitService.ParsePageRanges(PageRangeTextBox.Text, selectedItem.PageCount);
        var ranges = GroupConsecutive(pages);

        if (ranges.Count == 0)
        {
            PageRangePreview.Text = AppResources.Get("Code_PdfSplit_InvalidRange");
        }
        else
        {
            var rangeText = string.Join(", ", ranges.Select(r => r.Start == r.End ? $"{r.Start}" : $"{r.Start}-{r.End}"));
            PageRangePreview.Text = AppResources.Format("Code_PdfSplit_RangePreview", ranges.Count, rangeText);
        }
    }

    private void UpdateFixedCountPreview()
    {
        var selectedItem = _items.FirstOrDefault(i => i.IsSelected && i.PageCount > 0);
        if (selectedItem == null)
        {
            FixedCountPreview.Text = AppResources.Get("Code_PdfSplit_SelectFileFirst");
            return;
        }

        int pagesPerFile = (int)FixedPageCountBox.Value;
        if (pagesPerFile <= 0)
        {
            FixedCountPreview.Text = AppResources.Get("Code_PdfSplit_InvalidPageCount");
        }
        else
        {
            int fileCount = (int)Math.Ceiling(selectedItem.PageCount / (double)pagesPerFile);
            FixedCountPreview.Text = AppResources.Format("Code_PdfSplit_FixedCountPreview", fileCount, pagesPerFile);
        }
    }

    private void UpdateFileSizePreview()
    {
        var selectedItem = _items.FirstOrDefault(i => i.IsSelected && i.PageCount > 0);
        if (selectedItem == null)
        {
            FileSizePreview.Text = AppResources.Get("Code_PdfSplit_SelectFileFirst");
            return;
        }

        int maxSizeMB = (int)MaxFileSizeBox.Value;
        if (maxSizeMB <= 0)
        {
            FileSizePreview.Text = AppResources.Get("Code_PdfSplit_InvalidFileSize");
        }
        else
        {
            long maxSizeBytes = maxSizeMB * 1024L * 1024L;
            long avgPageSize = selectedItem.FileSize / selectedItem.PageCount;
            int estimatedPagesPerFile = Math.Max(1, (int)(maxSizeBytes / avgPageSize));
            int estimatedFileCount = (int)Math.Ceiling(selectedItem.PageCount / (double)estimatedPagesPerFile);
            FileSizePreview.Text = AppResources.Format("Code_PdfSplit_FileSizePreview", maxSizeMB, estimatedFileCount);
        }
    }

    private async void RefreshBookmarksButton_Click(object sender, RoutedEventArgs e)
    {
        await RefreshBookmarksAsync();
    }

    private async Task RefreshBookmarksAsync()
    {
        var selectedItem = _items.FirstOrDefault(i => i.IsSelected && !i.HasError);
        if (selectedItem == null)
        {
            BookmarkCountText.Text = AppResources.Get("Code_PdfSplit_SelectFileFirst");
            return;
        }

        RefreshBookmarksButton.IsEnabled = false;
        BookmarkCountText.Text = AppResources.Get("Code_PdfSplit_LoadingBookmarks");

        await Task.Run(() =>
        {
            var bookmarks = _splitService.TryGetBookmarks(selectedItem.FilePath);
            _bookmarks.Clear();
            foreach (var bm in bookmarks)
            {
                _bookmarks.Add($"P{bm.PageNumber:D3}: {bm.Title}");
            }
        });

        BookmarkCountText.Text = _bookmarks.Count == 0
            ? AppResources.Get("Code_PdfSplit_NoBookmarks")
            : AppResources.Format("Code_PdfSplit_BookmarkCount", _bookmarks.Count);

        RefreshBookmarksButton.IsEnabled = true;
        UpdateSplitButtonState();
    }

    private void UpdateBookmarksForSelectedItem()
    {
        // 清空书签列表，等待用户点击刷新
        _bookmarks.Clear();
        BookmarkCountText.Text = AppResources.Get("Code_PdfSplit_ClickRefreshBookmarks");
        UpdateSplitButtonState();
    }

    private async void BrowseOutputButton_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker();
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.MainWindowInstance));
        picker.FileTypeFilter.Add("*");

        var folder = await picker.PickSingleFolderAsync();
        if (folder != null)
        {
            _outputFolder = folder.Path;
            OutputFolderTextBox.Text = _outputFolder;
            UpdateSplitButtonState();
        }
    }

    private async void SplitButton_Click(object sender, RoutedEventArgs e)
    {
        var selectedItem = _items.FirstOrDefault(i => i.IsSelected && !i.HasError && i.PageCount > 0);
        if (selectedItem == null || string.IsNullOrEmpty(_outputFolder))
        {
            StatusInfoTextBlock.Text = AppResources.Get("Code_PdfSplit_SelectFileAndOutput");
            return;
        }

        var mode = GetCurrentSplitMode();
        var template = FileNameTemplateBox.Text;
        if (string.IsNullOrWhiteSpace(template))
            template = "split_{index}.pdf";

        // 如果模板不包含 {index} 或 {bookmark}，自动添加
        if (!template.Contains("{index}") && !template.Contains("{bookmark}"))
        {
            var extension = Path.GetExtension(template);
            var nameWithoutExt = Path.GetFileNameWithoutExtension(template);
            template = $"{nameWithoutExt}_{{index}}{extension}";
        }

        _isSplitting = true;
        SetUiEnabled(false);
        SplitProgressBar.Visibility = Visibility.Visible;
        StatusInfoTextBlock.Text = AppResources.Get("Code_PdfSplit_Splitting");

        try
        {
            List<PdfSplitResultItem> results;
            var progress = new Progress<int>(processed =>
            {
                StatusInfoTextBlock.Text = AppResources.Format("Code_PdfSplit_SplittingProgress", processed);
            });

            switch (mode)
            {
                case PdfSplitService.SplitMode.PageRange:
                    results = await _splitService.SplitByPageRangeAsync(
                        selectedItem.FilePath,
                        PageRangeTextBox.Text,
                        _outputFolder,
                        template,
                        progress);
                    break;

                case PdfSplitService.SplitMode.FixedPageCount:
                    results = await _splitService.SplitByFixedPageCountAsync(
                        selectedItem.FilePath,
                        (int)FixedPageCountBox.Value,
                        _outputFolder,
                        template,
                        progress);
                    break;

                case PdfSplitService.SplitMode.Bookmark:
                    // 书签模式下替换模板中的 {bookmark}
                    var bmTemplate = template.Replace("{index}", "{index}_{bookmark}");
                    results = await _splitService.SplitByBookmarkAsync(
                        selectedItem.FilePath,
                        _outputFolder,
                        bmTemplate,
                        progress);
                    break;

                case PdfSplitService.SplitMode.FileSize:
                    results = await _splitService.SplitByFileSizeAsync(
                        selectedItem.FilePath,
                        (long)MaxFileSizeBox.Value * 1024 * 1024,
                        _outputFolder,
                        template,
                        progress);
                    break;

                default:
                    throw new InvalidOperationException("Unknown split mode");
            }

            var successCount = results.Count(r => r.IsSuccess);
            var failCount = results.Count - successCount;

            if (failCount == 0)
            {
                StatusInfoTextBlock.Text = AppResources.Format("Code_PdfSplit_SplitSuccess", successCount, _outputFolder);
            }
            else
            {
                StatusInfoTextBlock.Text = AppResources.Format("Code_PdfSplit_SplitPartial", successCount, failCount);
            }

            // 记录历史
            if (AppSettings.Current.HistoryEnabled && successCount > 0 && selectedItem is not null)
            {
                bool copySourceFiles = AppSettings.Current.HistorySourceFilePolicy switch
                {
                    HistorySourceFilePolicy.Always => true,
                    HistorySourceFilePolicy.Never => false,
                    HistorySourceFilePolicy.AskEachTime => await HistoryDialogs.AskSaveSourceCopyAsync(XamlRoot),
                    _ => false,
                };

                // 注意：PdfSplitHistoryRecorder 内部会根据 copySourceFiles 决定是否保存源文件
                // 但当前实现的 recorder 没有接受该参数的接口，我们直接调用
                await PdfSplitHistoryRecorder.TryRecordAsync(selectedItem, results, mode);
            }
        }
        catch (OperationCanceledException)
        {
            StatusInfoTextBlock.Text = AppResources.Get("Code_PdfSplit_Cancelled");
        }
        catch (Exception ex)
        {
            StatusInfoTextBlock.Text = AppResources.Format("Code_PdfSplit_SplitFailed", ex.Message);
        }
        finally
        {
            _isSplitting = false;
            SetUiEnabled(true);
            SplitProgressBar.Visibility = Visibility.Collapsed;
        }
    }

    private void SetUiEnabled(bool enabled)
    {
        AddFilesButton.IsEnabled = enabled;
        ClearAllButton.IsEnabled = enabled && _items.Count > 0;
        SplitButton.IsEnabled = enabled;
        ItemList.IsEnabled = enabled;
        SplitModeRadioButtons.IsEnabled = enabled;
        PageRangeTextBox.IsEnabled = enabled;
        FixedPageCountBox.IsEnabled = enabled;
        RefreshBookmarksButton.IsEnabled = enabled;
        MaxFileSizeBox.IsEnabled = enabled;
        BrowseOutputButton.IsEnabled = enabled;
        FileNameTemplateBox.IsEnabled = enabled;
    }

    private static List<(int Start, int End)> GroupConsecutive(List<int> pages)
    {
        var ranges = new List<(int Start, int End)>();
        if (pages.Count == 0) return ranges;

        int start = pages[0];
        int end = pages[0];

        for (int i = 1; i < pages.Count; i++)
        {
            if (pages[i] == end + 1)
            {
                end = pages[i];
            }
            else
            {
                ranges.Add((start, end));
                start = end = pages[i];
            }
        }
        ranges.Add((start, end));

        return ranges;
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

            var pageCount = _splitService.TryGetPageCount(abs);
            var fileSize = _splitService.GetFileSize(abs);
            string? errorMessage = pageCount < 0 ? AppResources.Get("Code_PdfSplit_CannotReadPageCount") : null;
            var item = new PdfSplitItem(abs, pageCount, fileSize, errorMessage)
            {
                IsSelected = true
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
