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

/// <summary>Pozycja listy języków w ustawieniach.</summary>
public record LanguageOption(string Code, string Label);

public partial class MainViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private static readonly HttpClient SharedHttp = CreateSharedHttp();

    private static HttpClient CreateSharedHttp()
    {
        // UserAgent ustawiany raz — ParseAdd przy każdym żądaniu tylko dokleja duplikaty
        var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("BasaltRunner");
        return http;
    }
    private readonly EngineService _engineService = new(SharedHttp);
    private readonly ModelCatalogService _catalogService = new(SharedHttp);
    private readonly AppUpdateService _appUpdateService = new(SharedHttp);
    private readonly BasaltServerService _server = new();
    private CancellationTokenSource? _cts;
    /// <summary>CTS pobierania silnika.</summary>
    private CancellationTokenSource? _engineDownloadCts;
    /// <summary>CTS pobierania aktualizacji aplikacji — osobny, żeby anulowanie
    /// jednego pobierania nie kasowało drugiego.</summary>
    private CancellationTokenSource? _appUpdateDownloadCts;
    private string _modelsDir;
    /// <summary>True gdy proces serwera jest zatrzymywany celowo (wtedy nie otwieramy logów z błędem).</summary>
    private bool _stoppingIntentionally;

    public ObservableCollection<ModelEntry> Models { get; } = new();
    public ObservableCollection<CatalogItemViewModel> Catalog { get; } = [];

    [ObservableProperty] private string _engineVersion = "";
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private string _healthText = "";
    [ObservableProperty] private bool _engineReady;
    [ObservableProperty] private bool _serverRunning;
    [ObservableProperty] private double _downloadProgress;
    [ObservableProperty] private bool _busy;
    [ObservableProperty] private string _monitorUrl = "http://127.0.0.1:8080";
    [ObservableProperty] private string _logText = "";
    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private CatalogItemViewModel? _selectedCatalogItem;
    [ObservableProperty] private int _port = 8080;

    public string ModelsDir => _modelsDir;

    public string ModelsDirText => Localization.Loc.F("ModelsDirText", _modelsDir);

    public MainViewModel()
    {
        _settings = AppSettings.Load();
        Localization.Loc.Set(_settings.Language);
        Localization.Loc.Changed += RaiseLocalizedProperties;
        // porządki po poprzednich aktualizacjach (pobrane, ale niezainstalowane pliki MSI)
        AppUpdateService.CleanupStaleDownloads();
        foreach (var m in _settings.Models)
        {
            // Capabilities jest [JsonIgnore] — po odczycie z settings.json jest null.
            // Bez tego edytor ustawień nie wie, co model obsługuje, i blokada jest pozorna.
            m.Capabilities = Services.ModelCapabilities.For(m);
            Models.Add(m);
        }
        Port = _settings.Port;
        MonitorUrl = $"http://127.0.0.1:{_settings.Port}";
        _modelsDir = string.IsNullOrWhiteSpace(_settings.ModelsDir)
            ? Path.Combine(_settings.DataDir, "models")
            : _settings.ModelsDir;
        // stan silnika MUSI być odświeżony przed wyborem domyślnej zakładki
        RefreshEngineState();
        // ustawienia zapisane przed wprowadzeniem blokad (albo ręcznie edytowany settings.json)
        // mogą zawierać wartości nieobsługiwane przez model — napraw przy starcie
        if (Models.Any(ViewModels.ModelSettings.ClampToCapabilities)) Persist();
        // domyślna zakładka: Ustawienia gdy brak silnika, inaczej Pobrane modele (jeśli są) lub Katalog
        SelectedTab = !EngineReady ? 3 : Models.Count > 0 ? 1 : 0;
        // przywróć ostatnio używany model
        if (!string.IsNullOrEmpty(_settings.LastModelPath))
            SelectedModel = Models.FirstOrDefault(m => m.Path == _settings.LastModelPath);
        // przywróć ostatnio użyte źródło silnika
        SelectedEngineSource = EngineSources.FirstOrDefault(s =>
            string.Equals(s.Repo, _settings.EngineSourceRepo, StringComparison.OrdinalIgnoreCase)) ?? EngineSources[0];
        foreach (var item in ModelCatalogService.Catalog)
            Catalog.Add(new CatalogItemViewModel(item, _catalogService, _modelsDir));
        _server.LogReceived += line => AppendLog(line);
        _server.Stopped += () =>
        {
            // zdarzenie pochodzi z wątku procesu (Process.Exited) — marshaling na wątek UI
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is null || dispatcher.CheckAccess())
            {
                OnServerStopped();
                return;
            }
            dispatcher.BeginInvoke(OnServerStopped);
        };
    }

    /// <summary>Obsługa zatrzymania serwera (wywoływana na wątku UI).</summary>
    private void OnServerStopped()
    {
        // zatrzymanie nieplanowane (proces padł) — pokaż logi, żeby użytkownik zobaczył błąd
        if (ServerRunning && !_stoppingIntentionally)
        {
            IsLogPanelOpen = true;
            HealthText = Localization.Loc.T("ServerCrashed");
        }
        else
        {
            HealthText = Localization.Loc.T("ServerStopped");
        }
        ServerRunning = false;
    }

    /// <summary>Język się zmienił — odśwież wszystkie komunikaty zależne od lokalizacji.</summary>
    private void RaiseLocalizedProperties()
    {
        RefreshEngineState();
        if (!ServerRunning) HealthText = Localization.Loc.T("ServerStopped");
        OnPropertyChanged(nameof(ModelsDirText));
        OnPropertyChanged(nameof(UpdateNoticeText));
        OnPropertyChanged(nameof(AppVersionText));
        OnPropertyChanged(nameof(AppUpdateNoticeText));
        if (!string.IsNullOrEmpty(RecommendedEngineText)) _ = RefreshRecommendedEngineAsync();
        // etykiety źródeł silnika są tłumaczone leniwie — odśwież listę w combie
        OnPropertyChanged(nameof(EngineSources));
        foreach (var item in Catalog) item.RaiseLocalizedProperties();
        foreach (var m in Models) m.RefreshContextInfo();
    }

    /// <summary>Języki interfejsu do wyboru w ustawieniach.</summary>
    public LanguageOption[] LanguageOptions =>
    [
        new("pl", Localization.Loc.T("LangPL")),
        new("en", Localization.Loc.T("LangEN")),
    ];

    /// <summary>Kod bieżącego języka (do zaznaczenia w combie w ustawieniach).</summary>
    public string LanguageCode => Localization.Loc.Lang;

    /// <summary>Ustawia język interfejsu i zapisuje w ustawieniach.</summary>
    [RelayCommand]
    private void SetLanguage(string? lang)
    {
        if (lang is null || lang == Localization.Loc.Lang) return;
        Localization.Loc.Set(lang);
        _settings.Language = Localization.Loc.Lang;
        Persist();
    }

    // --- Stan nawigacji ---

    public bool IsMonitorTab => SelectedTab == 4 && SelectedCatalogItem is null;

    /// <summary>Nakładka nad monitorem (konfiguracja VS Code / ładowanie modelu) —
    /// wtedy chowamy WebView2, bo renderuje się ponad treścią WPF.</summary>
    public bool IsMonitorOverlayOpen => IsVSCodeConfigOpen || IsModelLoading;

    /// <summary>Widoczność WebView2: ukryj, gdy nad monitorem jest nakładka.</summary>
    public bool IsMonitorVisible => !IsMonitorOverlayOpen;
    public bool IsCatalogTab => SelectedTab == 0 && SelectedCatalogItem is null;
    public bool IsModelsTab => SelectedTab == 1 && SelectedCatalogItem is null;
    public bool IsSettingsTab => SelectedTab == 3 && SelectedCatalogItem is null;

    /// <summary>[SelectedCatalogItem, SelectedTab] dla konwertera PaneVisibility.</summary>
    public object[] MultiPaneState => [SelectedCatalogItem!, SelectedTab];

    partial void OnSelectedTabChanged(int value) => RaiseNavProperties();
    partial void OnIsVSCodeConfigOpenChanged(bool value)
    {
        OnPropertyChanged(nameof(IsMonitorOverlayOpen));
        OnPropertyChanged(nameof(IsMonitorVisible));
    }
    partial void OnIsModelLoadingChanged(bool value)
    {
        OnPropertyChanged(nameof(IsMonitorOverlayOpen));
        OnPropertyChanged(nameof(IsMonitorVisible));
    }
    partial void OnSelectedCatalogItemChanged(CatalogItemViewModel? value)
    {
        if (value is not null) _ = value.LoadFilesAsync();
        RaiseNavProperties();
    }

    private void RaiseNavProperties()
    {
        OnPropertyChanged(nameof(IsMonitorTab));
        OnPropertyChanged(nameof(IsCatalogTab));
        OnPropertyChanged(nameof(IsModelsTab));
        OnPropertyChanged(nameof(IsSettingsTab));
        OnPropertyChanged(nameof(MultiPaneState));
    }

    [RelayCommand]
    private void SelectMonitor()
    {
        SelectedCatalogItem = null;
        SelectedTab = 4;
    }

    [RelayCommand]
    private void SelectTab(string? index)
    {
        SelectedCatalogItem = null;
        SelectedTab = int.TryParse(index, out var i) ? i : 0;
    }

    [RelayCommand]
    private void SelectCatalogItem(CatalogItemViewModel? item) => SelectedCatalogItem = item;

    [RelayCommand]
    private void CloseCatalog() => SelectedCatalogItem = null;

    // --- Pomocnicze ---

    private const int MaxLogLines = 5000;
    private const int LogFlushInterval = 50;
    private readonly StringBuilder _logBuffer = new();
    private int _logLines;
    private int _logSinceFlush;

    private void AppendLog(string line)
    {
        // logi wpływają z wątków puli (Process.OutputDataReceived / Exited) —
        // właściwości Observable są powiązane z UI, więc marshaling na wątek UI
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            AppendLogCore(line);
            return;
        }
        dispatcher.BeginInvoke(() => AppendLogCore(line));
    }

    private void AppendLogCore(string line)
    {
        _logBuffer.Append(line).Append(Environment.NewLine);
        _logLines++;
        _logSinceFlush++;
        // tniemy rzadko (co 500 linii), żeby nie przycinać przy każdej linii
        if (_logLines > MaxLogLines + 500)
        {
            var text = _logBuffer.ToString();
            var lines = text.Split('\n');
            if (lines.Length > MaxLogLines)
            {
                _logBuffer.Clear();
                _logBuffer.Append(string.Join('\n', lines[^MaxLogLines..]));
                _logLines = MaxLogLines;
            }
            _logSinceFlush = 0;
        }
        // LogText = _logBuffer.ToString() przy każdej linii kosztował O(n) na linię
        // (przy intensywnym logu serwera to O(n²)); odświeżamy partiami
        if (_logSinceFlush >= LogFlushInterval)
        {
            LogText = _logBuffer.ToString();
            _logSinceFlush = 0;
        }
    }

    // --- Panel logów na dole okna ---

    /// <summary>Panel logów pod paskiem — domyślnie otwarty.</summary>
    [ObservableProperty] private bool _isLogPanelOpen = true;

    /// <summary>
    /// Zamyka panel logów po potwierdzeniu. Native MessageBox (nie nakładka WPF),
    /// żeby okienko było zawsze nad widokiem monitora (WebView2 renderuje się na wierzchu).
    /// </summary>
    [RelayCommand]
    private void CloseLogPanel()
    {
        var result = MessageBox.Show(
            Localization.Loc.T("CloseLogConfirmMsg"),
            Localization.Loc.T("CloseLogConfirmTitle"),
            MessageBoxButton.OKCancel,
            MessageBoxImage.Question);
        if (result == MessageBoxResult.OK) IsLogPanelOpen = false;
    }

    [RelayCommand]
    private void OpenLogPanel() => IsLogPanelOpen = true;

    private void RefreshEngineState()
    {
        EngineReady = File.Exists(_settings.BasaltExe);
        EngineVersion = EngineReady ? _settings.EngineVersion : Localization.Loc.T("EngineMissing");
        StatusText = EngineReady
            ? Localization.Loc.F("EngineReady", _settings.EngineVersion)
            : Localization.Loc.T("EngineNotDownloaded");
    }

    /// <summary>Zwraca true gdy silnik jest dostępny; w przeciwnym razie przechodzi do ustawień.</summary>
    public bool EnsureEngine()
    {
        if (EngineReady) return true;
        SelectedTab = 3;
        return false;
    }

    private void Persist()
    {
        _settings.Models = Models.ToList();
        _settings.ModelsDir = _modelsDir;
        _settings.Save();
    }

    partial void OnPortChanged(int value)
    {
        if (value is < 1 or > 65535) return;
        // serwer nasłuchuje na porcie z czasu startu — przywracamy poprzednią wartość
        if (ServerRunning && value != _settings.Port)
        {
            StatusText = Localization.Loc.T("StopServerFirst");
            Port = _settings.Port;
            return;
        }
        _settings.Port = value;
        MonitorUrl = $"http://127.0.0.1:{value}";
        Persist();
    }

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
        EngineSource recommended = upper.Contains("RTX 30") || upper.Contains("SM_86") || upper.Contains("AMPERE")
            ? EngineSources[0]
            : upper.Contains("RTX 40") || upper.Contains("ADA")
                ? EngineSources[1]
                : EngineSources[2];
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
            if (latest is null || CompareVersions(latest.TagName, _settings.EngineVersion) <= 0) return;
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
            if (string.IsNullOrEmpty(current) || CompareVersions(latest.TagName, current) <= 0)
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

    /// <summary>
    /// Porównuje wersje "1.2.3" (prefiks "v" ignorowany, część buildu po "+hash" odrzucana,
    /// nienumeryczne fragmenty traktowane jak 0); &gt;0 gdy a nowsze niż b.
    /// </summary>
    private static int CompareVersions(string a, string b)
    {
        var pa = SplitVersion(a);
        var pb = SplitVersion(b);
        for (int i = 0; i < Math.Max(pa.Length, pb.Length); i++)
        {
            int.TryParse(i < pa.Length ? pa[i] : "0", out var na);
            int.TryParse(i < pb.Length ? pb[i] : "0", out var nb);
            if (na != nb) return na.CompareTo(nb);
        }
        return 0;
    }

    /// <summary>Czyści wersję na części liczbowe: usuwa prefiks "v", hash "+commit" i białe znaki.</summary>
    private static string[] SplitVersion(string v)
    {
        v = v.Trim().TrimStart('v', 'V');
        var plus = v.IndexOf('+');
        if (plus >= 0) v = v[..plus];
        return v.Split('.');
    }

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
            var progress = new Progress<(int pct, string msg)>(t =>
            {
                StatusText = t.msg;
                DownloadProgress = t.pct;
            });
            await _engineService.DownloadAndExtractAsync(release, _settings.EngineDir, progress, ct);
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

    // --- Katalog / modele ---

    [RelayCommand]
    private async Task DownloadCatalogFileAsync(CatalogFileViewModel? file)
    {
        if (file is null || file.IsDownloading) return;
        await file.Parent.DownloadAsync(file);
        var dest = file.DestPath;
        if (file.IsDownloaded && !Models.Any(m => m.Path == dest))
        {
            // maks. kontekst modelu — z opisu katalogu (np. "Kontekst 262K tokenów")
            var supported = ParseContextFromDescription(file.Parent.Item.Details);
            var entry = new ModelEntry
            {
                Path = dest,
                Alias = Path.GetFileNameWithoutExtension(file.Name),
                MaxContextSupported = supported,
            };
            entry.Capabilities = Services.ModelCapabilities.For(entry, file.Parent.RepoId);
            Models.Add(entry);
            Persist();
        }
    }

    /// <summary>Anuluje trwające pobieranie modelu z katalogu.</summary>
    [RelayCommand]
    private void CancelCatalogDownload(CatalogFileViewModel? file)
    {
        if (file is null) return;
        file.Parent.CancelDownload(file);
    }

    /// <summary>Wyciąga maksymalny kontekst z opisu katalogu, np. "Kontekst 262K tokenów" → 268288 (262*1024).</summary>
    private static int? ParseContextFromDescription(string? description)
    {
        if (string.IsNullOrEmpty(description)) return null;
        var m = System.Text.RegularExpressions.Regex.Match(description, @"(\d+(?:[.,]\d+)?)\s*[KkMm]");
        if (!m.Success) return null;
        // przecinek jako separator dziesiętny (np. "1,5K") — zamiana na kropkę,
        // bo NumberStyles.Number w kulturze invariant traktowałby go jako separator tysięcy
        var numText = m.Groups[1].Value.Replace(',', '.');
        if (!double.TryParse(numText, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return null;
        var unit = description[m.Index + m.Length - 1];
        var tokens = unit is 'K' or 'k' ? n * 1024 : n * 1024 * 1024;
        return tokens > int.MaxValue ? null : (int)tokens;
    }

    [RelayCommand]
    private void RefreshCatalogStates()
    {
        foreach (var item in Catalog) item.RefreshAllStates();
    }

    [RelayCommand]
    private void AddModel()
    {
        var dlg = new OpenFileDialog
        {
            Title = Localization.Loc.T("SelectModelFile"),
            Filter = Localization.Loc.T("ModelFileFilter"),
        };
        if (dlg.ShowDialog() != true) return;
        var path = dlg.FileName;
        var entry = new ModelEntry { Path = path, Alias = Path.GetFileNameWithoutExtension(path) };
        entry.Capabilities = Services.ModelCapabilities.For(entry);
        Models.Add(entry);
        Persist();
    }

    [RelayCommand]
    private void RemoveModel(ModelEntry? model)
    {
        if (model is null) return;
        var result = MessageBox.Show(
            Localization.Loc.F("RemoveModelConfirmMsg", model.Alias ?? Path.GetFileNameWithoutExtension(model.Path)),
            Localization.Loc.T("RemoveModelConfirmTitle"),
            MessageBoxButton.OKCancel,
            MessageBoxImage.Question);
        if (result != MessageBoxResult.OK) return;
        Models.Remove(model);
        if (SelectedModel == model) SelectedModel = null;
        if (_settings.LastModelPath == model.Path) _settings.LastModelPath = null;
        Persist();
    }

    [ObservableProperty] private ModelEntry? _selectedModel;
    [ObservableProperty] private bool _isSettingsEditorOpen;
    [ObservableProperty] private List<SettingRow> _modelSettings = [];
    [ObservableProperty] private string _settingsEditorTitle = "";

    [RelayCommand]
    private void OpenModelSettings(ModelEntry? model)
    {
        if (model is null) return;
        SelectedModel = model;
        SettingsEditorTitle = Localization.Loc.F("SettingsEditorTitle", model.Alias);
        ModelSettings = BasaltRunner.ViewModels.ModelSettings.Build(model);
        foreach (var row in ModelSettings) row.Load(BasaltRunner.ViewModels.ModelSettings.Get(model, row.Key));
        IsSettingsEditorOpen = true;
    }

    [RelayCommand]
    private void SaveModelSettings()
    {
        if (SelectedModel is null) return;
        foreach (var row in ModelSettings) BasaltRunner.ViewModels.ModelSettings.Apply(SelectedModel, row);
        Persist();
        IsSettingsEditorOpen = false;
        StatusText = Localization.Loc.F("ModelSettingsSaved", SelectedModel.Alias);
    }

    [RelayCommand]
    private void CancelModelSettings() => IsSettingsEditorOpen = false;

    /// <summary>Uruchamia serwer z wybranym modelem (tylko ten model w konfiguracji).</summary>
    [RelayCommand]
    private async Task RunModelAsync(ModelEntry? model)
    {
        if (model is null) return;
        // ścieżka modelu bywała zapisana bez nazwy pliku (pusty "model" w settings.json)
        // albo jako względna — napraw na podstawie faktycznej lokalizacji pliku
        var resolved = ResolveModelPath(model);
        if (resolved is null)
        {
            StatusText = Localization.Loc.F("ModelFileNotFound", model.Alias ?? model.Path);
            return;
        }
        if (!string.Equals(resolved, model.Path, StringComparison.OrdinalIgnoreCase))
        {
            model.Path = resolved;
            Persist();
        }
        // jeśli ten sam model jest już uruchomiony — po prostu przejdź do monitora
        if (ServerRunning && ReferenceEquals(SelectedModel, model))
        {
            SelectedCatalogItem = null;
            SelectedTab = 4;
            return;
        }
        SelectedModel = model;
        _settings.LastModelPath = model.Path;
        Persist();
        // tylko jeden model może być uruchomiony naraz — wyłącz poprzedni
        if (ServerRunning)
        {
            StatusText = Localization.Loc.F("StoppingPreviousModel", model.Alias);
            await StopServerAsync();
            await Task.Delay(500); // daj procesowi czas na zwolnienie VRAM
        }
        await StartServerAsync();
    }

    /// <summary>Znajduje rzeczywistą ścieżkę pliku modelu: pełna ścieżka, folder modeli lub katalog silnika.</summary>
    private string? ResolveModelPath(ModelEntry model)
    {
        if (string.IsNullOrWhiteSpace(model.Path)) return null;
        if (Path.IsPathRooted(model.Path) && File.Exists(model.Path)) return model.Path;

        var candidates = new List<string>();
        var name = Path.GetFileName(model.Path);
        if (!string.IsNullOrEmpty(name))
        {
            candidates.Add(Path.Combine(_modelsDir, name));
            candidates.Add(Path.Combine(_settings.EngineDir, model.Path));
        }
        if (Path.IsPathRooted(model.Path)) candidates.Add(model.Path);
        return candidates.FirstOrDefault(File.Exists);
    }

    [RelayCommand]
    private void ChangeModelsDir()
    {
        var dlg = new OpenFolderDialog { Title = Localization.Loc.T("SelectModelsFolder") };
        if (dlg.ShowDialog() != true) return;
        _modelsDir = dlg.FolderName;
        // katalog modeli musi trafić do pozycji katalogu, żeby pobieranie szło do nowego folderu
        foreach (var item in Catalog) item.ModelsDir = _modelsDir;
        OnPropertyChanged(nameof(ModelsDir));
        OnPropertyChanged(nameof(ModelsDirText));
        Persist();
    }

    // --- Serwer ---

    private void WriteConfig()
    {
        var config = new BasaltConfig { Server = new ServerSection { Port = _settings.Port } };
        var toServe = SelectedModel is not null ? [SelectedModel] : Models.ToList();
        foreach (var m in toServe)
        {
            // ścieżka względem folderu silnika, jeśli plik leży w nim lub pod nim
            var rel = m.Path;
            if (Path.IsPathRooted(rel))
            {
                var engineFull = Path.GetFullPath(_settings.EngineDir);
                var full = Path.GetFullPath(rel);
                // prefiks z separatorem, żeby nie pasować do np. "...\engine2"
                if (full.StartsWith(engineFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    rel = Path.GetRelativePath(engineFull, full);
            }
            config.Models.Add(new EngineModelConfig
            {
                Path = rel.Replace('\\', '/'),
                Alias = string.IsNullOrWhiteSpace(m.Alias) ? Path.GetFileNameWithoutExtension(m.Path) : m.Alias,
                Gpu = m.Gpu,
                GpuMode = m.GpuMode,
                Kv = m.Kv,
                MaxContext = m.MaxContext,
                MaxRunning = m.MaxRunning,
                Vision = m.Vision,
                IdleSleep = m.IdleSleep,
                MinFreeVramMib = m.MinFreeVramMib,
                KvPool = m.KvPool,
                VideoMaxTokens = m.VideoMaxTokens,
                IdleUnload = m.IdleUnload,
                Grammar = m.Grammar,
                ReasoningEffort = m.ReasoningEffort,
                ThinkingLoopTokens = m.ThinkingLoopTokens,
                ReasoningWrapUp = m.ReasoningWrapUp,
                Temperature = m.Temperature,
                TopP = m.TopP,
                TopK = m.TopK,
                MinP = m.MinP,
                RepetitionPenalty = m.RepetitionPenalty,
                PenaltyLastN = m.PenaltyLastN,
            });
        }
        File.WriteAllText(_settings.ConfigPath, JsonSerializer.Serialize(config, AppSettings.JsonOptions));
    }

    /// <summary>Nakładka „ładowanie modelu” widoczna między uruchomieniem serwera a załadowaniem modelu.</summary>
    [ObservableProperty] private bool _isModelLoading;

    [ObservableProperty] private string _modelLoadingText = "";


    /// <summary>
    /// Tekst nakładki ładowania: nazwa modelu, rozmiar danych do wczytania
    /// i docelowa pamięć (wybrana karta GPU albo automatyczna detekcja).
    /// </summary>
    private string BuildModelLoadingText()
    {
        var name = SelectedModel?.Alias ?? Localization.Loc.T("ModelWord");
        var sb = new System.Text.StringBuilder(Localization.Loc.F("LoadingModelNamed", name));
        try
        {
            if (SelectedModel is not null && File.Exists(SelectedModel.Path))
            {
                var size = new FileInfo(SelectedModel.Path).Length;
                sb.AppendLine();
                sb.Append(Localization.Loc.F("LoadingModelData", SizeFormatter.Format(size)));
            }
            var target = SelectedModel?.Gpu is int g ? Localization.Loc.F("LoadingModelGpu", g) : Localization.Loc.T("LoadingModelAuto");
            sb.AppendLine();
            sb.Append(target);
        }
        catch
        {
            // info o rozmiarze/pamięci jest pomocnicze — błąd statystyki nie może zablokować ładowania
        }
        return sb.ToString();
    }

    [RelayCommand]
    private async Task StartServerAsync()
    {
        if (Busy || ServerRunning) return;
        if (!EnsureEngine())
        {
            StatusText = Localization.Loc.T("NoEngineGoSettings");
            return;
        }
        if (Models.Count == 0)
        {
            StatusText = Localization.Loc.T("AddModelFirst");
            return;
        }
        if (Port is < 1 or > 65535)
        {
            StatusText = Localization.Loc.T("InvalidPort");
            return;
        }
        Busy = true;
        try
        {
            WriteConfig();
            // zależności Python (uv) muszą się zgadzać z wersją silnika — synchronizujemy przed startem
            var (syncOk, syncMsg) = await RunEngineUvSyncAsync();
            if (!syncOk)
            {
                StatusText = syncMsg;
                return;
            }
            _server.Start(_settings.BasaltExe, _settings.EngineDir, _settings.ConfigPath);
            ServerRunning = true;
            HealthText = Localization.Loc.T("ServerStarting");
            StatusText = Localization.Loc.T("StartingServer");
            ModelLoadingText = BuildModelLoadingText();
            IsModelLoading = true;
            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            _ = PollHealthAsync(_cts.Token);
        }
        catch (Exception ex)
        {
            StatusText = Localization.Loc.F("StartError", ex.Message);
            ServerRunning = false;
        }
        finally
        {
            Busy = false;
        }
    }

    /// <summary>
    /// Uruchamia „uv sync" w katalogu silnika, aby zależności Python odpowiadały zainstalowanej wersji.
    /// Zwraca (true, komunikat) przy sukcesie/pominięciu lub (false, komunikat błędu) —
    /// przy błędzie serwer wtedy nie startuje.
    /// </summary>
    private async Task<(bool Success, string Message)> RunEngineUvSyncAsync()
    {
        var engineDir = _settings.EngineDir;
        if (!Directory.Exists(engineDir)) return (true, Localization.Loc.T("EngineSyncSkipped"));

        // synchronizacja jest droga (może trwać długo) — wykonujemy ją tylko przy zmianie wersji silnika
        var syncMarker = Path.Combine(engineDir, ".uv-synced-version");
        if (!string.IsNullOrEmpty(_settings.EngineVersion) && File.Exists(syncMarker))
        {
            try
            {
                if (string.Equals(File.ReadAllText(syncMarker).Trim(), _settings.EngineVersion, StringComparison.Ordinal))
                    return (true, Localization.Loc.T("EngineSyncAlreadyDone"));
            }
            catch { /* odczyt znacznika nie może blokować startu */ }
        }

        string? uv = null;
        try
        {
            using var which = Process.Start(new ProcessStartInfo("where", "uv")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            });
            if (which is not null)
            {
                var line = await which.StandardOutput.ReadLineAsync();
                await which.WaitForExitAsync();
                uv = string.IsNullOrWhiteSpace(line) ? null : line.Trim();
            }
        }
        catch
        {
            uv = null;
        }

        if (uv is null)
            return (false, Localization.Loc.T("UvNotFound"));

        StatusText = Localization.Loc.T("EngineSyncRunning");
        try
        {
            var psi = new ProcessStartInfo(uv, "sync")
            {
                WorkingDirectory = engineDir,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            using var proc = Process.Start(psi);
            if (proc is null)
                return (false, Localization.Loc.T("ProcessStartFailed"));
            proc.OutputDataReceived += (_, e) => { if (e.Data != null) AppendLog(e.Data); };
            proc.ErrorDataReceived += (_, e) => { if (e.Data != null) AppendLog(e.Data); };
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();
            // uv sync może trwać długo (pobieranie zależności), ale zawieszony proces
            // nie może blokować aplikacji na zawsze — limit 15 minut
            using var syncTimeout = new CancellationTokenSource(TimeSpan.FromMinutes(15));
            try
            {
                await proc.WaitForExitAsync(syncTimeout.Token);
            }
            catch (OperationCanceledException)
            {
                try { proc.Kill(entireProcessTree: true); } catch { /* może już nie żyć */ }
                return (false, Localization.Loc.T("EngineSyncTimeout"));
            }
            if (proc.ExitCode != 0)
                return (false, Localization.Loc.F("EngineSyncFailed", proc.ExitCode, engineDir));
            // znacznik: zależności są zsynchronizowane dla tej wersji silnika
            try { File.WriteAllText(syncMarker, _settings.EngineVersion); } catch { /* best effort */ }
            return (true, Localization.Loc.T("EngineSyncOk"));
        }
        catch (Exception ex)
        {
            return (false, Localization.Loc.F("EngineSyncFailed", -1, engineDir) + $" ({ex.Message})");
        }
    }

    private async Task PollHealthAsync(CancellationToken ct)
    {
        // czekaj aż serwer zgłosi zakończone ładowanie (loaded && !loading),
        // bo sam serwer odpowiada już zanim model skończy się ładować.
        // łączny limit 30 min niezależnie od stanu ładowania — serwer utknął w "loading",
        // to też jest błąd i użytkownik musi dostać komunikat timeoutu
        const int maxAttempts = 900;
        int attempts = 0;
        var started = DateTime.UtcNow;
        while (!ct.IsCancellationRequested && ServerRunning)
        {
            var health = await BasaltServerService.CheckHealthAsync(Port, ct);
            if (health is not null)
            {
                if (health.Loaded && !health.Loading)
                {
                    HealthText = Localization.Loc.T("ServerLoaded");
                    StatusText = Localization.Loc.T("ServerRunningOk");
                    // model załadowany — ukryj nakładkę i przejdź do monitora
                    IsModelLoading = false;
                    SelectedCatalogItem = null;
                    SelectedTab = 4;
                    return;
                }
                HealthText = Localization.Loc.T("ServerLoading");
                StatusText = Localization.Loc.T("LoadingModel");
            }
            else
            {
                attempts++;
            }
            // limit: 900 nieudanych odczytów LUB 30 minut łącznego czekania
            if (attempts >= maxAttempts || DateTime.UtcNow - started > TimeSpan.FromMinutes(30)) break;
            try
            {
                await Task.Delay(2000, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
        IsModelLoading = false;
        if (!ct.IsCancellationRequested && ServerRunning)
            HealthText = Localization.Loc.T("ServerTimeout");
    }

    /// <summary>Nakładka z konfiguracją VS Code do skopiowania.</summary>
    [ObservableProperty] private bool _isVSCodeConfigOpen;

    [ObservableProperty] private string _vscodeConfigJson = "";

    /// <summary>Buduje konfigurację VS Code (customendpoint) ze wszystkimi pobranymi modelami.</summary>
    private string BuildVSCodeConfig()
    {
        var models = Models.Select(m =>
        {
            var id = string.IsNullOrWhiteSpace(m.Alias)
                ? Path.GetFileNameWithoutExtension(m.Path)
                : m.Alias;
            // kontekst: ustawiony limit, albo maksymalny wspierany, albo 250k domyślnie
            var context = m.MaxContext ?? m.MaxContextSupported ?? 250_000;
            // output to nie kontekst — rozsądny limit generowanej odpowiedzi
            const int maxOutput = 8192;
            var vision = m.Vision is "on" or "dynamic" or "cpu";
            return new
            {
                id,
                name = $"{id} (Basalt)",
                url = $"http://127.0.0.1:{Port}/v1/chat/completions",
                toolCalling = true,
                vision,
                maxInputTokens = Math.Max(context - maxOutput, 1024),
                maxOutputTokens = maxOutput,
            };
        }).ToList();

        var config = new { name = "bazalt", vendor = "customendpoint", apiType = "chat-completions", models };
        return JsonSerializer.Serialize(new[] { config },
            new JsonSerializerOptions { WriteIndented = true });
    }

    [RelayCommand]
    private void OpenVSCodeConfig()
    {
        VscodeConfigJson = BuildVSCodeConfig();
        IsVSCodeConfigOpen = true;
    }

    [RelayCommand]
    private void CloseVSCodeConfig() => IsVSCodeConfigOpen = false;

    [RelayCommand]
    private void CopyVSCodeConfig()
    {
        try
        {
            System.Windows.Clipboard.SetText(VscodeConfigJson);
            StatusText = Localization.Loc.T("ConfigCopied");
        }
        catch (Exception ex)
        {
            StatusText = Localization.Loc.F("CopyFailed", ex.Message);
        }
    }

    [RelayCommand]
    private async Task StopServerAsync()
    {
        _cts?.Cancel();
        _stoppingIntentionally = true;
        // _server.Stop() może czekać do 5 s na zakończenie procesu — nie blokujemy wątku UI
        await Task.Run(() => _server.Stop());
        _stoppingIntentionally = false;
        ServerRunning = false;
        IsModelLoading = false;
        HealthText = Localization.Loc.T("ServerStopped");
        StatusText = Localization.Loc.T("ServerStoppedDot");
    }

    /// <summary>
    /// Zamykanie aplikacji: zatrzymuje proces serwera Basalt (zabija całe drzewo procesów,
    /// jeśli nie zakończy się w 5 s), anuluje pobieranie i zapisuje ustawienia.
    /// </summary>
    public void Shutdown()
    {
        try { _cts?.Cancel(); } catch { }
        try { _engineDownloadCts?.Cancel(); } catch { }
        try { _appUpdateDownloadCts?.Cancel(); } catch { }
        _stoppingIntentionally = true;
        // _server.Stop() może czekać do 7 s na zakończenie procesu — nie blokujemy
        // wątku UI dłużej niż 3 s, żeby okno nie "zamierało" przy zamykaniu
        var stopTask = Task.Run(() => _server.Stop());
        try { stopTask.Wait(TimeSpan.FromSeconds(3)); }
        catch { /* proces może już nie odpowiadać — kill nastąpi przy zamykaniu sesji */ }
        Persist();
    }
}








