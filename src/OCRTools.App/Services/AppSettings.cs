using System;
using Microsoft.UI.Xaml;
using Windows.Storage;
using Windows.Globalization;

namespace OCRTools_App.Services;

public enum AppTheme
{
    System = 0,
    Light = 1,
    Dark = 2,
}

public sealed class AppSettings
{
    private const string ThemeKey = "Appearance.Theme";
    private const string LanguageKey = "Localization.Language"; // "" = system
    private const string OcrProviderKey = "Ocr.DefaultProvider";

    private readonly ApplicationDataContainer _settings = ApplicationData.Current.LocalSettings;

    public static AppSettings Current { get; } = new();

    public AppTheme Theme
    {
        get
        {
            var raw = _settings.Values[ThemeKey];
            return raw is int i && Enum.IsDefined(typeof(AppTheme), i) ? (AppTheme)i : AppTheme.System;
        }
        set => _settings.Values[ThemeKey] = (int)value;
    }

    public string LanguageOverride
    {
        get => _settings.Values[LanguageKey] as string ?? string.Empty;
        set => _settings.Values[LanguageKey] = value ?? string.Empty;
    }

    public string DefaultOcrProviderId
    {
        get => _settings.Values[OcrProviderKey] as string ?? "umi-ocr";
        set => _settings.Values[OcrProviderKey] = string.IsNullOrWhiteSpace(value) ? "umi-ocr" : value;
    }

    public void ApplyThemeToRoot(FrameworkElement root)
    {
        root.RequestedTheme = Theme switch
        {
            AppTheme.Light => ElementTheme.Light,
            AppTheme.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
    }

    public void ApplyLanguageOverride()
    {
        // Note: changing PrimaryLanguageOverride typically requires app restart
        // to fully reload resources across all pages.
        ApplicationLanguages.PrimaryLanguageOverride =
            string.IsNullOrWhiteSpace(LanguageOverride) ? string.Empty : LanguageOverride.Trim();
    }
}

