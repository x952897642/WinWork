using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;

namespace OCRTools_App.Converters;

/// <summary>空字符串 → Collapsed，非空字符串 → Visible。</summary>
public sealed class StringToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is string s && !string.IsNullOrEmpty(s)
            ? Visibility.Visible
            : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}
