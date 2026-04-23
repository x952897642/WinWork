using System.Collections.Generic;
using System.Linq;
using OCRTools.Core.Tools;
using OCRTools.Tools.Basic;
using OCRTools_App.ViewModels;

namespace OCRTools_App.Services;

/// <summary>将 <see cref="ToolCatalog"/> 中的工具元数据映射为当前 UI 语言的展示文案。</summary>
public static class ToolCatalogUi
{
    public static IReadOnlyList<ToolCardViewModel> GetLocalizedToolCards() =>
        ToolCatalog.GetTools()
            .Where(t => !t.IsPro || AppSettings.Current.ProLlmEnabled)
            .Select(ToViewModel)
            .ToList();

    private static ToolCardViewModel ToViewModel(ToolDefinition t) =>
        new(
            Id: t.Id,
            DisplayName: Localize(t, "Name", t.DisplayName),
            Description: Localize(t, "Desc", t.Description),
            CategoryId: t.CategoryId,
            IconGlyph: t.IconGlyph);

    private static string Localize(ToolDefinition t, string suffix, string fallback)
    {
        var key = "Tool_" + t.Id.Replace('.', '_').Replace('-', '_') + "_" + suffix;
        var s = AppResources.Get(key);
        return string.IsNullOrEmpty(s) || s == key ? fallback : s;
    }
}
