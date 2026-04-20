using Microsoft.Data.Sqlite;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using OCRTools.Ai;
using OCRTools.Rag;
using OCRTools_App.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace OCRTools_App.Pages.Tools;

public sealed partial class KnowledgeBasePage : Page
{
    private readonly ObservableCollection<string> _sources = [];
    private CancellationTokenSource? _askCts;
    private bool _isAsking;
    private string _sessionId = Guid.NewGuid().ToString();

    public KnowledgeBasePage()
    {
        InitializeComponent();
        SourcesListView.ItemsSource = _sources;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        // Generate a new session ID each time the page is navigated to
        _sessionId = Guid.NewGuid().ToString();
        RefreshModelStatus();
        RefreshSources();
    }

    private void RefreshModelStatus()
    {
        var rag = RagServices.Rag;
        if (rag is null)
        {
            ModelStatusBar.Severity = InfoBarSeverity.Warning;
            ModelStatusBar.Title = "模型未就绪";
            ModelStatusBar.Message = "MiniLM 模型未找到，请点击下方按钮下载。";
            DownloadModelButton.Visibility = Visibility.Visible;
            IndexFromOcrButton.IsEnabled = false;
            IndexFromBatchButton.IsEnabled = false;
            AskButton.IsEnabled = false;
        }
        else if (!rag.IsLlmReady)
        {
            ModelStatusBar.Severity = InfoBarSeverity.Success;
            ModelStatusBar.Title = "检索模式";
            ModelStatusBar.Message = "Embedding 模型已就绪。未检测到 Phi-3 模型（models/phi3/），将直接返回检索结果。";
            DownloadModelButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            ModelStatusBar.Severity = InfoBarSeverity.Success;
            ModelStatusBar.Title = "完整 RAG 模式";
            ModelStatusBar.Message = "Embedding + Phi-3 均已就绪，支持 AI 生成回答。";
            DownloadModelButton.Visibility = Visibility.Collapsed;
        }
    }

    private void RefreshSources()
    {
        _sources.Clear();
        var rag = RagServices.Rag;
        if (rag is null) return;

        foreach (var s in rag.GetSources())
            _sources.Add(s);

        ChunkCountText.Text = $"{rag.GetChunkCount()} 个片段";
    }

    // ── 模型下载 ──────────────────────────────────────────────────────────

    private async void DownloadModelButton_Click(object sender, RoutedEventArgs e)
    {
        DownloadModelButton.IsEnabled = false;
        ModelStatusBar.Severity = InfoBarSeverity.Informational;
        ModelStatusBar.Title = "正在下载模型";
        ModelStatusBar.Message = "正在下载 MiniLM 模型，请稍候...";

        try
        {
            var progress = new Progress<ModelDownloadProgress>(p =>
            {
                var pct = p.TotalBytes is > 0
                    ? $"{p.BytesTransferred * 100 / p.TotalBytes.Value}%"
                    : $"{p.BytesTransferred / 1024 / 1024} MB";

                ModelStatusBar.Message = p.Phase switch
                {
                    ModelInstallPhase.Downloading => $"正在下载 {p.CurrentFileRelativePath}... {pct}",
                    ModelInstallPhase.Complete => "下载完成",
                    ModelInstallPhase.Failed => "下载失败",
                    _ => $"处理中... {p.CurrentFileRelativePath}",
                };
            });

            await RagServices.EnsureModelsAsync(progress);

            // 下载完成后重新初始化 RAG 服务
            RagServices.Shutdown();
            RagServices.Initialize();
            RefreshModelStatus();
            RefreshSources();
        }
        catch (OperationCanceledException)
        {
            ModelStatusBar.Severity = InfoBarSeverity.Warning;
            ModelStatusBar.Title = "下载已取消";
            ModelStatusBar.Message = "模型下载已取消。";
            DownloadModelButton.IsEnabled = true;
        }
        catch (Exception ex)
        {
            ModelStatusBar.Severity = InfoBarSeverity.Error;
            ModelStatusBar.Title = "下载失败";
            ModelStatusBar.Message = $"模型下载失败：{ex.Message}";
            DownloadModelButton.IsEnabled = true;
        }
    }

    // ── 入库：从单图 OCR ──────────────────────────────────────────────────

    private async void IndexFromOcrButton_Click(object sender, RoutedEventArgs e)
    {
        // 从最近一次单图 OCR 历史获取文本
        var repo = AppDataSession.HistoryRepository;
        if (repo is null) { ShowIndexError("历史记录不可用"); return; }

        var ops = await repo.ListOperationsAsync(new OCRTools.Data.Ocr.OcrHistoryQuery { Limit = 1 });
        if (ops.Count == 0) { ShowIndexError("暂无 OCR 历史，请先进行单图 OCR"); return; }

        var op = ops[0];
        var detail = await repo.GetOperationWithFilesAsync(op.Id);
        if (detail is null) { ShowIndexError("无法读取历史记录"); return; }

        var texts = new StringBuilder();
        foreach (var f in detail.Files)
        {
            if (!string.IsNullOrWhiteSpace(f.ResultPlain))
                texts.AppendLine(f.ResultPlain);
        }

        var text = texts.ToString().Trim();
        if (string.IsNullOrEmpty(text)) { ShowIndexError("OCR 结果为空"); return; }

        await IndexTextAsync(op.Title, text);
    }

    // ── 入库：从批量 OCR ──────────────────────────────────────────────────

    private async void IndexFromBatchButton_Click(object sender, RoutedEventArgs e)
    {
        var repo = AppDataSession.HistoryRepository;
        if (repo is null) { ShowIndexError("历史记录不可用"); return; }

        var ops = await repo.ListOperationsAsync(new OCRTools.Data.Ocr.OcrHistoryQuery { Limit = 10 });
        if (ops.Count == 0) { ShowIndexError("暂无 OCR 历史"); return; }

        // 选择最近一次批量 OCR（文件数 > 1）
        OCRTools.Data.Ocr.OcrOperationListRow? batchOp = null;
        foreach (var o in ops)
        {
            if (o.FileCount > 1) { batchOp = o; break; }
        }
        batchOp ??= ops[0];

        var detail = await repo.GetOperationWithFilesAsync(batchOp.Id);
        if (detail is null) { ShowIndexError("无法读取历史记录"); return; }

        var texts = new StringBuilder();
        foreach (var f in detail.Files)
        {
            if (!string.IsNullOrWhiteSpace(f.ResultPlain))
            {
                texts.AppendLine($"[{f.DisplayName}]");
                texts.AppendLine(f.ResultPlain);
                texts.AppendLine();
            }
        }

        var text = texts.ToString().Trim();
        if (string.IsNullOrEmpty(text)) { ShowIndexError("OCR 结果为空"); return; }

        await IndexTextAsync(batchOp.Title, text);
    }

    private async Task IndexTextAsync(string sourceName, string text)
    {
        var rag = RagServices.Rag;
        if (rag is null) return;

        SetIndexingState(true);
        IndexStatusText.Text = $"正在处理：{sourceName}";
        IndexStatusText.Visibility = Visibility.Visible;

        try
        {
            var progress = new Progress<double>(v =>
            {
                IndexProgressBar.Value = v;
                IndexStatusText.Text = $"入库中 {v:P0}：{sourceName}";
            });

            await rag.IndexTextAsync(sourceName, text, progress);
            IndexStatusText.Text = $"✓ 已入库：{sourceName}";
            RefreshSources();
        }
        catch (Exception ex)
        {
            ShowIndexError(ex.Message);
        }
        finally
        {
            SetIndexingState(false);
        }
    }

    private void SetIndexingState(bool indexing)
    {
        IndexFromOcrButton.IsEnabled = !indexing;
        IndexFromBatchButton.IsEnabled = !indexing;
        IndexProgressBar.Visibility = indexing ? Visibility.Visible : Visibility.Collapsed;
        IndexProgressBar.Value = 0;
    }

    private void ShowIndexError(string msg)
    {
        IndexStatusText.Text = $"⚠ {msg}";
        IndexStatusText.Visibility = Visibility.Visible;
    }

    // ── 删除来源 ──────────────────────────────────────────────────────────

    private async void DeleteSourceButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string sourceName) return;

        var dialog = new ContentDialog
        {
            Title = "删除确认",
            Content = $"确定要从知识库中删除「{sourceName}」的所有内容吗？",
            PrimaryButtonText = "删除",
            CloseButtonText = "取消",
            XamlRoot = XamlRoot,
            DefaultButton = ContentDialogButton.Close,
        };

        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary) return;

        RagServices.Rag?.DeleteSource(sourceName);
        RefreshSources();
    }

    // ── 清空知识库 ────────────────────────────────────────────────────────

    private async void ClearAllButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = "清空知识库",
            Content = "确定要清空整个知识库吗？此操作不可撤销。",
            PrimaryButtonText = "清空",
            CloseButtonText = "取消",
            XamlRoot = XamlRoot,
            DefaultButton = ContentDialogButton.Close,
        };

        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary) return;

        RagServices.Rag?.ClearAll();
        RefreshSources();
        AppendSystemMessage("知识库已清空。");
    }

    // ── 问答 ──────────────────────────────────────────────────────────────

    private void QuestionTextBox_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key == global::Windows.System.VirtualKey.Enter && !_isAsking)
        {
            e.Handled = true;
            _ = AskAsync();
        }
    }

    private void AskButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_isAsking)
            _ = AskAsync();
    }

    private async Task AskAsync()
    {
        var question = QuestionTextBox.Text?.Trim();
        if (string.IsNullOrEmpty(question)) return;

        var rag = RagServices.Rag;
        if (rag is null) return;

        _isAsking = true;
        AskButton.IsEnabled = false;
        QuestionTextBox.IsEnabled = false;
        WelcomeBanner.Visibility = Visibility.Collapsed;

        AppendUserMessage(question);
        QuestionTextBox.Text = string.Empty;

        // Persist user message
        SaveChatHistory("user", question, null);

        _askCts?.Cancel();
        _askCts = new CancellationTokenSource();

        try
        {
            if (rag.IsLlmReady)
            {
                // Streaming path: first retrieve chunks for sources, then stream tokens
                var (sources, retrievedChunks) = await rag.RetrieveAsync(question, topK: 5, _askCts.Token);

                var (answerBubble, answerTextBlock) = AppendAssistantMessageLive("正在思考...", isThinking: true);

                var fullAnswer = new StringBuilder();
                bool firstToken = true;

                await foreach (var token in rag.AskStreamAsync(question, topK: 5, _askCts.Token))
                {
                    if (firstToken)
                    {
                        answerTextBlock.Text = string.Empty;
                        answerTextBlock.Opacity = 1.0;
                        firstToken = false;
                    }
                    fullAnswer.Append(token);
                    answerTextBlock.Text = fullAnswer.ToString();
                    ScrollToBottom();
                }

                if (firstToken)
                {
                    // No tokens received
                    answerTextBlock.Text = "（无回答）";
                    answerTextBlock.Opacity = 1.0;
                }

                var answerText = fullAnswer.ToString();
                if (string.IsNullOrEmpty(answerText))
                    answerText = "（无回答）";

                // Persist assistant message
                var sourcesJson = sources.Count > 0
                    ? JsonSerializer.Serialize(sources)
                    : null;
                SaveChatHistory("assistant", answerText, sourcesJson);

                if (sources.Count > 0)
                    AppendSourcesMessage(sources, retrievedChunks);
            }
            else
            {
                // Non-streaming path (no LLM)
                var thinkingBubble = AppendAssistantMessage("正在思考...", isThinking: true);

                var answer = await rag.AskAsync(question, topK: 5, _askCts.Token);
                ChatPanel.Children.Remove(thinkingBubble);
                AppendAssistantMessage(answer.Answer);

                var sourcesJson = answer.Sources.Count > 0
                    ? JsonSerializer.Serialize(answer.Sources)
                    : null;
                SaveChatHistory("assistant", answer.Answer, sourcesJson);

                if (answer.Sources.Count > 0)
                    AppendSourcesMessage(answer.Sources, answer.RetrievedChunks);
            }
        }
        catch (OperationCanceledException)
        {
            // Remove any partial bubble if present
        }
        catch (Exception ex)
        {
            AppendAssistantMessage($"出错：{ex.Message}");
        }
        finally
        {
            _isAsking = false;
            AskButton.IsEnabled = true;
            QuestionTextBox.IsEnabled = true;
            ScrollToBottom();
        }
    }

    // ── 对话历史持久化 ────────────────────────────────────────────────────

    private void SaveChatHistory(string role, string content, string? sourcesJson)
    {
        try
        {
            var dbPath = AppDataSession.DatabasePath;
            if (string.IsNullOrEmpty(dbPath)) return;

            using var conn = new SqliteConnection(OCRTools.Data.Database.AppDatabase.CreateConnectionString(dbPath));
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO rag_chat_history (session_id, role, content, sources, created_at)
                VALUES (@session_id, @role, @content, @sources, @created_at);
                """;
            cmd.Parameters.AddWithValue("@session_id", _sessionId);
            cmd.Parameters.AddWithValue("@role", role);
            cmd.Parameters.AddWithValue("@content", content);
            cmd.Parameters.AddWithValue("@sources", (object?)sourcesJson ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@created_at", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            cmd.ExecuteNonQuery();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[KnowledgeBasePage] SaveChatHistory failed: {ex.Message}");
        }
    }

    // ── 消息气泡构建 ──────────────────────────────────────────────────────

    private void AppendUserMessage(string text)
    {
        var border = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            MaxWidth = 480,
            CornerRadius = new CornerRadius(12, 12, 2, 12),
            Padding = new Thickness(12, 8, 12, 8),
            Background = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"],
            Child = new TextBlock
            {
                Text = text,
                TextWrapping = TextWrapping.Wrap,
                Foreground = new SolidColorBrush(Colors.White),
            },
        };
        ChatPanel.Children.Add(border);
        ScrollToBottom();
    }

    private UIElement AppendAssistantMessage(string text, bool isThinking = false)
    {
        var tb = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            Opacity = isThinking ? 0.5 : 1.0,
        };

        var border = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            MaxWidth = 560,
            CornerRadius = new CornerRadius(12, 12, 12, 2),
            Padding = new Thickness(12, 8, 12, 8),
            Background = (Brush)Application.Current.Resources["CardBackgroundFillColorSecondaryBrush"],
            Child = tb,
        };

        ChatPanel.Children.Add(border);
        ScrollToBottom();
        return border;
    }

    /// <summary>
    /// Creates a live-updating assistant bubble for streaming output.
    /// Returns both the border container and the inner TextBlock for token appending.
    /// </summary>
    private (Border bubble, TextBlock textBlock) AppendAssistantMessageLive(string initialText, bool isThinking = false)
    {
        var tb = new TextBlock
        {
            Text = initialText,
            TextWrapping = TextWrapping.Wrap,
            Opacity = isThinking ? 0.5 : 1.0,
        };

        var border = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            MaxWidth = 560,
            CornerRadius = new CornerRadius(12, 12, 12, 2),
            Padding = new Thickness(12, 8, 12, 8),
            Background = (Brush)Application.Current.Resources["CardBackgroundFillColorSecondaryBrush"],
            Child = tb,
        };

        ChatPanel.Children.Add(border);
        ScrollToBottom();
        return (border, tb);
    }

    private void AppendSourcesMessage(List<string> sources, List<RagChunk> chunks)
    {
        var panel = new StackPanel { Spacing = 2 };
        panel.Children.Add(new TextBlock
        {
            Text = "参考来源：",
            FontSize = 11,
            Opacity = 0.5,
        });

        foreach (var s in sources)
        {
            // Find chunks belonging to this source for expandable content
            var sourceChunks = chunks.Where(c => c.SourceName == s).ToList();

            if (sourceChunks.Count == 0)
            {
                // Fallback: plain label
                panel.Children.Add(new TextBlock
                {
                    Text = $"• {s}",
                    FontSize = 11,
                    Opacity = 0.5,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
            }
            else
            {
                // Expandable source item
                var expander = new Expander
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Margin = new Thickness(0, 2, 0, 0),
                    Header = new TextBlock
                    {
                        Text = $"• {s}",
                        FontSize = 11,
                        Opacity = 0.6,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    },
                };

                var contentPanel = new StackPanel { Spacing = 6, Margin = new Thickness(8, 4, 0, 4) };
                foreach (var chunk in sourceChunks)
                {
                    contentPanel.Children.Add(new TextBlock
                    {
                        Text = chunk.Content,
                        FontSize = 11,
                        TextWrapping = TextWrapping.Wrap,
                        Opacity = 0.75,
                    });
                    if (chunk != sourceChunks[^1])
                    {
                        contentPanel.Children.Add(new Border
                        {
                            Height = 1,
                            Opacity = 0.2,
                            Background = (Brush)Application.Current.Resources["DividerStrokeColorDefaultBrush"],
                        });
                    }
                }

                expander.Content = contentPanel;
                panel.Children.Add(expander);
            }
        }

        ChatPanel.Children.Add(panel);
    }

    private void AppendSystemMessage(string text)
    {
        ChatPanel.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 12,
            Opacity = 0.45,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 4),
        });
    }

    private void ScrollToBottom()
    {
        ChatScrollViewer.UpdateLayout();
        ChatScrollViewer.ChangeView(null, ChatScrollViewer.ScrollableHeight, null);
    }
}
