using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using OCRTools_App.Services;

namespace OCRTools_App.Models;

/// <summary>PDF 合并列表中的单个文件条目。</summary>
public sealed class PdfMergeItem : INotifyPropertyChanged
{
    private int _pageCount;
    private bool _hasError;
    private string? _errorMessage;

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

    /// <summary>状态文字（用于 UI 绑定）：如 "3 页" 或 "无法读取"。</summary>
    public string StatusText => HasError
        ? AppResources.Get("Code_PdfMergeItem_CannotRead")
        : _pageCount >= 0
            ? AppResources.Format("Code_PdfMergeItem_PagesFmt", _pageCount)
            : AppResources.Get("Code_PdfMergeItem_Reading");

    public PdfMergeItem(string filePath, int pageCount, string? errorMessage = null)
    {
        FilePath = filePath;
        DisplayName = Path.GetFileName(filePath);
        _pageCount = pageCount;
        _errorMessage = errorMessage;
        _hasError = errorMessage is not null;
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
