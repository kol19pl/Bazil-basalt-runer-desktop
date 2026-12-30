using System.Globalization;
using System.Windows.Data;

namespace BasaltRunner;

/// <summary>
/// Konwertuje <see cref="MainWindowTab"/> na index liczbowy (0-4) dla MultiBindingu
/// w konwerterze PaneVisibility, który operuje na wartościach liczbowych.
/// </summary>
public sealed class TabToIndexConverter : IValueConverter
{
    public static readonly TabToIndexConverter Instance = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is MainWindowTab tab ? (int)tab : 0;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}