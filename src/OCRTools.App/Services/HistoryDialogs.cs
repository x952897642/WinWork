using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace OCRTools_App.Services;

public static class HistoryDialogs
{
    public static async Task<bool> AskSaveSourceCopyAsync(XamlRoot xamlRoot)
    {
        var dialog = new ContentDialog
        {
            Title = AppResources.Get("History_AskSaveSourceTitle"),
            Content = AppResources.Get("History_AskSaveSourceBody"),
            PrimaryButtonText = AppResources.Get("History_AskSaveSourceYes"),
            CloseButtonText = AppResources.Get("History_AskSaveSourceNo"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = xamlRoot,
        };

        var r = await dialog.ShowAsyncTask();
        return r == ContentDialogResult.Primary;
    }
}
