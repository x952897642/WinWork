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
using System.Threading.Tasks;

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
        RefreshModelsLocationDisplay();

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

    private void RefreshModelsLocationDisplay()
    {
        var settings = AppSettings.Current;
        var customPath = settings.ModelsDirectoryPath;
        if (string.IsNullOrWhiteSpace(customPath))
        {
            var defaultPath = System.IO.Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, "models");
            ModelsLocationPathText.Text = $"{defaultPath} ({AppResources.Get("Code_Settings_ModelsLocation_Default")})";
        }
        else
        {
            ModelsLocationPathText.Text = customPath;
        }
    }

    private async void ModelsLocationChange_Click(object sender, RoutedEventArgs e)
    {
        var folderPicker = new Windows.Storage.Pickers.FolderPicker();
        folderPicker.ViewMode = Windows.Storage.Pickers.PickerViewMode.List;
        folderPicker.SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.ComputerFolder;
        folderPicker.FileTypeFilter.Add("*");

        // 对于桌面应用需要初始化窗口句柄
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.CurrentWindow);
        WinRT.Interop.InitializeWithWindow.Initialize(folderPicker, hwnd);

        var folder = await folderPicker.PickSingleFolderAsync();
        if (folder == null)
            return;

        var newPath = folder.Path;
        var settings = AppSettings.Current;
        var oldCustomPath = settings.ModelsDirectoryPath;

        // 如果路径没有变化，不需要操作
        if (string.Equals(newPath, oldCustomPath, StringComparison.OrdinalIgnoreCase))
            return;

        // 验证新路径不是当前默认路径的子目录
        var defaultPath = System.IO.Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, "models");
        if (newPath.StartsWith(defaultPath, StringComparison.OrdinalIgnoreCase))
        {
            ShowModelsLocationInfoBar(AppResources.Get("Code_Settings_ModelsLocation_Invalid"), InfoBarSeverity.Warning);
            return;
        }

        // 尝试移动模型
        bool moveSuccess = false;
        string? errorMessage = null;

        try
        {
            // 确定源目录：如果有自定义路径则使用，否则使用默认路径
            var sourcePath = !string.IsNullOrWhiteSpace(oldCustomPath) && System.IO.Directory.Exists(oldCustomPath)
                ? oldCustomPath
                : defaultPath;

            // 如果源目录存在且有内容，移动到新位置
            if (System.IO.Directory.Exists(sourcePath) && System.IO.Directory.GetFiles(sourcePath, "*", System.IO.SearchOption.AllDirectories).Length > 0)
            {
                // 如果目标目录已存在且非空，需要确认
                if (System.IO.Directory.Exists(newPath) && System.IO.Directory.GetFiles(newPath, "*", System.IO.SearchOption.AllDirectories).Length > 0)
                {
                    var confirmDialog = new ContentDialog
                    {
                        Title = AppResources.Get("Code_Settings_ModelsLocation_TargetNotEmpty_Title"),
                        Content = AppResources.Get("Code_Settings_ModelsLocation_TargetNotEmpty_Content"),
                        PrimaryButtonText = AppResources.Get("Code_Common_Merge"),
                        SecondaryButtonText = AppResources.Get("Code_Common_Overwrite"),
                        CloseButtonText = AppResources.Get("Code_Common_Cancel"),
                        DefaultButton = ContentDialogButton.Primary,
                        XamlRoot = this.XamlRoot
                    };

                    var result = await confirmDialog.ShowAsync();
                    if (result == ContentDialogResult.None)
                    {
                        return; // 用户取消
                    }

                    // 执行移动操作
                    moveSuccess = await MoveModelsAsync(sourcePath, newPath, result == ContentDialogResult.Secondary, error =>
                    {
                        errorMessage = error;
                    });
                }
                else
                {
                    // 目标目录为空或不存在，直接移动
                    moveSuccess = await MoveModelsAsync(sourcePath, newPath, false, error =>
                    {
                        errorMessage = error;
                    });
                }
            }
            else
            {
                // 源目录为空或不存在，无需移动
                moveSuccess = true;
            }

            if (moveSuccess)
            {
                // 更新设置
                settings.ModelsDirectoryPath = newPath;
                RefreshModelsLocationDisplay();

                // 重启提示
                ShowModelsLocationInfoBar(AppResources.Get("Code_Settings_ModelsLocation_Changed_RestartRequired"), InfoBarSeverity.Informational);
            }
            else
            {
                ShowModelsLocationInfoBar(errorMessage ?? AppResources.Get("Code_Settings_ModelsLocation_MoveFailed"), InfoBarSeverity.Error);
            }
        }
        catch (Exception ex)
        {
            ShowModelsLocationInfoBar(string.Format(AppResources.Get("Code_Settings_ModelsLocation_ErrorFmt") ?? "移动模型失败: {0}", ex.Message), InfoBarSeverity.Error);
        }
    }

    private async void ModelsLocationReset_Click(object sender, RoutedEventArgs e)
    {
        var settings = AppSettings.Current;
        var customPath = settings.ModelsDirectoryPath;

        if (string.IsNullOrWhiteSpace(customPath))
            return; // 已经是默认路径

        var confirmDialog = new ContentDialog
        {
            Title = AppResources.Get("Code_Settings_ModelsLocation_ResetConfirm_Title"),
            Content = AppResources.Get("Code_Settings_ModelsLocation_ResetConfirm_Content"),
            PrimaryButtonText = AppResources.Get("Code_Common_Yes"),
            CloseButtonText = AppResources.Get("Code_Common_Cancel"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = this.XamlRoot
        };

        var result = await confirmDialog.ShowAsync();
        if (result != ContentDialogResult.Primary)
            return;

        try
        {
            var defaultPath = System.IO.Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, "models");
            string? errorMessage = null;

            // 如果自定义路径存在模型，移回默认位置
            bool moveSuccess = true;
            if (System.IO.Directory.Exists(customPath) && System.IO.Directory.GetFiles(customPath, "*", System.IO.SearchOption.AllDirectories).Length > 0)
            {
                moveSuccess = await MoveModelsAsync(customPath, defaultPath, false, error =>
                {
                    errorMessage = error;
                });
            }

            if (moveSuccess)
            {
                // 清除自定义路径
                settings.ModelsDirectoryPath = string.Empty;
                RefreshModelsLocationDisplay();

                // 重启提示
                ShowModelsLocationInfoBar(AppResources.Get("Code_Settings_ModelsLocation_Reset_RestartRequired"), InfoBarSeverity.Informational);
            }
            else
            {
                ShowModelsLocationInfoBar(errorMessage ?? AppResources.Get("Code_Settings_ModelsLocation_MoveFailed"), InfoBarSeverity.Error);
            }
        }
        catch (Exception ex)
        {
            ShowModelsLocationInfoBar(string.Format(AppResources.Get("Code_Settings_ModelsLocation_ErrorFmt") ?? "重置模型位置失败: {0}", ex.Message), InfoBarSeverity.Error);
        }
    }

    private async Task<bool> MoveModelsAsync(string sourcePath, string destPath, bool overwrite, Action<string> onError)
    {
        return await Task.Run(() =>
        {
            try
            {
                System.IO.Directory.CreateDirectory(destPath);

                // 获取源目录下所有文件
                var files = System.IO.Directory.GetFiles(sourcePath, "*", System.IO.SearchOption.AllDirectories);

                foreach (var file in files)
                {
                    var relativePath = file.Substring(sourcePath.Length).TrimStart(System.IO.Path.DirectorySeparatorChar);
                    var destFilePath = System.IO.Path.Combine(destPath, relativePath);
                    var destFileDir = System.IO.Path.GetDirectoryName(destFilePath);

                    if (!string.IsNullOrEmpty(destFileDir))
                        System.IO.Directory.CreateDirectory(destFileDir);

                    if (System.IO.File.Exists(destFilePath))
                    {
                        if (overwrite)
                        {
                            System.IO.File.Delete(destFilePath);
                        }
                        else
                        {
                            continue; // 跳过已存在的文件
                        }
                    }

                    System.IO.File.Move(file, destFilePath);
                }

                // 尝试删除源目录中的空文件夹
                try
                {
                    var dirs = System.IO.Directory.GetDirectories(sourcePath, "*", System.IO.SearchOption.AllDirectories)
                        .OrderByDescending(d => d.Length);
                    foreach (var dir in dirs)
                    {
                        if (System.IO.Directory.GetFiles(dir).Length == 0 &&
                            System.IO.Directory.GetDirectories(dir).Length == 0)
                        {
                            System.IO.Directory.Delete(dir);
                        }
                    }
                }
                catch { /* 忽略删除空文件夹的失败 */ }

                return true;
            }
            catch (Exception ex)
            {
                onError(ex.Message);
                return false;
            }
        });
    }

    private void ShowModelsLocationInfoBar(string message, InfoBarSeverity severity)
    {
        ModelsLocationInfoBar.Message = message;
        ModelsLocationInfoBar.Severity = severity;
        ModelsLocationInfoBar.IsOpen = true;
    }

}
