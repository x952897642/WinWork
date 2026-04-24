using System.Collections.Concurrent;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using SixLabors.ImageSharp.Processing.Processors.Transforms;

namespace OCRTools.Ai.Enhancement;

/// <summary>
/// RealESRGAN x2 超分辨率增强器。
/// 输入：任意尺寸 PNG/JPG（含 Alpha 通道），输出：2x 放大后的 PNG。
/// 自动读取模型元数据，适配固定尺寸或动态尺寸输入，大图自动分块处理。
/// </summary>
public sealed class RealEsrganRunner : IImageEnhancer, IDisposable
{
    public const int Scale = 2;

    private readonly object _sessionLock = new();
    private readonly string _modelPath;
    private readonly AiExecutionPreference _preference;
    private InferenceSession _session;
    private volatile bool _cpuFallbackActive;

    // Session 池（用于大图并行分块推理）
    private ConcurrentQueue<InferenceSession>? _sessionPool;
    private int _poolSize;

    // 从模型元数据读取的实际节点名和输入尺寸
    private readonly string _inputName;
    private readonly string _outputName;
    private readonly int _tileSize; // 固定尺寸模型的 tile 大小，-1 表示动态

    public RealEsrganRunner(string modelPath, AiExecutionPreference preference)
    {
        _modelPath  = modelPath;
        _preference = preference;
        _session    = OnnxSessionFactory.CreateSession(modelPath, preference);

        // 读取模型实际输入输出节点名和尺寸
        var inputMeta  = _session.InputMetadata;
        var outputMeta = _session.OutputMetadata;

        _inputName  = inputMeta.Keys.First();
        _outputName = outputMeta.Keys.First();

        // 检查输入是否为固定尺寸
        var inputDims = inputMeta[_inputName].Dimensions;
        // inputDims: [N, C, H, W]，-1 或 0 表示动态，正数表示固定尺寸
        _tileSize = (inputDims.Length == 4 && inputDims[2] > 0 && inputDims[3] > 0)
            ? inputDims[2]  // 固定尺寸模型的 tile 大小
            : -1;           // -1 表示动态尺寸模型

        // 调试信息（如需要可查看）
        System.Diagnostics.Debug.WriteLine($"RealESRGAN 模型输入形状: [{string.Join(",", inputDims)}], TileSize={_tileSize}");
    }

    public byte[] Enhance(ReadOnlySpan<byte> imageBytes, ImageEnhanceOptions options)
    {
        // 加载原图，分离 Alpha 通道
        using var srcRgba = Image.Load<Rgba32>(imageBytes);
        var hasAlpha = HasMeaningfulAlpha(srcRgba);

        // 提取 RGB 通道做超分
        using var srcRgb = srcRgba.CloneAs<Rgb24>();

        // 超分处理
        using var upscaled = RunSuperResolution(srcRgb);

        // 如果有 Alpha 通道，将原始 Alpha 放大后合并回去
        Image<Rgba32> result;
        if (hasAlpha)
        {
            // 放大 Alpha 通道（双线性插值）
            using var alphaUpscaled = ExtractAndUpscaleAlpha(srcRgba, upscaled.Width, upscaled.Height);
            result = MergeAlpha(upscaled, alphaUpscaled);
        }
        else
        {
            result = upscaled.CloneAs<Rgba32>();
        }

        // 可选：在超分后再做参数化增强
        if (options.AutoEnhance || options.Brightness != 0 || options.Contrast != 0
            || options.Saturation != 0 || options.Sharpness != 1f)
        {
            var paramOpts = new ImageEnhanceOptions
            {
                AutoEnhance = options.AutoEnhance,
                Brightness  = options.Brightness,
                Contrast    = options.Contrast,
                Saturation  = options.Saturation,
                Sharpness   = options.Sharpness,
                AiSuperResolution = false,
            };
            ImageSharpEnhancer.Apply(result, paramOpts);
        }

        using var ms = new MemoryStream();
        result.SaveAsPng(ms, new PngEncoder { ColorType = PngColorType.RgbWithAlpha });
        result.Dispose();
        return ms.ToArray();
    }

    // 小图直接推理的像素阈值（宽*高），512*512 = 262144
    private const int MaxDirectPixels = 1024 * 1024;

    private Image<Rgb24> RunSuperResolution(Image<Rgb24> src)
    {
        // 固定尺寸模型（如 64x64）：整图 resize 到模型输入尺寸，推理一次，输出再放大回原始尺寸
        if (_tileSize > 0)
        {
            return RunFixedSizeModel(src);
        }

        // 动态尺寸模型：小图直接整张推理，大图分块处理
        var pixelCount = src.Width * src.Height;
        if (pixelCount <= MaxDirectPixels)
        {
            // 小图直接整张推理，避免分块开销和拼接伪影
            var inputTensor = RealEsrganPreprocessor.BuildTileTensor(src);
            return RunTile(inputTensor);
        }

        // 大图分块处理（并行推理）
        var effectiveTileSize = RealEsrganPreprocessor.DefaultTileSize;
        var tiles = RealEsrganPreprocessor.SplitTiles(src, effectiveTileSize);

        if (tiles.Count == 1)
        {
            using var t = tiles[0].Tile;
            var inputTensor = RealEsrganPreprocessor.BuildTileTensor(t);
            return RunTile(inputTensor);
        }

        return RunTilesParallel(tiles, src.Width, src.Height);
    }

    /// <summary>
    /// 固定尺寸模型的推理策略：
    /// 将原图 resize 到模型输入尺寸推理一次，得到 scale 倍输出，
    /// 再用高质量插值放大回目标尺寸（原图尺寸 * scale）。
    /// </summary>
    private Image<Rgb24> RunFixedSizeModel(Image<Rgb24> src)
    {
        var targetW = src.Width * Scale;
        var targetH = src.Height * Scale;

        // resize 到模型输入尺寸
        using var resized = src.Clone(op => op.Resize(_tileSize, _tileSize));
        var inputTensor = RealEsrganPreprocessor.BuildTileTensor(resized);

        // 推理一次
        using var inferResult = RunTile(inputTensor);

        // 放大到目标尺寸（Lanczos 高质量插值）
        var upscaled = inferResult.Clone(op => op.Resize(targetW, targetH, LanczosResampler.Lanczos3));
        return upscaled;
    }

    /// <summary>
    /// 并行推理多个分块（使用 Session 池）
    /// </summary>
    private Image<Rgb24> RunTilesParallel(
        List<(Image<Rgb24> Tile, int SrcX, int SrcY, int SrcW, int SrcH)> tiles,
        int originalWidth,
        int originalHeight)
    {
        EnsureSessionPool(tiles.Count);

        var tileResults = new (Image<Rgb24> TileResult, int SrcX, int SrcY, int SrcW, int SrcH)[tiles.Count];

        var parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = _poolSize
        };

        Parallel.ForEach(tiles.Select((t, i) => (t, i)), parallelOptions, item =>
        {
            var ((tile, srcX, srcY, srcW, srcH), index) = item;
            using var t = tile;

            // 从池中借出 Session（若池为空则临时创建，防止死锁）
            if (!_sessionPool!.TryDequeue(out var session))
                session = OnnxSessionFactory.CreateSession(_modelPath, _preference);

            try
            {
                var inputTensor = RealEsrganPreprocessor.BuildTileTensor(t);
                var inputs = new List<NamedOnnxValue>
                {
                    NamedOnnxValue.CreateFromTensor(_inputName, inputTensor),
                };

                using var outputs = session.Run(inputs, [_outputName]);
                var outTensor = outputs[0].AsTensor<float>() as DenseTensor<float>
                    ?? throw new InvalidOperationException("RealESRGAN 输出非 DenseTensor<float>。");
                tileResults[index] = (RealEsrganPostprocessor.TensorToImage(outTensor), srcX, srcY, srcW, srcH);
            }
            finally
            {
                _sessionPool.Enqueue(session);  // 归还
            }
        });

        return RealEsrganPostprocessor.MergeTiles(tileResults.ToList(), originalWidth, originalHeight, Scale);
    }

    /// <summary>
    /// 初始化 Session 池（懒加载）
    /// </summary>
    private void EnsureSessionPool(int tileCount)
    {
        if (_sessionPool is not null) return;

        lock (_sessionLock)
        {
            if (_sessionPool is not null) return;

            // 池大小：min(tile 数量, 处理器数 / 2, 硬上限 4)
            _poolSize = Math.Min(tileCount, Math.Max(1, Environment.ProcessorCount / 2));
            _poolSize = Math.Min(_poolSize, 4);

            // DirectML 模式不支持多实例并行，池大小设为 1
            if (_preference != AiExecutionPreference.CpuOnly && !_cpuFallbackActive)
                _poolSize = 1;

            _sessionPool = new ConcurrentQueue<InferenceSession>();
            for (var i = 0; i < _poolSize; i++)
            {
                var session = OnnxSessionFactory.CreateSession(_modelPath, _preference);
                _sessionPool.Enqueue(session);
            }
        }
    }

    private Image<Rgb24> RunTile(DenseTensor<float> inputTensor)    {
        lock (_sessionLock)
        {
            while (true)
            {
                var inputs = new List<NamedOnnxValue>
                {
                    NamedOnnxValue.CreateFromTensor(_inputName, inputTensor),
                };

                try
                {
                    using var outputs = _session.Run(inputs, [_outputName]);
                    var outTensor = outputs[0].AsTensor<float>() as DenseTensor<float>
                        ?? throw new InvalidOperationException("RealESRGAN 输出非 DenseTensor<float>。");
                    return RealEsrganPostprocessor.TensorToImage(outTensor);
                }
                catch (OnnxRuntimeException) when (!_cpuFallbackActive && _preference != AiExecutionPreference.CpuOnly)
                {
                    _cpuFallbackActive = true;
                    try { _session.Dispose(); } catch { }
                    _session = OnnxSessionFactory.CreateSession(_modelPath, AiExecutionPreference.CpuOnly);
                }
            }
        }
    }

    private static bool HasMeaningfulAlpha(Image<Rgba32> img)
    {
        // 快速采样检查是否有非全不透明像素
        var step = Math.Max(1, Math.Min(img.Width, img.Height) / 32);
        for (var y = 0; y < img.Height; y += step)
        for (var x = 0; x < img.Width; x += step)
        {
            if (img[x, y].A < 255) return true;
        }
        return false;
    }

    private static Image<L8> ExtractAndUpscaleAlpha(Image<Rgba32> src, int targetW, int targetH)
    {
        var alpha = new Image<L8>(src.Width, src.Height);
        src.ProcessPixelRows(alpha, (srcAccessor, alphaAccessor) =>
        {
            for (var y = 0; y < src.Height; y++)
            {
                var srcRow   = srcAccessor.GetRowSpan(y);
                var alphaRow = alphaAccessor.GetRowSpan(y);
                for (var x = 0; x < src.Width; x++)
                    alphaRow[x] = new L8(srcRow[x].A);
            }
        });
        alpha.Mutate(op => op.Resize(targetW, targetH, LanczosResampler.Lanczos3));
        return alpha;
    }

    private static Image<Rgba32> MergeAlpha(Image<Rgb24> rgb, Image<L8> alpha)
    {
        var result = new Image<Rgba32>(rgb.Width, rgb.Height);
        rgb.ProcessPixelRows(result, (rgbAccessor, resultAccessor) =>
        {
            for (var y = 0; y < rgb.Height; y++)
            {
                var rgbRow    = rgbAccessor.GetRowSpan(y);
                var resultRow = resultAccessor.GetRowSpan(y);
                for (var x = 0; x < rgb.Width; x++)
                {
                    var p = rgbRow[x];
                    resultRow[x] = new Rgba32(p.R, p.G, p.B, alpha[x, y].PackedValue);
                }
            }
        });
        return result;
    }

    public void Dispose()
    {
        lock (_sessionLock)
        {
            _session.Dispose();

            // 清理 Session 池
            if (_sessionPool is not null)
            {
                while (_sessionPool.TryDequeue(out var poolSession))
                {
                    try { poolSession.Dispose(); } catch { }
                }
            }
        }
    }
}
