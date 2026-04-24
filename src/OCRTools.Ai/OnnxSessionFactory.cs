using Microsoft.ML.OnnxRuntime;

namespace OCRTools.Ai;

public static class OnnxSessionFactory
{
    public static InferenceSession CreateSession(string modelPath, AiExecutionPreference preference)
    {
        if (preference == AiExecutionPreference.CpuOnly)
        {
            var cpuOpts = new SessionOptions();
            cpuOpts.GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL;
            cpuOpts.IntraOpNumThreads      = Environment.ProcessorCount;
            cpuOpts.EnableMemoryPattern    = true;
            return new InferenceSession(modelPath, cpuOpts);
        }

        try
        {
            var opts = new SessionOptions();
            opts.GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL;
            opts.EnableMemoryPattern    = true;
            opts.AppendExecutionProvider_DML(0);
            return new InferenceSession(modelPath, opts);
        }
        catch
        {
            var fallbackOpts = new SessionOptions();
            fallbackOpts.GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL;
            fallbackOpts.IntraOpNumThreads      = Environment.ProcessorCount;
            fallbackOpts.EnableMemoryPattern    = true;
            return new InferenceSession(modelPath, fallbackOpts);
        }
    }
}
