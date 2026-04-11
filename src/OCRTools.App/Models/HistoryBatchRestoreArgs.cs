namespace OCRTools_App.Models;

/// <summary>从历史打开批量 OCR 页时传入，按操作 ID 还原任务列表。</summary>
public sealed class HistoryBatchRestoreArgs
{
    public required string OperationId { get; init; }
}
