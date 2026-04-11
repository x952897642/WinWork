namespace OCRTools.OcrProviders;

public static class OcrProviderIds
{
    public static OcrProviderId Parse(string? id) =>
        (id ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "umi-ocr" => OcrProviderId.UmiOcr,
            "microsoft" => OcrProviderId.Microsoft,
            "tencent" => OcrProviderId.Tencent,
            _ => OcrProviderId.UmiOcr,
        };

    public static string ToSettingsId(OcrProviderId id) =>
        id switch
        {
            OcrProviderId.UmiOcr => "umi-ocr",
            OcrProviderId.Microsoft => "microsoft",
            OcrProviderId.Tencent => "tencent",
            _ => "umi-ocr",
        };
}
