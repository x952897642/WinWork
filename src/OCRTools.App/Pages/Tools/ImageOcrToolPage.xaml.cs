using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using OCRTools.OcrProviders;
using OCRTools_App.Services;

namespace OCRTools_App.Pages.Tools;

public sealed partial class ImageOcrToolPage : Page
{
    private string? _filePath;

    public ImageOcrToolPage()
    {
        InitializeComponent();
    }

    private async void PickImageButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new Windows.Storage.Pickers.FileOpenPicker();
            picker.FileTypeFilter.Add(".png");
            picker.FileTypeFilter.Add(".jpg");
            picker.FileTypeFilter.Add(".jpeg");
            picker.FileTypeFilter.Add(".bmp");
            picker.FileTypeFilter.Add(".webp");

            if (App.MainWindowInstance is not null)
            {
                var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindowInstance);
                WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
            }

            var file = await picker.PickSingleFileAsync();
            if (file is null)
            {
                return;
            }

            _filePath = file.Path;
            RunOcrButton.IsEnabled = true;
            ResultTextBox.Text = $"已选择：{_filePath}";
        }
        catch (Exception ex)
        {
            ResultTextBox.Text = ex.ToString();
        }
    }

    private async void RunOcrButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_filePath))
        {
            return;
        }

        try
        {
            var bytes = await System.IO.File.ReadAllBytesAsync(_filePath);

            var providerId = OcrProviderIds.Parse(AppSettings.Current.DefaultOcrProviderId);
            if (!App.OcrProviders.TryGet(providerId, out var provider))
            {
                ResultTextBox.Text = "所选 OCR Provider 未注册。";
                return;
            }

            var result = await provider.RecognizeAsync(new OcrRequest(bytes));
            ResultTextBox.Text = result.Text;
        }
        catch (Exception ex)
        {
            ResultTextBox.Text = ex.ToString();
        }
    }
}

