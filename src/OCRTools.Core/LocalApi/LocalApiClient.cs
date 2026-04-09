using System.Net.Http.Headers;
using System.Text.Json;

namespace OCRTools.Core.LocalApi;

public sealed class LocalApiClient
{
    private readonly HttpClient _http;
    private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    public LocalApiClient(LocalApiConnectionInfo conn, HttpClient? httpClient = null)
    {
        _http = httpClient ?? new HttpClient();
        _http.BaseAddress = conn.BaseUri;
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", conn.Token);
    }

    public async Task<IReadOnlyList<ProviderSummary>> GetProvidersAsync(CancellationToken cancellationToken = default)
    {
        using var resp = await _http.GetAsync("/providers", cancellationToken);
        resp.EnsureSuccessStatusCode();

        await using var stream = await resp.Content.ReadAsStreamAsync(cancellationToken);
        var data = await JsonSerializer.DeserializeAsync<List<ProviderSummary>>(stream, _jsonOptions, cancellationToken);
        return data ?? [];
    }
}

public sealed record ProviderSummary(
    string ProviderId,
    string DisplayName,
    string Version
);

