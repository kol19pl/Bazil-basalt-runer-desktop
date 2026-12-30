namespace BasaltRunner;

/// <summary>
/// Zakładki nawigacji głównego okna. Wartości numeryczne są stabilne —
/// XAML przekazuje je jako CommandParameter (string), a ViewModel parsuje na enum.
/// Zmiana kolejności zakładek wymaga zaktualizowania CommandParameter w MainWindow.xaml.
/// </summary>
public enum MainWindowTab
{
    Catalog = 0,
    Models = 1,
    Settings = 3,
    Monitor = 4,
    Downloads = 5,
}