namespace OCRTools.OcrProviders;

public sealed class OcrProviderManager : IAsyncDisposable
{
    private readonly Dictionary<OcrProviderId, IOcrProvider> _providers = new();

    public OcrProviderManager(IEnumerable<IOcrProvider> providers)
    {
        foreach (var p in providers)
        {
            _providers[p.Id] = p;
        }
    }

    public IOcrProvider Get(OcrProviderId id) => _providers[id];

    public bool TryGet(OcrProviderId id, out IOcrProvider provider) => _providers.TryGetValue(id, out provider!);

    public async ValueTask DisposeAsync()
    {
        foreach (var p in _providers.Values)
        {
            await p.DisposeAsync();
        }
    }
}
