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
    private bool _isInitializing;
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
    /// <summary>Globalny menedżer pobrań (model + silnik) — zakładka "Menedżer pobierania".</summary>
    public Services.DownloadsManager Downloads { get; } = new();
    /// <summary>Helper edytora JSON w oknie ustawień modelu (walidacja, klikalne podpowiedzi, formatowanie).</summary>
    public JsonEditorHelper JsonEditor { get; } = new();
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
    [ObservableProperty] private MainWindowTab _selectedTab;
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
        RebuildParamHints();
        foreach (var m in _settings.Models)
        {
            // Capabilities jest [JsonIgnore] — po odczycie z settings.json jest null.
            // Bez tego edytor ustawień nie wie, co model obsługuje, i blokada jest pozorna.
            m.Capabilities = Services.ModelCapabilities.For(m);
            Models.Add(m);
        }
        // katalog modeli MUSI być gotowy przed przypisaniem Port —
        // OnPortChanged może wywołać Persist(), które zapisuje _modelsDir
        _modelsDir = string.IsNullOrWhiteSpace(_settings.ModelsDir)
            ? Path.Combine(_settings.DataDir, "models")
            : _settings.ModelsDir;
        // ustawienia nie są jeszcze w pełni załadowane w VM (m.in. _modelsDir);
        // Persist() w czasu konstrukcji nadpisałby settings.json niepełnymi danymi
        _isInitializing = true;
        try
        {
            Port = _settings.Port;
        }
        finally
        {
            _isInitializing = false;
        }
        MonitorUrl = $"http://127.0.0.1:{_settings.Port}";
        // stan silnika MUSI być odświeżony przed wyborem domyślnej zakładki
        RefreshEngineState();
        // ustawienia zapisane przed wprowadzeniem blokad (albo ręcznie edytowany settings.json)
        // mogą zawierać wartości nieobsługiwane przez model — napraw przy starcie
        if (Models.Any(ViewModels.ModelSettings.ClampToCapabilities)) Persist();
        // domyślna zakładka: Ustawienia gdy brak silnika, inaczej Pobrane modele (jeśli są) lub Katalog
        SelectedTab = !EngineReady ? MainWindowTab.Settings : Models.Count > 0 ? MainWindowTab.Models : MainWindowTab.Catalog;
        // przywróć ostatnio używany model (ścieżki na Windowsie są case-insensitive)
        if (!string.IsNullOrEmpty(_settings.LastModelPath))
            SelectedModel = Models.FirstOrDefault(m =>
                string.Equals(m.Path, _settings.LastModelPath, StringComparison.OrdinalIgnoreCase));
        // przywróć ostatnio użyte źródło silnika
        SelectedEngineSource = EngineSources.FirstOrDefault(s =>
            string.Equals(s.Repo, _settings.EngineSourceRepo, StringComparison.OrdinalIgnoreCase)) ?? EngineSources[0];
        // katalog startuje listą statyczną (fallback offline); RefreshCatalogAsync podmienia ją na dynamiczną z HF
        foreach (var item in ModelCatalogService.Catalog)
            Catalog.Add(new CatalogItemViewModel(item, _catalogService, _modelsDir, Downloads));
        // przerwane pobrania z poprzednich sesji (.part w katalogu modeli) —
        // menedżer pobierania widzi je od razu i oferuje wznowienie
        Downloads.ScanIncomplete(_modelsDir, ResumeIncompleteAsync);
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
        // podpowiedzi parametrów w edytorze ustawień — przebuduj z nowym językiem
        RebuildParamHints();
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

    public bool IsMonitorTab => SelectedTab == MainWindowTab.Monitor && SelectedCatalogItem is null;

    /// <summary>Nakładka nad monitorem (konfiguracja VS Code / ładowanie modelu) —
    /// wtedy chowamy WebView2, bo renderuje się ponad treścią WPF.</summary>
    public bool IsMonitorOverlayOpen => IsVSCodeConfigOpen || IsModelLoading;

    /// <summary>Widoczność WebView2: ukryj, gdy nad monitorem jest nakładka.</summary>
    public bool IsMonitorVisible => !IsMonitorOverlayOpen;
    public bool IsCatalogTab => SelectedTab == MainWindowTab.Catalog && SelectedCatalogItem is null;
    public bool IsModelsTab => SelectedTab == MainWindowTab.Models && SelectedCatalogItem is null;
    public bool IsSettingsTab => SelectedTab == MainWindowTab.Settings && SelectedCatalogItem is null;
    public bool IsDownloadsTab => SelectedTab == MainWindowTab.Downloads && SelectedCatalogItem is null;

    /// <summary>[SelectedCatalogItem, SelectedTab] dla konwertera PaneVisibility.</summary>
    public object[] MultiPaneState => [SelectedCatalogItem!, SelectedTab];

    partial void OnSelectedTabChanged(MainWindowTab value) => RaiseNavProperties();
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
        OnPropertyChanged(nameof(IsDownloadsTab));
        OnPropertyChanged(nameof(MultiPaneState));
    }

    [RelayCommand]
    private void SelectMonitor()
    {
        SelectedCatalogItem = null;
        SelectedTab = MainWindowTab.Monitor;
    }

    [RelayCommand]
    private void SelectTab(string? index)
    {
        SelectedCatalogItem = null;
        SelectedTab = int.TryParse(index, out var i) && Enum.IsDefined(typeof(MainWindowTab), i)
            ? (MainWindowTab)i
            : MainWindowTab.Catalog;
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
        SelectedTab = MainWindowTab.Settings;
        return false;
    }

    private void Persist()
    {
        // podczas inicializacji dane w VM mogą być jeszcze niepełne —
        // Persist() w czasu konstrukcji nadpisałby pełny settings.json
        if (_isInitializing) return;
        _settings.Models = Models.ToList();
        _settings.ModelsDir = _modelsDir;
        _settings.Save();
    }

    partial void OnPortChanged(int value)
    {
        if (value is < 1 or > 65535)
        {
            // nieprawidłowy port: przywróć poprzednią wartość, ale tylko jeśli jest ważna
            var prev = _settings.Port;
            if (value != prev && prev is >= 1 and <= 65535)
                Port = prev;
            return;
        }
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

}

/// <summary>ViewModel for a single profile item in the list.</summary>
public partial class ProfileItemViewModel(ConfigProfile profile, ModelEntry model, MainViewModel parent)
    : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    public string Name { get; } = profile.Name;
    public string Json { get; } = profile.Json;
    public DateTime CreatedAt { get; } = profile.CreatedAt;
    public ModelEntry Model { get; } = model;
    public MainViewModel Parent { get; } = parent;

    public bool IsActive { get; set; }

    public string CreatedText => CreatedAt.ToString("yyyy-MM-dd HH:mm");

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void Activate() => Parent.ActivateProfileCommand.Execute(this);

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void Delete() => Parent.DeleteProfileCommand.Execute(this);
}

/// <summary>Single parameter hint row in the settings editor left panel.</summary>
public partial class ParamHint(string key, string hint) : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    public string Key { get; } = key;

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    private string _hint = hint;

    /// <summary>Klucz już obecny w bieżącym JSON-ie edytora (badge na karcie).</summary>
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    private bool _isPresent;
}

