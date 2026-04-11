using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.Graphics.Imaging;
using Microsoft.Windows.AI;
using Microsoft.Windows.AI.Imaging;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace OCRTools.OcrProviders;

/// <summary>
/// Windows 系统 OCR（旧版 <see cref="Windows.Media.Ocr"/> / 可选 Windows AI）的兜底实现。
/// 识别率与结构化行、词框与 Umi 不一致；仅作兼容，后续可能移除。新功能请以 <see cref="UmiOcrProvider"/> 为准。
/// </summary>
public sealed class MicrosoftOcrProvider : IOcrProvider
{
    public OcrProviderId Id => OcrProviderId.Microsoft;
    public string DisplayName => "Windows 系统 OCR（兼容）";

    public Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            if (IsLegacyOcrEngineAvailable())
            {
                return Task.FromResult(true);
            }

            var aiState = TextRecognizer.GetReadyState();
            return Task.FromResult(
                aiState is AIFeatureReadyState.Ready or AIFeatureReadyState.NotReady);
        }
        catch
        {
            return Task.FromResult(IsLegacyOcrEngineAvailable());
        }
    }

    public async Task<OcrResult> RecognizeAsync(OcrRequest request, CancellationToken cancellationToken = default)
    {
        var bitmap = await DecodeToSoftwareBitmapAsync(request.ImageBytes, cancellationToken);
        try
        {
            // 显式语言时仍走旧版 Windows.Media.Ocr（新版 TextRecognizer 无按语言创建 API）
            if (string.IsNullOrWhiteSpace(request.Language))
            {
                var aiResult = await TryRecognizeWithWindowsAiAsync(bitmap, cancellationToken);
                if (aiResult is not null)
                {
                    return aiResult;
                }
            }

            return await RecognizeWithLegacyMediaOcrAsync(bitmap, request.Language, cancellationToken);
        }
        finally
        {
            bitmap.Dispose();
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static bool IsLegacyOcrEngineAvailable()
    {
        try
        {
            return OcrEngine.TryCreateFromUserProfileLanguages() is not null;
        }
        catch
        {
            return false;
        }
    }

    private static OcrEngine? CreateLegacyEngine(string? languageTag)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(languageTag))
            {
                var lang = new Windows.Globalization.Language(languageTag);
                return OcrEngine.TryCreateFromLanguage(lang);
            }

            return OcrEngine.TryCreateFromUserProfileLanguages();
        }
        catch
        {
            return null;
        }
    }

    private static async Task<OcrResult?> TryRecognizeWithWindowsAiAsync(SoftwareBitmap bitmap, CancellationToken ct)
    {
        try
        {
            var ready = TextRecognizer.GetReadyState();
            if (ready is AIFeatureReadyState.NotSupportedOnCurrentSystem or AIFeatureReadyState.DisabledByUser)
            {
                return null;
            }

            if (ready == AIFeatureReadyState.NotReady)
            {
                var loadResult = await TextRecognizer.EnsureReadyAsync().AsTask(ct);
                if (loadResult.Status != AIFeatureReadyResultState.Success)
                {
                    return null;
                }
            }

            using var textRecognizer = await TextRecognizer.CreateAsync().AsTask(ct);
            using var imageBuffer = ImageBuffer.CreateForSoftwareBitmap(bitmap);
            var recognizedText = await textRecognizer.RecognizeTextFromImageAsync(imageBuffer).AsTask(ct);

            var lines = recognizedText.Lines?.Select(line => new OcrLine(
                Text: line.Text ?? string.Empty,
                Words: line.Words?.Select(word => new OcrWord(
                    Text: word.Text ?? string.Empty,
                    Confidence: word.MatchConfidence,
                    BoundingRect: BoundingBoxToRect(word.BoundingBox)
                )).ToList() ?? new List<OcrWord>()
            )).ToList();

            var fullText = lines is { Count: > 0 }
                ? string.Join(Environment.NewLine, lines.Select(l => l.Text))
                : string.Empty;

            return new OcrResult(
                Text: fullText,
                ProviderId: OcrProviderId.Microsoft,
                Raw: recognizedText,
                Lines: lines,
                TextAngle: recognizedText.TextAngle);
        }
        catch
        {
            return null;
        }
    }

    private static Windows.Foundation.Rect BoundingBoxToRect(RecognizedTextBoundingBox box)
    {
        static double X(Windows.Foundation.Point p) => p.X;
        static double Y(Windows.Foundation.Point p) => p.Y;

        var minX = Math.Min(Math.Min(X(box.TopLeft), X(box.TopRight)), Math.Min(X(box.BottomLeft), X(box.BottomRight)));
        var maxX = Math.Max(Math.Max(X(box.TopLeft), X(box.TopRight)), Math.Max(X(box.BottomLeft), X(box.BottomRight)));
        var minY = Math.Min(Math.Min(Y(box.TopLeft), Y(box.TopRight)), Math.Min(Y(box.BottomLeft), Y(box.BottomRight)));
        var maxY = Math.Max(Math.Max(Y(box.TopLeft), Y(box.TopRight)), Math.Max(Y(box.BottomLeft), Y(box.BottomRight)));

        return new Windows.Foundation.Rect(minX, minY, Math.Max(0, maxX - minX), Math.Max(0, maxY - minY));
    }

    private static async Task<OcrResult> RecognizeWithLegacyMediaOcrAsync(
        SoftwareBitmap bitmap,
        string? languageTag,
        CancellationToken ct)
    {
        var engine = CreateLegacyEngine(languageTag);
        if (engine is null)
        {
            throw new InvalidOperationException("Microsoft OCR 引擎不可用（系统不支持或缺少语言包）。");
        }

        var ocr = await engine.RecognizeAsync(bitmap).AsTask(ct);

        var lines = ocr.Lines?.Select(line => new OcrLine(
            Text: line.Text ?? string.Empty,
            Words: line.Words?.Select(word => new OcrWord(
                Text: word.Text ?? string.Empty,
                Confidence: -1.0,
                BoundingRect: word.BoundingRect
            )).ToList() ?? new List<OcrWord>()
        )).ToList();

        return new OcrResult(
            Text: ocr.Text ?? string.Empty,
            ProviderId: OcrProviderId.Microsoft,
            Raw: ocr,
            Lines: lines,
            TextAngle: ocr.TextAngle != null ? (double)ocr.TextAngle : 0.0);
    }

    private static async Task<SoftwareBitmap> DecodeToSoftwareBitmapAsync(byte[] bytes, CancellationToken ct)
    {
        using var ms = new MemoryStream(bytes);
        var ras = ms.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(ras).AsTask(ct);
        var bitmap = await decoder.GetSoftwareBitmapAsync().AsTask(ct);

        if (bitmap.BitmapPixelFormat != BitmapPixelFormat.Bgra8 ||
            bitmap.BitmapAlphaMode == BitmapAlphaMode.Premultiplied)
        {
            bitmap = SoftwareBitmap.Convert(
                bitmap,
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Ignore);
        }

        return bitmap;
    }
}
