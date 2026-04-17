using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;

namespace OCRTools_App.Models;

public enum BgRemovalStatus
{
    Pending,
    Running,
    Succeeded,
    Failed,
    Cancelled,
}

public sealed class BgRemovalItem : INotifyPropertyChanged
{
    private BgRemovalStatus _status = BgRemovalStatus.Pending;
    private string? _errorMessage;
    private BitmapImage? _thumbnail;
    private BitmapImage? _resultPreview;
    private byte[]? _resultBytes;

    public StorageFile File { get; }
    public string DisplayName { get; }

    public BitmapImage? Thumbnail
    {
        get => _thumbnail;
        set { _thumbnail = value; OnPropertyChanged(); }
    }

    public BitmapImage? ResultPreview
    {
        get => _resultPreview;
        set { _resultPreview = value; OnPropertyChanged(); }
    }

    public byte[]? ResultBytes
    {
        get => _resultBytes;
        set { _resultBytes = value; OnPropertyChanged(); }
    }

    public BgRemovalStatus Status
    {
        get => _status;
        set { _status = value; OnPropertyChanged(); OnPropertyChanged(nameof(StatusText)); }
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        set { _errorMessage = value; OnPropertyChanged(); }
    }

    public string StatusText => Status switch
    {
        BgRemovalStatus.Pending   => "等待中",
        BgRemovalStatus.Running   => "处理中...",
        BgRemovalStatus.Succeeded => "完成",
        BgRemovalStatus.Failed    => "失败",
        BgRemovalStatus.Cancelled => "已取消",
        _                         => string.Empty,
    };

    public BgRemovalItem(StorageFile file, string displayName)
    {
        File        = file;
        DisplayName = displayName;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
