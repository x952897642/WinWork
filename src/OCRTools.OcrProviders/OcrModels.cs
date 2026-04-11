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

/// <summary>
/// 一行内的词列表及拼接文本。产品侧坐标、分行、导出 Word 等逻辑以 <see cref="UmiOcrProvider"/> 返回的
/// <see cref="OcrResult.Lines"/> 为权威定义；其它引擎仅作兼容，行内几何可能与视觉行不一致。
/// </summary>
public sealed record OcrLine(
    string Text,
    IReadOnlyList<OcrWord> Words
);

/// <summary>
/// 统一识别结果。结构化字段（<see cref="Lines"/>、词级框）以 umi-ocr（dict）管线为准设计与测试；
/// Windows 系统 OCR 等为兜底兼容，不保证与 Umi 语义一致。
/// </summary>
public sealed record OcrResult(
    string Text,
    OcrProviderId ProviderId,
    object? Raw = null,
    IReadOnlyList<OcrLine>? Lines = null,
    double TextAngle = 0.0
);
