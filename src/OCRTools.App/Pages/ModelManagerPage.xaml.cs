using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using OCRTools_App.ViewModels;
using OCRTools_App.Converters;

namespace OCRTools_App.Pages;

public sealed partial class ModelManagerPage : Page
{
    public ModelManagerViewModel ViewModel { get; }

    public ModelManagerPage()
    {
        ViewModel = new ModelManagerViewModel(ConfirmDeleteAsync);
        InitializeComponent();
        DataContext = ViewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _ = ViewModel.RefreshCommand.ExecuteAsync(null);
    }

    private async Task<bool> ConfirmDeleteAsync(string modelId)
    {
        var dialog = new ContentDialog
        {
            Title = "确认删除",
            Content = "确定要删除此模型吗？删除后需要重新下载。",
            PrimaryButtonText = "删除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };

        var result = await dialog.ShowAsync();
        return result == ContentDialogResult.Primary;
    }
}
