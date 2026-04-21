using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using OCRTools_App.Services;

namespace OCRTools_App.Models;

/// <summary>图片转PDF的转换状态。</summary>
public enum ImageToPdfItemStatus
{
    Pending,    // 等待转换
    Converting, // 转换中
    Succeeded,  // 已完成
    Failed,     // 失败
    Cancelled,  // 已取消
}

/// <summary>图片转PDF列表中的单个文件条目。</summary>
public sealed class ImageToPdfItem : INotifyPropertyChanged
{
    private int _width;
    private int _height;
    private long _fileSize;
    private ImageToPdfItemStatus _status;
    private string? _errorMessage;
    private ImageSource? _previewThumbnail;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>文件绝对路径（唯一键，用于去重）。</summary>
    public string FilePath { get; }

    /// <summary>显示名称（文件名，不含路径）。</summary>
    public string DisplayName { get; }

    /// <summary>图片宽度（像素）。</summary>
    public int Width
    {
        get => _width;
        set
        {
            if (_width == value) return;
            _width = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(IsLandscape));
        }
    }

    /// <summary>图片高度（像素）。</summary>
    public int Height
    {
        get => _height;
        set
        {
            if (_height == value) return;
            _height = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(IsLandscape));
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
            OnPropertyChanged(nameof(StatusText));
        }
    }

    /// <summary>是否为横向图片。</summary>
    public bool IsLandscape => _width > _height;

    /// <summary>转换状态。</summary>
    public ImageToPdfItemStatus Status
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

    /// <summary>
    /// 状态文字（UI 绑定）。
    /// Pending:    显示尺寸和文件大小
    /// Converting: "转换中..."
    /// Succeeded:  "已就绪"
    /// Failed:     "失败"
    /// Cancelled:  "已取消"
    /// </summary>
    public string StatusText => _status switch
    {
        ImageToPdfItemStatus.Pending => FormatDimensions(),
        ImageToPdfItemStatus.Converting => AppResources.Get("Code_ImageToPdfItem_Converting"),
        ImageToPdfItemStatus.Succeeded => AppResources.Get("Code_ImageToPdfItem_Ready"),
        ImageToPdfItemStatus.Failed => AppResources.Get("Code_ImageToPdfItem_Failed"),
        ImageToPdfItemStatus.Cancelled => AppResources.Get("Code_ImageToPdfItem_Cancelled"),
        _ => string.Empty,
    };

    private string FormatDimensions()
    {
        var sizeStr = FormatFileSize(_fileSize);
        if (_width > 0 && _height > 0)
        {
            var orientation = IsLandscape ? AppResources.Get("Code_ImageToPdfItem_Landscape") : AppResources.Get("Code_ImageToPdfItem_Portrait");
            return $"{_width}×{_height} · {sizeStr} · {orientation}";
        }
        return sizeStr;
    }

    private static string FormatFileSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024 * 1024 * 1024) return $"{bytes / (1024.0 * 1024.0):F1} MB";
        return $"{bytes / (1024.0 * 1024.0 * 1024.0):F2} GB";
    }

    /// <summary>预览缩略图（可为 null）。</summary>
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

    public ImageToPdfItem(string filePath, int width = 0, int height = 0, long fileSize = 0)
    {
        FilePath = filePath;
        DisplayName = Path.GetFileName(filePath);
        _width = width;
        _height = height;
        _fileSize = fileSize;
        _status = ImageToPdfItemStatus.Pending;
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
