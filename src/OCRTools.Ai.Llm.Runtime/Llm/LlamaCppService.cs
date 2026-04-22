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
    private InteractiveExecutor? _executor;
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

            _executor = new InteractiveExecutor(_context);

            _isLoaded = true;
            CurrentConfig = config;
        }, ct);
    }

    /// <summary>卸载模型释放资源</summary>
    public void UnloadModel()
    {
        lock (_lock)
        {
            _executor = null;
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
        if (!_isLoaded || _executor == null)
        {
            throw new InvalidOperationException("模型未加载，请先调用 LoadModelAsync");
        }

        var options = inferenceParams ?? new LlmInferenceParams();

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

        // 使用 LLamaSharp 的 InteractiveExecutor 流式输出，避免自维护 token/采样 API 变更风险
        await foreach (var chunk in _executor.InferAsync(prompt, inferenceParamsInternal))
        {
            if (!string.IsNullOrEmpty(chunk))
            {
                yield return chunk;
            }
        }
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
        // 当前简化实现依赖 ChatSession 内部历史；如需“清空上下文”，建议卸载并重载模型/会话
    }

    /// <summary>获取模型信息</summary>
    public string GetModelInfo()
    {
        if (_weights == null) return "未加载模型";

        return $"模型: {Path.GetFileName(CurrentConfig?.GgufRelativePath ?? "unknown")}\n上下文: {CurrentConfig?.ContextSize ?? 0}\nGPU 层: {CurrentConfig?.GpuLayerCount ?? 0}";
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

