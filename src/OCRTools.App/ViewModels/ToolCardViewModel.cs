namespace OCRTools_App.ViewModels;

public sealed record ToolCardViewModel(
    string Id,
    string DisplayName,
    string Description,
    string CategoryId,
    string IconGlyph
);

