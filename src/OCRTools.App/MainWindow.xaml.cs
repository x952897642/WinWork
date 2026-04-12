using System;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using OCRTools_App.Pages;
using OCRTools_App.Pages.Tools;
using OCRTools_App.Services;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace OCRTools_App;

public sealed partial class MainWindow : Window
{
    internal Frame RootFrame => NavFrame;

    public MainWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.SetIcon("Assets/AppIcon.png");

        AppSettings.Current.ApplyThemeToRoot(RootGrid);
        NavFrame.Navigate(typeof(HomePage));
        RootGrid.Loaded += (_, _) => ScreenshotHotkeyService.Attach(this);
        Closed += (_, _) => AiServices.Shutdown();
    }

    private void TitleBar_PaneToggleRequested(TitleBar sender, object args)
    {
        NavView.IsPaneOpen = !NavView.IsPaneOpen;
    }

    private void TitleBar_BackRequested(TitleBar sender, object args)
    {
        NavFrame.GoBack();
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.IsSettingsSelected)
        {
            NavFrame.Navigate(typeof(SettingsPage));
        }
        else if (args.SelectedItem is NavigationViewItem item)
        {
            switch (item.Tag)
            {
                case "home":
                    NavFrame.Navigate(typeof(HomePage));
                    break;
                case "capture":
                    NavFrame.Navigate(typeof(HomePage));
                    break;
                case "batch":
                    NavFrame.Navigate(typeof(BatchImageOcrPage));
                    break;
                case "history":
                    NavFrame.Navigate(typeof(HistoryPage));
                    break;
                case "ai-demo":
                    NavFrame.Navigate(typeof(AiModelsDemoPage));
                    break;
                case "about":
                    NavFrame.Navigate(typeof(AboutPage));
                    break;
                case "legal":
                    NavFrame.Navigate(typeof(LegalPage));
                    break;
                default:
                    throw new InvalidOperationException($"Unknown navigation item tag: {item.Tag}");
            }
        }
    }
}
