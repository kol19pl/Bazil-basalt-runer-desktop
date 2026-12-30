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
                Catalog.Add(new CatalogItemViewModel(e, _catalogService, _modelsDir, Downloads));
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
        // ten sam plik nie może być dodany dwa razy
        if (Models.Any(m => string.Equals(m.Path, path, StringComparison.OrdinalIgnoreCase)))
        {
            StatusText = Localization.Loc.T("ModelAlreadyAdded");
            return;
        }
        var alias = Path.GetFileNameWithoutExtension(path);
        // unikalny alias — per-model config i config silnika kluczują się aliasem,
        // duplikat mógłby trafić pod zły plik konfiguracyjny
        var unique = alias;
        int n = 2;
        while (Models.Any(m => string.Equals(m.Alias ?? Path.GetFileNameWithoutExtension(m.Path), unique, StringComparison.OrdinalIgnoreCase)))
            unique = $"{alias} ({n++})";
        var entry = new ModelEntry { Path = path, Alias = unique };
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
        // helper edytora: nowa treść + stan kart podpowiedzi + wyczyszczony filtr
        JsonEditor.Json = ModelConfigJson;
        JsonEditor.HintFilter = "";
        LoadProfiles(model);
        IsSettingsEditorOpen = true;
    }

    [RelayCommand]
    private void SaveModelSettings()
    {
        if (SelectedModel is null) return;
        // walidacja na bieżąco już pokazałaby błąd, ale blokujemy zapis też tutaj
        if (!string.IsNullOrEmpty(JsonEditor.ValidationError))
        {
            StatusText = Localization.Loc.T("JsonEditorInvalidSave");
            return;
        }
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

    /// <summary>
    /// Podpowiedzi parametrów w lewym panelu edytora ustawień.
    /// Klucze (nie treść) — teksty pochodzą z zasobów lokalizacyjnych (Hint_&lt;klucz&gt;),
    /// żeby zmiana języka od razu przekładała podpowiedzi.
    /// </summary>
    private static readonly string[] ParamHintKeys =
    [
        // --- wymagane ---
        "model", "alias",
        // --- GPU / karty ---
        "gpu", "gpu-mode", "gpu-share",
        // --- kontekst / KV ---
        "max-context", "kv", "kv-pool", "kv-resident",
        // --- wydajność ---
        "max-running", "min-free-vram-mib", "min-free-vram-wait", "idle-unload", "idle-sleep",
        // --- vision ---
        "vision", "video-max-tokens",
        // --- próbkowanie ---
        "temperature", "top-p", "top-k", "min-p", "repetition-penalty", "penalty-last-n",
        "presence-penalty", "frequency-penalty", "seed",
        // --- reasoning / thinking ---
        "reasoning-effort", "reasoning-budget-tokens", "reasoning-wrap-up", "answer-room",
        "thinking-loop-tokens", "thinking-max-codeblocks",
        // --- format / grammars ---
        "grammar", "fit-max-tokens",
        // --- inne ---
        "expert-profile",
    ];

    /// <summary>
    /// Podpowiedzi parametrów widoczne w edytorze — to samo co JsonEditor.FilteredHints
    /// (filtr autocomplete); teksty z zasobów, odświeżane przy zmianie języka.
    /// </summary>
    public ObservableCollection<ParamHint> ParamHints => JsonEditor.FilteredHints;

    /// <summary>Przebudowuje listę podpowiedzi z bieżąco wybranym językiem.</summary>
    private void RebuildParamHints()
    {
        // ParamHints to JsonEditor.FilteredHints — wystarczy odświeżyć teksty i stan kart
        JsonEditor.RefreshHints();
        JsonEditor.UpdateHintStatesPublic();
    }

    /// <summary>
    /// Wznowienie pobrania spoza bieżącej listy katalogu (skan przy starcie):
    /// znajduje wpis katalogu po RepoId i pobiera plik — DownloadFileAsync sam
    /// wznawia od offsetu .part (HTTP Range). Brak wpisu w katalogu = brak akcji.
    /// </summary>
    private async Task ResumeIncompleteAsync(string repoId, string fileName)
    {
        // repoId pusty = stary .part bez sidecar-a — szukamy wpisu po nazwie pliku
        CatalogItemViewModel? entry = null;
        if (!string.IsNullOrEmpty(repoId))
            entry = Catalog.FirstOrDefault(c => string.Equals(c.RepoId, repoId, StringComparison.OrdinalIgnoreCase));
        if (entry is null)
        {
            // fallback: najpierw kandydaci pasujący po nazwie pliku (np. "Qwen4" z
            // "Qwen4-...basalt"); listingi plików są leniwe — LoadFilesAsync pobiera je z HF.
            // Plik może pochodzić z repo spoza statycznej listy katalogu (np.
            // nokeepai/Qwen4-35B-A3B-Unbound-Basalt), więc gdy kandydaci po nazwie zawiodą,
            // skanujemy pozostałe wpisy katalogu.
            var prefix = fileName.Split('-', '.', '_')[0];
            var ordered = Catalog
                .Where(c => c.RepoId.Contains(prefix, StringComparison.OrdinalIgnoreCase)
                         || c.Title.Contains(prefix, StringComparison.OrdinalIgnoreCase))
                .Concat(Catalog.Except(Catalog
                    .Where(c => c.RepoId.Contains(prefix, StringComparison.OrdinalIgnoreCase)
                             || c.Title.Contains(prefix, StringComparison.OrdinalIgnoreCase))));
            foreach (var c in ordered)
            {
                await c.LoadFilesAsync();
                if (c.Files.Any(f => string.Equals(f.Name, fileName, StringComparison.OrdinalIgnoreCase)))
                {
                    entry = c;
                    break;
                }
            }
        }
        if (entry is null)
        {
            StatusText = Localization.Loc.F("ResumeSourceMissing", fileName);
            return;
        }
        var file = entry.Files.FirstOrDefault(f => string.Equals(f.Name, fileName, StringComparison.OrdinalIgnoreCase));
        if (file is null)
        {
            StatusText = Localization.Loc.F("ResumeFileMissing", fileName);
            return;
        }
        SelectedTab = MainWindowTab.Downloads;
        await entry.DownloadAsync(file);
    }

    /// <summary>Saves the JSON editor content to the per-model config file.</summary>
    [RelayCommand]
    private void SaveModelConfigJson()
    {
        if (SelectedModel is null) return;
        if (!string.IsNullOrEmpty(JsonEditor.ValidationError))
        {
            StatusText = Localization.Loc.T("JsonEditorInvalidSave");
            return;
        }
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
