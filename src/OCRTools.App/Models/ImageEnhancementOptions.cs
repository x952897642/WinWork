using System;

namespace OCRTools_App.Models;

/// <summary>图像增强类型</summary>
public enum EnhancementType
{
    None = 0,
    AutoEnhance = 1,
    Brightness = 2,
    Contrast = 3,
    Saturation = 4,
    Sharpness = 5,
    EdgeSmooth = 6,
}

/// <summary>图像增强选项</summary>
public sealed class ImageEnhancementOptions : System.ComponentModel.INotifyPropertyChanged
{
    private bool _autoEnhance;
    private float _brightness = 0f;    // -1.0 ~ 1.0
    private float _contrast = 0f;      // -1.0 ~ 1.0
    private float _saturation = 0f;    // -1.0 ~ 1.0
    private float _sharpness = 1f;     // 0.0 ~ 2.0 (1.0 = 原图)
    private bool _edgeAntiAlias = true;
    private float _featherRadius = 0f; // 0 ~ 10
    private bool _aiSuperResolution;   // AI 超分辨率

    public bool AutoEnhance
    {
        get => _autoEnhance;
        set { _autoEnhance = value; OnPropertyChanged(); }
    }

    public float Brightness
    {
        get => _brightness;
        set { _brightness = Math.Clamp(value, -1f, 1f); OnPropertyChanged(); }
    }

    public float Contrast
    {
        get => _contrast;
        set { _contrast = Math.Clamp(value, -1f, 1f); OnPropertyChanged(); }
    }

    public float Saturation
    {
        get => _saturation;
        set { _saturation = Math.Clamp(value, -1f, 1f); OnPropertyChanged(); }
    }

    public float Sharpness
    {
        get => _sharpness;
        set { _sharpness = Math.Clamp(value, 0f, 2f); OnPropertyChanged(); }
    }

    public bool EdgeAntiAlias
    {
        get => _edgeAntiAlias;
        set { _edgeAntiAlias = value; OnPropertyChanged(); }
    }

    public float FeatherRadius
    {
        get => _featherRadius;
        set { _featherRadius = Math.Clamp(value, 0f, 10f); OnPropertyChanged(); }
    }

    public bool AiSuperResolution
    {
        get => _aiSuperResolution;
        set { _aiSuperResolution = value; OnPropertyChanged(); }
    }

    /// <summary>是否有任何增强设置</summary>
    public bool HasEnhancement => AutoEnhance
        || AiSuperResolution
        || Brightness != 0
        || Contrast != 0
        || Saturation != 0
        || Sharpness != 1f
        || FeatherRadius > 0;

    /// <summary>重置所有设置</summary>
    public void Reset()
    {
        AutoEnhance = false;
        AiSuperResolution = false;
        Brightness = 0f;
        Contrast = 0f;
        Saturation = 0f;
        Sharpness = 1f;
        EdgeAntiAlias = true;
        FeatherRadius = 0f;
    }

    /// <summary>一键优化预设</summary>
    public static ImageEnhancementOptions AutoPreset => new()
    {
        AutoEnhance = true,
        Brightness = 0.05f,
        Contrast = 0.1f,
        Sharpness = 1.2f,
    };

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([System.Runtime.CompilerServices.CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name));
}
