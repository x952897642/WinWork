using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using OCRTools.LocalApi.UmiOcr;

var port = GetPort(args);
var token = Convert.ToBase64String(Guid.NewGuid().ToByteArray());

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options =>
{
    if (port == 0)
    {
        options.Listen(IPAddress.Loopback, 0, listenOptions =>
        {
            listenOptions.Protocols = HttpProtocols.Http1;
        });
    }
    else
    {
        options.ListenLocalhost(port, listenOptions =>
        {
            listenOptions.Protocols = HttpProtocols.Http1;
        });
    }
});

var app = builder.Build();

app.Use(async (ctx, next) =>
{
    // Health endpoint is intentionally unauthenticated for bootstrapping.
    if (ctx.Request.Path.Equals("/health"))
    {
        await next();
        return;
    }

    var auth = ctx.Request.Headers.Authorization.ToString();
    if (!auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
        !string.Equals(auth["Bearer ".Length..].Trim(), token, StringComparison.Ordinal))
    {
        ctx.Response.StatusCode = (int)HttpStatusCode.Unauthorized;
        await ctx.Response.WriteAsJsonAsync(new { error = "unauthorized" });
        return;
    }

    await next();
});

var providers = new[]
{
    new ProviderInfo(
        ProviderId: "umi-ocr",
        DisplayName: "umi-ocr (default)",
        Version: "0.0.0",
        Capabilities: new ProviderCapabilities(
            SupportsImageOcr: true,
            SupportsBatchOcr: false,
            SupportsLayoutAnalysis: false,
            SupportsPdf: false
        )
    ),
};

var umiHost = new UmiOcrEngineHost();
app.Lifetime.ApplicationStopping.Register(() =>
{
    _ = umiHost.DisposeAsync();
});

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.MapGet("/providers", () =>
{
    return providers.Select(p => new { providerId = p.ProviderId, displayName = p.DisplayName, version = p.Version });
});

app.MapGet("/providers/{providerId}/capabilities", Results<Ok<ProviderCapabilities>, NotFound> (string providerId) =>
{
    var provider = providers.FirstOrDefault(p => string.Equals(p.ProviderId, providerId, StringComparison.OrdinalIgnoreCase));
    return provider is null ? TypedResults.NotFound() : TypedResults.Ok(provider.Capabilities);
});

// Placeholder: will be implemented when umi-ocr/local engines are wired up.
app.MapPost("/ocr/image", async (HttpRequest request, CancellationToken ct) =>
{
    // multipart/form-data: image file + optional optionsJson + providerId
    if (!request.HasFormContentType)
    {
        return Results.BadRequest(new { error = "expected multipart/form-data" });
    }

    var form = await request.ReadFormAsync(ct);
    var providerId = form["providerId"].FirstOrDefault() ?? "umi-ocr";
    if (!string.Equals(providerId, "umi-ocr", StringComparison.OrdinalIgnoreCase))
    {
        return Results.BadRequest(new { error = "unknown providerId" });
    }

    var file = form.Files.GetFile("image");
    if (file is null)
    {
        return Results.BadRequest(new { error = "missing image file field 'image'" });
    }

    if (!await umiHost.EnsureStartedAsync(ct))
    {
        return Results.Problem(
            title: "umi-ocr engine not available",
            detail: "Umi-OCR.exe 未找到或启动失败。请将便携版放入 ocr-engine/vendor/umi-ocr/ 或打包到应用的 OcrEngine/umi-ocr/ 下。",
            statusCode: (int)HttpStatusCode.ServiceUnavailable);
    }

    await using var s = file.OpenReadStream();
    using var ms = new MemoryStream();
    await s.CopyToAsync(ms, ct);
    var base64 = Convert.ToBase64String(ms.ToArray());

    // Default: return pure text (matches umi-ocr example)
    var options = new Dictionary<string, object?>
    {
        ["data.format"] = "text",
    };

    var optionsJson = form["optionsJson"].FirstOrDefault();
    if (!string.IsNullOrWhiteSpace(optionsJson))
    {
        try
        {
            var doc = JsonDocument.Parse(optionsJson);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var p in doc.RootElement.EnumerateObject())
                {
                    options[p.Name] = p.Value.ValueKind switch
                    {
                        JsonValueKind.String => p.Value.GetString(),
                        JsonValueKind.Number => p.Value.TryGetInt64(out var l) ? l : p.Value.GetDouble(),
                        JsonValueKind.True => true,
                        JsonValueKind.False => false,
                        JsonValueKind.Null => null,
                        _ => p.Value.GetRawText(),
                    };
                }
            }
        }
        catch
        {
            return Results.BadRequest(new { error = "optionsJson is invalid json object" });
        }
    }

    var umiResp = await umiHost.OcrBase64Async(base64, options, ct);
    return Results.Ok(new { providerId = "umi-ocr", raw = umiResp });
});

await app.StartAsync();

var address = app.Urls.FirstOrDefault();
var boundPort = address is null ? port : new Uri(address).Port;

Console.Out.WriteLine(JsonSerializer.Serialize(new
{
    port = boundPort,
    token,
}));
Console.Out.Flush();

await app.WaitForShutdownAsync();

static int GetPort(string[] args)
{
    // --port 0 (0 = dynamic)
    var idx = Array.FindIndex(args, a => string.Equals(a, "--port", StringComparison.OrdinalIgnoreCase));
    if (idx >= 0 && idx + 1 < args.Length && int.TryParse(args[idx + 1], out var p) && p >= 0 && p <= 65535)
    {
        return p;
    }

    return 0;
}

internal sealed record ProviderInfo(
    string ProviderId,
    string DisplayName,
    string Version,
    ProviderCapabilities Capabilities
);

internal sealed record ProviderCapabilities(
    bool SupportsImageOcr,
    bool SupportsBatchOcr,
    bool SupportsLayoutAnalysis,
    bool SupportsPdf
);
