namespace OCRTools.Core.Tools;

public sealed record ToolDefinition(
    string Id,
    string DisplayName,
    string Description,
    string CategoryId,
    string IconGlyph,
    int Order,
    bool IsPro = false
);

