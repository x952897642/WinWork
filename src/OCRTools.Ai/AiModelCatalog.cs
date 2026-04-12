using System.Text.Json;

namespace OCRTools.Ai;

public sealed class AiModelCatalog
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly IReadOnlyDictionary<string, AiModelCatalogEntry> _byId;

    public AiModelCatalog(IEnumerable<AiModelCatalogEntry> models)
    {
        _byId = models.ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);
    }

    public static AiModelCatalog LoadEmbedded()
    {
        var assembly = typeof(AiModelCatalog).Assembly;
        var name = assembly.GetManifestResourceNames().Single(n => n.EndsWith("catalog.json", StringComparison.OrdinalIgnoreCase));
        using var stream = assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Embedded catalog not found: {name}");
        using var reader = new StreamReader(stream);
        var json = reader.ReadToEnd();
        var doc = JsonSerializer.Deserialize<AiModelCatalogDocument>(json, JsonOptions)
            ?? throw new InvalidOperationException("Invalid catalog JSON.");
        return new AiModelCatalog(doc.Models);
    }

    public AiModelCatalogEntry? TryGet(string modelId) =>
        _byId.TryGetValue(modelId, out var e) ? e : null;

    public AiModelCatalogEntry GetRequired(string modelId) =>
        TryGet(modelId) ?? throw new KeyNotFoundException($"Unknown model id: {modelId}");

    public IReadOnlyList<AiModelCatalogEntry> All => _byId.Values.ToList();
}
