namespace OCRTools_App.Models;

/// <summary>
/// 打开富文本编辑器窗口时传入的初始参数。
/// </summary>
public sealed class RichTextEditorArgs
{
    /// <summary>窗口标题栏显示的文档名称（如图片文件名、批量任务名等）。</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>初始纯文本内容（来自 OCR 结果）。</summary>
    public string InitialText { get; init; } = string.Empty;
}
