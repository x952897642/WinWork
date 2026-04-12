using Microsoft.ML.OnnxRuntime.Tensors;

namespace OCRTools.Ai.Layout;

/// <summary>
/// PicoDet 风格后处理，与 RapidLayout <c>PPPostProcess</c> 对齐；
/// 针对 layout_cdla.onnx 已 flatten 的输出 [1,N,num_classes] / [1,N,4*(reg_max+1)]。
/// </summary>
public sealed class PpPicoDetPostProcessor
{
    private static readonly int[] Strides = [8, 16, 32, 64];

    private readonly string[] _labels;
    private readonly float _confThres;
    private readonly float _iouThres;
    private const int NmsTopK = 1000;
    private const int KeepTopK = 100;

    public PpPicoDetPostProcessor(string[] labels, float confThres = 0.4f, float iouThres = 0.5f)
    {
        _labels = labels;
        _confThres = confThres;
        _iouThres = iouThres;
    }

    public (List<float[]> Boxes, List<float> Scores, List<string> ClassNames) Run(
        int originHeight,
        int originWidth,
        int inputHeight,
        int inputWidth,
        IReadOnlyList<DenseTensor<float>> scoreTensors,
        IReadOnlyList<DenseTensor<float>> boxTensors)
    {
        if (scoreTensors.Count != boxTensors.Count || scoreTensors.Count != Strides.Length)
        {
            throw new ArgumentException("需要 4 组 score/box 输出（stride 8/16/32/64）。");
        }

        var regMax = boxTensors[0].Dimensions[2] / 4 - 1;
        var regCount = regMax + 1;

        var imScaleY = inputHeight / (float)originHeight;
        var imScaleX = inputWidth / (float)originWidth;

        var decodeBoxesPerStride = new List<float[]>();
        var scoresPerStride = new List<float[]>();

        for (var si = 0; si < Strides.Length; si++)
        {
            var stride = Strides[si];
            var scoreT = scoreTensors[si];
            var boxT = boxTensors[si];
            var n = scoreT.Dimensions[1];
            var numClass = scoreT.Dimensions[2];
            // 与 PicoDet / 本 ONNX 一致：特征图尺寸按输入对齐 stride 向上取整（如 800/64→13、608/64→10），
            // 不能用整除 floor，否则 stride=64 会得到 12×9=108，与模型输出 N=130 不一致。
            var fmH = (inputHeight + stride - 1) / stride;
            var fmW = (inputWidth + stride - 1) / stride;
            if (fmH * fmW != n)
            {
                throw new InvalidOperationException($"锚点数量不匹配 stride={stride}: {fmH}*{fmW}!={n}");
            }

            if (boxT.Dimensions[1] != n || boxT.Dimensions[2] != 4 * regCount)
            {
                throw new InvalidOperationException("box 张量形状与 score 不一致。");
            }

            var centerCol = new float[n];
            var centerRow = new float[n];
            for (var hh = 0; hh < fmH; hh++)
            {
                for (var ww = 0; ww < fmW; ww++)
                {
                    var idx = hh * fmW + ww;
                    centerCol[idx] = (ww + 0.5f) * stride;
                    centerRow[idx] = (hh + 0.5f) * stride;
                }
            }

            var boxFlat = new float[n * 4 * regCount];
            for (var i = 0; i < n; i++)
            {
                for (var k = 0; k < 4 * regCount; k++)
                {
                    boxFlat[i * (4 * regCount) + k] = boxT[0, i, k];
                }
            }

            var boxDist = new float[n * 4];
            for (var edge = 0; edge < n * 4; edge++)
            {
                var rowOffset = edge * regCount;
                SoftmaxRow(boxFlat.AsSpan(rowOffset, regCount), boxDist.AsSpan(edge, 1), regCount, stride);
            }

            var decodeBox = new float[n * 4];
            for (var i = 0; i < n; i++)
            {
                var cx = centerCol[i];
                var cy = centerRow[i];
                var d0 = boxDist[i * 4];
                var d1 = boxDist[i * 4 + 1];
                var d2 = boxDist[i * 4 + 2];
                var d3 = boxDist[i * 4 + 3];
                decodeBox[i * 4] = cx - d0;
                decodeBox[i * 4 + 1] = cy - d1;
                decodeBox[i * 4 + 2] = cx + d2;
                decodeBox[i * 4 + 3] = cy + d3;
            }

            var scoreFlat = new float[n * numClass];
            for (var i = 0; i < n; i++)
            {
                for (var c = 0; c < numClass; c++)
                {
                    scoreFlat[i * numClass + c] = scoreT[0, i, c];
                }
            }

            var order = Enumerable.Range(0, n)
                .OrderByDescending(i =>
                {
                    var row = i * numClass;
                    var max = scoreFlat[row];
                    for (var c = 1; c < numClass; c++)
                    {
                        if (scoreFlat[row + c] > max)
                        {
                            max = scoreFlat[row + c];
                        }
                    }

                    return max;
                })
                .Take(NmsTopK)
                .ToArray();

            var keptDecode = new float[order.Length * 4];
            var keptScore = new float[order.Length * numClass];
            for (var k = 0; k < order.Length; k++)
            {
                var i = order[k];
                Array.Copy(decodeBox, i * 4, keptDecode, k * 4, 4);
                Array.Copy(scoreFlat, i * numClass, keptScore, k * numClass, numClass);
            }

            decodeBoxesPerStride.Add(keptDecode);
            scoresPerStride.Add(keptScore);
        }

        var total = decodeBoxesPerStride.Sum(b => b.Length / 4);
        var bboxes = new float[total * 4];
        var confidences = new float[total * _labels.Length];
        var off = 0;
        for (var si = 0; si < Strides.Length; si++)
        {
            var db = decodeBoxesPerStride[si];
            var sc = scoresPerStride[si];
            var count = db.Length / 4;
            var nc = sc.Length / count;
            Array.Copy(db, 0, bboxes, off * 4, db.Length);
            Array.Copy(sc, 0, confidences, off * nc, sc.Length);
            off += count;
        }

        var numClassFinal = _labels.Length;
        var pickedBoxProbs = new List<float[]>();
        var pickedLabels = new List<int>();

        for (var classIndex = 0; classIndex < numClassFinal; classIndex++)
        {
            var indices = new List<int>();
            for (var i = 0; i < total; i++)
            {
                if (confidences[i * numClassFinal + classIndex] > _confThres)
                {
                    indices.Add(i);
                }
            }

            if (indices.Count == 0)
            {
                continue;
            }

            var boxScores = new float[indices.Count * 5];
            for (var j = 0; j < indices.Count; j++)
            {
                var i = indices[j];
                boxScores[j * 5] = bboxes[i * 4];
                boxScores[j * 5 + 1] = bboxes[i * 4 + 1];
                boxScores[j * 5 + 2] = bboxes[i * 4 + 2];
                boxScores[j * 5 + 3] = bboxes[i * 4 + 3];
                boxScores[j * 5 + 4] = confidences[i * numClassFinal + classIndex];
            }

            var nms = HardNms(boxScores, _iouThres, KeepTopK);
            foreach (var row in nms)
            {
                pickedBoxProbs.Add(row);
                pickedLabels.Add(classIndex);
            }
        }

        if (pickedBoxProbs.Count == 0)
        {
            return ([], [], []);
        }

        var merged = pickedBoxProbs.ToArray();
        WarpBoxesInPlace(merged, originWidth, originHeight);
        for (var i = 0; i < merged.Length; i++)
        {
            merged[i][0] /= imScaleX;
            merged[i][1] /= imScaleY;
            merged[i][2] /= imScaleX;
            merged[i][3] /= imScaleY;
        }

        var outBoxes = new List<float[]>();
        var outScores = new List<float>();
        var outNames = new List<string>();
        for (var i = 0; i < merged.Length; i++)
        {
            var cls = pickedLabels[i];
            outBoxes.Add([merged[i][0], merged[i][1], merged[i][2], merged[i][3]]);
            outScores.Add(merged[i][4]);
            outNames.Add(_labels[cls]);
        }

        return (outBoxes, outScores, outNames);
    }

    private static void SoftmaxRow(ReadOnlySpan<float> logits, Span<float> destSingle, int regCount, float stride)
    {
        var max = logits[0];
        for (var i = 1; i < regCount; i++)
        {
            if (logits[i] > max)
            {
                max = logits[i];
            }
        }

        var sum = 0f;
        var exp = new float[regCount];
        for (var i = 0; i < regCount; i++)
        {
            exp[i] = MathF.Exp(logits[i] - max);
            sum += exp[i];
        }

        var acc = 0f;
        for (var i = 0; i < regCount; i++)
        {
            var p = exp[i] / sum;
            acc += p * i;
        }

        destSingle[0] = acc * stride;
    }

    private static void WarpBoxesInPlace(float[][] boxes, int width, int height)
    {
        foreach (var b in boxes)
        {
            var x1 = b[0];
            var y1 = b[1];
            var x2 = b[2];
            var y2 = b[3];
            var xs = new[] { x1, x2, x1, x2 };
            var ys = new[] { y1, y2, y2, y1 };
            var nx1 = Math.Clamp(xs.Min(), 0, width);
            var ny1 = Math.Clamp(ys.Min(), 0, height);
            var nx2 = Math.Clamp(xs.Max(), 0, width);
            var ny2 = Math.Clamp(ys.Max(), 0, height);
            b[0] = nx1;
            b[1] = ny1;
            b[2] = nx2;
            b[3] = ny2;
        }
    }

    private static float[][] HardNms(float[] boxScores, float iouThres, int topK)
    {
        var n = boxScores.Length / 5;
        var order = Enumerable.Range(0, n).OrderBy(i => boxScores[i * 5 + 4]).ToArray();
        var candidateSize = Math.Min(200, n);
        var start = Math.Max(0, order.Length - candidateSize);
        var indexes = order.Skip(start).ToList();

        var picked = new List<float[]>();
        while (indexes.Count > 0)
        {
            var current = indexes[^1];
            var curBox = new[]
            {
                boxScores[current * 5],
                boxScores[current * 5 + 1],
                boxScores[current * 5 + 2],
                boxScores[current * 5 + 3],
                boxScores[current * 5 + 4],
            };
            picked.Add(curBox);
            if ((topK > 0 && picked.Count == topK) || indexes.Count == 1)
            {
                break;
            }

            indexes.RemoveAt(indexes.Count - 1);
            if (indexes.Count == 0)
            {
                break;
            }

            var rest = indexes.Where(idx =>
            {
                var other = new[]
                {
                    boxScores[idx * 5],
                    boxScores[idx * 5 + 1],
                    boxScores[idx * 5 + 2],
                    boxScores[idx * 5 + 3],
                };
                return IouOf(other, curBox) <= iouThres;
            }).ToList();
            indexes = rest;
        }

        return picked.ToArray();
    }

    private static float IouOf(ReadOnlySpan<float> box0, ReadOnlySpan<float> box1)
    {
        var xl = Math.Max(box0[0], box1[0]);
        var yl = Math.Max(box0[1], box1[1]);
        var xr = Math.Min(box0[2], box1[2]);
        var yr = Math.Min(box0[3], box1[3]);
        var interW = Math.Max(0f, xr - xl);
        var interH = Math.Max(0f, yr - yl);
        var inter = interW * interH;
        var a0 = Math.Max(0f, box0[2] - box0[0]) * Math.Max(0f, box0[3] - box0[1]);
        var a1 = Math.Max(0f, box1[2] - box1[0]) * Math.Max(0f, box1[3] - box1[1]);
        return inter / (a0 + a1 - inter + 1e-5f);
    }
}
