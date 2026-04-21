using OCRTools_App.Services;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;

namespace OCRTools_App.Models;

/// <summary>PDF 拆分列表中的单个文件条目。</summary>
public sealed class PdfSplitItem : INotifyPropertyChanged
{
    private int _pageCount;
    private long _fileSize;
    private bool _hasError;
    private string? _errorMessage;
    private bool _isSelected;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>文件绝对路径（唯一键，用于去重）。</summary>
    public string FilePath { get; }

    /// <summary>显示名称（文件名，不含路径）。</summary>
    public string DisplayName { get; }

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

    /// <summary>文件大小（字节）。</summary>
    public long FileSize
    {
        get => _fileSize;
        set
        {
            if (_fileSize == value) return;
            _fileSize = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(FileSizeText));
        }
    }

    /// <summary>是否处于错误状态。</summary>
    public bool HasError
    {
        get => _hasError;
        private set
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
        private set
        {
            if (_errorMessage == value) return;
            _errorMessage = value;
            OnPropertyChanged();
        }
    }

    /// <summary>是否被选中。</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            OnPropertyChanged();
        }
    }

    /// <summary>状态文字（用于 UI 绑定）：如 "3 页" 或 "无法读取"。</summary>
    public string StatusText => HasError
        ? AppResources.Get("Code_PdfSplitItem_CannotRead")
        : _pageCount >= 0
            ? AppResources.Format("Code_PdfSplitItem_PagesFmt", _pageCount)
            : AppResources.Get("Code_PdfSplitItem_Reading");

    /// <summary>文件大小文字（用于 UI 绑定）：如 "1.5 MB"。</summary>
    public string FileSizeText
    {
        get
        {
            if (_fileSize < 1024)
                return $"{_fileSize} B";
            if (_fileSize < 1024 * 1024)
                return $"{_fileSize / 1024.0:F1} KB";
            if (_fileSize < 1024 * 1024 * 1024)
                return $"{_fileSize / (1024.0 * 1024.0):F1} MB";
            return $"{_fileSize / (1024.0 * 1024.0 * 1024.0):F2} GB";
        }
    }

    public PdfSplitItem(string filePath, int pageCount, long fileSize, string? errorMessage = null)
    {
        FilePath = filePath;
        DisplayName = Path.GetFileName(filePath);
        _pageCount = pageCount;
        _fileSize = fileSize;
        _errorMessage = errorMessage;
        _hasError = errorMessage is not null;
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>PDF 拆分结果项。</summary>
public sealed class PdfSplitResultItem
{
    /// <summary>输出文件路径。</summary>
    public string OutputPath { get; set; } = string.Empty;

    /// <summary>起始页码（1-based）。</summary>
    public int StartPage { get; set; }

    /// <summary>结束页码（1-based，包含）。</summary>
    public int EndPage { get; set; }

    /// <summary>页数。</summary>
    public int PageCount => EndPage - StartPage + 1;

    /// <summary>书签名称（如果是按书签拆分）。</summary>
    public string? BookmarkName { get; set; }

    /// <summary>是否成功。</summary>
    public bool IsSuccess { get; set; }

    /// <summary>错误消息（如果失败）。</summary>
    public string? ErrorMessage { get; set; }
}
