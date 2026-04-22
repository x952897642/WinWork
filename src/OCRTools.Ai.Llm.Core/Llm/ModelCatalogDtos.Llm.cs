using System.Text.Json.Serialization;

namespace OCRTools.Ai.Llm;

/// <summary>
/// LLM 模型特定配置扩展
/// </summary>
public sealed class LlmModelConfig
{
    /// <summary>GGUF 文件在模型目录中的相对路径</summary>
    [JsonPropertyName("ggufRelativePath")]
    public string GgufRelativePath { get; set; } = "";

    /// <summary>模型大小（GB），用于显示和硬件检测</summary>
    [JsonPropertyName("modelSizeGb")]
    public double ModelSizeGb { get; set; }

    /// <summary>运行所需最小内存（GB）</summary>
    [JsonPropertyName("minMemoryGb")]
    public double MinMemoryGb { get; set; }

    /// <summary>推荐内存（GB）以获得良好体验</summary>
    [JsonPropertyName("recommendedMemoryGb")]
    public double RecommendedMemoryGb { get; set; }

    /// <summary>上下文长度（默认 4096）</summary>
    [JsonPropertyName("contextSize")]
    public int ContextSize { get; set; } = 4096;

    /// <summary>GPU 层数（0=纯CPU，-1=自动）</summary>
    [JsonPropertyName("gpuLayerCount")]
    public int GpuLayerCount { get; set; } = -1;

    /// <summary>模型系列标识（qwen/gemma/llama等）</summary>
    [JsonPropertyName("modelFamily")]
    public string ModelFamily { get; set; } = "";

    /// <summary>模型描述/推荐语</summary>
    [JsonPropertyName("description")]
    public string Description { get; set; } = "";

    /// <summary>
    /// 面向用户的模式（不暴露具体模型名）。
    /// 允许值：compatible / speed / smart（留空表示由逻辑推断）
    /// </summary>
    [JsonPropertyName("userMode")]
    public string UserMode { get; set; } = "";

    /// <summary>是否要求 CPU 支持 AVX2（不满足则视为不支持）。</summary>
    [JsonPropertyName("requiresAvx2")]
    public bool RequiresAvx2 { get; set; }

    /// <summary>最低逻辑核心数（不满足则视为不支持）。</summary>
    [JsonPropertyName("minLogicalCores")]
    public int MinLogicalCores { get; set; }

    /// <summary>推荐逻辑核心数（不满足则提示“可能较慢”，但不禁用）。</summary>
    [JsonPropertyName("recommendedLogicalCores")]
    public int RecommendedLogicalCores { get; set; }
}

/// <summary>
/// 系统硬件信息与模型兼容性评估
/// </summary>
public sealed class SystemHardwareInfo
{
    /// <summary>总物理内存（GB）</summary>
    public double TotalMemoryGb { get; set; }

    /// <summary>是否支持 GPU 加速</summary>
    public bool HasGpu { get; set; }

    /// <summary>GPU 显存（GB），无 GPU 时为 0</summary>
    public double GpuMemoryGb { get; set; }

    /// <summary>系统区域设置（用于推荐模型）</summary>
    public string SystemLocale { get; set; } = "en-US";

    /// <summary>逻辑核心数（线程数）。</summary>
    public int LogicalCoreCount { get; set; }

    /// <summary>CPU 是否支持 AVX2。</summary>
    public bool HasAvx2 { get; set; }

    /// <summary>是否为中文系统</summary>
    public bool IsChineseSystem => SystemLocale.StartsWith("zh", StringComparison.OrdinalIgnoreCase);

    /// <summary>获取硬件摘要文本</summary>
    public string GetSummary()
    {
        var gpuInfo = HasGpu ? $" | GPU: {(GpuMemoryGb > 0 ? $"{GpuMemoryGb:F1}GB" : "可用")}" : "";
        return $"内存: {TotalMemoryGb:F1}GB{gpuInfo}";
    }

    /// <summary>检测是否可以运行指定 LLM 模型</summary>
    public bool CanRunLlm(LlmModelConfig config)
    {
        // 简单估算：模型大小 * 1.3 为运行时内存需求
        var requiredMemory = config.ModelSizeGb * 1.3;
        return TotalMemoryGb >= requiredMemory;
    }

    /// <summary>检测系统硬件</summary>
    public static SystemHardwareInfo Detect()
    {
        var info = new SystemHardwareInfo
        {
            TotalMemoryGb = GetTotalMemoryGb(),
            SystemLocale = System.Globalization.CultureInfo.CurrentCulture.Name,
            LogicalCoreCount = Math.Max(1, Environment.ProcessorCount),
            HasAvx2 = System.Runtime.Intrinsics.X86.Avx2.IsSupported
        };

        // 简单检测 GPU（通过检查是否有 CUDA 或 DirectML 环境）
        try
        {
            // 这里可以扩展为实际检测 CUDA 或 DirectML
            info.HasGpu = false; // 默认保守设置
            info.GpuMemoryGb = 0;
        }
        catch
        {
            info.HasGpu = false;
        }

        return info;
    }

    private static double GetTotalMemoryGb()
    {
        // 读取物理内存：不要用 GC.GetGCMemoryInfo()（那是进程可用内存估计，不等于物理内存）
        if (GlobalMemoryStatusEx(out var status))
        {
            return status.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
        }

        // 回退：保守假设
        return 8;
    }

    private static bool GlobalMemoryStatusEx(out MemoryStatusEx status)
    {
        status = new MemoryStatusEx();
        status.dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MemoryStatusEx>();
        return PInvokeGlobalMemoryStatusEx(ref status);
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "GlobalMemoryStatusEx", SetLastError = true)]
    private static extern bool PInvokeGlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);
}

/// <summary>
/// LLM 模型推荐结果
/// </summary>
public sealed class LlmRecommendation
{
    /// <summary>推荐的模型 ID</summary>
    public string RecommendedModelId { get; set; } = "";

    /// <summary>推荐原因说明</summary>
    public string Reason { get; set; } = "";

    /// <summary>硬件是否满足推荐模型要求</summary>
    public bool IsHardwareSufficient { get; set; }

    /// <summary>备选模型 ID（如果主推荐不满足）</summary>
    public string? AlternativeModelId { get; set; }
}

