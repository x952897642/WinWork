namespace OCRTools.Ai.BgRemoval;

/// <summary>抠图模型统一接口。</summary>
public interface IBgRemovalRunner
{
    /// <summary>对单张图片执行抠图，返回 RGBA PNG 字节数组（背景透明）。</summary>
    byte[] RemoveBackground(ReadOnlySpan<byte> imageBytes);
}
