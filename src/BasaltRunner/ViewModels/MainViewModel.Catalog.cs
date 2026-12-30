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
    // --- Katalog / modele ---

    [RelayCommand]
    private async Task DownloadCatalogFileAsync(CatalogFileViewModel? file)
    {
        if (file is null || file.IsDownloading) return;
        await file.Parent.DownloadAsync(file);
        var dest = file.DestPath;
        // ścieżki na Windowsie są case-insensitive — porównanie ordinalne mogłoby dodać duplikat
        if (file.IsDownloaded && !Models.Any(m => string.Equals(m.Path, dest, StringComparison.OrdinalIgnoreCase)))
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

    /// <summary>Wyciąga maksymalny kontekst z opisu katalogu (patrz <see cref="Services.ContextParser.Parse"/>).</summary>
    private static int? ParseContextFromDescription(string? description) => Services.ContextParser.Parse(description);

    /// <summary>True gdy katalog jest właśnie odświeżany z Hugging Face.</summary>
    [ObservableProperty] private bool _isRefreshingCatalog;

    /// <summary>Komunikat stanu odświeżania katalogu (np. offline fallback).</summary>
    [ObservableProperty] private string _catalogStatus = "";

    /// <summary>Odświeża katalog z Hugging Face; przy błędzie sieci zostawia listę statyczną (fallback offline).</summary>
    [RelayCommand]
    public async Task RefreshCatalogAsync()
    {
        if (IsRefreshingCatalog) return;
        IsRefreshingCatalog = true;
        CatalogStatus = Localization.Loc.T("CatalogRefreshing");
        try
        {
            var entries = await _catalogService.FetchCatalogAsync();
            if (entries.Count == 0)
            {
                CatalogStatus = Localization.Loc.T("CatalogEmpty");
                SelectedCatalogItem = null;
                return;
            }
            var selected = SelectedCatalogItem?.RepoId;
            SelectedCatalogItem = null; // nie zostawiaj zaznaczenia na starym VM po Clear()
            Catalog.Clear();
            foreach (var e in entries)
                Catalog.Add(new CatalogItemViewModel(e, _catalogService, _modelsDir));
            CatalogStatus = "";
            // przywróć zaznaczenie, jeśli model nadal jest na liście
            if (selected is not null)
                SelectedCatalogItem = Catalog.FirstOrDefault(c => c.RepoId == selected);
        }
        catch (Exception ex)
        {
            // offline: zostaw listę statyczną, pokaż przyczynę
            CatalogStatus = Localization.Loc.F("CatalogOffline", ex.Message);
        }
        finally
        {
            IsRefreshingCatalog = false;
        }
    }

    /// <summary>Otwiera nakładkę z opisem modelu z Hugging Face (README).</summary>
    [RelayCommand]
    private void OpenHfDescription()
    {
        if (SelectedCatalogItem is null) return;
        _ = SelectedCatalogItem.LoadReadmeAsync();
    }

    [RelayCommand]
    private void CloseHfDescription() => SelectedCatalogItem?.CloseHfDescriptionCommand.Execute(null);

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
        if (string.Equals(_settings.LastModelPath, model.Path, StringComparison.OrdinalIgnoreCase))
            _settings.LastModelPath = null;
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
        // load JSON editor content: active profile > per-model config > defaults
        var activeJson = ProfileService.LoadActiveJson(model);
        if (activeJson is not null)
            ModelConfigJson = activeJson;
        else
        {
            var existing = Services.ModelConfigService.Read(model);
            ModelConfigJson = existing is not null
                ? System.Text.Json.JsonSerializer.Serialize(existing, AppSettings.JsonOptions)
                : Services.ModelConfigService.ToJson(model);
        }
        LoadProfiles(model);
        IsSettingsEditorOpen = true;
    }

    [RelayCommand]
    private void SaveModelSettings()
    {
        if (SelectedModel is null) return;
        // save JSON editor content to per-model config file
        try
        {
            var config = Services.ModelConfigService.Parse(ModelConfigJson);
            Services.ModelConfigService.Write(SelectedModel, config);
        }
        catch (Exception ex)
        {
            StatusText = Localization.Loc.F("ModelConfigJsonInvalid", ex.Message);
            return;
        }
        // also apply slider values on top (sliders take lower priority than JSON)
        foreach (var row in ModelSettings) BasaltRunner.ViewModels.ModelSettings.Apply(SelectedModel, row);
        Persist();
        IsSettingsEditorOpen = false;
        StatusText = Localization.Loc.F("ModelSettingsSaved", SelectedModel.Alias);
    }

    [RelayCommand]
    private void CancelModelSettings() => IsSettingsEditorOpen = false;

    // --- JSON editor per-model config ---

    /// <summary>Raw JSON text for the per-model config editor.</summary>
    [ObservableProperty] private string _modelConfigJson = "";

    /// <summary>Path to the per-model config file (shown in the editor).</summary>
    public string ModelConfigFilePath => SelectedModel is not null
        ? Services.ModelConfigService.GetConfigPath(SelectedModel)
        : "";

    /// <summary>Parameter hints displayed in the left panel of the settings editor.</summary>
    public ObservableCollection<ParamHint> ParamHints { get; } =
    [
        // --- wymagane ---
        new("model", "(WYMAGANE) Ścieżka do pliku .basalt względem basalt_config.json"),
        new("alias", "Nazwa modelu w API (domyślnie nazwa pliku)"),
        // --- GPU / karty ---
        new("gpu", "Karty: 0, 1, [0,1], \"all\" — jak nvidia-smi. Pierwsza = główna"),
        new("gpu-mode", "Wymagane przy ≥2 kartach: \"split\" | \"peer\" | \"pool\""),
        new("gpu-share", "Udziały kart: \"3,1\" (proporcjonalnie do gpu)"),
        // --- kontekst / KV ---
        new("max-context", "Limit tokenów kontekstu (np. 8192, 32768, 262144)"),
        new("kv", "KV cache: \"fp16\" | \"int8\" | \"nvfp4\" | \"k8v4\" | \"k8v5\" (zależne od modelu)"),
        new("kv-pool", "Pula KV: true | \"full\" | liczba tokenów (np. \"300k\")"),
        new("kv-resident", "KV w VRAM: \"host\" | \"auto\" | 0 | liczba"),
        // --- wydajność ---
        new("max-running", "Równoległe zapytania (sloty); 1 = domyślnie"),
        new("min-free-vram-mib", "Min. wolne VRAM (MiB) przed załadowaniem; inaczej 503"),
        new("min-free-vram-wait", "Czas oczekiwania na VRAM (s); 0 = bez limitu"),
        new("idle-unload", "Pełny unload po bezczynności — zwolnienie VRAM"),
        new("idle-sleep", "Sleep po bezczynności (VRAM→RAM; Linux only)"),
        // --- vision ---
        new("vision", "Nr GPU (sidecar) | \"cpu\" | \"dynamic\" — obsługa obrazów/wideo"),
        new("video-max-tokens", "Maks. tokenów wideo (wymaga vision + FFmpeg)"),
        // --- próbkowanie ---
        new("temperature", "0.0–2.0 (domyślnie z pakietu; np. 0.7)"),
        new("top-p", "0.0–1.0 — nucleus sampling"),
        new("top-k", "Liczba całkowita — top-K sampling"),
        new("min-p", "0.0–1.0 — minimalne prawdopodobieństwo"),
        new("repetition-penalty", "1.0 = off; >1.0 kara za powtórzenia"),
        new("penalty-last-n", "Okno kar za powtórzenia (tokeny)"),
        new("presence-penalty", "Kara za obecność tokenu"),
        new("frequency-penalty", "Kara za częstotliwość tokenu"),
        new("seed", "Stałe ziarno = powtarzalne outputy"),
        // --- reasoning / thinking ---
        new("reasoning-effort", "\"low\" | \"medium\" | \"high\" (poziomy zależne od modelu)"),
        new("reasoning-budget-tokens", "Budżet tokenów na rozumowanie"),
        new("reasoning-wrap-up", "\"model\" | \"bare\" — zachowanie przy wyczerpaniu budżetu"),
        new("answer-room", "Tokeny na odpowiedź: \"auto\" | liczba (0 = brak)"),
        new("thinking-loop-tokens", "Zakończ thinking gdy token powtarza się N razy (0=off)"),
        new("thinking-max-codeblocks", "Maks. bloków kodu w thinking (np. 6)"),
        // --- format / grammars ---
        new("grammar", "true/false — wymuszanie JSON schemas i tool calls"),
        new("fit-max-tokens", "true — clamp max_tokens do pozostałego kontekstu (zamiast 400)"),
        // --- inne ---
        new("expert-profile", "Które ekspertrea startują w VRAM (MoE)"),
    ];

    /// <summary>Saves the JSON editor content to the per-model config file.</summary>
    [RelayCommand]
    private void SaveModelConfigJson()
    {
        if (SelectedModel is null) return;
        try
        {
            var config = Services.ModelConfigService.Parse(ModelConfigJson);
            Services.ModelConfigService.Write(SelectedModel, config);
            StatusText = Localization.Loc.F("ModelConfigJsonSaved", Path.GetFileName(Services.ModelConfigService.GetConfigPath(SelectedModel)));
        }
        catch (System.Text.Json.JsonException ex)
        {
            StatusText = Localization.Loc.F("ModelConfigJsonInvalid", ex.Message);
            return;
        }
        catch (Exception ex)
        {
            StatusText = Localization.Loc.F("ModelConfigJsonSaveFailed", ex.Message);
            return;
        }
        IsSettingsEditorOpen = false;
    }

    /// <summary>Deletes the per-model config file (reverts to settings.json values).</summary>
    [RelayCommand]
    private void DeleteModelConfigJson()
    {
        if (SelectedModel is null) return;
        var result = MessageBox.Show(
            Localization.Loc.F("DeleteModelConfigConfirm", Path.GetFileName(Services.ModelConfigService.GetConfigPath(SelectedModel))),
            Localization.Loc.T("DeleteModelConfigTitle"),
            MessageBoxButton.OKCancel,
            MessageBoxImage.Question);
        if (result != MessageBoxResult.OK) return;
        Services.ModelConfigService.Delete(SelectedModel);
        StatusText = Localization.Loc.T("ModelConfigJsonDeleted");
        // refresh the JSON editor to show settings.json values
        ModelConfigJson = Services.ModelConfigService.ToJson(SelectedModel);
    }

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
            SelectedTab = MainWindowTab.Monitor;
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

    /// <summary>Znajduje rzeczywistą ścieżkę pliku modelu (patrz <see cref="Services.ModelPathResolver.Resolve"/>).</summary>
    private string? ResolveModelPath(ModelEntry model)
        => Services.ModelPathResolver.Resolve(model.Path, _modelsDir, _settings.EngineDir);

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

}
