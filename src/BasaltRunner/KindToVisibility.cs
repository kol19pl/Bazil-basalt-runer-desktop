using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace BasaltRunner;

/// <summary>Kind ("text"/"combo"/"slider"/"readonly") → Visible gdy pasuje do ConverterParameter.</summary>
public class KindToVisibility : IValueConverter
{
    public static readonly KindToVisibility Instance = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => (value as string) == (parameter as string) ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>Widoczność elementu: null/pusty tekst → Collapsed, inaczej → Visible.</summary>
public class NullToVisibility : IValueConverter
{
    public static readonly NullToVisibility Instance = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is null || string.IsNullOrWhiteSpace(value as string) ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
