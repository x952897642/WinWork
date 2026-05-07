using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using OCRTools_App.Services;

namespace OCRTools_App.Models;

public enum RedactionType
{
    PhoneNumber,      // 电话号码
    IdCard,           // 身份证号码
    DriverLicense,    // 驾驶证号码
    Passport,         // 护照号码
    Address,          // 家庭住址
    Name,             // 姓名
    CompanyName       // 公司名称
}

public enum PrivacyRedactionStatus
{
    Pending,
    Processing,
    Completed,
    Failed,
    Cancelled
}

public class RedactionOption
{
    public RedactionType Type { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public bool IsSelected { get; set; } = true;
}

public class PrivacyRedactionItem : INotifyPropertyChanged
{
    private PrivacyRedactionStatus _status = PrivacyRedactionStatus.Pending;
    private string? _errorMessage;
    private string? _outputPath;
    private int _redactionCount;

    public string FilePath { get; set; } = string.Empty;

    public string FileName => Path.GetFileName(FilePath);

    public long FileSize { get; set; }

    public bool IsPdf => FilePath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);

    public bool IsImage => !IsPdf;

    public string FileIcon => IsPdf ? "\uEA90" : "\uE91B";  // PDF icon or Picture icon

    public PrivacyRedactionStatus Status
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

    public int RedactionCount
    {
        get => _redactionCount;
        set
        {
            if (_redactionCount != value)
            {
                _redactionCount = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(RedactionCountText));
            }
        }
    }

    public string FileInfoText => FormatFileSize(FileSize);

    public string RedactionCountText => RedactionCount > 0 ? AppResources.Format("Code_PrivacyRedaction_RedactionCountFmt", RedactionCount) : "";

    public string StatusIcon => Status switch
    {
        PrivacyRedactionStatus.Pending => "\uE7C3",      // Clock
        PrivacyRedactionStatus.Processing => "\uE768",     // Scan
        PrivacyRedactionStatus.Completed => "\uE73E",     // CheckMark
        PrivacyRedactionStatus.Failed => "\uE711",         // Cancel
        PrivacyRedactionStatus.Cancelled => "\uE7BA",      // Blocked
        _ => "\uE7C3"
    };

    public string StatusText => Status switch
    {
        PrivacyRedactionStatus.Pending => AppResources.Get("Code_PrivacyRedaction_StatusPending"),
        PrivacyRedactionStatus.Processing => AppResources.Get("Code_PrivacyRedaction_StatusProcessing"),
        PrivacyRedactionStatus.Completed => AppResources.Format("Code_PrivacyRedaction_StatusCompleted", RedactionCount),
        PrivacyRedactionStatus.Failed => AppResources.Format("Code_PrivacyRedaction_StatusFailed", ErrorMessage ?? ""),
        PrivacyRedactionStatus.Cancelled => AppResources.Get("Code_PrivacyRedaction_StatusCancelled"),
        _ => AppResources.Get("Code_PrivacyRedaction_HistoryUnknown")
    };

    public bool IsPending => Status == PrivacyRedactionStatus.Pending;

    public bool IsRunning => Status == PrivacyRedactionStatus.Processing;

    public bool IsCompleted => Status == PrivacyRedactionStatus.Completed;

    public bool HasError => Status == PrivacyRedactionStatus.Failed;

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
