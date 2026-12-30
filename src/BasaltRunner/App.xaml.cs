using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace BasaltRunner;

/// <summary>
/// Interaction logic for App.xaml.
/// Globalna obsługa wyjątków: nieobsłużony wyjątek (np. w eventach async void)
/// nie ubija aplikacji cicho — pokazujemy komunikat i zapisujemy szczegóły do loga.
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        base.OnStartup(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogCrash(e.Exception);
        MessageBox.Show(
            Localization.Loc.F("UnexpectedError", e.Exception.Message),
            Localization.Loc.T("AppTitle"),
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        LogCrash(e.Exception);
        e.SetObserved();
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex) LogCrash(ex);
    }

    /// <summary>Maksymalny rozmiar crash.log — powyżej tego rotujemy do crash.log.1.</summary>
    private const long MaxCrashLogBytes = 1_048_576;

    private static void LogCrash(Exception ex)
    {
        try
        {
            var dir = Models.AppSettings.DataDirSafe();
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "crash.log");
            // rotacja: stary log > 1 MB archiwizujemy jako crash.log.1 (nadpisując poprzedni)
            try
            {
                var info = new FileInfo(path);
                if (info.Exists && info.Length > MaxCrashLogBytes)
                {
                    var archived = path + ".1";
                    File.Delete(archived);
                    info.MoveTo(archived);
                }
            }
            catch { /* rotacja nie może wywrócić logowania */ }
            File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch { /* log awarii nie może sam wywrócić aplikacji */ }
    }
}