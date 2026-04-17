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
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace OCRTools_App.Pages.Tools;

public sealed partial class PdfMergePage : Page
{
    private readonly ObservableCollection<PdfMergeItem> _items = new();
    private readonly PdfMergerService _mergerService = new();
    private bool _isMerging;

    public PdfMergePage()
    {
        InitializeComponent();
        ItemList.ItemsSource = _items;
        _items.CollectionChanged += (_, _) => UpdateStats();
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

    private void UpdateStats()
    {
        var count = _items.Count;
        var totalPages = _items.Where(i => !i.HasError && i.PageCount >= 0).Sum(i => i.PageCount);

        StatsTextBlock.Text = count == 0
            ? AppResources.Get("Code_PdfMerge_FileListHeader")
            : AppResources.Format("Code_PdfMerge_StatsFmt", count, totalPages);

        PlaceholderTextBlock.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        MergeButton.IsEnabled = count >= 2 && !_isMerging;
        ClearAllButton.IsEnabled = count > 0 && !_isMerging;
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
            var pageCount = _mergerService.TryGetPageCount(file.Path);
            string? errorMessage = pageCount < 0 ? AppResources.Get("Code_PdfMerge_CannotReadPageCount") : null;
            _items.Add(new PdfMergeItem(file.Path, pageCount, errorMessage));
            existingPaths.Add(file.Path);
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
    }

    private void ItemList_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        UpdateStats();
    }

    private async void MergeButton_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileSavePicker();
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.MainWindowInstance));
        picker.FileTypeChoices.Add(AppResources.Get("Code_PdfMerge_PdfFileType"), new List<string> { ".pdf" });
        picker.SuggestedFileName = "merged";
        picker.DefaultFileExtension = ".pdf";

        var file = await picker.PickSaveFileAsync();
        if (file is null) return;

        _isMerging = true;
        AddFilesButton.IsEnabled = false;
        ClearAllButton.IsEnabled = false;
        MergeButton.IsEnabled = false;
        MergeProgressBar.Visibility = Visibility.Visible;
        StatusInfoTextBlock.Text = AppResources.Get("Code_PdfMerge_Merging");

        var itemsSnapshot = _items.ToList();
        int totalPages;
        try
        {
            var progress = new Progress<int>(processed =>
            {
                StatusInfoTextBlock.Text = AppResources.Format("Code_PdfMerge_MergingProgress", processed, itemsSnapshot.Count);
            });

            totalPages = await _mergerService.MergeAsync(itemsSnapshot, file.Path, progress);
        }
        catch (Exception ex)
        {
            StatusInfoTextBlock.Text = AppResources.Get("Code_PdfMerge_MergeFailed") + ex.Message;
            _isMerging = false;
            AddFilesButton.IsEnabled = true;
            UpdateStats();
            MergeProgressBar.Visibility = Visibility.Collapsed;
            return;
        }

        StatusInfoTextBlock.Text = AppResources.Format("Code_PdfMerge_MergeSuccess", itemsSnapshot.Count, totalPages, file.Name);
        _isMerging = false;
        AddFilesButton.IsEnabled = true;
        MergeProgressBar.Visibility = Visibility.Collapsed;
        UpdateStats();

        // 写入历史
        if (AppSettings.Current.HistoryEnabled)
        {
            bool copySourceFiles = AppSettings.Current.HistorySourceFilePolicy switch
            {
                HistorySourceFilePolicy.Always => true,
                HistorySourceFilePolicy.Never => false,
                HistorySourceFilePolicy.AskEachTime => await HistoryDialogs.AskSaveSourceCopyAsync(XamlRoot),
                _ => false,
            };
            await PdfHistoryRecorder.TryRecordAsync(itemsSnapshot, totalPages, copySourceFiles);
        }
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

            var pageCount = _mergerService.TryGetPageCount(abs);
            string? errorMessage = pageCount < 0 ? AppResources.Get("Code_PdfMerge_CannotReadPageCount") : null;
            _items.Add(new PdfMergeItem(abs, pageCount, errorMessage));
        }

        if (_items.Count == 0)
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
