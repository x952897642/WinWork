namespace OCRTools.Ai.Invoice;

/// <summary>PP-Layout CDLA + umi OCR 行关联后的结构化中间结果，便于后续对接字段抽取。</summary>
public sealed class InvoicePostProcessResult
{
    public required IReadOnlyList<InvoiceLayoutRegion> Regions { get; init; }
}
