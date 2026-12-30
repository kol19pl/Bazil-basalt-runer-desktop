using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace BasaltRunner;

/// <summary>int → Visibility: 0 = Visible (np. "lista pusta — pokaż komunikat"), &gt;0 = Collapsed.</summary>
public sealed class CountToVisibility : IValueConverter
{
    public static readonly CountToVisibility Instance = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is int count && count > 0 ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}