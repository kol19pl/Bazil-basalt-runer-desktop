using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Navigation;
using BasaltRunner.ViewModels;

namespace BasaltRunner;

public class BoolInverter : IValueConverter
{
    public static readonly BoolInverter Instance = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is bool b ? !b : value;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public class BoolToVisibility : IValueConverter
{
    public static readonly BoolToVisibility Instance = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is true ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}


/// <summary>
/// Widoczność panelu głównego: values = [SelectedCatalogItem, SelectedTab], parameter = "detail" | "content" | "monitor".
/// detail  → szczegóły modelu (wybrany model != null)
/// content → treść zakładki 0-3 gdy nie wybrano modelu
/// monitor → zakładka 4 (Monitor)
/// </summary>
public class PaneVisibility : IMultiValueConverter
{
    public static readonly PaneVisibility Instance = new();

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        var item = values.Length > 0 ? values[0] : null;
        var tab = values.Length > 1 && values[1] is int i ? i : -1;
        var mode = parameter as string;
        var visible = mode switch
        {
            "detail" => item is not null,
            // content = zakładki trestronicowe 0-3 i 5 (monitor 4 renderuje się osobno)
            "content" => item is null && (tab is >= 0 and <= 3 || tab == 5),
            "monitor" => tab == 4,
            _ => false,
        };
        return visible ? Visibility.Visible : Visibility.Collapsed;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public partial class MainWindow : System.Windows.Window
{
    public MainWindow()
    {
        InitializeComponent();
        var vm = new MainViewModel();
        DataContext = vm;
        Loaded += OnLoadedAsync;
        Closing += OnWindowClosing;
    }

    /// <summary>Zamknięcie okna: zabija proces serwera Basalt, żeby nie zostawił osieroconego procesu.</summary>
    private void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (DataContext is MainViewModel vm) vm.Shutdown();
    }

    private void SettingCombo_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (sender is not System.Windows.Controls.ComboBox { Tag: ViewModels.SettingRow row } cb) return;
        if (cb.SelectedItem is string label) row.SelectByLabel(label);
    }

    private void LanguageCombo_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (sender is not System.Windows.Controls.ComboBox cb) return;
        if (cb.SelectedValue is string code) ((MainViewModel)DataContext).SetLanguageCommand.Execute(code);
    }

    private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
    }

    private void PortTextBox_PreviewTextInput(object sender, System.Windows.Input.TextCompositionEventArgs e)
    {
        e.Handled = !int.TryParse(e.Text, out _);
    }

    private async void OnLoadedAsync(object sender, System.Windows.RoutedEventArgs e)
    {
        var vm = (MainViewModel)DataContext;

        // Powiadomienie o braku silnika przy starcie
        if (!vm.EngineReady)
        {
            var result = MessageBox.Show(
                Localization.Loc.T("EngineMissingMsg"),
                Localization.Loc.T("EngineMissingTitle"),
                MessageBoxButton.OKCancel,
                MessageBoxImage.Warning);
            if (result == MessageBoxResult.OK)
                vm.SelectedTab = MainWindowTab.Settings;
        }

        try
        {
            await MonitorView.EnsureCoreWebView2Async();
        }
        catch (Exception ex)
        {
            MessageBox.Show(Localization.Loc.F("MonitorInitFailed", ex.Message),
                Localization.Loc.T("AppTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        // monitor odświeża się tylko przy zmianie stanu serwera (start/stop), nie cyklicznie
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(MainViewModel.ServerRunning)) return;
            if (vm.IsMonitorTab && MonitorView.CoreWebView2 is not null)
                MonitorView.CoreWebView2.Reload();
        };

        // katalog modeli z Hugging Face przy starcie (nie blokuje reszty UI; fallback = lista statyczna)
        _ = vm.RefreshCatalogCommand.ExecuteAsync(null);

        // detekcja karty + wczytanie listy wersji silnika przy starcie (nie blokuje reszty UI)
        _ = vm.RefreshRecommendedEngineAsync();
        _ = vm.LoadEngineReleasesCommand.ExecuteAsync(null);

        // sprawdzenie aktualizacji zainstalowanego silnika
        _ = vm.CheckEngineUpdateAsync();

        // sprawdzenie aktualizacji aplikacji (nowsze wydanie z GitHub Releases)
        _ = vm.CheckAppUpdateAsync();
    }
}

