using Microsoft.ML.OnnxRuntime;

namespace OCRTools.Ai;

public static class OnnxSessionFactory
{
    /// <summary>
    /// 磁盘缓存优化后的模型图，避免每次冷启动重复做图优化（对大模型如 BiRefNet 效果明显）。
    /// </summary>
    private static readonly string OptCacheDir =
        Path.Combine(Path.GetTempPath(), "ort_opt_cache");

    public static InferenceSession CreateSession(string modelPath, AiExecutionPreference preference)
    {
        if (preference == AiExecutionPreference.CpuOnly)
        {
            return new InferenceSession(modelPath, BuildCpuOptions(modelPath));
        }

        try
        {
            var opts = new SessionOptions();
            opts.GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL;
            opts.EnableMemoryPattern    = true;
            opts.ExecutionMode          = ExecutionMode.ORT_PARALLEL;
            opts.InterOpNumThreads      = Environment.ProcessorCount;
            ApplyOptCache(opts, modelPath, "dml");
            opts.AppendExecutionProvider_DML(0);
            return new InferenceSession(modelPath, opts);
        }
        catch
        {
            return new InferenceSession(modelPath, BuildCpuOptions(modelPath));
        }
    }

    private static SessionOptions BuildCpuOptions(string modelPath)
    {
        var opts = new SessionOptions();
        opts.GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL;
        opts.IntraOpNumThreads      = Environment.ProcessorCount;
        opts.InterOpNumThreads      = Environment.ProcessorCount;
        opts.ExecutionMode          = ExecutionMode.ORT_PARALLEL;
        opts.EnableMemoryPattern    = true;
        ApplyOptCache(opts, modelPath, "cpu");
        return opts;
    }

    /// <summary>
    /// 将图优化结果缓存到磁盘。key 由模型文件名 + provider 标识组成，
    /// 避免 DML / CPU 两种优化结果互相覆盖。
    /// </summary>
    private static void ApplyOptCache(SessionOptions opts, string modelPath, string providerTag)
    {
        try
        {
            Directory.CreateDirectory(OptCacheDir);
            var modelName = Path.GetFileNameWithoutExtension(modelPath);
            var cachePath = Path.Combine(OptCacheDir, $"{modelName}_{providerTag}_opt.onnx");
            opts.OptimizedModelFilePath = cachePath;
        }
        catch
        {
            // 缓存目录创建失败时静默跳过，不影响正常推理
        }
    }
}
