using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Media;
using OCRTools_App.Services;

namespace OCRTools_App.Models;

/// <summary>PDF 转图片的转换状态。</summary>
public enum PdfToImageItemStatus
{
    Pending,    // 等待转换
    Converting, // 转换中
    Succeeded,  // 已完成
    Failed,     // 失败
    Cancelled,  // 已取消
}

/// <summary>PDF 转图片列表中的单个文件条目。</summary>
public sealed class PdfToImageItem : INotifyPropertyChanged
{
    private int _pageCount;
    private PdfToImageItemStatus _status;
    private string? _errorMessage;
    private int _convertedPageCount;
    private ImageSource? _previewThumbnail;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>文件绝对路径（唯一键，用于去重）。</summary>
    public string FilePath { get; }

    /// <summary>显示名称（文件名，不含路径）。</summary>
    public string DisplayName { get; }

    /// <summary>页数（-1 表示读取失败，0 表示读取中）。</summary>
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

    /// <summary>转换状态。</summary>
    public PdfToImageItemStatus Status
    {
        get => _status;
        set
        {
            if (_status == value) return;
            _status = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusText));
        }
    }

    /// <summary>错误消息（Status == Failed 时有值）。</summary>
    public string? ErrorMessage
    {
        get => _errorMessage;
        set
        {
            if (_errorMessage == value) return;
            _errorMessage = value;
            OnPropertyChanged();
        }
    }

    /// <summary>已转换页数（用于单文件进度显示）。</summary>
    public int ConvertedPageCount
    {
        get => _convertedPageCount;
        set
        {
            if (_convertedPageCount == value) return;
            _convertedPageCount = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusText));
        }
    }

    /// <summary>
    /// 状态文字（UI 绑定）。
    /// Pending:    PageCount &gt; 0 → "N 页"；PageCount == -1 → "读取失败"；PageCount == 0 → "读取中..."
    /// Converting: "转换中 {ConvertedPageCount}/{PageCount}"
    /// Succeeded:  "已完成 {PageCount} 页"
    /// Failed:     "失败"
    /// Cancelled:  "已取消"
    /// </summary>
    public string StatusText => _status switch
    {
        PdfToImageItemStatus.Pending => _pageCount switch
        {
            > 0 => AppResources.Format("Code_PdfToImageItem_PagesFmt", _pageCount),
            -1 => AppResources.Get("Code_PdfToImageItem_ReadFailed"),
            _ => AppResources.Get("Code_PdfToImageItem_Reading"),
        },
        PdfToImageItemStatus.Converting => AppResources.Format("Code_PdfToImageItem_ConvertingFmt", _convertedPageCount, _pageCount),
        PdfToImageItemStatus.Succeeded => AppResources.Format("Code_PdfToImageItem_SucceededFmt", _pageCount),
        PdfToImageItemStatus.Failed => AppResources.Get("Code_PdfToImageItem_Failed"),
        PdfToImageItemStatus.Cancelled => AppResources.Get("Code_PdfToImageItem_Cancelled"),
        _                               => string.Empty,
    };

    /// <summary>预览缩略图（首页渲染，可为 null）。</summary>
    public ImageSource? PreviewThumbnail
    {
        get => _previewThumbnail;
        set
        {
            if (ReferenceEquals(_previewThumbnail, value)) return;
            _previewThumbnail = value;
            OnPropertyChanged();
        }
    }

    public PdfToImageItem(string filePath, int pageCount = 0)
    {
        FilePath = filePath;
        DisplayName = Path.GetFileName(filePath);
        _pageCount = pageCount;
        _status = PdfToImageItemStatus.Pending;
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
