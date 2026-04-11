using Microsoft.UI.Xaml.Controls;
using OCRTools.OcrProviders;

namespace OCRTools_App.Services;

public static class OcrProviderUiHelper
{
    public static void FillOcrProviderComboBox(ComboBox comboBox)
    {
        comboBox.Items.Clear();
        comboBox.Items.Add(new ComboBoxItem { Content = "umi-ocr（推荐，本机离线）", Tag = "umi-ocr" });
        comboBox.Items.Add(new ComboBoxItem { Content = "腾讯 OCR（占位）", Tag = "tencent" });
        comboBox.Items.Add(new ComboBoxItem { Content = "Windows 系统 OCR（兼容，效果较差）", Tag = "microsoft" });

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
}
