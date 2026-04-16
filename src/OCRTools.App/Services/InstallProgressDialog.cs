using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using OCRTools.Ai;

namespace OCRTools_App.Services;

/// <summary>
/// 安装进度对话框（纯代码实现，动态构建 ContentDialog UI）。
/// 标题："正在初始化 OCR 模型"
/// </summary>
public sealed class InstallProgressDialog
{
    private readonly XamlRoot _xamlRoot;
    private ContentDialog? _dialog;
    private ProgressBar? _progressBar;
    private TextBlock? _progressText;
    private InfoBar? _errorInfoBar;
    private Button? _retryButton;
    private Button? _skipButton;

    private CancellationTokenSource? _cts;
    private bool _skipped;
    private string? _modelId;

    public InstallProgressDialog(XamlRoot xamlRoot)
    {
        _xamlRoot = xamlRoot;
    }

    /// <summary>
    /// 显示对话框并执行安装。对话框关闭后返回。
    /// 若用户点击"跳过"，<see cref="StartupChecker.OcrUnavailableForSession"/> 将被设为 true。
    /// </summary>
    public async Task ShowAndInstallAsync(string modelId)
    {
        _cts = new CancellationTokenSource();
        _skipped = false;
        _modelId = modelId;

        BuildDialog();

        var installTask = RunInstallAsync(modelId, _cts.Token);

        await _dialog!.ShowAsync();

        // 对话框已关闭（自动关闭或用户跳过），确保安装任务取消
        if (!installTask.IsCompleted)
        {
            await _cts.CancelAsync();
        }

        try
        {
            await installTask;
        }
        catch (OperationCanceledException)
        {
            // 用户跳过，正常
        }
        catch
        {
            // 安装失败已在 UI 中处理
        }
    }

    private void BuildDialog()
    {
        _progressBar = new ProgressBar
        {
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            IsIndeterminate = true,
            Margin = new Thickness(0, 8, 0, 4),
        };

        _progressText = new TextBlock
        {
            Text = "正在准备...",
            FontSize = 12,
            Opacity = 0.7,
            Margin = new Thickness(0, 0, 0, 8),
        };

        _errorInfoBar = new InfoBar
        {
            Severity = InfoBarSeverity.Error,
            IsOpen = false,
            IsClosable = false,
            Margin = new Thickness(0, 8, 0, 0),
        };

        _retryButton = new Button
        {
            Content = "重试",
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 8, 8, 0),
        };
        _retryButton.Click += OnRetryClicked;

        _skipButton = new Button
        {
            Content = "跳过",
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 8, 0, 0),
        };
        _skipButton.Click += OnSkipClicked;

        var buttonPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
        };
        buttonPanel.Children.Add(_retryButton);
        buttonPanel.Children.Add(_skipButton);

        var content = new StackPanel
        {
            MinWidth = 320,
        };
        content.Children.Add(_progressBar);
        content.Children.Add(_progressText);
        content.Children.Add(_errorInfoBar);
        content.Children.Add(buttonPanel);

        _dialog = new ContentDialog
        {
            Title = "正在初始化 OCR 模型",
            Content = content,
            XamlRoot = _xamlRoot,
            // 不提供默认按钮，由代码控制关闭
        };
    }

    private async Task RunInstallAsync(string modelId, CancellationToken ct)
    {
        if (AiServices.Models is null)
        {
            ShowError("模型管理器未初始化。");
            return;
        }

        var progress = new Progress<ModelDownloadProgress>(OnProgress);

        try
        {
            await AiServices.Models.EnsureModelAsync(modelId, progress, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    private void OnProgress(ModelDownloadProgress p)
    {
        if (_dialog?.DispatcherQueue is null) return;

        _dialog.DispatcherQueue.TryEnqueue(() =>
        {
            if (p.Phase == ModelInstallPhase.Complete)
            {
                // 安装完成，自动关闭
                _dialog.Hide();
                return;
            }

            if (p.Phase == ModelInstallPhase.Failed)
            {
                ShowError("安装失败，请重试。");
                return;
            }

            // 更新进度条
            if (p.TotalBytes is > 0)
            {
                var pct = Math.Clamp((double)p.BytesTransferred / p.TotalBytes.Value * 100.0, 0, 100);
                _progressBar!.IsIndeterminate = false;
                _progressBar.Value = pct;
                _progressText!.Text = $"{FormatBytes(p.BytesTransferred)} / {FormatBytes(p.TotalBytes.Value)}";
            }
            else
            {
                _progressBar!.IsIndeterminate = true;
                _progressText!.Text = PhaseLabel(p.Phase);
            }
        });
    }

    private void ShowError(string message)
    {
        if (_dialog?.DispatcherQueue is null) return;

        _dialog.DispatcherQueue.TryEnqueue(() =>
        {
            _progressBar!.IsIndeterminate = false;
            _errorInfoBar!.Message = message;
            _errorInfoBar.IsOpen = true;
            _retryButton!.Visibility = Visibility.Visible;
            _skipButton!.Visibility = Visibility.Visible;
        });
    }

    private void OnRetryClicked(object sender, RoutedEventArgs e)
    {
        // 隐藏错误，重置进度，重新安装
        _errorInfoBar!.IsOpen = false;
        _retryButton!.Visibility = Visibility.Collapsed;
        _skipButton!.Visibility = Visibility.Collapsed;
        _progressBar!.IsIndeterminate = true;
        _progressText!.Text = "正在准备...";

        _cts?.Cancel();
        _cts = new CancellationTokenSource();

        _ = RunInstallAsync(_modelId ?? "umi-ocr", _cts.Token);
    }

    private void OnSkipClicked(object sender, RoutedEventArgs e)
    {
        _skipped = true;
        StartupChecker.OcrUnavailableForSession = true;
        _cts?.Cancel();
        _dialog?.Hide();
    }

    private static string PhaseLabel(ModelInstallPhase phase) => phase switch
    {
        ModelInstallPhase.CopyingBundled => "正在复制内置文件...",
        ModelInstallPhase.Downloading => "正在下载...",
        ModelInstallPhase.Extracting => "正在解压...",
        ModelInstallPhase.Verifying => "正在校验...",
        ModelInstallPhase.Failed => "安装失败。",
        _ => "正在准备...",
    };

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1024 * 1024 * 1024)
            return $"{bytes / (1024.0 * 1024 * 1024):F1} GB";
        if (bytes >= 1024 * 1024)
            return $"{bytes / (1024.0 * 1024):F1} MB";
        if (bytes >= 1024)
            return $"{bytes / 1024.0:F1} KB";
        return $"{bytes} B";
    }
}
