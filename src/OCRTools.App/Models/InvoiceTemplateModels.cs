using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Media.Imaging;
using OCRTools.OcrProviders;
using OCRTools_App.Services;
using Windows.Storage;

namespace OCRTools_App.Models;

public enum InvoiceSourceType
{
    ImageFile,
    Pdf,
}

public sealed class InvoiceTemplate
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public List<InvoiceFieldDefinition> Fields { get; set; } = new();

    public byte[]? SampleImageBytes { get; set; }
}

public sealed partial class InvoiceFieldDefinition
{
    public required string FieldKey { get; set; }
    public required string DisplayName { get; set; }

    /// <summary>ROI 以像素坐标存储（相对 OCR 输入图）。</summary>
    public global::Windows.Foundation.Rect Rect { get; set; }
}

public sealed class InvoiceFieldValue : INotifyPropertyChanged
{
    private string _value = string.Empty;
    private bool _isEdited;
    private double? _confidence;

    public required string FieldKey { get; init; }
    public required string DisplayName { get; init; }

    public string Value
    {
        get => _value;
        set
        {
            if (!SetField(ref _value, value))
            {
                return;
            }

            IsEdited = true;
        }
    }

    public bool IsEdited
    {
        get => _isEdited;
        set => SetField(ref _isEdited, value);
    }

    public double? Confidence
    {
        get => _confidence;
        set
        {
            if (!SetField(ref _confidence, value))
            {
                return;
            }

            OnPropertyChanged(nameof(ConfidenceText));
        }
    }

    public string ConfidenceText => Confidence is { } c ? c.ToString("F2") : "—";

    public event PropertyChangedEventHandler? PropertyChanged;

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

public sealed class InvoiceBatchItem : INotifyPropertyChanged
{
    private BatchItemStatus _status = BatchItemStatus.Pending;
    private string? _errorMessage;
    private BitmapImage? _thumbnail;
    private OcrResult? _result;
    private byte[]? _preparedImageBytes;

    private InvoiceBatchItem()
    {
    }

    public string Id { get; } = Guid.NewGuid().ToString("N");

    public InvoiceSourceType SourceType { get; private init; }

    public bool IsPdfPlaceholder { get; private init; }

    public StorageFile? SourceFile { get; private init; }

    public string DisplayName { get; private init; } = string.Empty;

    public int PageIndex { get; private init; } = -1;

    public byte[]? ImageBytes { get; private init; }

    /// <summary>
    /// 按当前模板样例图尺寸重采样后的图片（PNG bytes）。
    /// 识别与 ROI 坐标都应基于这份 bytes，保证与模板像素坐标一致。
    /// </summary>
    public byte[]? PreparedImageBytes
    {
        get => _preparedImageBytes;
        set => SetField(ref _preparedImageBytes, value);
    }

    public ObservableCollection<InvoiceFieldValue> Fields { get; } = new();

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

    public string SubTitle
    {
        get
        {
            if (SourceType == InvoiceSourceType.Pdf)
            {
                return PageIndex >= 0 ? $"PDF 第 {PageIndex + 1} 页" : "PDF";
            }

            return "图片";
        }
    }

    public string BadgeText
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(ErrorMessage) && Status == BatchItemStatus.Failed)
            {
                return "!";
            }

            return Status == BatchItemStatus.Succeeded ? "✓" : string.Empty;
        }
    }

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

    public static bool IsSupportedImageFile(string fileType)
    {
        var exts = new[] { ".png", ".jpg", ".jpeg", ".bmp", ".webp" };
        return Array.Exists(exts, ext => ext.Equals(fileType, StringComparison.OrdinalIgnoreCase));
    }

    public static InvoiceBatchItem FromImageFile(StorageFile file, byte[] imageBytes)
    {
        var item = new InvoiceBatchItem
        {
            SourceType = InvoiceSourceType.ImageFile,
            SourceFile = file,
            DisplayName = file.Name,
            PageIndex = -1,
            ImageBytes = imageBytes,
            IsPdfPlaceholder = false,
        };

        item.Fields.Add(new InvoiceFieldValue { FieldKey = "_fulltext", DisplayName = "全文", Value = string.Empty });
        return item;
    }

    public static InvoiceBatchItem FromPdfPlaceholder(StorageFile pdfFile)
    {
        var item = new InvoiceBatchItem
        {
            SourceType = InvoiceSourceType.Pdf,
            SourceFile = pdfFile,
            DisplayName = pdfFile.Name,
            PageIndex = -1,
            ImageBytes = null,
            IsPdfPlaceholder = true,
        };

        item.Fields.Add(new InvoiceFieldValue { FieldKey = "_fulltext", DisplayName = "全文", Value = string.Empty });
        return item;
    }

    public static InvoiceBatchItem FromPdfPage(StorageFile pdfFile, int pageIndex, byte[] imageBytes, string? displayName = null)
    {
        var name = displayName ?? pdfFile.Name;
        var item = new InvoiceBatchItem
        {
            SourceType = InvoiceSourceType.Pdf,
            SourceFile = pdfFile,
            DisplayName = name,
            PageIndex = pageIndex,
            ImageBytes = imageBytes,
            IsPdfPlaceholder = false,
        };

        item.Fields.Add(new InvoiceFieldValue { FieldKey = "_fulltext", DisplayName = "全文", Value = string.Empty });
        return item;
    }

    public static InvoiceBatchItem FromHistoryImageBytes(string displayName, byte[] imageBytes)
    {
        var item = new InvoiceBatchItem
        {
            SourceType = InvoiceSourceType.ImageFile,
            SourceFile = null,
            DisplayName = displayName ?? "历史图片",
            PageIndex = -1,
            ImageBytes = imageBytes,
            IsPdfPlaceholder = false,
        };

        item.Fields.Add(new InvoiceFieldValue { FieldKey = "_fulltext", DisplayName = "全文", Value = string.Empty });
        return item;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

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

