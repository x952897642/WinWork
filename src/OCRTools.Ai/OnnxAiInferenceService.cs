using System.Collections.Concurrent;
using Microsoft.ML.OnnxRuntime;

namespace OCRTools.Ai;

public sealed class OnnxAiInferenceService : IAiInferenceService, IDisposable
{
    private readonly ModelManager _models;
    private readonly Func<AiExecutionPreference> _getPreference;
    private readonly ConcurrentDictionary<string, InferenceSession> _sessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _disposeLock = new();

    public OnnxAiInferenceService(ModelManager models, Func<AiExecutionPreference> getPreference)
    {
        _models = models;
        _getPreference = getPreference;
    }

    public void InvalidateSessions()
    {
        foreach (var kv in _sessions.ToArray())
        {
            if (_sessions.TryRemove(kv.Key, out var s))
            {
                s.Dispose();
            }
        }
    }

    public Task<bool> TryWarmupSessionAsync(string modelId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = _models.GetResolvedModelPath(modelId);
        if (path is null)
        {
            return Task.FromResult(false);
        }

        var pref = _getPreference();
        var cacheKey = $"{modelId}|{pref}";
        if (_sessions.ContainsKey(cacheKey))
        {
            return Task.FromResult(true);
        }

        try
        {
            var session = OnnxSessionFactory.CreateSession(path, pref);
            _sessions[cacheKey] = session;
            return Task.FromResult(true);
        }
        catch
        {
            return Task.FromResult(false);
        }
    }

    public InferenceSession? TryGetCachedSession(string modelId)
    {
        var pref = _getPreference();
        var cacheKey = $"{modelId}|{pref}";
        return _sessions.TryGetValue(cacheKey, out var s) ? s : null;
    }

    public void Dispose()
    {
        lock (_disposeLock)
        {
            foreach (var s in _sessions.Values)
            {
                s.Dispose();
            }

            _sessions.Clear();
        }
    }
}
