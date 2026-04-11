namespace OCRTools.Data.Ocr;

public sealed class OcrOperationInsert
{
    public required string Id { get; init; }
    public required long CreatedAtUnixMs { get; init; }
    public required string ToolId { get; init; }
    public required string ProviderId { get; init; }
    public required string ProviderDisplayName { get; init; }
    public string? EngineDetailJson { get; init; }
    public required string Title { get; init; }
    public required string SummaryPlain { get; init; }
    public required int FileCount { get; init; }
    public required int SuccessCount { get; init; }
    public required int FailedCount { get; init; }
    public required string BatchStatus { get; init; }
}

public sealed class OcrOperationFileInsert
{
    public required string Id { get; init; }
    public required string OperationId { get; init; }
    public required int SortOrder { get; init; }
    public required string DisplayName { get; init; }
    public required string Status { get; init; }
    public string? ErrorMessage { get; init; }
    public string? ResultPlain { get; init; }
    public string? ResultJson { get; init; }
    public required string ThumbRelativePath { get; init; }
    public string? OcrImageRelativePath { get; init; }
    public string? SourceOriginalPath { get; init; }
    public string? SourceStoredRelativePath { get; init; }
}

public sealed class OcrOperationListRow
{
    public required string Id { get; init; }
    public required long CreatedAtUnixMs { get; init; }
    public required string ToolId { get; init; }
    public required string ProviderId { get; init; }
    public required string ProviderDisplayName { get; init; }
    public required string Title { get; init; }
    public required string SummaryPlain { get; init; }
    public required int FileCount { get; init; }
    public required int SuccessCount { get; init; }
    public required int FailedCount { get; init; }
}

public sealed class OcrOperationFileRow
{
    public required string Id { get; init; }
    public required string OperationId { get; init; }
    public required int SortOrder { get; init; }
    public required string DisplayName { get; init; }
    public required string Status { get; init; }
    public string? ErrorMessage { get; init; }
    public string? ResultPlain { get; init; }
    public string? ResultJson { get; init; }
    public required string ThumbRelativePath { get; init; }
    public string? OcrImageRelativePath { get; init; }
    public string? SourceOriginalPath { get; init; }
    public string? SourceStoredRelativePath { get; init; }
}

public sealed class OcrOperationDetail
{
    public required OcrOperationListRow Operation { get; init; }
    public required IReadOnlyList<OcrOperationFileRow> Files { get; init; }
}

public sealed class OcrHistoryQuery
{
    public string? Keyword { get; init; }
    public string? ToolId { get; init; }
    public string? ProviderId { get; init; }
    public long? CreatedFromUnixMs { get; init; }
    public long? CreatedToUnixMs { get; init; }
    public int Offset { get; init; }
    public int Limit { get; init; } = 50;
}
