using System;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using OCRTools_App.Services;
using Windows.UI;

namespace OCRTools_App.Converters;

public sealed class BatchSeverityToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not BatchQualitySeverity s)
        {
            return new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
        }

        var c = s switch
        {
            BatchQualitySeverity.Green => Color.FromArgb(255, 38, 180, 80),
            BatchQualitySeverity.Yellow => Color.FromArgb(255, 220, 160, 30),
            BatchQualitySeverity.Red => Color.FromArgb(255, 220, 38, 38),
            _ => Color.FromArgb(0, 0, 0, 0),
        };

        return new SolidColorBrush(c);
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}
