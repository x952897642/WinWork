using System;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml;
using OCRTools_App.Services;

namespace OCRTools_App.Pages;

public sealed partial class AiModelsDemoPage : Page
{
    public AiModelsDemoPage()
    {
        InitializeComponent();
    }

    private async void WarmupButton_Click(object sender, RoutedEventArgs e)
    {
        WarmupResultText.Text = string.Empty;
        try
        {
            _ = AiServices.GetOrCreateLayoutCdlaRunner();
            _ = AiServices.GetOrCreateSlanetRunner();
            WarmupResultText.Text = "PP-CDLA 版面与 PP-SLANet 表格模型会话已就绪（与单图 OCR 页一致）。";
        }
        catch (Exception ex)
        {
            WarmupResultText.Text = ex.Message;
        }
    }
}
