using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using OCRTools.Data.Ocr;
using OCRTools_App.Models;
using OCRTools_App.Pages.Tools;
using OCRTools_App.Services;
using OCRTools_App.ViewModels;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace OCRTools_App.Pages;

public sealed partial class HomePage : Page
{
    // 辅助工具列表（次要能力：PDF小工具、图片辅助工具）
    private static readonly string[] UtilityToolIds =
    {
        "pdf.merge",
        "pdf.split",
        "pdf.compress",
        "pdf.to-image",
        "image.to-pdf",
        "image.bg-remove"
    };

    // 工具ID到显示名称的映射（用于最近处理区）
    private static readonly Dictionary<string, string> ToolDisplayNames = new()
    {
        ["basic.ocr.batch"] = "批量 OCR",
        ["basic.invoice.batch"] = "票据识别",
        ["pdf.to-searchable"] = "PDF 转可搜索",
        ["pdf.merge"] = "PDF 合并",
        ["pdf.split"] = "PDF 拆分",
        ["pdf.compress"] = "PDF 压缩",
        ["pdf.to-image"] = "PDF 转图片",
        ["image.to-pdf"] = "图片转 PDF",
        ["image.bg-remove"] = "批量抠图",
    };

    public HomePage()
    {
        InitializeComponent();

        // 加载辅助工具到网格
        LoadUtilityTools();

        // 页面加载完成后加载最近处理记录
        Loaded += HomePage_Loaded;
    }

    private async void HomePage_Loaded(object sender, RoutedEventArgs e)
    {
        Loaded -= HomePage_Loaded;
        await LoadRecentActivityAsync();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        // 每次回到首页都刷新最近处理
        if (IsLoaded)
        {
            _ = LoadRecentActivityAsync();
        }
    }

    /// <summary>
    /// 加载最近处理记录（最多6条）
    /// </summary>
    private async Task LoadRecentActivityAsync()
    {
        var repo = AppDataSession.HistoryRepository;
        if (repo is null)
        {
            ShowEmptyState();
            return;
        }

        try
        {
            var query = new OcrHistoryQuery
            {
                Offset = 0,
                Limit = 6, // 首页最多显示6条
            };

            var rows = await repo.ListOperationsAsync(query);

            if (rows.Count == 0)
            {
                ShowEmptyState();
                return;
            }

            var viewModels = rows
                .Select(r => RecentActivityViewModel.FromOperationRow(
                    r,
                    GetToolDisplayName(r.ToolId)))
                .ToList();

            RecentActivityList.ItemsSource = viewModels;
            RecentActivityList.Visibility = Visibility.Visible;
            RecentActivityEmptyState.Visibility = Visibility.Collapsed;
        }
        catch
        {
            // 加载失败时显示空状态
            ShowEmptyState();
        }
    }

    private void ShowEmptyState()
    {
        RecentActivityList.Visibility = Visibility.Collapsed;
        RecentActivityEmptyState.Visibility = Visibility.Visible;
    }

    /// <summary>
    /// 获取工具的友好显示名称
    /// </summary>
    private static string GetToolDisplayName(string toolId)
    {
        if (ToolDisplayNames.TryGetValue(toolId, out var name))
            return name;

        // 尝试从工具目录查找
        var tool = ToolCatalogUi.GetLocalizedToolCards()
            .FirstOrDefault(t => t.Id == toolId);
        return tool?.DisplayName ?? toolId;
    }

    /// <summary>
    /// 加载辅助工具到网格
    /// </summary>
    private void LoadUtilityTools()
    {
        var allTools = ToolCatalogUi.GetLocalizedToolCards().ToList();
        var utilityTools = allTools
            .Where(t => UtilityToolIds.Contains(t.Id))
            .OrderBy(t => Array.IndexOf(UtilityToolIds, t.Id))
            .ToList();

        UtilityToolsGrid.ItemsSource = utilityTools;
    }

    /// <summary>
    /// 核心场景卡片点击：根据 Tag 导航到对应功能
    /// </summary>
    private void ScenarioCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn) return;

        var scenarioTag = btn.Tag as string;
        var frame = this.Frame;

        switch (scenarioTag)
        {
            case "pdf.to-searchable":
                // 扫描件转可搜索 PDF - 第一主线
                frame.Navigate(typeof(PdfToSearchablePage));
                break;

            case "image.ocr":
                // 图片文字提取 - 第二主线，暂时导航到批量 OCR 页（包含单图和批量）
                frame.Navigate(typeof(BatchImageOcrPage));
                break;

            case "invoice.extract":
                // 票据提取与复核 - 第二主线
                frame.Navigate(typeof(InvoiceBatchOcrPage));
                break;

            default:
                // 未知场景，弹出提示
                ShowNotImplementedDialog(scenarioTag);
                break;
        }
    }

    /// <summary>
    /// 最近处理项点击：重新打开历史任务
    /// </summary>
    private void RecentActivity_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not RecentActivityViewModel vm) return;

        // 根据工具ID导航到对应页面并传递历史恢复参数
        var frame = this.Frame;
        var args = new HistoryBatchRestoreArgs { OperationId = vm.Id };

        switch (vm.ToolId)
        {
            case "basic.ocr.batch":
                frame.Navigate(typeof(BatchImageOcrPage), args);
                break;

            case "basic.invoice.batch":
                frame.Navigate(typeof(InvoiceBatchOcrPage), args);
                break;

            case "pdf.merge":
                frame.Navigate(typeof(PdfMergePage), args);
                break;

            case "pdf.split":
                frame.Navigate(typeof(PdfSplitPage), args);
                break;

            case "pdf.compress":
                frame.Navigate(typeof(PdfCompressPage), args);
                break;

            case "pdf.to-image":
                frame.Navigate(typeof(PdfToImagePage), args);
                break;

            case "image.to-pdf":
                frame.Navigate(typeof(ImageToPdfPage), args);
                break;

            case "image.bg-remove":
                frame.Navigate(typeof(BatchBgRemovePage), args);
                break;

            default:
                // 默认跳转到历史页面查看详情
                frame.Navigate(typeof(HistoryPage));
                break;
        }
    }

    /// <summary>
    /// 查看全部历史记录
    /// </summary>
    private void ViewAllHistory_Click(object sender, RoutedEventArgs e)
    {
        this.Frame.Navigate(typeof(HistoryPage));
    }

    /// <summary>
    /// 辅助工具网格点击
    /// </summary>
    private void UtilityToolsGrid_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not ToolCardViewModel tool) return;

        var frame = this.Frame;
        if (!ToolNavigation.TryNavigate(frame, tool.Id))
        {
            ShowNotImplementedDialog(tool.DisplayName);
        }
    }

    /// <summary>
    /// 模型与引擎区：AI 模型管理
    /// </summary>
    private void ModelsButton_Click(object sender, RoutedEventArgs e)
    {
        var frame = this.Frame;
        frame.Navigate(typeof(ModelManagerPage));
    }

    private async void ShowNotImplementedDialog(string? featureName)
    {
        var dialog = new ContentDialog
        {
            Title = "功能开发中",
            Content = $"{featureName ?? "该功能"} 即将上线，敬请期待。",
            CloseButtonText = "知道了",
            XamlRoot = this.XamlRoot
        };
        await dialog.ShowAsync();
    }
}
