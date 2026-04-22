using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using OCRTools_App.Models;
using OCRTools_App.Services;

namespace OCRTools_App.Controls;

public sealed partial class ImageEnhancementPanel : UserControl
{
    public event EventHandler? ApplyRequested;

    private bool _suppressEvents;
    private bool _hasResult; // 外部告知是否有可增强的结果

    public ImageEnhancementPanel()
    {
        InitializeComponent();
        EsrganModelGate.RequiredModelId = "realesrgan-x2plus";
        UpdatePanelVisibility();
        UpdateHeaderSummary();
    }

    /// <summary>当前增强选项</summary>
    public ImageEnhancementOptions CurrentOptions => BuildOptions();

    /// <summary>启用/禁用应用按钮（外部在抠图完成后调用）</summary>
    public void SetApplyEnabled(bool enabled)
    {
        _hasResult = enabled;
        RefreshApplyButton();
    }

    private void RefreshApplyButton()
    {
        ApplyButton?.IsEnabled = _hasResult && !IsNoneMode;
    }

    /// <summary>从外部恢复选项状态</summary>
    public void SetOptions(ImageEnhancementOptions? options)
    {
        _suppressEvents = true;
        try
        {
            if (options is null || (!options.HasEnhancement))
            {
                ModeNoneRadio.IsChecked = true;
            }
            else if (options.AiSuperResolution)
            {
                ModeAiRadio.IsChecked = true;
            }
            else if (options.AutoEnhance)
            {
                ModeAutoRadio.IsChecked = true;
            }
            else
            {
                ModeManualRadio.IsChecked = true;
                BrightnessSlider.Value = Math.Round(options.Brightness * 100);
                ContrastSlider.Value = Math.Round(options.Contrast * 100);
                SaturationSlider.Value = Math.Round(options.Saturation * 100);
                SharpnessSlider.Value = Math.Round(options.Sharpness * 100);
                UpdateSliderLabels();
            }
        }
        finally
        {
            _suppressEvents = false;
        }

        UpdatePanelVisibility();
        RefreshApplyButton();
        UpdateHeaderSummary();
    }

    private bool IsNoneMode => ModeNoneRadio.IsChecked == true;

    private void OnModeChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents) return;
        UpdatePanelVisibility();
        RefreshApplyButton();
        UpdateHeaderSummary();
    }

    private void OnSliderChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_suppressEvents) return;
        UpdateSliderLabels();
        UpdateHeaderSummary();
    }

    private void OnResetClick(object sender, RoutedEventArgs e)
    {
        _suppressEvents = true;
        try
        {
            BrightnessSlider.Value = 0;
            ContrastSlider.Value = 0;
            SaturationSlider.Value = 0;
            SharpnessSlider.Value = 100;
            UpdateSliderLabels();
        }
        finally
        {
            _suppressEvents = false;
        }
        UpdateHeaderSummary();
    }

    private void OnApplyClick(object sender, RoutedEventArgs e)
    {
        ApplyRequested?.Invoke(this, EventArgs.Empty);
    }

    private void UpdatePanelVisibility()
    {
        var isAi = ModeAiRadio?.IsChecked == true;
        var isManual = ModeManualRadio?.IsChecked == true;

        if (AiInfoPanel != null)
            AiInfoPanel.Visibility = isAi ? Visibility.Visible : Visibility.Collapsed;
        ManualPanel?.Visibility = isManual ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateSliderLabels()
    {
        BrightnessValueText.Text = ((int)BrightnessSlider.Value).ToString();
        ContrastValueText.Text = ((int)ContrastSlider.Value).ToString();
        SaturationValueText.Text = ((int)SaturationSlider.Value).ToString();
        SharpnessValueText?.Text = ((int)SharpnessSlider.Value).ToString();
    }

    private void UpdateHeaderSummary()
    {
        if (IsNoneMode)
        {
            HeaderSummaryText.Text = string.Empty;
            return;
        }

        if (ModeAiRadio?.IsChecked == true)
        {
            HeaderSummaryText.Text = "AI 超分 2x";
            return;
        }

        if (ModeAutoRadio.IsChecked == true)
        {
            HeaderSummaryText.Text = AppResources.Get("Code_Enhancement_ModeAutoShort");
            return;
        }

        // 手动模式：显示非零参数摘要
        var parts = new System.Collections.Generic.List<string>();
        var b = (int)BrightnessSlider.Value;
        var c = (int)ContrastSlider.Value;
        var s = (int)SaturationSlider.Value;
        var sh = (int)SharpnessSlider.Value;
        if (b != 0) parts.Add($"亮度{(b > 0 ? "+" : "")}{b}");
        if (c != 0) parts.Add($"对比度{(c > 0 ? "+" : "")}{c}");
        if (s != 0) parts.Add($"饱和度{(s > 0 ? "+" : "")}{s}");
        if (sh != 100) parts.Add($"锐化{sh}");
        HeaderSummaryText.Text = parts.Count > 0 ? string.Join(" ", parts) : string.Empty;
    }

    private ImageEnhancementOptions BuildOptions()
    {
        if (IsNoneMode)
            return new ImageEnhancementOptions();

        if (ModeAiRadio?.IsChecked == true)
            return new ImageEnhancementOptions { AiSuperResolution = true };

        if (ModeAutoRadio.IsChecked == true)
            return new ImageEnhancementOptions { AutoEnhance = true, Sharpness = 1.25f };

        // 手动模式
        return new ImageEnhancementOptions
        {
            Brightness = (float)BrightnessSlider.Value / 100f,
            Contrast   = (float)ContrastSlider.Value / 100f,
            Saturation = (float)SaturationSlider.Value / 100f,
            Sharpness  = (float)SharpnessSlider.Value / 100f,
        };
    }
}
