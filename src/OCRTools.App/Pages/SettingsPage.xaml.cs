// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml;
using OCRTools.Ai;
using OCRTools_App.Services;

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
            "tencent" => 1,
            "microsoft" => 2,
            _ => 0, // umi-ocr
        };

        ScreenshotHotkeyEnabledToggle.IsOn = settings.ScreenshotHotkeyEnabled;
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
        HistorySourcePolicyCombo.SelectedIndex = (int)settings.HistorySourceFilePolicy;

        //AiExecutionComboBox.SelectedIndex = (int)settings.AiExecutionPreference;
        RefreshAiModelList();

        _isInitializing = false;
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

        //if (AiExecutionComboBox.SelectedItem is not ComboBoxItem item || item.Tag is not string tag
        //    || !int.TryParse(tag, out var v) || !Enum.IsDefined(typeof(AiExecutionPreference), v))
        //{
        //    return;
        //}

        //AppSettings.Current.AiExecutionPreference = (AiExecutionPreference)v;
        //AiServices.NotifyExecutionPreferenceChanged();
    }

    private void HistoryEnabledToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        AppSettings.Current.HistoryEnabled = HistoryEnabledToggle.IsOn;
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
            return;
        }

        settings.ScreenshotHotkeyEnabled = true;
        ApplyScreenshotHotkeyPresetToSettings();
        ScreenshotHotkeyService.ApplyFromSettings();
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
            string.Equals(tag, "tencent", StringComparison.OrdinalIgnoreCase)
            || string.Equals(tag, "microsoft", StringComparison.OrdinalIgnoreCase);
    }

}
