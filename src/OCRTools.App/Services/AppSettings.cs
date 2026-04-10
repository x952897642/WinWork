using System;
using Microsoft.UI.Xaml;
using Windows.Storage;
using Windows.Globalization;
using Windows.System;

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
    private const string ScreenshotHotkeyEnabledKey = "Hotkey.ScreenshotEnabled";
    private const string ScreenshotHotkeyModifiersKey = "Hotkey.ScreenshotModifiers";
    private const string ScreenshotHotkeyVkKey = "Hotkey.ScreenshotVk";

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

    /// <summary>是否注册全局截图识别快捷键（RegisterHotKey）。</summary>
    public bool ScreenshotHotkeyEnabled
    {
        get => _settings.Values[ScreenshotHotkeyEnabledKey] is bool b ? b : true;
        set => _settings.Values[ScreenshotHotkeyEnabledKey] = value;
    }

    /// <summary>RegisterHotKey 修饰键：MOD_CONTROL | MOD_SHIFT 等（Win32）。</summary>
    public uint ScreenshotHotkeyModifiers
    {
        get
        {
            var raw = _settings.Values[ScreenshotHotkeyModifiersKey];
            if (raw is int i)
            {
                return (uint)i;
            }

            if (raw is uint u)
            {
                return u;
            }

            return ModControl | ModShift;
        }
        set => _settings.Values[ScreenshotHotkeyModifiersKey] = (int)value;
    }

    /// <summary>RegisterHotKey 虚拟键码，如 <see cref="VirtualKey.S"/>。</summary>
    public uint ScreenshotHotkeyVirtualKey
    {
        get
        {
            var raw = _settings.Values[ScreenshotHotkeyVkKey];
            if (raw is int i)
            {
                return (uint)i;
            }

            if (raw is uint u)
            {
                return u;
            }

            return (uint)VirtualKey.S;
        }
        set => _settings.Values[ScreenshotHotkeyVkKey] = (int)value;
    }

    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;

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

