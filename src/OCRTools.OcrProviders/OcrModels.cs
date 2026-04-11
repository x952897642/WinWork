namespace OCRTools.OcrProviders;

public sealed record OcrRequest(
    byte[] ImageBytes,
    string? Language = null
);

public sealed record OcrWord(
    string Text,
    double Confidence,
    Windows.Foundation.Rect BoundingRect
);

public sealed record OcrLine(
    string Text,
    IReadOnlyList<OcrWord> Words
);

public sealed record OcrResult(
    string Text,
    OcrProviderId ProviderId,
    object? Raw = null,
    IReadOnlyList<OcrLine>? Lines = null,
    double TextAngle = 0.0
);
