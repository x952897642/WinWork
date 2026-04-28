using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Media;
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
        set
        {
            if (!SetField(ref _isEdited, value))
                return;
            OnPropertyChanged(nameof(ConfidenceBorderBrush));
            OnPropertyChanged(nameof(NeedsReview));
            OnPropertyChanged(nameof(ReviewStatusText));
        }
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
            OnPropertyChanged(nameof(ConfidenceColor));
            OnPropertyChanged(nameof(ConfidenceBorderBrush));
            OnPropertyChanged(nameof(ConfidenceIcon));
        }
    }

    public string ConfidenceText => Confidence is { } c ? $"{(int)(c * 100)}%" : "—";

    /// <summary>置信度颜色（用于风险提示）</summary>
    public Brush ConfidenceColor
    {
        get
        {
            if (Confidence is not { } c)
                return new SolidColorBrush(Microsoft.UI.Colors.Gray);
            // 低于 0.7 显示警告色，0.7-0.9 显示中性色，高于 0.9 显示成功色
            if (c < 0.7)
                return new SolidColorBrush(Microsoft.UI.Colors.Orange);
            if (c < 0.9)
                return new SolidColorBrush(Microsoft.UI.Colors.Goldenrod);
            return new SolidColorBrush(Microsoft.UI.Colors.ForestGreen);
        }
    }

    /// <summary>置信度边框颜色（用于输入框边框提示）</summary>
    public Brush ConfidenceBorderBrush
    {
        get
        {
            if (IsEdited || Confidence is not { } c)
                return new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            // 低置信度时显示警告边框
            if (c < 0.7)
                return new SolidColorBrush(Microsoft.UI.Colors.Orange);
            return new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        }
    }

    /// <summary>置信度图标</summary>
    public string ConfidenceIcon
    {
        get
        {
            if (Confidence is not { } c)
                return "\uE711"; // Error/未知
            if (c < 0.7)
                return "\uE7C3"; // Warning/需要复核
            if (c < 0.9)
                return "\uE73E"; // Check/可接受
            return "\uE73E"; // Check/高置信度
        }
    }

    /// <summary>是否需要人工复核（置信度低于 0.7）</summary>
    public bool NeedsReview
    {
        get
        {
            if (IsEdited)
                return false; // 用户已编辑，视为已复核
            if (Confidence is not { } c)
                return true; // 无置信度数据，默认需要复核
            return c < 0.7;
        }
    }

    /// <summary>复核状态文本</summary>
    public string ReviewStatusText
    {
        get
        {
            if (IsEdited)
                return "已确认";
            if (Confidence is not { } c)
                return "待复核";
            if (c < 0.7)
                return "待复核";
            return "";
        }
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

    /// <summary>低置信度字段数量（待复核）</summary>
    public int LowConfidenceFieldCount => Fields.Where(f => f.NeedsReview && f.FieldKey != "_fulltext").Count();

    /// <summary>待复核标记文本</summary>
    public string NeedsReviewBadgeText
    {
        get
        {
            var count = LowConfidenceFieldCount;
            return count > 0 ? $"{count} 待复核" : string.Empty;
        }
    }

    /// <summary>待复核标记是否可见</summary>
    public bool NeedsReviewBadgeVisible => LowConfidenceFieldCount > 0;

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

    /// <summary>刷新待复核统计（在字段识别完成后调用）</summary>
    public void RefreshReviewStats()
    {
        OnPropertyChanged(nameof(LowConfidenceFieldCount));
        OnPropertyChanged(nameof(NeedsReviewBadgeText));
        OnPropertyChanged(nameof(NeedsReviewBadgeVisible));
    }
}

