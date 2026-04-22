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
    private bool _cpuFallbackActive;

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

        // 大图分块处理
        var effectiveTileSize = RealEsrganPreprocessor.DefaultTileSize;
        var tiles = RealEsrganPreprocessor.SplitTiles(src, effectiveTileSize);
        var tileResults = new List<(Image<Rgb24> TileResult, int SrcX, int SrcY, int SrcW, int SrcH)>();

        foreach (var (tile, srcX, srcY, srcW, srcH) in tiles)
        {
            using var t = tile;
            var inputTensor = RealEsrganPreprocessor.BuildTileTensor(t);
            var tileResult = RunTile(inputTensor);
            tileResults.Add((tileResult, srcX, srcY, srcW, srcH));
        }

        if (tileResults.Count == 1)
        {
            var (single, _, _, _, _) = tileResults[0];
            return single;
        }

        return RealEsrganPostprocessor.MergeTiles(tileResults, src.Width, src.Height, Scale);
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

    private Image<Rgb24> RunTile(DenseTensor<float> inputTensor)
    {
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
                    _session = new InferenceSession(_modelPath);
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
        for (var y = 0; y < src.Height; y++)
        for (var x = 0; x < src.Width; x++)
            alpha[x, y] = new L8(src[x, y].A);

        alpha.Mutate(op => op.Resize(targetW, targetH, LanczosResampler.Lanczos3));
        return alpha;
    }

    private static Image<Rgba32> MergeAlpha(Image<Rgb24> rgb, Image<L8> alpha)
    {
        var result = new Image<Rgba32>(rgb.Width, rgb.Height);
        for (var y = 0; y < rgb.Height; y++)
        for (var x = 0; x < rgb.Width; x++)
        {
            var p = rgb[x, y];
            result[x, y] = new Rgba32(p.R, p.G, p.B, alpha[x, y].PackedValue);
        }
        return result;
    }

    public void Dispose()
    {
        lock (_sessionLock)
        {
            _session.Dispose();
        }
    }
}
