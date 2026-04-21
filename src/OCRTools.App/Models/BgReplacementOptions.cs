namespace OCRTools_App.Models;

/// <summary>背景替换类型</summary>
public enum BgReplacementType
{
    Transparent = 0,
    SolidColor = 1,
    BlurOriginal = 2,
    CustomImage = 3,
    Gradient = 4,
}

/// <summary>渐变方向</summary>
public enum GradientDirection
{
    TopToBottom,
    LeftToRight,
    TopLeftToBottomRight,
}

/// <summary>简单的 ARGB 颜色结构</summary>
public readonly struct ColorArgb
{
    public readonly byte A;
    public readonly byte R;
    public readonly byte G;
    public readonly byte B;

    public ColorArgb(byte a, byte r, byte g, byte b)
    {
        A = a; R = r; G = g; B = b;
    }

    public static ColorArgb FromArgb(byte a, byte r, byte g, byte b) => new(a, r, g, b);
    public static ColorArgb FromRgb(byte r, byte g, byte b) => new(255, r, g, b);

    public static readonly ColorArgb White = new(255, 255, 255, 255);
    public static readonly ColorArgb Black = new(255, 0, 0, 0);
}

/// <summary>UI层使用的背景替换选项</summary>
public sealed class BgReplacementOptions : System.ComponentModel.INotifyPropertyChanged
{
    private BgReplacementType _type = BgReplacementType.Transparent;
    private ColorArgb _solidColor = ColorArgb.White;
    private ColorArgb _gradientStart = ColorArgb.FromArgb(255, 100, 149, 237);
    private ColorArgb _gradientEnd = ColorArgb.FromArgb(255, 25, 25, 112);
    private GradientDirection _gradientDirection = GradientDirection.TopToBottom;
    private float _blurSigma = 15f;
    private string? _customImagePath;

    public BgReplacementType Type
    {
        get => _type;
        set { _type = value; OnPropertyChanged(); }
    }

    public ColorArgb SolidColor
    {
        get => _solidColor;
        set { _solidColor = value; OnPropertyChanged(); }
    }

    public ColorArgb GradientStart
    {
        get => _gradientStart;
        set { _gradientStart = value; OnPropertyChanged(); }
    }

    public ColorArgb GradientEnd
    {
        get => _gradientEnd;
        set { _gradientEnd = value; OnPropertyChanged(); }
    }

    public GradientDirection GradientDirection
    {
        get => _gradientDirection;
        set { _gradientDirection = value; OnPropertyChanged(); }
    }

    public float BlurSigma
    {
        get => _blurSigma;
        set { _blurSigma = value; OnPropertyChanged(); }
    }

    public string? CustomImagePath
    {
        get => _customImagePath;
        set { _customImagePath = value; OnPropertyChanged(); }
    }

    // 转换为 AI 层的选项
    public OCRTools.Ai.BgRemoval.BgReplacementOptions ToAiOptions()
    {
        return new OCRTools.Ai.BgRemoval.BgReplacementOptions
        {
            Type = (OCRTools.Ai.BgRemoval.BgReplacementType)Type,
            SolidColor = ConvertColor(SolidColor),
            GradientStart = ConvertColor(GradientStart),
            GradientEnd = ConvertColor(GradientEnd),
            GradientDirection = (OCRTools.Ai.BgRemoval.GradientDirection)GradientDirection,
            BlurSigma = BlurSigma,
            CustomImagePath = CustomImagePath,
        };
    }

    private static SixLabors.ImageSharp.Color ConvertColor(ColorArgb color)
    {
        return SixLabors.ImageSharp.Color.FromRgba(color.R, color.G, color.B, color.A);
    }

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([System.Runtime.CompilerServices.CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name));

    // 预设选项
    public static BgReplacementOptions Transparent => new() { Type = BgReplacementType.Transparent };
    public static BgReplacementOptions White => new() { Type = BgReplacementType.SolidColor, SolidColor = ColorArgb.White };
    public static BgReplacementOptions Black => new() { Type = BgReplacementType.SolidColor, SolidColor = ColorArgb.Black };
    public static BgReplacementOptions Blue => new() { Type = BgReplacementType.SolidColor, SolidColor = ColorArgb.FromRgb(59, 130, 246) };
    public static BgReplacementOptions Red => new() { Type = BgReplacementType.SolidColor, SolidColor = ColorArgb.FromRgb(239, 68, 68) };
    public static BgReplacementOptions Green => new() { Type = BgReplacementType.SolidColor, SolidColor = ColorArgb.FromRgb(34, 197, 94) };
    public static BgReplacementOptions Gray => new() { Type = BgReplacementType.SolidColor, SolidColor = ColorArgb.FromRgb(156, 163, 175) };
    public static BgReplacementOptions Blur => new() { Type = BgReplacementType.BlurOriginal, BlurSigma = 15f };
}
