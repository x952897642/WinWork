namespace OCRTools.Ai.Layout;

/// <summary>PP-Structure CDLA 版面类别（与 PaddleOCR layout_cdla_dict 一致）。</summary>
public static class PpLayoutCdlaLabels
{
    public static readonly string[] All =
    [
        "text",
        "title",
        "figure",
        "figure_caption",
        "table",
        "table_caption",
        "header",
        "footer",
        "reference",
        "equation",
    ];
}
