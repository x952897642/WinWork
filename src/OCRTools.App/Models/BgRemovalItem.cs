using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Media.Imaging;
using OCRTools_App.Services;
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
    private BitmapImage? _enhancedPreview;
    private byte[]? _resultBytes;
    private byte[]? _originalBytes;
    private byte[]? _enhancedBytes;
    private BgReplacementOptions? _appliedBackground;
    private ImageEnhancementOptions? _appliedEnhancement;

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

    public byte[]? OriginalBytes
    {
        get => _originalBytes;
        set { _originalBytes = value; OnPropertyChanged(); }
    }

    public byte[]? EnhancedBytes
    {
        get => _enhancedBytes;
        set { _enhancedBytes = value; OnPropertyChanged(); }
    }

    public BitmapImage? EnhancedPreview
    {
        get => _enhancedPreview;
        set { _enhancedPreview = value; OnPropertyChanged(); }
    }

    public BgReplacementOptions? AppliedBackground
    {
        get => _appliedBackground;
        set { _appliedBackground = value; OnPropertyChanged(); }
    }

    public ImageEnhancementOptions? AppliedEnhancement
    {
        get => _appliedEnhancement;
        set { _appliedEnhancement = value; OnPropertyChanged(); }
    }

    public bool HasResult => _resultBytes is not null && _resultBytes.Length > 0;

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
        BgRemovalStatus.Pending   => AppResources.Get("Code_BgRemove_Status_Pending"),
        BgRemovalStatus.Running   => AppResources.Get("Code_BgRemove_Status_Running"),
        BgRemovalStatus.Succeeded => AppResources.Get("Code_BgRemove_Status_Succeeded"),
        BgRemovalStatus.Failed    => AppResources.Get("Code_BgRemove_Status_Failed"),
        BgRemovalStatus.Cancelled => AppResources.Get("Code_BgRemove_Status_Cancelled"),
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
