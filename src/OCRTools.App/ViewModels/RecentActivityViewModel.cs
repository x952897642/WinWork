using System;
using OCRTools.Data.Ocr;

namespace OCRTools_App.ViewModels;

/// <summary>首页最近处理项的视图模型</summary>
public sealed class RecentActivityViewModel
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string ToolId { get; init; }
    public required string ToolDisplayName { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public required int FileCount { get; init; }
    public required int SuccessCount { get; init; }
    public required int FailedCount { get; init; }

    /// <summary>格式化的时间显示（相对时间或绝对时间）</summary>
    public string FormattedTime
    {
        get
        {
            var now = DateTimeOffset.Now;
            var diff = now - CreatedAt;

            if (diff.TotalMinutes < 1)
                return "刚刚";
            if (diff.TotalHours < 1)
                return $"{diff.Minutes} 分钟前";
            if (diff.TotalDays < 1)
                return $"{diff.Hours} 小时前";
            if (diff.TotalDays < 7)
                return $"{diff.Days} 天前";

            return CreatedAt.ToString("yyyy-MM-dd");
        }
    }

    /// <summary>进度文本，如 "5/6 成功"</summary>
    public string ProgressText => $"{SuccessCount}/{FileCount}";

    /// <summary>是否全部成功</summary>
    public bool IsAllSuccess => SuccessCount == FileCount && FileCount > 0;

    /// <summary>是否有失败</summary>
    public bool HasFailures => FailedCount > 0;

    /// <summary>从数据模型创建视图模型</summary>
    public static RecentActivityViewModel FromOperationRow(OcrOperationListRow row, string toolDisplayName)
    {
        return new RecentActivityViewModel
        {
            Id = row.Id,
            Title = row.Title,
            ToolId = row.ToolId,
            ToolDisplayName = toolDisplayName,
            CreatedAt = DateTimeOffset.FromUnixTimeMilliseconds(row.CreatedAtUnixMs).ToLocalTime(),
            FileCount = row.FileCount,
            SuccessCount = row.SuccessCount,
            FailedCount = row.FailedCount,
        };
    }
}
