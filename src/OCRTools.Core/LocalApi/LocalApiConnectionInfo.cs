namespace OCRTools.Core.LocalApi;

public sealed record LocalApiConnectionInfo(
    Uri BaseUri,
    string Token
);

