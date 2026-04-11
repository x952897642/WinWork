using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Windows.Foundation;
using OCRTools.Data.Ocr;
using OCRTools.OcrProviders;

namespace OCRTools_App.Services;

public static class OcrPersistMapper
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    public static string ToResultJson(OcrResult result)
    {
        var dto = new OcrResultPersistedDto
        {
            Text = result.Text ?? string.Empty,
            ProviderId = OcrProviderIds.ToSettingsId(result.ProviderId),
            TextAngle = result.TextAngle,
            Lines = result.Lines?.Select(l => new OcrLinePersistedDto
            {
                Text = l.Text,
                Words = l.Words?.Select(w => new OcrWordPersistedDto
                {
                    Text = w.Text,
                    Confidence = w.Confidence,
                    X = w.BoundingRect.X,
                    Y = w.BoundingRect.Y,
                    Width = w.BoundingRect.Width,
                    Height = w.BoundingRect.Height,
                }).ToList(),
            }).ToList(),
        };

        return JsonSerializer.Serialize(dto, JsonOptions);
    }

    public static OcrResult FromResultJson(string? json, OcrProviderId fallbackProvider)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new OcrResult(string.Empty, fallbackProvider, null, null, 0);
        }

        var dto = JsonSerializer.Deserialize<OcrResultPersistedDto>(json, JsonOptions);
        if (dto is null)
        {
            return new OcrResult(string.Empty, fallbackProvider, null, null, 0);
        }

        var pid = OcrProviderIds.Parse(dto.ProviderId);
        IReadOnlyList<OcrLine>? lines = null;
        if (dto.Lines is { Count: > 0 })
        {
            var list = new List<OcrLine>();
            foreach (var l in dto.Lines)
            {
                IReadOnlyList<OcrWord>? words = null;
                if (l.Words is { Count: > 0 })
                {
                    words = l.Words.Select(w => new OcrWord(
                        w.Text,
                        w.Confidence,
                        new Rect(w.X, w.Y, w.Width, w.Height))).ToList();
                }

                list.Add(new OcrLine(l.Text, words ?? Array.Empty<OcrWord>()));
            }

            lines = list;
        }

        return new OcrResult(dto.Text ?? string.Empty, pid, null, lines, dto.TextAngle);
    }
}
