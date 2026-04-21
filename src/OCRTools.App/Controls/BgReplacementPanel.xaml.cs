using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using OCRTools_App.Models;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;
using WindowsColor = Windows.UI.Color;
using WindowsPoint = Windows.Foundation.Point;

namespace OCRTools_App.Controls;

public sealed partial class BgReplacementPanel : UserControl
{
    public event EventHandler<BgReplacementOptions>? BackgroundOptionsChanged;
    public event EventHandler? ApplyRequested;

    private BgReplacementOptions _currentOptions = BgReplacementOptions.Transparent;
    private BgReplacementType _selectedType = BgReplacementType.Transparent;
    private WindowsColor _customColor = WindowsColor.FromArgb(255, 255, 255, 255);
    private string? _customImagePath;

    public BgReplacementPanel()
    {
        InitializeComponent();
        UpdateSelectionState();
    }

    /// <summary>当前选中的背景选项</summary>
    public BgReplacementOptions CurrentOptions => _currentOptions;

    /// <summary>用于颜色选择器绑定的属性</summary>
    public WindowsColor SelectedColor
    {
        get => _customColor;
        set
        {
            _customColor = value;
            if (_selectedType == BgReplacementType.SolidColor)
            {
                _currentOptions = new BgReplacementOptions
                {
                    Type = BgReplacementType.SolidColor,
                    SolidColor = ToColorArgb(value)
                };
                UpdateCurrentPreview();
                NotifyOptionsChanged();
            }
        }
    }

    /// <summary>设置当前选项（用于初始化或恢复状态）</summary>
    public void SetOptions(BgReplacementOptions? options)
    {
        if (options is null)
        {
            _currentOptions = BgReplacementOptions.Transparent;
            _selectedType = BgReplacementType.Transparent;
        }
        else
        {
            _currentOptions = options;
            _selectedType = options.Type;
            _customColor = ToWindowsColor(options.SolidColor);
            _customImagePath = options.CustomImagePath;
        }
        UpdateSelectionState();
        UpdateCurrentPreview();
    }

    /// <summary>启用/禁用应用按钮</summary>
    public void SetApplyEnabled(bool enabled)
    {
        ApplyButton.IsEnabled = enabled;
    }

    private void OnBgOptionClick(object sender, RoutedEventArgs e)
    {
        _selectedType = sender switch
        {
            _ when sender == TransparentButton => BgReplacementType.Transparent,
            _ when sender == WhiteButton => BgReplacementType.SolidColor,
            _ when sender == BlackButton => BgReplacementType.SolidColor,
            _ when sender == BlueButton => BgReplacementType.SolidColor,
            _ when sender == RedButton => BgReplacementType.SolidColor,
            _ when sender == GreenButton => BgReplacementType.SolidColor,
            _ when sender == GrayButton => BgReplacementType.SolidColor,
            _ when sender == BlurButton => BgReplacementType.BlurOriginal,
            _ => BgReplacementType.Transparent
        };

        _currentOptions = sender switch
        {
            _ when sender == TransparentButton => BgReplacementOptions.Transparent,
            _ when sender == WhiteButton => BgReplacementOptions.White,
            _ when sender == BlackButton => BgReplacementOptions.Black,
            _ when sender == BlueButton => BgReplacementOptions.Blue,
            _ when sender == RedButton => BgReplacementOptions.Red,
            _ when sender == GreenButton => BgReplacementOptions.Green,
            _ when sender == GrayButton => BgReplacementOptions.Gray,
            _ when sender == BlurButton => BgReplacementOptions.Blur,
            _ => BgReplacementOptions.Transparent
        };

        UpdateSelectionState();
        UpdateCurrentPreview();
        NotifyOptionsChanged();
    }

    private void OnCustomColorClick(object sender, RoutedEventArgs e)
    {
        _selectedType = BgReplacementType.SolidColor;
        ColorPickerFlyout.ShowAt(CustomColorButton);
    }

    private async void OnCustomImageClick(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".png");
        picker.FileTypeFilter.Add(".jpg");
        picker.FileTypeFilter.Add(".jpeg");
        picker.FileTypeFilter.Add(".bmp");
        picker.FileTypeFilter.Add(".webp");
        picker.SuggestedStartLocation = PickerLocationId.PicturesLibrary;

        if (App.MainWindowInstance is not null)
        {
            var hwnd = WindowNative.GetWindowHandle(App.MainWindowInstance);
            InitializeWithWindow.Initialize(picker, hwnd);
        }

        var file = await picker.PickSingleFileAsync();
        if (file is null) return;

        _selectedType = BgReplacementType.CustomImage;
        _customImagePath = file.Path;
        _currentOptions = new BgReplacementOptions
        {
            Type = BgReplacementType.CustomImage,
            CustomImagePath = file.Path
        };

        UpdateSelectionState();
        UpdateCurrentPreview();
        NotifyOptionsChanged();
    }

    private void OnApplyClick(object sender, RoutedEventArgs e)
    {
        ApplyRequested?.Invoke(this, EventArgs.Empty);
    }

    private void NotifyOptionsChanged()
    {
        BackgroundOptionsChanged?.Invoke(this, _currentOptions);
    }

    private void UpdateSelectionState()
    {
        // 重置所有按钮的边框状态
        var accentBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
        var defaultBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"];

        TransparentButton.BorderBrush = _selectedType == BgReplacementType.Transparent && _currentOptions.Type == BgReplacementType.Transparent ? accentBrush : defaultBrush;
        WhiteButton.BorderBrush = _selectedType == BgReplacementType.SolidColor && IsColorArgbMatch(_currentOptions.SolidColor, ColorArgb.White) ? accentBrush : defaultBrush;
        BlackButton.BorderBrush = _selectedType == BgReplacementType.SolidColor && IsColorArgbMatch(_currentOptions.SolidColor, ColorArgb.Black) ? accentBrush : defaultBrush;
        BlueButton.BorderBrush = _selectedType == BgReplacementType.SolidColor && IsColorArgbMatch(_currentOptions.SolidColor, ColorArgb.FromRgb(59, 130, 246)) ? accentBrush : defaultBrush;
        RedButton.BorderBrush = _selectedType == BgReplacementType.SolidColor && IsColorArgbMatch(_currentOptions.SolidColor, ColorArgb.FromRgb(239, 68, 68)) ? accentBrush : defaultBrush;
        GreenButton.BorderBrush = _selectedType == BgReplacementType.SolidColor && IsColorArgbMatch(_currentOptions.SolidColor, ColorArgb.FromRgb(34, 197, 94)) ? accentBrush : defaultBrush;
        GrayButton.BorderBrush = _selectedType == BgReplacementType.SolidColor && IsColorArgbMatch(_currentOptions.SolidColor, ColorArgb.FromRgb(156, 163, 175)) ? accentBrush : defaultBrush;
        BlurButton.BorderBrush = _selectedType == BgReplacementType.BlurOriginal ? accentBrush : defaultBrush;
        CustomColorButton.BorderBrush = _selectedType == BgReplacementType.SolidColor && !IsPresetColorArgb(_currentOptions.SolidColor) ? accentBrush : defaultBrush;
        CustomImageButton.BorderBrush = _selectedType == BgReplacementType.CustomImage ? accentBrush : defaultBrush;
    }

    private static bool IsColorArgbMatch(ColorArgb a, ColorArgb b)
    {
        return a.R == b.R && a.G == b.G && a.B == b.B;
    }

    private bool IsPresetColorArgb(ColorArgb color)
    {
        return IsColorArgbMatch(color, ColorArgb.White)
            || IsColorArgbMatch(color, ColorArgb.Black)
            || IsColorArgbMatch(color, ColorArgb.FromRgb(59, 130, 246))
            || IsColorArgbMatch(color, ColorArgb.FromRgb(239, 68, 68))
            || IsColorArgbMatch(color, ColorArgb.FromRgb(34, 197, 94))
            || IsColorArgbMatch(color, ColorArgb.FromRgb(156, 163, 175));
    }

    private void UpdateCurrentPreview()
    {
        CurrentSelectionPanel.Visibility = Visibility.Visible;

        switch (_currentOptions.Type)
        {
            case BgReplacementType.Transparent:
                CurrentSelectionPreview.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(WindowsColor.FromArgb(255, 211, 211, 211));
                // 使用 Checkered 图案表示透明
                break;

            case BgReplacementType.SolidColor:
                CurrentSelectionPreview.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(ToWindowsColor(_currentOptions.SolidColor));
                break;

            case BgReplacementType.BlurOriginal:
                CurrentSelectionPreview.Background = new Microsoft.UI.Xaml.Media.LinearGradientBrush
                {
                    StartPoint = new WindowsPoint(0, 0),
                    EndPoint = new WindowsPoint(1, 1),
                    GradientStops =
                    {
                        new Microsoft.UI.Xaml.Media.GradientStop { Offset = 0, Color = WindowsColor.FromArgb(255, 224, 231, 255) },
                        new Microsoft.UI.Xaml.Media.GradientStop { Offset = 1, Color = WindowsColor.FromArgb(255, 199, 210, 254) }
                    }
                };
                break;

            case BgReplacementType.CustomImage:
                CurrentSelectionPreview.Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
                break;

            default:
                CurrentSelectionPreview.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(WindowsColor.FromArgb(0, 255, 255, 255));
                break;
        }
    }

    private static ColorArgb ToColorArgb(WindowsColor c) => ColorArgb.FromArgb(c.A, c.R, c.G, c.B);
    private static WindowsColor ToWindowsColor(ColorArgb c) => WindowsColor.FromArgb(c.A, c.R, c.G, c.B);
}
