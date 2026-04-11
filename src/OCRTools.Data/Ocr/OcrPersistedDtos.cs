using System.Text.Json.Serialization;

namespace OCRTools.Data.Ocr;

/// <summary>JSON 持久化的 OCR 结构（无 WinRT 类型）。</summary>
public sealed class OcrResultPersistedDto
{
    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;

    [JsonPropertyName("providerId")]
    public string ProviderId { get; set; } = string.Empty;

    [JsonPropertyName("textAngle")]
    public double TextAngle { get; set; }

    [JsonPropertyName("lines")]
    public List<OcrLinePersistedDto>? Lines { get; set; }
}

public sealed class OcrLinePersistedDto
{
    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;

    [JsonPropertyName("words")]
    public List<OcrWordPersistedDto>? Words { get; set; }
}

public sealed class OcrWordPersistedDto
{
    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;

    [JsonPropertyName("confidence")]
    public double Confidence { get; set; }

    [JsonPropertyName("x")]
    public double X { get; set; }

    [JsonPropertyName("y")]
    public double Y { get; set; }

    [JsonPropertyName("width")]
    public double Width { get; set; }

    [JsonPropertyName("height")]
    public double Height { get; set; }
}
