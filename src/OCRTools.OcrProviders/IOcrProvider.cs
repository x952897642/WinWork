namespace OCRTools.OcrProviders;

public interface IOcrProvider : IAsyncDisposable
{
    OcrProviderId Id { get; }
    string DisplayName { get; }

    Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default);

    Task<OcrResult> RecognizeAsync(OcrRequest request, CancellationToken cancellationToken = default);
}
