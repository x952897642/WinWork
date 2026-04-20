using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using System.Text;

namespace OCRTools.Rag;

/// <summary>
/// 使用 MiniLM-L12-v2 ONNX 模型生成文本 embedding。
/// 输出 384 维 float32 向量，已做 L2 归一化。
/// </summary>
public sealed class EmbeddingService : IDisposable
{
    private readonly InferenceSession _session;
    private readonly BertTokenizer _tokenizer;
    private const int MaxTokens = 512;
    public const int Dimensions = 384;

    public EmbeddingService(string modelPath, string vocabPath)
    {
        var opts = new SessionOptions();
        opts.GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL;
        // MiniLM embedding inference runs on CPU only.
        // The DirectML package registers a DML provider automatically, but DML is not
        // needed here and causes "Unknown provider type: dml" on some systems.
        opts.AppendExecutionProvider_CPU();
        _session = new InferenceSession(modelPath, opts);
        _tokenizer = new BertTokenizer(vocabPath);
    }

    /// <summary>对单段文本生成 embedding 向量（384 维，L2 归一化）。</summary>
    public float[] Embed(string text)
    {
        var (inputIds, attentionMask, tokenTypeIds) = _tokenizer.Tokenize(text, MaxTokens);
        int seqLen = inputIds.Length;

        var inputIdsTensor = new DenseTensor<long>(inputIds, [1, seqLen]);
        var attentionMaskTensor = new DenseTensor<long>(attentionMask, [1, seqLen]);
        var tokenTypeIdsTensor = new DenseTensor<long>(tokenTypeIds, [1, seqLen]);

        var inputs = new List<NamedOnnxValue>
        {
            NamedOnnxValue.CreateFromTensor("input_ids", inputIdsTensor),
            NamedOnnxValue.CreateFromTensor("attention_mask", attentionMaskTensor),
            NamedOnnxValue.CreateFromTensor("token_type_ids", tokenTypeIdsTensor),
        };

        using var results = _session.Run(inputs);
        // last_hidden_state: [1, seqLen, 384] — mean pool over token dim
        var lastHidden = results.First(r => r.Name == "last_hidden_state")
                                .AsEnumerable<float>().ToArray();

        return MeanPoolAndNormalize(lastHidden, attentionMask, seqLen, Dimensions);
    }

    private static float[] MeanPoolAndNormalize(float[] hidden, long[] attentionMask, int seqLen, int dims)
    {
        var pooled = new float[dims];
        long validTokens = 0;
        for (int t = 0; t < seqLen; t++)
        {
            if (attentionMask[t] == 0) continue;
            validTokens++;
            for (int d = 0; d < dims; d++)
                pooled[d] += hidden[t * dims + d];
        }

        if (validTokens == 0) validTokens = 1;

        float norm = 0f;
        for (int d = 0; d < dims; d++)
        {
            pooled[d] /= validTokens;
            norm += pooled[d] * pooled[d];
        }

        norm = MathF.Sqrt(norm);
        if (norm > 1e-9f)
        {
            for (int d = 0; d < dims; d++)
                pooled[d] /= norm;
        }

        return pooled;
    }

    public void Dispose() => _session.Dispose();
}
