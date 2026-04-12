using System.Text.Json.Serialization;

namespace OCRTools.Ai;

public sealed class AiModelCatalogDocument
{
    [JsonPropertyName("models")]
    public List<AiModelCatalogEntry> Models { get; set; } = [];
}

public sealed class AiModelCatalogEntry
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("displayName")]
    public string DisplayName { get; set; } = "";

    [JsonPropertyName("version")]
    public string Version { get; set; } = "";

    [JsonPropertyName("featureTags")]
    public List<string> FeatureTags { get; set; } = [];

    [JsonPropertyName("runtime")]
    public string Runtime { get; set; } = "onnx";

    [JsonPropertyName("primaryFileRelativePath")]
    public string PrimaryFileRelativePath { get; set; } = "model.onnx";

    [JsonPropertyName("source")]
    public AiModelSource Source { get; set; } = new();

    [JsonPropertyName("files")]
    public List<AiModelFileSpec> Files { get; set; } = [];
}

public sealed class AiModelSource
{
    [JsonPropertyName("kind")]
    public string Kind { get; set; } = "bundled";

    /// <summary>安装包根目录下的相对路径（使用 / 分隔）。</summary>
    [JsonPropertyName("bundledRelativePath")]
    public string? BundledRelativePath { get; set; }

    [JsonPropertyName("url")]
    public string? Url { get; set; }
}

public sealed class AiModelFileSpec
{
    [JsonPropertyName("relativePath")]
    public string RelativePath { get; set; } = "";

    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = "";

    [JsonPropertyName("sizeBytes")]
    public long SizeBytes { get; set; }

    /// <summary>多文件远程模型时可选；缺省则使用条目级 <see cref="AiModelSource.Url"/>。</summary>
    [JsonPropertyName("url")]
    public string? Url { get; set; }
}
