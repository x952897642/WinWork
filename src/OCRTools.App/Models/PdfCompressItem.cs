using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using OCRTools_App.Services;

namespace OCRTools_App.Models;

/// <summary>PDF 压缩列表中的单个文件条目。</summary>
public sealed class PdfCompressItem : INotifyPropertyChanged
{
    private long _originalSize;
    private long _compressedSize;
    private int _pageCount;
    private bool _hasError;
    private string? _errorMessage;
    private bool _isProcessing;
    private bool _isCompleted;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>文件绝对路径（唯一键，用于去重）。</summary>
    public string FilePath { get; }

    /// <summary>显示名称（文件名，不含路径）。</summary>
    public string DisplayName { get; }

    /// <summary>原始文件大小（字节）。</summary>
    public long OriginalSize
    {
        get => _originalSize;
        set
        {
            if (_originalSize == value) return;
            _originalSize = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(OriginalSizeText));
            OnPropertyChanged(nameof(CompressionRatioText));
        }
    }

    /// <summary>压缩后文件大小（字节）。</summary>
    public long CompressedSize
    {
        get => _compressedSize;
        set
        {
            if (_compressedSize == value) return;
            _compressedSize = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(CompressedSizeText));
            OnPropertyChanged(nameof(CompressionRatioText));
            OnPropertyChanged(nameof(SavedSpaceText));
        }
    }

    /// <summary>页数（-1 表示读取失败）。</summary>
    public int PageCount
    {
        get => _pageCount;
        set
        {
            if (_pageCount == value) return;
            _pageCount = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusText));
        }
    }

    /// <summary>是否处于错误状态。</summary>
    public bool HasError
    {
        get => _hasError;
        internal set
        {
            if (_hasError == value) return;
            _hasError = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusText));
        }
    }

    /// <summary>错误消息（HasError 为 true 时有值）。</summary>
    public string? ErrorMessage
    {
        get => _errorMessage;
        internal set
        {
            if (_errorMessage == value) return;
            _errorMessage = value;
            OnPropertyChanged();
        }
    }

    /// <summary>是否正在处理中。</summary>
    public bool IsProcessing
    {
        get => _isProcessing;
        set
        {
            if (_isProcessing == value) return;
            _isProcessing = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusText));
        }
    }

    /// <summary>是否已完成压缩。</summary>
    public bool IsCompleted
    {
        get => _isCompleted;
        set
        {
            if (_isCompleted == value) return;
            _isCompleted = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusText));
        }
    }

    /// <summary>压缩后的文件路径。</summary>
    public string? CompressedFilePath { get; set; }

    /// <summary>原始大小文本（如 "1.5 MB"）。</summary>
    public string OriginalSizeText => FormatFileSize(_originalSize);

    /// <summary>压缩后大小文本。</summary>
    public string CompressedSizeText => _compressedSize > 0 ? FormatFileSize(_compressedSize) : "-";

    /// <summary>压缩率文本（如 "50%"）。</summary>
    public string CompressionRatioText
    {
        get
        {
            if (_originalSize <= 0 || _compressedSize <= 0) return "-";
            var ratio = (1 - (double)_compressedSize / _originalSize) * 100;
            return $"{ratio:F0}%";
        }
    }

    /// <summary>节省空间文本。</summary>
    public string SavedSpaceText
    {
        get
        {
            if (_originalSize <= 0 || _compressedSize <= 0) return "-";
            var saved = _originalSize - _compressedSize;
            if (saved <= 0) return "-";
            return $"-{FormatFileSize(saved)}";
        }
    }

    /// <summary>状态文字（用于 UI 绑定）。</summary>
    public string StatusText
    {
        get
        {
            if (_hasError) return _errorMessage ?? AppResources.Get("Code_PdfCompressItem_CannotRead");
            if (_isProcessing) return AppResources.Get("Code_PdfCompressItem_Processing");
            if (_isCompleted) return AppResources.Format("Code_PdfCompressItem_CompletedFmt", OriginalSizeText, CompressedSizeText, CompressionRatioText);
            if (_pageCount >= 0) return AppResources.Format("Code_PdfCompressItem_ReadyFmt", _pageCount, OriginalSizeText);
            return AppResources.Get("Code_PdfCompressItem_Reading");
        }
    }

    public PdfCompressItem(string filePath, long originalSize, int pageCount, string? errorMessage = null)
    {
        FilePath = filePath;
        DisplayName = Path.GetFileName(filePath);
        _originalSize = originalSize;
        _pageCount = pageCount;
        _errorMessage = errorMessage;
        _hasError = errorMessage is not null;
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

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
