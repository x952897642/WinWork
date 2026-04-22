// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System;
using System.Reflection;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml;
using OCRTools.Ai;
using OCRTools_App.Services;
using OCRTools_App.Pages;
using System.Linq;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace OCRTools_App.Pages;

public sealed partial class SettingsPage : Page
{
    private bool _isInitializing;

    public SettingsPage()
    {
        InitializeComponent();

        var settings = AppSettings.Current;

        _isInitializing = true;
        ThemeComboBox.SelectedIndex = settings.Theme switch
        {
            AppTheme.Light => 1,
            AppTheme.Dark => 2,
            _ => 0,
        };

        LanguageComboBox.SelectedIndex = settings.LanguageOverride switch
        {
            "zh-CN" => 1,
            "en-US" => 2,
            _ => 0,
        };

        OcrProviderComboBox.SelectedIndex = settings.DefaultOcrProviderId switch
        {
            "microsoft" => 1,
            _ => 0, // umi-ocr
        };

        ScreenshotHotkeyEnabledToggle.IsOn = settings.ScreenshotHotkeyEnabled;
        ScreenshotHotkeyStateText.Text = ScreenshotHotkeyEnabledToggle.IsOn
            ? AppResources.Get("Code_Settings_ToggleOn")
            : AppResources.Get("Code_Settings_ToggleOff");
        var mods = settings.ScreenshotHotkeyModifiers;
        var vk = settings.ScreenshotHotkeyVirtualKey;
        var tag = $"{mods}|{vk}";
        var presetIdx = 0;
        for (var i = 0; i < ScreenshotHotkeyPresetCombo.Items.Count; i++)
        {
            if (ScreenshotHotkeyPresetCombo.Items[i] is ComboBoxItem item
                && string.Equals(item.Tag as string, tag, StringComparison.Ordinal))
            {
                presetIdx = i;
                break;
            }
        }

        ScreenshotHotkeyPresetCombo.SelectedIndex = presetIdx;

        HistoryEnabledToggle.IsOn = settings.HistoryEnabled;
        HistoryEnabledStateText.Text = HistoryEnabledToggle.IsOn
            ? AppResources.Get("Code_Settings_ToggleOn")
            : AppResources.Get("Code_Settings_ToggleOff");
        HistorySourcePolicyCombo.SelectedIndex = (int)settings.HistorySourceFilePolicy;
        InitializeHistoryRetentionCombo();

        AiExecutionComboBox.SelectedIndex = (int)settings.AiExecutionPreference;
        RefreshAiModelList();
        InitializeBgRemovalModelComboBox();

        AboutVersionText.Text = GetDisplayVersion();

        _isInitializing = false;
    }

    private static string GetDisplayVersion()
    {
        try
        {
            var v = global::Windows.ApplicationModel.Package.Current.Id.Version;
            return AppResources.Format("Code_Settings_VersionFmt", $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}");
        }
        catch
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v is null
                ? AppResources.Get("Code_Settings_VersionUnknown")
                : AppResources.Format("Code_Settings_VersionFmt", $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}");
        }
    }

    private void AboutPrivacy_Click(object sender, RoutedEventArgs e)
    {
        Frame.Navigate(typeof(PrivacyPage));
    }

    private void AboutThirdParty_Click(object sender, RoutedEventArgs e)
    {
        Frame.Navigate(typeof(ThirdPartyNoticesPage));
    }

    private void ReportAiContent_Click(object sender, RoutedEventArgs e)
    {
        Frame.Navigate(typeof(ReportAiContentPage));
    }

    private void RefreshAiModelList()
    {
        if (AiServices.Models is null)
        {
            //AiModelListView.ItemsSource = Array.Empty<ModelStorageRow>();
            return;
        }

        //AiModelListView.ItemsSource = AiServices.Models.ListModelStorageRows();
    }

    private void InitializeBgRemovalModelComboBox()
    {
        var mgr = AiServices.Models;
        if (mgr is null) return;

        BgRemovalModelComboBox.Items.Clear();

        // 获取所有支持 bg-removal 标签的模型
        var bgRemovalModels = mgr.Catalog.All
            .Where(m => m.FeatureTags?.Contains("bg-removal") == true)
            .ToList();

        foreach (var model in bgRemovalModels)
        {
            BgRemovalModelComboBox.Items.Add(new ComboBoxItem
            {
                Content = model.DisplayName,
                Tag = model.Id
            });
        }

        // 选中当前设置的模型
        var currentModelId = AppSettings.Current.BgRemovalDefaultModelId;
        if (BgRemovalModelComboBox.Items.Count > 0)
        {
            var defaultIndex = bgRemovalModels.FindIndex(m => m.Id == currentModelId);
            BgRemovalModelComboBox.SelectedIndex = defaultIndex >= 0 ? defaultIndex : 0;
        }
    }

    private void BgRemovalModelComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        if (BgRemovalModelComboBox.SelectedItem is not ComboBoxItem item || item.Tag is not string modelId)
        {
            return;
        }

        AppSettings.Current.BgRemovalDefaultModelId = modelId;
    }

    private async void AiModelRemove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string id } || AiServices.Models is null)
        {
            return;
        }

        await AiServices.Models.DeleteUserInstalledAsync(id, default);
        RefreshAiModelList();
    }

    private void AiExecutionComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        if (AiExecutionComboBox.SelectedItem is not ComboBoxItem item || item.Tag is not string tag
            || !int.TryParse(tag, out var v) || !Enum.IsDefined(typeof(AiExecutionPreference), v))
        {
            return;
        }

        AppSettings.Current.AiExecutionPreference = (AiExecutionPreference)v;
        AiServices.NotifyExecutionPreferenceChanged();
    }

    private void HistoryEnabledToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        AppSettings.Current.HistoryEnabled = HistoryEnabledToggle.IsOn;
        HistoryEnabledStateText.Text = HistoryEnabledToggle.IsOn
            ? AppResources.Get("Code_Settings_ToggleOn")
            : AppResources.Get("Code_Settings_ToggleOff");
    }

    private void HistorySourcePolicyCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        if (HistorySourcePolicyCombo.SelectedItem is ComboBoxItem item && item.Tag is string tag && int.TryParse(tag, out var v))
        {
            AppSettings.Current.HistorySourceFilePolicy = (HistorySourceFilePolicy)v;
        }
    }

    private void InitializeHistoryRetentionCombo()
    {
        var days = AppSettings.Current.HistoryRetentionDays;
        // 0 = 永久, 7 = 7天, 30 = 30天
        var selectedIndex = days switch
        {
            0 => 2,   // 永久
            30 => 1, // 30天
            _ => 0,  // 默认7天
        };
        HistoryRetentionCombo.SelectedIndex = selectedIndex;
    }

    private void HistoryRetentionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        if (HistoryRetentionCombo.SelectedItem is ComboBoxItem item && item.Tag is string tag && int.TryParse(tag, out var days))
        {
            AppSettings.Current.HistoryRetentionDays = days;
            // days = 0 表示永久保留，此时禁用自动清理
            AppSettings.Current.HistoryAutoCleanupEnabled = days > 0;
        }
    }

    private void ScreenshotHotkeyEnabledToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        var settings = AppSettings.Current;
        if (!ScreenshotHotkeyEnabledToggle.IsOn)
        {
            settings.ScreenshotHotkeyEnabled = false;
            ScreenshotHotkeyService.ApplyFromSettings();
            ScreenshotHotkeyStateText.Text = AppResources.Get("Code_Settings_ToggleOff");
            return;
        }

        settings.ScreenshotHotkeyEnabled = true;
        ApplyScreenshotHotkeyPresetToSettings();
        ScreenshotHotkeyService.ApplyFromSettings();
        ScreenshotHotkeyStateText.Text = AppResources.Get("Code_Settings_ToggleOn");
    }

    private void ScreenshotHotkeyPresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        if (!ScreenshotHotkeyEnabledToggle.IsOn)
        {
            return;
        }

        ApplyScreenshotHotkeyPresetToSettings();
        ScreenshotHotkeyService.ApplyFromSettings();
    }

    private void ApplyScreenshotHotkeyPresetToSettings()
    {
        if (ScreenshotHotkeyPresetCombo.SelectedItem is not ComboBoxItem item || item.Tag is not string tag)
        {
            return;
        }

        var parts = tag.Split('|');
        if (parts.Length != 2
            || !uint.TryParse(parts[0], out var mods)
            || !uint.TryParse(parts[1], out var vk))
        {
            return;
        }

        var settings = AppSettings.Current;
        settings.ScreenshotHotkeyModifiers = mods;
        settings.ScreenshotHotkeyVirtualKey = vk;
    }

    private void ThemeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing) return;
        if (ThemeComboBox.SelectedItem is not ComboBoxItem item || item.Tag is not string tag)
        {
            return;
        }

        var settings = AppSettings.Current;
        settings.Theme = tag switch
        {
            "Light" => AppTheme.Light,
            "Dark" => AppTheme.Dark,
            _ => AppTheme.System,
        };

        if (XamlRoot?.Content is FrameworkElement root)
        {
            settings.ApplyThemeToRoot(root);
        }
    }

    private void LanguageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing) return;
        if (LanguageComboBox.SelectedItem is not ComboBoxItem item || item.Tag is not string tag)
        {
            return;
        }

        var settings = AppSettings.Current;
        settings.LanguageOverride = tag;
        settings.ApplyLanguageOverride();
        LanguageRestartInfoBar.IsOpen = true;
    }

    private void OcrProviderComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing) return;
        if (OcrProviderComboBox.SelectedItem is not ComboBoxItem item || item.Tag is not string tag)
        {
            return;
        }

        var settings = AppSettings.Current;
        settings.DefaultOcrProviderId = tag;
        OcrProviderInfoBar.IsOpen =
            string.Equals(tag, "microsoft", StringComparison.OrdinalIgnoreCase);
    }

}
