namespace OCRTools.ImageSmartPreprocess.Planning;

/// <summary>
/// 由规则/规划器填充的处理计划；执行器按固定顺序消费布尔标志。
/// </summary>
public sealed class SmartPreprocessPlan
{
    public bool Brighten { get; set; }
    public byte BrightenDelta { get; set; }

    public bool HistogramStretch { get; set; }
    public float StretchLowPercentile { get; set; } = 2f;
    public float StretchHighPercentile { get; set; } = 98f;

    public bool LightSharpen { get; set; }
    public float SharpenSigma { get; set; } = 0.65f;

    public bool BinarizeOtsu { get; set; }

    /// <summary>供 UI/日志展示的策略轨迹。</summary>
    public List<string> Trace { get; } = new();

    public void AddTrace(string line) => Trace.Add(line);
}
