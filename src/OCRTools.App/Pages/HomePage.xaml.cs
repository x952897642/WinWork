using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml.Controls;
using OCRTools_App.Services;
using OCRTools_App.ViewModels;
using OCRTools.Tools.Basic;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace OCRTools_App.Pages;

public sealed partial class HomePage : Page
{
    private readonly List<ToolCardViewModel> _allTools;

    public HomePage()
    {
        InitializeComponent();

        _allTools = ToolCatalog.GetTools()
            .Select(t => new ToolCardViewModel(
                Id: t.Id,
                DisplayName: t.DisplayName,
                Description: t.Description,
                CategoryId: t.CategoryId,
                IconGlyph: t.IconGlyph
            ))
            .ToList();

        ToolsGrid.ItemsSource = _allTools;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var q = (SearchBox.Text ?? string.Empty).Trim();
        if (q.Length == 0)
        {
            ToolsGrid.ItemsSource = _allTools;
            return;
        }

        ToolsGrid.ItemsSource = _allTools
            .Where(t =>
                t.DisplayName.Contains(q, StringComparison.CurrentCultureIgnoreCase) ||
                t.Description.Contains(q, StringComparison.CurrentCultureIgnoreCase) ||
                t.CategoryId.Contains(q, StringComparison.CurrentCultureIgnoreCase))
            .ToList();
    }

    private void ToolsGrid_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not ToolCardViewModel tool)
        {
            return;
        }

        // 尽量从当前窗口 Frame 导航
        var frame = this.Frame;
        if (!ToolNavigation.TryNavigate(frame, tool.Id))
        {
            // TODO: 统一的“未实现/找不到工具页”体验
        }
    }
}
