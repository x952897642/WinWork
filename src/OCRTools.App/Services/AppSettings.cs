using System;
using Microsoft.UI.Xaml;
using OCRTools.Ai;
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
    private const string OcrPreprocessEnabledKey = "Ocr.Preprocess.Enabled";
    private const string OcrPreprocessDeskewKey = "Ocr.Preprocess.Deskew";
    private const string OcrPreprocessBinarizeKey = "Ocr.Preprocess.Binarize";
    /// <summary>历史键名保留：现表示将长边缩放到 OCR 合适像素范围，而非按 DPI 换算（避免截图 96dpi 元数据导致巨幅放大发糊）。</summary>
    private const string OcrPreprocessDpiKey = "Ocr.Preprocess.Normalize300Dpi";
    private const string OcrPreprocessDenoiseKey = "Ocr.Preprocess.Denoise";
    private const string OcrPreprocessTrimKey = "Ocr.Preprocess.TrimMargins";
    private const string OcrPreprocessClaheKey = "Ocr.Preprocess.ContrastClahe";
    private const string OcrPreprocessPerspectiveKey = "Ocr.Preprocess.Perspective";
    private const string ScreenshotHotkeyEnabledKey = "Hotkey.ScreenshotEnabled";
    private const string ScreenshotHotkeyModifiersKey = "Hotkey.ScreenshotModifiers";
    private const string ScreenshotHotkeyVkKey = "Hotkey.ScreenshotVk";
    private const string HistoryEnabledKey = "History.Enabled";
    private const string HistorySourceFilePolicyKey = "History.SourceFilePolicy";
    private const string HistoryAutoCleanupEnabledKey = "History.AutoCleanupEnabled";
    private const string HistoryRetentionDaysKey = "History.RetentionDays";
    private const string AiExecutionPreferenceKey = "Ai.ExecutionPreference";
    private const string ProLlmEnabledKey = "Pro.Llm.Enabled";
    private const string InvoiceDefaultTemplateIdKey = "Invoice.DefaultTemplateId";
    private const string BgRemovalDefaultModelIdKey = "BgRemoval.DefaultModelId";
    private const string ModelsDirectoryPathKey = "Models.DirectoryPath";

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

    /// <summary>单图 OCR 页是否启用预处理（与勾选项一并映射到 ImageSharp 智能管线）。</summary>
    public bool OcrPreprocessEnabled
    {
        get => _settings.Values[OcrPreprocessEnabledKey] is bool b && b;
        set => _settings.Values[OcrPreprocessEnabledKey] = value;
    }

    public bool OcrPreprocessDeskew
    {
        get => _settings.Values[OcrPreprocessDeskewKey] is bool b && b;
        set => _settings.Values[OcrPreprocessDeskewKey] = value;
    }

    public bool OcrPreprocessBinarize
    {
        get => _settings.Values[OcrPreprocessBinarizeKey] is bool b && b;
        set => _settings.Values[OcrPreprocessBinarizeKey] = value;
    }

    public bool OcrPreprocessNormalize300Dpi
    {
        get => _settings.Values[OcrPreprocessDpiKey] is bool b && b;
        set => _settings.Values[OcrPreprocessDpiKey] = value;
    }

    public bool OcrPreprocessTrimMargins
    {
        get => _settings.Values[OcrPreprocessTrimKey] is bool b && b;
        set => _settings.Values[OcrPreprocessTrimKey] = value;
    }

    public bool OcrPreprocessContrastClahe
    {
        get => _settings.Values[OcrPreprocessClaheKey] is bool b && b;
        set => _settings.Values[OcrPreprocessClaheKey] = value;
    }

    public bool OcrPreprocessPerspective
    {
        get => _settings.Values[OcrPreprocessPerspectiveKey] is bool b && b;
        set => _settings.Values[OcrPreprocessPerspectiveKey] = value;
    }

    public bool OcrPreprocessDenoise
    {
        get => _settings.Values[OcrPreprocessDenoiseKey] is bool b && b;
        set => _settings.Values[OcrPreprocessDenoiseKey] = value;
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

    /// <summary>是否自动写入 OCR 历史（应用级数据库）。</summary>
    public bool HistoryEnabled
    {
        get => _settings.Values[HistoryEnabledKey] is bool b ? b : true;
        set => _settings.Values[HistoryEnabledKey] = value;
    }

    /// <summary>是否在历史记录中复制用户原始文件到应用数据目录。</summary>
    public HistorySourceFilePolicy HistorySourceFilePolicy
    {
        get
        {
            var raw = _settings.Values[HistorySourceFilePolicyKey];
            return raw is int i && Enum.IsDefined(typeof(HistorySourceFilePolicy), i)
                ? (HistorySourceFilePolicy)i
                : HistorySourceFilePolicy.Never;
        }
        set => _settings.Values[HistorySourceFilePolicyKey] = (int)value;
    }

    /// <summary>是否启用历史记录自动清理（按保留天数删除旧数据）。</summary>
    public bool HistoryAutoCleanupEnabled
    {
        get => _settings.Values[HistoryAutoCleanupEnabledKey] is bool b ? b : true;
        set => _settings.Values[HistoryAutoCleanupEnabledKey] = value;
    }

    /// <summary>历史记录保留天数（仅当自动清理启用时生效）。</summary>
    public int HistoryRetentionDays
    {
        get => _settings.Values[HistoryRetentionDaysKey] is int i && i > 0 ? i : 7;
        set => _settings.Values[HistoryRetentionDaysKey] = value > 0 ? value : 7;
    }

    /// <summary>ONNX 推理执行提供程序偏好（DirectML / CPU）。</summary>
    public AiExecutionPreference AiExecutionPreference
    {
        get
        {
            var raw = _settings.Values[AiExecutionPreferenceKey];
            if (raw is not int i)
            {
                return AiExecutionPreference.Auto;
            }

            // 0=CpuOnly，1=Auto；历史版本曾存 2（GpuPreferred，与 Auto 行为相同）。
            return i switch
            {
                0 => AiExecutionPreference.CpuOnly,
                1 => AiExecutionPreference.Auto,
                _ => AiExecutionPreference.Auto,
            };
        }
        set => _settings.Values[AiExecutionPreferenceKey] = (int)value;
    }

    /// <summary>
    /// Pro 功能开关：本地 LLM（智能助手）。
    /// 后续可替换为本地授权/许可证校验 + feature flag。
    /// </summary>
    public bool ProLlmEnabled
    {
        get => _settings.Values[ProLlmEnabledKey] is bool b && b;
        set => _settings.Values[ProLlmEnabledKey] = value;
    }

    public string InvoiceDefaultTemplateId
    {
        get => _settings.Values[InvoiceDefaultTemplateIdKey] as string ?? string.Empty;
        set => _settings.Values[InvoiceDefaultTemplateIdKey] = value ?? string.Empty;
    }

    public string BgRemovalDefaultModelId
    {
        get => _settings.Values[BgRemovalDefaultModelIdKey] as string ?? "u2netp-bg-removal";
        set => _settings.Values[BgRemovalDefaultModelIdKey] = value ?? "u2netp-bg-removal";
    }

    /// <summary>用户自定义的模型存储目录路径，空字符串表示使用默认位置。</summary>
    public string ModelsDirectoryPath
    {
        get => _settings.Values[ModelsDirectoryPathKey] as string ?? string.Empty;
        set => _settings.Values[ModelsDirectoryPathKey] = value ?? string.Empty;
    }

    /// <summary>获取有效的模型存储目录路径（优先使用自定义路径，否则使用默认路径）。</summary>
    public string GetEffectiveModelsDirectoryPath(string defaultPath)
    {
        var customPath = ModelsDirectoryPath;
        if (!string.IsNullOrWhiteSpace(customPath) && System.IO.Directory.Exists(customPath))
        {
            return customPath;
        }
        return defaultPath;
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
        //模拟Pro用户
        Current.ProLlmEnabled = false;
    }
}

