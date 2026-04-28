using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;

namespace OCRTools_App.Converters;

/// <summary>将布尔值转换为待复核高亮背景</summary>
public sealed class BoolToReviewHighlightConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is bool b && b)
        {
            // 需要复核时使用浅橙色背景
            return new SolidColorBrush(Microsoft.UI.Colors.LightYellow);
        }
        return new SolidColorBrush(Microsoft.UI.Colors.Transparent);
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        throw new NotImplementedException();
    }
}

/// <summary>将布尔值转换为字体粗细</summary>
public sealed class BoolToFontWeightConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is bool b && b)
        {
            // 需要复核时使用加粗字体
            return Microsoft.UI.Text.FontWeights.SemiBold;
        }
        return Microsoft.UI.Text.FontWeights.Normal;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        throw new NotImplementedException();
    }
}

/// <summary>将布尔值转换为输入框高亮背景</summary>
public sealed class BoolToHighlightBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is bool b && b)
        {
            // 需要复核时使用非常浅的橙色背景
            return new SolidColorBrush(Microsoft.UI.Colors.FloralWhite);
        }
        return new SolidColorBrush(Microsoft.UI.Colors.Transparent);
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        throw new NotImplementedException();
    }
}
