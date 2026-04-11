using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using OCRTools.OcrProviders;
using Windows.UI;

namespace OCRTools_App.Services;

/// <summary>与单图 OCR 叠加层一致的置信度阈值与批量页质量判定。</summary>
public static class OcrConfidenceHelper
{
    /// <summary>低于此值视为「低置信」（与单图红框一致）。</summary>
    public const double LowThreshold = 0.6;

    /// <summary>低于此值视为「中置信」（与单图黄框一致）。</summary>
    public const double MediumThreshold = 0.85;

    /// <summary>列表「严重」红色：最低词置信低于此值。</summary>
    public const double SevereMinThreshold = 0.4;

    /// <summary>低置信词占比超过此值则 NeedsReview。</summary>
    public const double NeedsReviewLowRatio = 0.05;

    /// <summary>单图叠加层描边颜色（与 word.Confidence 规则一致）。</summary>
    public static Color GetOverlayColor(double confidence)
    {
        if (confidence < 0)
        {
            return Color.FromArgb(180, 158, 158, 158);
        }

        if (confidence < LowThreshold)
        {
            return Color.FromArgb(180, 220, 38, 38);
        }

        if (confidence < MediumThreshold)
        {
            return Color.FromArgb(180, 220, 160, 30);
        }

        return Color.FromArgb(180, 38, 180, 80);
    }

    public static OcrQualityMetrics ComputeMetrics(IReadOnlyList<OcrLine>? lines)
    {
        if (lines is null || lines.Count == 0)
        {
            return OcrQualityMetrics.Empty;
        }

        var known = 0;
        var low = 0;
        double? minKnown = null;

        foreach (var line in lines)
        {
            foreach (var w in line.Words)
            {
                var c = w.Confidence;
                if (c < 0)
                {
                    continue;
                }

                known++;
                if (c < LowThreshold)
                {
                    low++;
                }

                minKnown = minKnown.HasValue ? Math.Min(minKnown.Value, c) : c;
            }
        }

        var ratio = known > 0 ? (double)low / known : 0.0;
        return new OcrQualityMetrics(known, low, ratio, minKnown);
    }

    public static bool NeedsReview(in OcrQualityMetrics m)
    {
        if (m.KnownWordCount == 0)
        {
            return false;
        }

        if (m.MinConfidenceAmongKnown is { } min && min < LowThreshold)
        {
            return true;
        }

        return m.LowConfidenceRatio > NeedsReviewLowRatio;
    }

    public static BatchQualitySeverity GetListSeverity(BatchItemStatus status, in OcrQualityMetrics metrics)
    {
        if (status == BatchItemStatus.Failed)
        {
            return BatchQualitySeverity.Red;
        }

        if (status != BatchItemStatus.Succeeded)
        {
            return BatchQualitySeverity.Neutral;
        }

        if (metrics.KnownWordCount == 0)
        {
            return BatchQualitySeverity.Yellow;
        }

        if (metrics.MinConfidenceAmongKnown is { } min && min < SevereMinThreshold)
        {
            return BatchQualitySeverity.Red;
        }

        if (NeedsReview(metrics))
        {
            return BatchQualitySeverity.Yellow;
        }

        return BatchQualitySeverity.Green;
    }

    /// <summary>Word 导出：低置信底纹（浅红）。w:shd Fill 须为 RRGGBB 六位十六进制。</summary>
    public const string WordShadingLowConfidence = "FFD4D4";

    /// <summary>Word 导出：中置信底纹（浅黄）。</summary>
    public const string WordShadingMediumConfidence = "FFFFCC";

    public static string? GetWordExportShadingHex(double confidence)
    {
        if (confidence < 0)
        {
            return null;
        }

        if (confidence < LowThreshold)
        {
            return WordShadingLowConfidence;
        }

        if (confidence < MediumThreshold)
        {
            return WordShadingMediumConfidence;
        }

        return null;
    }
}

public readonly struct OcrQualityMetrics : IEquatable<OcrQualityMetrics>
{
    public static readonly OcrQualityMetrics Empty = new(0, 0, 0, null);

    public OcrQualityMetrics(int knownWordCount, int lowConfidenceWordCount, double lowConfidenceRatio, double? minConfidenceAmongKnown)
    {
        KnownWordCount = knownWordCount;
        LowConfidenceWordCount = lowConfidenceWordCount;
        LowConfidenceRatio = lowConfidenceRatio;
        MinConfidenceAmongKnown = minConfidenceAmongKnown;
    }

    public int KnownWordCount { get; }
    public int LowConfidenceWordCount { get; }
    public double LowConfidenceRatio { get; }
    public double? MinConfidenceAmongKnown { get; }

    public bool Equals(OcrQualityMetrics other) =>
        KnownWordCount == other.KnownWordCount
        && LowConfidenceWordCount == other.LowConfidenceWordCount
        && LowConfidenceRatio.Equals(other.LowConfidenceRatio)
        && MinConfidenceAmongKnown.Equals(other.MinConfidenceAmongKnown);

    public override bool Equals([NotNullWhen(true)] object? obj) => obj is OcrQualityMetrics m && Equals(m);

    public override int GetHashCode() => HashCode.Combine(KnownWordCount, LowConfidenceWordCount, LowConfidenceRatio, MinConfidenceAmongKnown);
}

public enum BatchItemStatus
{
    Pending,
    Running,
    Succeeded,
    Failed,
    Cancelled,
}

public enum BatchQualitySeverity
{
    Neutral,
    Green,
    Yellow,
    Red,
}
