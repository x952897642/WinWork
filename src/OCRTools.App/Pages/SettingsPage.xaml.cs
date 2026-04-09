// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml;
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
            "microsoft" => 1,
            "tencent" => 2,
            _ => 0, // umi-ocr
        };
        _isInitializing = false;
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
        OcrProviderInfoBar.IsOpen = string.Equals(tag, "tencent", StringComparison.OrdinalIgnoreCase);
    }
}
