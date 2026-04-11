using System;
using Microsoft.UI.Xaml.Controls;
using OCRTools.OcrProviders;

namespace OCRTools_App.Services;

public static class OcrProviderUiHelper
{
    public static void FillOcrProviderComboBox(ComboBox comboBox)
    {
        comboBox.Items.Clear();
        comboBox.Items.Add(new ComboBoxItem { Content = AppResources.Get("OcrProvider_UmiLabel"), Tag = "umi-ocr" });
        comboBox.Items.Add(new ComboBoxItem { Content = AppResources.Get("OcrProvider_TencentLabel"), Tag = "tencent" });
        comboBox.Items.Add(new ComboBoxItem { Content = AppResources.Get("OcrProvider_MicrosoftLabel"), Tag = "microsoft" });

        var defaultProvider = AppSettings.Current.DefaultOcrProviderId;
        foreach (ComboBoxItem item in comboBox.Items)
        {
            if (item.Tag?.ToString() == defaultProvider)
            {
                comboBox.SelectedItem = item;
                break;
            }
        }

        if (comboBox.SelectedItem == null && comboBox.Items.Count > 0)
        {
            comboBox.SelectedIndex = 0;
        }
    }

    public static OcrProviderId GetSelectedProviderId(ComboBox comboBox)
    {
        var providerId = "umi-ocr";
        if (comboBox.SelectedItem is ComboBoxItem selectedItem && selectedItem.Tag != null)
        {
            providerId = selectedItem.Tag.ToString() ?? "umi-ocr";
        }

        return OcrProviderIds.Parse(providerId);
    }

    public static void SelectProviderBySettingsId(ComboBox comboBox, string settingsId)
    {
        var id = string.IsNullOrWhiteSpace(settingsId) ? "umi-ocr" : settingsId.Trim().ToLowerInvariant();
        foreach (var o in comboBox.Items)
        {
            if (o is ComboBoxItem item
                && string.Equals(item.Tag as string, id, StringComparison.OrdinalIgnoreCase))
            {
                comboBox.SelectedItem = item;
                return;
            }
        }
    }
}
