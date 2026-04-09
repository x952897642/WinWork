using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using OCRTools.Core.LocalApi;

namespace OCRTools_App.Services;

public sealed class LocalApiHost : IDisposable
{
    private Process? _process;

    public LocalApiConnectionInfo? Connection { get; private set; }

    public async Task<bool> TryStartAsync(CancellationToken cancellationToken = default)
    {
        if (Connection is not null)
        {
            return true;
        }

        var baseDir = AppContext.BaseDirectory;
        var exePath = Path.Combine(baseDir, "OCRTools.LocalApi.exe");
        var dllPath = Path.Combine(baseDir, "OCRTools.LocalApi.dll");

        ProcessStartInfo? psi = null;

        if (File.Exists(exePath))
        {
            psi = new ProcessStartInfo(exePath, "--port 0");
        }
        else if (File.Exists(dllPath))
        {
            psi = new ProcessStartInfo("dotnet", $"\"{dllPath}\" --port 0");
        }

        if (psi is null)
        {
            return false;
        }

        psi.UseShellExecute = false;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.CreateNoWindow = true;

        _process = Process.Start(psi);
        if (_process is null)
        {
            return false;
        }

        // First line from LocalApi is a JSON: {"port":12345,"token":"..."}
        var line = await _process.StandardOutput.ReadLineAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(line))
        {
            return false;
        }

        var payload = JsonSerializer.Deserialize<BootstrapPayload>(line, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        if (payload is null || payload.Port <= 0 || string.IsNullOrWhiteSpace(payload.Token))
        {
            return false;
        }

        Connection = new LocalApiConnectionInfo(new Uri($"http://127.0.0.1:{payload.Port}"), payload.Token);
        return true;
    }

    public void Dispose()
    {
        try
        {
            if (_process is { HasExited: false })
            {
                _process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Best-effort cleanup.
        }
        finally
        {
            _process?.Dispose();
            _process = null;
        }
    }

    private sealed record BootstrapPayload(int Port, string Token);
}

