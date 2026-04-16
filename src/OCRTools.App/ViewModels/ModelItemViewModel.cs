using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OCRTools.Ai;
using OCRTools_App.Services;

namespace OCRTools_App.ViewModels;

public sealed partial class ModelItemViewModel : ObservableObject
{
    private readonly ModelManager _modelManager;
    private readonly Func<Task<bool>> _confirmDeleteAsync;

    public string Id { get; }
    public string DisplayName { get; }
    public string Version { get; }
    public string ModelType { get; }
    /// <summary>模型简短描述，用于 UI 展示（如 Paddle/Rapid 的适用场景说明）。</summary>
    public string Description { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDownload))]
    [NotifyPropertyChangedFor(nameof(CanDelete))]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyPropertyChangedFor(nameof(SizeText))]
    public partial ModelReadinessKind Readiness { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeText))]
    public partial long SizeBytes { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDownload))]
    [NotifyPropertyChangedFor(nameof(CanDelete))]
    public partial bool IsDownloading { get; set; }

    [ObservableProperty]
    public partial double DownloadProgress { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DownloadProgressInt))]
    public partial int DownloadProgressInt { get; set; }

    public bool CanDownload =>
        ModelType == "remote" && Readiness != ModelReadinessKind.Ready && !IsDownloading;

    public bool CanDelete =>
        ModelType == "remote" && Readiness == ModelReadinessKind.Ready && !IsDownloading;

    public string StatusText => Readiness switch
    {
        ModelReadinessKind.Ready => AppResources.Get("Code_ModelManager_StatusReady"),
        ModelReadinessKind.Missing => AppResources.Get("Code_ModelManager_StatusMissing"),
        ModelReadinessKind.Corrupt => AppResources.Get("Code_ModelManager_StatusCorrupt"),
        _ => AppResources.Get("Code_ModelManager_StatusUnknown"),
    };

    public string SizeText => Readiness == ModelReadinessKind.Ready
        ? FormatBytes(SizeBytes)
        : "—";

    public IAsyncRelayCommand DownloadCommand { get; }
    public IAsyncRelayCommand DeleteCommand { get; }

    public ModelItemViewModel(
        ModelStorageRow row,
        ModelReadinessKind readiness,
        string modelType,
        ModelManager modelManager,
        Func<Task<bool>> confirmDeleteAsync)
    {
        Id = row.Id;
        DisplayName = row.DisplayName;
        Version = row.Version;
        SizeBytes = row.SizeBytes;
        Readiness = readiness;
        ModelType = modelType;
        Description = ResolveDescription(row.Id);
        _modelManager = modelManager;
        _confirmDeleteAsync = confirmDeleteAsync;

        DownloadCommand = new AsyncRelayCommand(ExecuteDownloadAsync);
        DeleteCommand = new AsyncRelayCommand(ExecuteDeleteAsync);
    }

    private async Task ExecuteDownloadAsync()
    {
        IsDownloading = true;
        DownloadProgress = 0;
        try
        {
            var progress = new Progress<ModelDownloadProgress>(p =>
            {
                if (p.TotalBytes is > 0)
                {
                    DownloadProgress = Math.Clamp((double)p.BytesTransferred / p.TotalBytes.Value * 100.0, 0, 100);
                    DownloadProgressInt = (int)DownloadProgress;
                }
                else if (p.Phase == ModelInstallPhase.Complete)
                {
                    DownloadProgress = 100;
                    DownloadProgressInt = 100;
                }
            });

            await _modelManager.EnsureModelAsync(Id, progress, CancellationToken.None).ConfigureAwait(false);
            await RefreshStatusAsync().ConfigureAwait(false);
        }
        finally
        {
            IsDownloading = false;
        }
    }

    private async Task ExecuteDeleteAsync()
    {
        var confirmed = await _confirmDeleteAsync().ConfigureAwait(false);
        if (!confirmed)
            return;

        await _modelManager.DeleteUserInstalledAsync(Id, CancellationToken.None).ConfigureAwait(false);
        await RefreshStatusAsync().ConfigureAwait(false);
    }

    private async Task RefreshStatusAsync()
    {
        var readiness = await _modelManager.GetReadinessAsync(Id, CancellationToken.None).ConfigureAwait(false);
        Readiness = readiness.Kind;

        var rows = _modelManager.ListModelStorageRows();
        foreach (var r in rows)
        {
            if (r.Id == Id)
            {
                SizeBytes = r.SizeBytes;
                break;
            }
        }
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1_073_741_824)
            return $"{bytes / 1_073_741_824.0:F1} GB";
        if (bytes >= 1_048_576)
            return $"{bytes / 1_048_576.0:F1} MB";
        if (bytes >= 1_024)
            return $"{bytes / 1_024.0:F1} KB";
        return $"{bytes} B";
    }

    private static string ResolveDescription(string modelId) => modelId.ToLowerInvariant() switch
    {
        "umi-ocr-paddle" => "性能强、速度快，适合高配机器（不兼容奔腾/赛扬/凌动 CPU）",
        "umi-ocr-rapid"  => "内存占用低、兼容性好，适合低配机器",
        _ => string.Empty,
    };
}
