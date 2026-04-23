using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using OCRTools.Ai;
using OCRTools.Ai.Llm;
using OCRTools_App.Services;

namespace OCRTools_App.Pages.Tools;

public sealed partial class LlmChatTestPage : Page
{
    private LlmServiceManager? _llmManager;
    private CancellationTokenSource? _generationCts;
    private readonly StringBuilder _currentResponseBuilder = new();
    private TextBlock? _currentResponseTextBlock;

    public LlmChatTestPage()
    {
        InitializeComponent();
        UpdateModelStatus();
    }

    private void UpdateModelStatus()
    {
        if (_llmManager?.LlmService.IsLoaded == true)
        {
            ModelStatusText.Text = "模型状态: 已加载 ✓";
            ModelInfoText.Text = _llmManager.LlmService.GetModelInfo();
            LoadModelButton.Content = "重新加载";
        }
        else
        {
            ModelStatusText.Text = "模型状态: 未加载";
            ModelInfoText.Text = "";
            LoadModelButton.Content = "加载模型";
        }
    }

    private async void LoadModelButton_Click(object sender, RoutedEventArgs e)
    {
        if (AiServices.Models is null)
        {
            ShowError("ModelManager 未初始化");
            return;
        }

        LoadModelButton.IsEnabled = false;
        ModelStatusText.Text = "模型状态: 正在加载...";

        try
        {
            _llmManager?.Dispose();
            _llmManager = new LlmServiceManager(AiServices.Models.Catalog.CatalogDocument);
            _llmManager.DetectHardwareAndRecommend();

            var models = _llmManager.GetAvailableLlmModels();
            if (models.Count == 0)
            {
                ShowError("没有可用的 LLM 模型，请在模型管理页面下载");
                return;
            }

            // 优先加载推荐模型，否则加载第一个可用模型
            var entry = models[0];

            // 检查模型是否已安装
            var readiness = await AiServices.Models.GetReadinessAsync(entry.Id, CancellationToken.None);
            if (readiness.Kind != ModelReadinessKind.Ready)
            {
                ShowError($"模型 {entry.DisplayName} 未安装，请先安装");
                return;
            }

            await _llmManager.EnsureAndLoadModelAsync(entry, AiServices.Models, null, CancellationToken.None);

            UpdateModelStatus();
            AddSystemMessage($"模型 {entry.DisplayName} 加载成功！");
        }
        catch (Exception ex)
        {
            ModelStatusText.Text = "模型状态: 加载失败";
            ShowError($"加载模型失败: {ex.Message}");
        }
        finally
        {
            LoadModelButton.IsEnabled = true;
        }
    }

    private void ClearChatButton_Click(object sender, RoutedEventArgs e)
    {
        ChatMessagesPanel.Children.Clear();
        AddSystemMessage("对话已清空");
    }

    private void MessageInput_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        // Ctrl+Enter 发送消息
        //if (e.Key == Windows.System.VirtualKey.Enter && 
        //    InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down))
        //{
        //    SendButton_Click(sender, e);
        //    e.Handled = true;
        //}
    }

    private async void SendButton_Click(object sender, RoutedEventArgs e)
    {
        var message = MessageInput.Text?.Trim();
        if (string.IsNullOrEmpty(message))
        {
            return;
        }

        if (_llmManager?.LlmService.IsLoaded != true)
        {
            ShowError("请先加载模型");
            return;
        }

        // 取消之前的生成任务
        CancelGeneration();

        // 添加用户消息
        AddUserMessage(message);
        MessageInput.Text = "";
        SendButton.IsEnabled = false;
        LoadingRing.IsActive = true;

        _generationCts = new CancellationTokenSource();

        try
        {
            // 创建助手消息占位
            _currentResponseBuilder.Clear();
            _currentResponseTextBlock = AddAssistantMessage("");

            // 构建简单的对话格式
            var prompt = $"User: {message}\nAssistant:";

            // 流式生成
            var inferenceParams = new LlmInferenceParams
            {
                MaxTokens = 1024,
                Temperature = 0.7f,
                TopP = 0.9f,
                RepeatPenalty = 1.1f
            };

            await foreach (var token in _llmManager.LlmService.ChatAsync(prompt, inferenceParams)
                .WithCancellation(_generationCts.Token))
            {
                _currentResponseBuilder.Append(token);
                if (_currentResponseTextBlock != null)
                {
                    _currentResponseTextBlock.Text = _currentResponseBuilder.ToString();
                }
                //ChatScrollViewer.ScrollToBottom();
            }

            // 清理响应中可能的停止词
            var response = _currentResponseBuilder.ToString();
            var stopWords = new[] { "User:", "Human:", "###" };
            foreach (var stop in stopWords)
            {
                var index = response.IndexOf(stop, StringComparison.OrdinalIgnoreCase);
                if (index >= 0)
                {
                    response = response[..index].Trim();
                    break;
                }
            }

            if (_currentResponseTextBlock != null)
            {
                _currentResponseTextBlock.Text = response;
            }
        }
        catch (OperationCanceledException)
        {
            if (_currentResponseTextBlock != null && _currentResponseBuilder.Length > 0)
            {
                _currentResponseTextBlock.Text = _currentResponseBuilder.ToString() + " [已停止]";
            }
        }
        catch (Exception ex)
        {
            if (_currentResponseTextBlock != null)
            {
                _currentResponseTextBlock.Text = $"[错误: {ex.Message}]";
            }
        }
        finally
        {
            LoadingRing.IsActive = false;
            SendButton.IsEnabled = true;
            _generationCts?.Dispose();
            _generationCts = null;
            _currentResponseTextBlock = null;
        }
    }

    private void CancelGeneration()
    {
        try
        {
            _generationCts?.Cancel();
        }
        catch { }
    }

    private TextBlock AddUserMessage(string text)
    {
        var border = new Border
        {
            Background = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"],
            CornerRadius = new CornerRadius(12, 12, 4, 12),
            Padding = new Thickness(16, 12, 16, 12),
            HorizontalAlignment = HorizontalAlignment.Right,
            MaxWidth = 600
        };

        var textBlock = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)Application.Current.Resources["TextOnAccentFillColorPrimaryBrush"]
        };

        border.Child = textBlock;
        ChatMessagesPanel.Children.Add(border);
        //ChatScrollViewer.ScrollToBottom();
        return textBlock;
    }

    private TextBlock AddAssistantMessage(string text)
    {
        var border = new Border
        {
            Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12, 12, 12, 4),
            Padding = new Thickness(16, 12, 16, 12),
            HorizontalAlignment = HorizontalAlignment.Left,
            MaxWidth = 600
        };

        var textBlock = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true
        };

        border.Child = textBlock;
        ChatMessagesPanel.Children.Add(border);
        //ChatScrollViewer.ScrollToBottom();
        return textBlock;
    }

    private void AddSystemMessage(string text)
    {
        var textBlock = new TextBlock
        {
            Text = text,
            FontSize = 12,
            Opacity = 0.6,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 8, 0, 8)
        };
        ChatMessagesPanel.Children.Add(textBlock);
        //ChatScrollViewer.ScrollToBottom();
    }

    private void ShowError(string message)
    {
        AddSystemMessage($"[错误] {message}");
    }

    protected override void OnNavigatedFrom(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        CancelGeneration();
        _llmManager?.Dispose();
    }
}
