using System.Text.Json.Serialization;
using OCRTools.Ai.Llm;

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

    /// <summary>LLM 模型专属配置（仅当 runtime=llama 时有效）</summary>
    [JsonPropertyName("llmConfig")]
    public LlmModelConfig? LlmConfig { get; set; }
}

public sealed class AiModelSource
{
    [JsonPropertyName("kind")]
    public string Kind { get; set; } = "bundled";

    /// <summary>安装包根目录下的相对路径（使用 / 分隔）。</summary>
    [JsonPropertyName("bundledRelativePath")]
    public string? BundledRelativePath { get; set; }

    /// <summary>全球下载地址（GitHub 等）。</summary>
    [JsonPropertyName("url")]
    public string? Url { get; set; }

    /// <summary>国内下载地址（SourceForge / 蓝奏云等），系统语言为中文时优先使用。</summary>
    [JsonPropertyName("urlCn")]
    public string? UrlCn { get; set; }

    /// <summary>
    /// 安装方式。默认 "direct"（直接下载文件）；
    /// "self-extract-exe" 表示下载后需运行 .exe 自解压，再从解压目录复制文件。
    /// </summary>
    [JsonPropertyName("installKind")]
    public string InstallKind { get; set; } = "direct";

    /// <summary>
    /// 自解压安装完成后，需要覆盖到目标目录的额外配置文件列表。
    /// key = 嵌入资源名后缀（如 ".settings"），value = 目标相对路径（如 "UmiOCR-data/.settings"）。
    /// </summary>
    [JsonPropertyName("postInstallCopyFiles")]
    public Dictionary<string, string>? PostInstallCopyFiles { get; set; }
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
