using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;

namespace OCRTools_App.Converters;

/// <summary>true → Visible，false → Collapsed（支持可选反转参数）。</summary>
public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        var flag = value is bool b && b;
        var invert = parameter is string s && string.Equals(s, "invert", StringComparison.OrdinalIgnoreCase);
        if (invert) flag = !flag;

        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

