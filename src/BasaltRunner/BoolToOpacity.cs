using System.Globalization;
using System.Windows.Data;

namespace BasaltRunner;

/// <summary>bool → double: true = 0.5 (wygaszony), false = 1.0 (pełna widoczność).</summary>
public class BoolToOpacity : IValueConverter
{
    public static readonly BoolToOpacity Instance = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is true ? 0.5 : 1.0;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}