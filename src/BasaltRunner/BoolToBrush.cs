using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace BasaltRunner;

/// <summary>bool → Brush: true = akcent (wybrana pozycja nawigacji), false = przezroczysty.</summary>
public class BoolToBrush : IValueConverter
{
    public static readonly BoolToBrush Instance = new();

    private static readonly Brush Active = new SolidColorBrush(Color.FromRgb(0x1C, 0x21, 0x28));
    private static readonly Brush Inactive = Brushes.Transparent;

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is true ? Active : Inactive;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
