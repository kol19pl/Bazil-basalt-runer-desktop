using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using BasaltRunner.Models;
using BasaltRunner.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using System.Windows;

namespace BasaltRunner.ViewModels;

// Partial klasy MainViewModel — sekcje: silnik, aktualizacje, katalog/modele, edytor ustawień, serwer, profile.
public partial class MainViewModel
{
    // --- Silnik ---

    [ObservableProperty] private bool _isDownloadingEngine;

    /// <summary>Wydania silnika do wyboru (do pobrania starszej wersji); pusta dopóki nie zostaną wczytane.</summary>
    [ObservableProperty] private List<ReleaseInfo> _engineReleases = [];

    [ObservableProperty] private ReleaseInfo? _selectedEngineRelease;

    [ObservableProperty] private bool _isLoadingReleases;

    /// <summary>Źródła silnika (repozytorium) — Ampere / Ada / ogólny.</summary>
    public EngineSource[] EngineSources => EngineService.Sources;

    [ObservableProperty] private EngineSource? _selectedEngineSource;

    /// <summary>Etykieta zalecanego źródła na podstawie wykrytej karty NVIDIA (informacyjnie).</summary>
    [ObservableProperty] private string _recommendedEngineText = "";

    partial void OnSelectedEngineSourceChanged(EngineSource? value)
    {
        // zmiana źródła czyści listę wersji i wczytuje nową
        EngineReleases = [];
        SelectedEngineRelease = null;
        _ = LoadEngineReleasesAsync();
    }

    /// <summary>Detekcja karty NVIDIA przez nvidia-smi; zwraca np. "NVIDIA GeForce RTX 4070".</summary>
    private static async Task<string?> DetectGpuNameAsync()
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo("nvidia-smi", "--query-gpu=name --format=csv,noheader")
            {
                RedirectStandardOutput = true,
                // bez przekierowania stderr: nieodczytany potok mógłby zablokować proces
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var p = System.Diagnostics.Process.Start(psi);
            if (p is null) return null;
            var outputTask = p.StandardOutput.ReadToEndAsync();
            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try { await p.WaitForExitAsync(timeoutCts.Token); }
            catch (OperationCanceledException) { try { p.Kill(); } catch { } return null; }
            var output = (await outputTask).Trim();
            return p.ExitCode == 0 && output.Length > 0 ? output.Split('\n')[0].Trim() : null;
        }
        catch
        {
            return null; // brak nvidia-smi / sterowników — zalecanie pomijamy
        }
    }

    /// <summary>Wybiera zalecane źródło silnika na podstawie wykrytej karty (informacyjnie, bez blokowania).</summary>
    public async Task RefreshRecommendedEngineAsync()
    {
        var gpu = await DetectGpuNameAsync();
        if (gpu is null)
        {
            RecommendedEngineText = Localization.Loc.T("NoNvidiaGpu");
            return;
        }
        var upper = gpu.ToUpperInvariant();
        // identyfikacja po repozytorium, nie po indeksie — kolejność listy w UI może się zmienić
        EngineSource recommended = upper.Contains("RTX 30") || upper.Contains("SM_86") || upper.Contains("AMPERE")
            ? EngineService.SourceByRepo(EngineService.AmpereRepo)
            : upper.Contains("RTX 40") || upper.Contains("ADA")
                ? EngineService.SourceByRepo(EngineService.AdaRepo)
                : EngineService.SourceByRepo(EngineService.GeneralRepo);
        SelectedEngineSource ??= recommended;
        RecommendedEngineText = Localization.Loc.F("GpuDetected", gpu, recommended.Label);
    }

    /// <summary>Informacja o dostępnej aktualizacji silnika (null = brak / aktualna).</summary>
    [ObservableProperty] private ReleaseInfo? _availableEngineUpdate;

    public bool HasEngineUpdate => AvailableEngineUpdate is not null;

    public string UpdateNoticeText => AvailableEngineUpdate is null
        ? ""
        : Localization.Loc.F("EngineUpdateAvailable", AvailableEngineUpdate.TagName, _settings.EngineVersion);

    partial void OnAvailableEngineUpdateChanged(ReleaseInfo? value)
    {
        OnPropertyChanged(nameof(HasEngineUpdate));
        OnPropertyChanged(nameof(UpdateNoticeText));
    }

    /// <summary>Sprawdza przy starcie, czy dla zainstalowanego silnika jest nowsze wydanie.</summary>
    public async Task CheckEngineUpdateAsync()
    {
        if (!EngineReady || string.IsNullOrEmpty(_settings.EngineVersion)) return;
        try
        {
            var repo = SelectedEngineSource?.Repo ?? _settings.EngineSourceRepo ?? EngineSources[0].Repo;
            var latest = await _engineService.GetLatestWindowsReleaseAsync(repo);
            // porównujemy numerycznie (tag bywa "v1.2.3" albo "1.2.3")
            if (latest is null || VersionComparer.Compare(latest.TagName, _settings.EngineVersion) <= 0) return;
            AvailableEngineUpdate = latest;
            // automatycznie ustaw wersję do pobrania na najnowszą
            SelectedEngineRelease = EngineReleases.FirstOrDefault(r => r.TagName == latest.TagName) ?? latest;
            StatusText = Localization.Loc.F("EngineUpdateStatus", latest.TagName, _settings.EngineVersion);
        }
        catch (Exception ex)
        {
            // brak sieci / API — aktualizacja nie jest krytyczna, ale błąd warto pokazać
            StatusText = Localization.Loc.F("EngineUpdateCheckFailed", ex.Message);
        }
    }

    // --- Aktualizacja aplikacji ---

    [ObservableProperty] private bool _isCheckingAppUpdate;
    [ObservableProperty] private bool _isDownloadingAppUpdate;
    [ObservableProperty] private AppReleaseInfo? _availableAppUpdate;

    public bool HasAppUpdate => AvailableAppUpdate is not null;

    public string AppVersionText => Localization.Loc.F("AppVersionFormat", AppUpdateService.GetInstalledVersion());

    public string AppUpdateNoticeText => AvailableAppUpdate is null
        ? ""
        : Localization.Loc.F("AppUpdateAvailable", AvailableAppUpdate.TagName, AppUpdateService.GetInstalledVersion());

    partial void OnAvailableAppUpdateChanged(AppReleaseInfo? value)
    {
        OnPropertyChanged(nameof(HasAppUpdate));
        OnPropertyChanged(nameof(AppUpdateNoticeText));
    }

    /// <summary>Sprawdza przy starcie, czy jest nowsze wydanie aplikacji (GitHub Releases, MSI).</summary>
    [RelayCommand]
    public async Task CheckAppUpdateAsync()
    {
        if (IsCheckingAppUpdate) return;
        IsCheckingAppUpdate = true;
        try
        {
            var latest = await _appUpdateService.GetLatestAppReleaseAsync();
            if (latest is null) return;
            var current = AppUpdateService.GetInstalledVersion();
            if (string.IsNullOrEmpty(current) || VersionComparer.Compare(latest.TagName, current) <= 0)
            {
                // ręczne sprawdzenie bez nowej wersji — daj użytkownikowi znać
                if (!_isStartupAppUpdateCheck) StatusText = Localization.Loc.T("AppUpdateUpToDate");
                return;
            }
            AvailableAppUpdate = latest;
        }
        catch (Exception ex)
        {
            // brak sieci / API — aktualizacja nie jest krytyczna, ale błąd warto pokazać
            StatusText = Localization.Loc.F("AppUpdateCheckFailed", ex.Message);
        }
        finally
        {
            IsCheckingAppUpdate = false;
            _isStartupAppUpdateCheck = false;
        }
    }

    /// <summary>True tylko dla pierwszego, startowego sprawdzenia — ręczne nie pokazuje "aktualne" bez powodu.</summary>
    private bool _isStartupAppUpdateCheck = true;

    [RelayCommand]
    private async Task DownloadAppUpdateAsync()
    {
        if (IsDownloadingAppUpdate || AvailableAppUpdate is null) return;
        IsDownloadingAppUpdate = true;
        _appUpdateDownloadCts = new CancellationTokenSource();
        var ct = _appUpdateDownloadCts.Token;
        try
        {
            var progress = new Progress<string>(msg => StatusText = msg);
            var msiPath = await _appUpdateService.DownloadMsiAsync(AvailableAppUpdate, progress, ct);
            // weryfikacja podpisu przed uruchomieniem — pobrany plik musi przejść kontrolę integralności
            var (sigOk, sigMsg) = AppUpdateService.VerifyInstallerSignature(msiPath);
            if (!sigOk)
            {
                StatusText = sigMsg;
                return;
            }
            StatusText = Localization.Loc.T("AppUpdateReady");
            if (AppUpdateService.RunInstaller(msiPath))
            {
                // instalator wystartował — zamykamy aplikację, żeby msiexec mógł podmienić pliki.
                // Krótkie opóźnienie (nie Thread.Sleep — nie blokujemy wątku UI) daje msiexec
                // czas na start; jeśli proces natychmiast padł, aplikacja kontynuuje pracę.
                await Task.Delay(1500, CancellationToken.None);
                Application.Current?.Dispatcher.BeginInvoke(() => Application.Current.Shutdown());
            }
            else
            {
                StatusText = Localization.Loc.F("DownloadError", Localization.Loc.T("ProcessStartFailed"));
            }
        }
        catch (OperationCanceledException)
        {
            StatusText = Localization.Loc.T("EngineDownloadCancelled");
        }
        catch (Exception ex)
        {
            StatusText = Localization.Loc.F("DownloadError", ex.Message);
        }
        finally
        {
            IsDownloadingAppUpdate = false;
            _appUpdateDownloadCts?.Dispose();
            _appUpdateDownloadCts = null;
        }
    }

    [RelayCommand]
    private void CancelDownloadAppUpdate() => _appUpdateDownloadCts?.Cancel();

    /// <summary>Wczytuje listę wydań z GitHub (najnowsze pierwsze) z archiwum windows-x64.</summary>
    [RelayCommand]
    private async Task LoadEngineReleasesAsync()
    {
        if (IsLoadingReleases) return;
        var source = SelectedEngineSource ?? EngineSources[0];
        IsLoadingReleases = true;
        try
        {
            var releases = await _engineService.GetWindowsReleasesAsync(source.Repo);
            EngineReleases = releases;
            if (SelectedEngineRelease is null || releases.All(r => r.TagName != SelectedEngineRelease.TagName))
                SelectedEngineRelease = releases.FirstOrDefault();
            if (releases.Count == 0)
                StatusText = Localization.Loc.F("NoReleasesFound", source.Label);
        }
        catch (Exception ex)
        {
            StatusText = Localization.Loc.F("ReleasesListError", ex.Message);
        }
        finally
        {
            IsLoadingReleases = false;
        }
    }

    [RelayCommand]
    private async Task DownloadEngineAsync()
    {
        if (Busy || IsDownloadingEngine) return;
        if (ServerRunning)
        {
            StatusText = Localization.Loc.T("StopServerFirst");
            return;
        }
        IsDownloadingEngine = true;
        _engineDownloadCts = new CancellationTokenSource();
        var ct = _engineDownloadCts.Token;
        try
        {
            var source = SelectedEngineSource ?? EngineSources[0];
            // wybrana wersja z listy, albo najnowsza jeśli nic nie wybrano
            ReleaseInfo? release = SelectedEngineRelease;
            if (release is null)
            {
                StatusText = Localization.Loc.F("CheckingLatest", source.Label);
                release = await _engineService.GetLatestWindowsReleaseAsync(source.Repo, ct);
            }
            if (release is null)
            {
                StatusText = Localization.Loc.T("NoWindowsArchive");
                return;
            }
            // śledzenie w menedżerze pobierań: wiersz postępu silnika w zakładce "Menedżer pobierania"
            var engineTrackPath = Path.Combine(Path.GetTempPath(), $"basalt-engine-{release.TagName}.zip");
            var trackItem = Downloads.Register(Services.DownloadKind.Engine,
                Localization.Loc.F("EngineDownloadName", release.TagName), engineTrackPath,
                release.Size > 0 ? SizeFormatter.Format(release.Size) : "");
            trackItem.Resume = null; // archiwum silnika nie ma wznowienia z .part
            Downloads.MarkActive(engineTrackPath, true);
            var progress = new Progress<(int pct, string msg)>(t =>
            {
                StatusText = t.msg;
                DownloadProgress = t.pct;
                Downloads.ReportProgress(engineTrackPath, t.pct, t.msg);
            });
            try
            {
                await _engineService.DownloadAndExtractAsync(release, _settings.EngineDir, progress, ct);
                Downloads.MarkCompleted(engineTrackPath);
            }
            catch (OperationCanceledException)
            {
                Downloads.MarkCancelled(engineTrackPath);
                throw;
            }
            catch (Exception)
            {
                Downloads.MarkError(engineTrackPath, Localization.Loc.T("DownloadFailed"));
                throw;
            }
            finally
            {
                Downloads.MarkActive(engineTrackPath, false);
            }
            _settings.EngineVersion = release.TagName;
            _settings.EngineSourceRepo = source.Repo;
            Persist();
            RefreshEngineState();
            DownloadProgress = 100;
            // nowa wersja / inne źródło silnika może wymagać odświeżenia zależności Python (uv sync)
            StatusText = Localization.Loc.F("EngineDownloaded", release.TagName) + " " + Localization.Loc.T("EngineSyncRequired");
            // synchronizuj zależności od razu po pobraniu i pokaż użytkownikowi wynik
            var (syncOk, syncMsg) = await RunEngineUvSyncAsync();
            StatusText = syncOk
                ? Localization.Loc.F("EngineDownloaded", release.TagName)
                : syncMsg;
            ShowEngineDownloadResult(release.TagName, syncOk, syncMsg);
        }
        catch (OperationCanceledException)
        {
            StatusText = Localization.Loc.T("EngineDownloadCancelled");
            DownloadProgress = 0;
        }
        catch (Exception ex)
        {
            StatusText = Localization.Loc.F("DownloadError", ex.Message);
        }
        finally
        {
            IsDownloadingEngine = false;
            _engineDownloadCts?.Dispose();
            _engineDownloadCts = null;
        }
    }

    [RelayCommand]
    private void CancelDownloadEngine() => _engineDownloadCts?.Cancel();

    /// <summary>Okno powiadomienia po zakończeniu pobierania silnika wraz z wynikiem uv sync.</summary>
    private static void ShowEngineDownloadResult(string tag, bool syncOk, string syncMsg)
    {
        var msg = Localization.Loc.F("EngineDownloadDoneMsg", tag) + Environment.NewLine + Environment.NewLine + syncMsg;
        MessageBox.Show(
            msg,
            Localization.Loc.T(syncOk ? "EngineDownloadDoneTitle" : "EngineDownloadDoneWarnTitle"),
            MessageBoxButton.OK,
            syncOk ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

}
