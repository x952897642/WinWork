using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using OCRTools.Ai;
using OCRTools_App.Services;

namespace OCRTools_App.Controls;

[ContentProperty(Name = nameof(ReadyContent))]
public sealed partial class ModelRequirementHost : UserControl
{
    public static readonly DependencyProperty RequiredModelIdProperty = DependencyProperty.Register(
        nameof(RequiredModelId),
        typeof(string),
        typeof(ModelRequirementHost),
        new PropertyMetadata(null, OnRequiredModelIdChanged));

    private static void OnRequiredModelIdChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ModelRequirementHost { IsLoaded: true } h)
        {
            _ = h.RefreshAsync();
        }
    }

    public static readonly DependencyProperty ReadyContentProperty = DependencyProperty.Register(
        nameof(ReadyContent),
        typeof(object),
        typeof(ModelRequirementHost),
        new PropertyMetadata(null, OnReadyContentChanged));

    private CancellationTokenSource? _downloadCts;

    public ModelRequirementHost()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public string? RequiredModelId
    {
        get => (string?)GetValue(RequiredModelIdProperty);
        set => SetValue(RequiredModelIdProperty, value);
    }

    public object? ReadyContent
    {
        get => GetValue(ReadyContentProperty);
        set => SetValue(ReadyContentProperty, value);
    }

    private static void OnReadyContentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ModelRequirementHost h)
        {
            h.ReadyHost.Content = e.NewValue;
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ReadyHost.Content = ReadyContent;
        _ = RefreshAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _downloadCts?.Cancel();
        _downloadCts?.Dispose();
        _downloadCts = null;
    }

    /// <summary>重新检查就绪状态（安装完成后也可调用）。</summary>
    public async Task RefreshAsync()
    {
        var mgr = AiServices.Models;
        var id = RequiredModelId;
        if (mgr is null || string.IsNullOrWhiteSpace(id))
        {
            // 如果不需要模型（id为null），直接显示就绪内容（隐藏门禁）
            if (string.IsNullOrWhiteSpace(id))
            {
                ShowReady();
                return;
            }
            // 否则是模型管理器不可用，显示错误
            ShowGate(AppResources.Get("Code_ModelReq_AiNotReadyTitle"), AppResources.Get("Code_ModelReq_AiNotReadyDetail"));
            GateErrorBar.IsOpen = true;
            GateErrorBar.Message = AppResources.Get("Code_ModelReq_ModelManagerUnavailable");
            DownloadButton.IsEnabled = false;
            return;
        }

        var entry = mgr.Catalog.TryGet(id);
        if (entry is null)
        {
            ShowGate(AppResources.Get("Code_ModelReq_UnknownModelTitle"), id);
            GateErrorBar.IsOpen = true;
            GateErrorBar.Message = AppResources.Get("Code_ModelReq_ModelNotInCatalog");
            DownloadButton.IsEnabled = false;
            return;
        }

        try
        {
            var readiness = await mgr.GetReadinessAsync(id, CancellationToken.None).ConfigureAwait(true);
            if (readiness.Kind == ModelReadinessKind.Ready)
            {
                ShowReady();
                return;
            }

            var hint = readiness.Kind switch
            {
                ModelReadinessKind.Corrupt => AppResources.Get("Code_ModelReq_CorruptHint"),
                _ => AppResources.Get("Code_ModelReq_PrepareHint"),
            };

            ShowGate(entry.DisplayName, hint);
            GateProgressBar.IsIndeterminate = false;
            GateProgressBar.Value = 0;
            GateProgressLabel.Text = string.Empty;
            GateErrorBar.IsOpen = readiness.Kind == ModelReadinessKind.Corrupt;
            GateErrorBar.Message = readiness.Detail ?? string.Empty;
            DownloadButton.IsEnabled = true;
        }
        catch (Exception ex)
        {
            ShowGate(entry.DisplayName, AppResources.Get("Code_ModelReq_CheckStateError"));
            GateErrorBar.IsOpen = true;
            GateErrorBar.Message = ex.Message;
            DownloadButton.IsEnabled = true;
        }
    }

    private static string LocalizePhase(ModelInstallPhase phase) =>
        phase switch
        {
            ModelInstallPhase.Idle => AppResources.Get("Code_ModelReq_Phase_Idle"),
            ModelInstallPhase.CopyingBundled => AppResources.Get("Code_ModelReq_Phase_CopyingBundled"),
            ModelInstallPhase.Downloading => AppResources.Get("Code_ModelReq_Phase_Downloading"),
            ModelInstallPhase.Extracting => AppResources.Get("Code_ModelReq_Phase_Extracting"),
            ModelInstallPhase.Verifying => AppResources.Get("Code_ModelReq_Phase_Verifying"),
            ModelInstallPhase.Complete => AppResources.Get("Code_ModelReq_Phase_Complete"),
            ModelInstallPhase.Failed => AppResources.Get("Code_ModelReq_Phase_Failed"),
            _ => phase.ToString(),
        };

    private void ShowReady()
    {
        GatePanel.Visibility = Visibility.Collapsed;
        ReadyHost.Visibility = Visibility.Visible;
        _downloadCts?.Cancel();
    }

    private void ShowGate(string title, string detail)
    {
        ReadyHost.Visibility = Visibility.Collapsed;
        GatePanel.Visibility = Visibility.Visible;
        GateTitleText.Text = title;
        GateDetailText.Text = detail;
    }

    private DispatcherQueue GetDispatcher() =>
        DispatcherQueue.GetForCurrentThread();

    private async void DownloadButton_Click(object sender, RoutedEventArgs e)
    {
        var mgr = AiServices.Models;
        var id = RequiredModelId;
        if (mgr is null || string.IsNullOrWhiteSpace(id))
        {
            return;
        }

        _downloadCts?.Cancel();
        _downloadCts?.Dispose();
        _downloadCts = new CancellationTokenSource();
        var ct = _downloadCts.Token;

        DownloadButton.IsEnabled = false;
        DownloadButton.Visibility = Visibility.Collapsed;
        GateErrorBar.IsOpen = false;
        GateProgressBar.IsIndeterminate = false;
        GateProgressBar.Value = 0;

        var dq = GetDispatcher();
        var progress = new Progress<ModelDownloadProgress>(p =>
        {
            dq.TryEnqueue(() =>
            {
                if (p.TotalBytes is long tot && tot > 0)
                {
                    GateProgressBar.IsIndeterminate = false;
                    GateProgressBar.Value = 100.0 * p.BytesTransferred / tot;
                    GateProgressLabel.Text = AppResources.Format(
                        "Code_ModelReq_ProgressBytesFmt",
                        p.BytesTransferred,
                        tot,
                        LocalizePhase(p.Phase));
                }
                else
                {
                    GateProgressBar.IsIndeterminate = p.Phase is ModelInstallPhase.Downloading or ModelInstallPhase.CopyingBundled;
                    GateProgressLabel.Text = LocalizePhase(p.Phase);
                }
            });
        });

        try
        {
            await mgr.EnsureModelAsync(id, progress, ct).ConfigureAwait(true);
            await RefreshAsync().ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            dq.TryEnqueue(() =>
            {
                DownloadButton.IsEnabled = true;
                DownloadButton.Visibility = Visibility.Visible;
                GateProgressLabel.Text = AppResources.Get("Code_ModelReq_Cancelled");
            });
        }
        catch (Exception ex)
        {
            dq.TryEnqueue(() =>
            {
                GateErrorBar.IsOpen = true;
                GateErrorBar.Message = ex.Message;
                DownloadButton.IsEnabled = true;
                DownloadButton.Visibility = Visibility.Visible;
            });
        }
    }
}
