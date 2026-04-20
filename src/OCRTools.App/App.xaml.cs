using System;
using Microsoft.UI.Xaml;
using OCRTools_App.Services;
using OCRTools.OcrProviders;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace OCRTools_App;

/// <summary>
/// Provides application-specific behavior to supplement the default Application class.
/// </summary>
public partial class App : Application
{
    private Window? _window;
    private OcrProviderManager? _ocrProviders;

    public static Window? MainWindowInstance { get; private set; }
    public static OcrProviderManager OcrProviders =>
        (Current as App)?._ocrProviders ?? throw new InvalidOperationException("OcrProviders not initialized");
    
    /// <summary>
    /// Initializes the singleton application object.  This is the first line of authored code
    /// executed, and as such is the logical equivalent of main() or WinMain().
    /// </summary>
    public App()
    {
        InitializeComponent();

        AppSettings.Current.ApplyLanguageOverride();

        UnhandledException += (_, __) =>
        {
            // best-effort: keep engines from lingering if app crashes
            TryDisposeProviders();
            AiServices.Shutdown();
            RagServices.Shutdown();
        };
    }

    /// <summary>
    /// Invoked when the application is launched.
    /// </summary>
    /// <param name="args">Details about the launch request and process.</param>
    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        AppDataSession.Initialize();
        AiServices.Initialize();
        RagServices.Initialize();

        // 注册顺序无关；产品逻辑以 Umi 为权威，Microsoft 仅兜底（见各 Provider / OcrResult 注释）。
        _ocrProviders = new OcrProviderManager(new IOcrProvider[]
        {
            new UmiOcrProvider(AiServices.Models!),
            new MicrosoftOcrProvider(),
            // TODO: Tencent provider
        });

        _window = new MainWindow();
        MainWindowInstance = _window;
        _window.Activate();

        _ = StartupChecker.CheckAndPromptAsync(_window.Content.XamlRoot);
    }

    private void TryDisposeProviders()
    {
        try
        {
            _ocrProviders?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        catch
        {
        }
        finally
        {
            _ocrProviders = null;
        }
    }
}
