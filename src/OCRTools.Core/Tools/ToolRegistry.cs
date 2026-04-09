namespace OCRTools.Core.Tools;

public sealed class ToolRegistry
{
    private readonly List<ToolDefinition> _tools = [];

    public IReadOnlyList<ToolDefinition> Tools => _tools;

    public void Register(ToolDefinition tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        _tools.Add(tool);
    }

    public IReadOnlyList<ToolDefinition> GetOrderedTools() =>
        _tools.OrderBy(t => t.CategoryId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(t => t.Order)
            .ThenBy(t => t.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
}

