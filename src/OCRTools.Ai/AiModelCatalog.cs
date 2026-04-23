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
    private readonly AiModelCatalogDocument _document;

    public AiModelCatalog(AiModelCatalogDocument document)
    {
        _document = document;
        _byId = document.Models.ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);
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
        return new AiModelCatalog(doc);
    }

    /// <summary>原始 catalog 文档（用于 LLM 服务等需要完整文档的场景）</summary>
    public AiModelCatalogDocument CatalogDocument => _document;

    public AiModelCatalogEntry? TryGet(string modelId) =>
        _byId.TryGetValue(modelId, out var e) ? e : null;

    public AiModelCatalogEntry GetRequired(string modelId) =>
        TryGet(modelId) ?? throw new KeyNotFoundException($"Unknown model id: {modelId}");

    public IReadOnlyList<AiModelCatalogEntry> All => _byId.Values.ToList();
}
