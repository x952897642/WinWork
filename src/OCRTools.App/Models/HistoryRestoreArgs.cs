namespace OCRTools_App.Models;

public sealed class HistoryRestoreArgs
{
    public required string OperationId { get; init; }

    /// <summary>可选；默认取该操作下第一条成功子记录或唯一子记录。</summary>
    public string? FileId { get; init; }
}
