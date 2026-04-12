using Microsoft.ML.OnnxRuntime;

namespace OCRTools.Ai;

public static class OnnxSessionFactory
{
    public static InferenceSession CreateSession(string modelPath, AiExecutionPreference preference)
    {
        if (preference == AiExecutionPreference.CpuOnly)
        {
            return new InferenceSession(modelPath);
        }

        try
        {
            var opts = new SessionOptions();
            opts.AppendExecutionProvider_DML(0);
            return new InferenceSession(modelPath, opts);
        }
        catch
        {
            return new InferenceSession(modelPath);
        }
    }
}
