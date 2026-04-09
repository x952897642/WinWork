using OCRTools.Core.Tools;

namespace OCRTools.Tools.Basic;

public static class ToolCatalog
{
    public static IEnumerable<ToolDefinition> GetTools()
    {
        yield return new ToolDefinition(
            Id: "basic.sample",
            DisplayName: "示例工具",
            Description: "这是一个用于验证工具注册与导航的示例页面。",
            CategoryId: "basic",
            IconGlyph: "\uE8A5",
            Order: 0
        );
    }
}

