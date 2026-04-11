using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Media.Imaging;
using OCRTools.OcrProviders;
using OCRTools_App.Services;
using Windows.Storage;

namespace OCRTools_App.Models;

public sealed class BatchOcrItem : INotifyPropertyChanged
{
    private BatchItemStatus _status = BatchItemStatus.Pending;
    private OcrResult? _result;
    private string? _errorMessage;
    private OcrQualityMetrics _metrics;
    private BatchQualitySeverity _severity = BatchQualitySeverity.Neutral;
    private BitmapImage? _thumbnail;
    private string _qualityHint = string.Empty;

    public BatchOcrItem(StorageFile file, string displayName)
    {
        File = file;
        DisplayName = displayName;
    }

    public StorageFile File { get; }

    public string DisplayName { get; }

    public BitmapImage? Thumbnail
    {
        get => _thumbnail;
        set => SetField(ref _thumbnail, value);
    }

    public BatchItemStatus Status
    {
        get => _status;
        set
        {
            if (!SetField(ref _status, value))
            {
                return;
            }

            OnPropertyChanged(nameof(StatusText));
            Severity = value switch
            {
                BatchItemStatus.Failed => BatchQualitySeverity.Red,
                BatchItemStatus.Succeeded => OcrConfidenceHelper.GetListSeverity(BatchItemStatus.Succeeded, _metrics),
                _ => value == BatchItemStatus.Pending ? BatchQualitySeverity.Neutral : BatchQualitySeverity.Neutral,
            };
        }
    }

    public string StatusText => Status switch
    {
        BatchItemStatus.Pending => AppResources.Get("BatchStatus_Pending"),
        BatchItemStatus.Running => AppResources.Get("BatchStatus_Running"),
        BatchItemStatus.Succeeded => AppResources.Get("BatchStatus_Succeeded"),
        BatchItemStatus.Failed => AppResources.Get("BatchStatus_Failed"),
        BatchItemStatus.Cancelled => AppResources.Get("BatchStatus_Cancelled"),
        _ => string.Empty,
    };

    public OcrResult? Result
    {
        get => _result;
        set => SetField(ref _result, value);
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        set => SetField(ref _errorMessage, value);
    }

    public OcrQualityMetrics Metrics
    {
        get => _metrics;
        set
        {
            if (!SetField(ref _metrics, value))
            {
                return;
            }

            QualityHint = BuildQualityHint(value);
            if (Status == BatchItemStatus.Succeeded)
            {
                Severity = OcrConfidenceHelper.GetListSeverity(Status, value);
            }
        }
    }

    public string QualityHint
    {
        get => _qualityHint;
        private set => SetField(ref _qualityHint, value);
    }

    public BatchQualitySeverity Severity
    {
        get => _severity;
        private set => SetField(ref _severity, value);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private static string BuildQualityHint(in OcrQualityMetrics m)
    {
        if (m.KnownWordCount == 0)
        {
            return AppResources.Get("Code_Batch_QualityUnknown");
        }

        var pct = (m.LowConfidenceRatio * 100.0).ToString("F0");
        var min = m.MinConfidenceAmongKnown?.ToString("F2") ?? "—";
        return AppResources.Format("Code_Batch_QualityHint", pct, min);
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
