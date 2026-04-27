using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;

namespace OCRTools_App.Models;

public enum PdfToSearchableStatus
{
    Pending,
    Uploading,
    Processing,
    Downloading,
    Completed,
    Failed,
    Cancelled
}

public class PdfToSearchableItem : INotifyPropertyChanged
{
    private PdfToSearchableStatus _status = PdfToSearchableStatus.Pending;
    private string? _taskId;
    private string? _errorMessage;
    private string? _outputPath;

    public string FilePath { get; set; } = string.Empty;

    public string FileName => Path.GetFileName(FilePath);

    public long FileSize { get; set; }

    public int PageCount { get; set; } = -1; // -1表示未知

    public PdfToSearchableStatus Status
    {
        get => _status;
        set
        {
            if (_status != value)
            {
                _status = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(StatusIcon));
                OnPropertyChanged(nameof(StatusText));
            }
        }
    }

    public string? TaskId
    {
        get => _taskId;
        set
        {
            if (_taskId != value)
            {
                _taskId = value;
                OnPropertyChanged();
            }
        }
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        set
        {
            if (_errorMessage != value)
            {
                _errorMessage = value;
                OnPropertyChanged();
            }
        }
    }

    public string? OutputPath
    {
        get => _outputPath;
        set
        {
            if (_outputPath != value)
            {
                _outputPath = value;
                OnPropertyChanged();
            }
        }
    }

    public string FileInfoText => FormatFileSize(FileSize);

    public string PageCountText => PageCount > 0 ? $"{PageCount} 页" : "";

    public string StatusIcon => Status switch
    {
        PdfToSearchableStatus.Pending => "\uE7C3",      // Clock
        PdfToSearchableStatus.Uploading => "\uE898",   // Upload
        PdfToSearchableStatus.Processing => "\uE768",  // Scan
        PdfToSearchableStatus.Downloading => "\uE896", // Download
        PdfToSearchableStatus.Completed => "\uE73E",   // CheckMark
        PdfToSearchableStatus.Failed => "\uE711",      // Cancel
        PdfToSearchableStatus.Cancelled => "\uE7BA",   // Blocked
        _ => "\uE7C3"
    };

    public string StatusText => Status switch
    {
        PdfToSearchableStatus.Pending => "待处理",
        PdfToSearchableStatus.Uploading => "上传中...",
        PdfToSearchableStatus.Processing => "识别中...",
        PdfToSearchableStatus.Downloading => "下载中...",
        PdfToSearchableStatus.Completed => "完成",
        PdfToSearchableStatus.Failed => $"失败: {ErrorMessage}",
        PdfToSearchableStatus.Cancelled => "已取消",
        _ => "未知"
    };

    public bool IsPending => Status == PdfToSearchableStatus.Pending;

    public bool IsRunning => Status is PdfToSearchableStatus.Uploading
        or PdfToSearchableStatus.Processing
        or PdfToSearchableStatus.Downloading;

    public bool IsCompleted => Status == PdfToSearchableStatus.Completed;

    public bool HasError => Status == PdfToSearchableStatus.Failed;

    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string propertyName = "")
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    private static string FormatFileSize(long bytes)
    {
        const long KB = 1024;
        const long MB = KB * 1024;
        const long GB = MB * 1024;

        if (bytes >= GB) return $"{bytes / (double)GB:F2} GB";
        if (bytes >= MB) return $"{bytes / (double)MB:F1} MB";
        if (bytes >= KB) return $"{bytes / (double)KB:F0} KB";
        return $"{bytes} B";
    }
}
