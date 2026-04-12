namespace OCRTools.Ai.Invoice;

public sealed class InvoiceLayoutRegion
{
    public required string Label { get; init; }
    public float Score { get; init; }
    public float X1 { get; init; }
    public float Y1 { get; init; }
    public float X2 { get; init; }
    public float Y2 { get; init; }

    /// <summary>落入该版面区域内的 OCR 行合并文本（按阅读顺序粗略排序）。</summary>
    public string MergedText { get; init; } = "";
}
