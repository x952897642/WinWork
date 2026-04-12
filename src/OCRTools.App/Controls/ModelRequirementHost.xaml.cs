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
            ShowGate("AI 未就绪", "应用未完成初始化，请重启应用。");
            GateErrorBar.IsOpen = true;
            GateErrorBar.Message = "ModelManager 不可用。";
            DownloadButton.IsEnabled = false;
            return;
        }

        var entry = mgr.Catalog.TryGet(id);
        if (entry is null)
        {
            ShowGate("未知模型", id);
            GateErrorBar.IsOpen = true;
            GateErrorBar.Message = "清单中不存在该模型 id。";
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
                ModelReadinessKind.Corrupt => "本地文件损坏或不完整，可尝试删除后重新下载。",
                _ => "使用该功能前需要准备模型文件。内置模型将自动复制；远程模型需联网下载。",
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
            ShowGate(entry.DisplayName, "检查模型状态时出错。");
            GateErrorBar.IsOpen = true;
            GateErrorBar.Message = ex.Message;
            DownloadButton.IsEnabled = true;
        }
    }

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
                    GateProgressLabel.Text = $"{p.BytesTransferred} / {tot} 字节 · {p.Phase}";
                }
                else
                {
                    GateProgressBar.IsIndeterminate = p.Phase is ModelInstallPhase.Downloading or ModelInstallPhase.CopyingBundled;
                    GateProgressLabel.Text = p.Phase.ToString();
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
                GateProgressLabel.Text = "已取消";
            });
        }
        catch (Exception ex)
        {
            dq.TryEnqueue(() =>
            {
                GateErrorBar.IsOpen = true;
                GateErrorBar.Message = ex.Message;
                DownloadButton.IsEnabled = true;
            });
        }
    }
}
