using System.Text;
using LLama;
using LLama.Common;
using LLama.Sampling;

namespace OCRTools.Ai.Llm;

/// <summary>
/// llama.cpp (GGUF) 模型推理服务封装 - 简化版
/// </summary>
public sealed class LlamaCppService : IDisposable
{
    private LLamaWeights? _weights;
    private LLamaContext? _context;
    private ChatSession? _session;
    private readonly List<ChatHistory.Message> _history = new();
    private readonly object _lock = new();
    private bool _isLoaded;

    /// <summary>当前加载的模型配置</summary>
    public LlmModelConfig? CurrentConfig { get; private set; }

    /// <summary>模型是否已加载</summary>
    public bool IsLoaded => _isLoaded;

    /// <summary>加载 GGUF 模型</summary>
    public async Task LoadModelAsync(string modelPath, LlmModelConfig config, CancellationToken ct = default)
    {
        if (_isLoaded)
        {
            UnloadModel();
        }

        if (!File.Exists(modelPath))
        {
            throw new FileNotFoundException($"GGUF 模型文件不存在: {modelPath}");
        }

        // 在后台线程加载模型
        await Task.Run(() =>
        {
            var parameters = new ModelParams(modelPath)
            {
                ContextSize = (uint)config.ContextSize,
                GpuLayerCount = config.GpuLayerCount
            };

            _weights = LLamaWeights.LoadFromFile(parameters);
            _context = _weights.CreateContext(parameters);
            
            // 创建聊天会话
            var executor = new InteractiveExecutor(_context);
            var chatHistory = new ChatHistory();
            _session = new ChatSession(executor, chatHistory);
            
            _isLoaded = true;
            CurrentConfig = config;
        }, ct);
    }

    /// <summary>卸载模型释放资源</summary>
    public void UnloadModel()
    {
        lock (_lock)
        {
            _session = null;
            _history.Clear();
            _context?.Dispose();
            _context = null;
            _weights?.Dispose();
            _weights = null;
            
            _isLoaded = false;
            CurrentConfig = null;
        }
    }

    /// <summary>
    /// 流式对话生成
    /// </summary>
    public async IAsyncEnumerable<string> ChatAsync(
        string prompt,
        LlmInferenceParams? inferenceParams = null)
    {
        if (!_isLoaded || _session == null || _context == null)
        {
            throw new InvalidOperationException("模型未加载，请先调用 LoadModelAsync");
        }

        var options = inferenceParams ?? new LlmInferenceParams();
        
        // 添加用户消息到历史
        _history.Add(new ChatHistory.Message(AuthorRole.User, prompt));

        // 构建完整提示词（包含历史）
        var fullPrompt = BuildPromptFromHistory();

        // 使用原始生成方式
        var inferenceParamsInternal = new InferenceParams
        {
            AntiPrompts = new List<string> { "User:", "Human:", "###" },
            MaxTokens = options.MaxTokens,
            SamplingPipeline = new DefaultSamplingPipeline
            {
                Temperature = options.Temperature,
                TopP = options.TopP,
                RepeatPenalty = options.RepeatPenalty
            }
        };

        // 流式生成回复 - 使用 ChatSession 生成
        var responseBuilder = new StringBuilder();
        
        // 使用最简单的生成方式：直接调用模型
        var tokens = Tokenize(fullPrompt);
        var generatedTokens = new List<int>();
        
        for (int i = 0; i < options.MaxTokens; i++)
        {
            // 使用 Native API 生成下一个 token
            var token = GenerateNextToken(tokens.Concat(generatedTokens).ToList(), inferenceParamsInternal);
            if (token < 0) break; // EOS
            
            generatedTokens.Add(token);
            var tokenText = Detokenize(new[] { token });
            responseBuilder.Append(tokenText);
            yield return tokenText;
            
            // 检查停止条件
            if (ShouldStop(tokenText, inferenceParamsInternal.AntiPrompts)) break;
        }

        // 将完整回复添加到历史
        var response = responseBuilder.ToString().Trim();
        _history.Add(new ChatHistory.Message(AuthorRole.Assistant, response));
    }

    /// <summary>
    /// 非流式对话生成（简单场景使用）
    /// </summary>
    public async Task<string> ChatSimpleAsync(
        string prompt,
        LlmInferenceParams? inferenceParams = null,
        CancellationToken ct = default)
    {
        var sb = new StringBuilder();
        await foreach (var token in ChatAsync(prompt, inferenceParams).WithCancellation(ct))
        {
            sb.Append(token);
        }
        return sb.ToString();
    }

    /// <summary>清除对话历史</summary>
    public void ClearHistory()
    {
        _history.Clear();
    }

    /// <summary>获取模型信息</summary>
    public string GetModelInfo()
    {
        if (_weights == null) return "未加载模型";
        
        return $"模型: {Path.GetFileName(CurrentConfig?.GgufRelativePath ?? "unknown")}\n上下文: {CurrentConfig?.ContextSize ?? 0}\nGPU 层: {CurrentConfig?.GpuLayerCount ?? 0}";
    }

    private string BuildPromptFromHistory()
    {
        var sb = new StringBuilder();
        foreach (var msg in _history)
        {
            var role = msg.AuthorRole == AuthorRole.User ? "User" : "Assistant";
            sb.AppendLine($"{role}: {msg.Content}");
        }
        sb.Append("Assistant:");
        return sb.ToString();
    }

    private List<int> Tokenize(string text)
    {
        if (_context == null) return new List<int>();
        return _context.Tokenize(text, addBos: true).ToList();
    }

    private string Detokenize(IEnumerable<int> tokens)
    {
        if (_context == null) return "";
        return _context.DeTokenize(tokens.ToArray());
    }

    private int GenerateNextToken(List<int> inputTokens, InferenceParams inferenceParams)
    {
        if (_context == null || _weights == null) return -1;
        
        // 使用 LLamaContext 的评估和采样功能
        _context.Eval(inputTokens.ToArray());
        
        // 获取采样结果
        var token = _context.Sample(inferenceParams.SamplingPipeline);
        
        // 检查 EOS
        if (token == _weights.NativeHandle.Tokens.EOS) return -1;
        
        return token;
    }

    private bool ShouldStop(string generatedText, List<string> antiPrompts)
    {
        foreach (var antiPrompt in antiPrompts)
        {
            if (generatedText.Contains(antiPrompt, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public void Dispose()
    {
        UnloadModel();
    }
}

/// <summary>
/// LLM 推理参数
/// </summary>
public sealed class LlmInferenceParams
{
    /// <summary>最大生成 token 数</summary>
    public int MaxTokens { get; set; } = 2048;

    /// <summary>温度（创造性，0.0-2.0，默认 0.7）</summary>
    public float Temperature { get; set; } = 0.7f;

    /// <summary>Top-P 采样（默认 0.9）</summary>
    public float TopP { get; set; } = 0.9f;

    /// <summary>重复惩罚（默认 1.1）</summary>
    public float RepeatPenalty { get; set; } = 1.1f;

    /// <summary>系统提示词（角色设定）</summary>
    public string? SystemPrompt { get; set; }
}
