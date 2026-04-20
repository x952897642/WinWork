using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using OCRTools_App.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace OCRTools_App.Pages;

public sealed partial class ReportAiContentPage : Page
{
    public ReportAiContentPage()
    {
        InitializeComponent();
    }

    private void CopyEmail_Click(object sender, RoutedEventArgs e)
    {
        var package = new DataPackage();
        package.SetText("947542112@qq.com");
        Clipboard.SetContent(package);

        // Show confirmation (optional - could use a teaching tip or info bar)
        var dialog = new ContentDialog
        {
            Title = AppResources.Get("ReportAiCopySuccessTitle"),
            Content = AppResources.Get("ReportAiCopySuccessMessage"),
            CloseButtonText = AppResources.Get("ReportAiCopySuccessButton"),
            XamlRoot = this.XamlRoot
        };
        _ = dialog.ShowAsync();
    }

    private async void OpenForm_Click(object sender, RoutedEventArgs e)
    {
        // Open the online form URL
        var uri = new Uri("https://forms.office.com/r/your-report-form-id");
        await Launcher.LaunchUriAsync(uri);
    }
}
