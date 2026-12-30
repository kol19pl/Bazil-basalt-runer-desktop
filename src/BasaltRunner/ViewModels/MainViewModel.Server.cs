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
        // merge per-model config files (basalt_<alias>_config.json) if they exist
        foreach (var m in toServe)
        {
            var perModel = Services.ModelConfigService.Read(m);
            if (perModel is null) continue;
            var entry = config.Models.FirstOrDefault(c =>
                string.Equals(c.Alias,
                    string.IsNullOrWhiteSpace(m.Alias) ? Path.GetFileNameWithoutExtension(m.Path) : m.Alias,
                    StringComparison.OrdinalIgnoreCase));
            if (entry is not null)
                Services.ModelConfigService.Apply(entry, perModel);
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
                    SelectedTab = MainWindowTab.Monitor;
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

    // --- Profiles (per-model named configurations) ---

    /// <summary>Observable list of profiles for the currently edited model.</summary>
    [ObservableProperty] private ObservableCollection<ProfileItemViewModel> _profiles = [];

    /// <summary>Profile name entered by user for saving.</summary>
    [ObservableProperty] private string _profileName = "";

    /// <summary>Currently active profile name (shown in UI).</summary>
    [ObservableProperty] private string? _activeProfileName;

    /// <summary>Loads profiles for the given model into the Profiles collection.</summary>
    private void LoadProfiles(ModelEntry model)
    {
        Profiles.Clear();
        var list = ProfileService.List(model);
        foreach (var p in list)
            Profiles.Add(new ProfileItemViewModel(p, model, this));
        ActiveProfileName = ProfileService.GetActive(model);
    }

    /// <summary>Saves the current JSON content as a new or existing profile.</summary>
    [RelayCommand]
    private void SaveProfile()
    {
        if (SelectedModel is null) return;
        var name = ProfileName.Trim();
        if (string.IsNullOrEmpty(name))
        {
            StatusText = Localization.Loc.T("ProfileNameRequired");
            return;
        }
        ProfileService.Save(SelectedModel, name, ModelConfigJson);
        LoadProfiles(SelectedModel);
        StatusText = Localization.Loc.F("ProfileSaved", name);
    }

    /// <summary>Activates the selected profile (loads its JSON into editor, marks as active).</summary>
    [RelayCommand]
    private void ActivateProfile(ProfileItemViewModel? profile)
    {
        if (profile is null || SelectedModel is null) return;
        ProfileService.SetActive(SelectedModel, profile.Name);
        ModelConfigJson = profile.Json;
        ActiveProfileName = profile.Name;
        LoadProfiles(SelectedModel);
        StatusText = Localization.Loc.F("ProfileActivated", profile.Name);
    }

    /// <summary>Deletes the selected profile.</summary>
    [RelayCommand]
    private void DeleteProfile(ProfileItemViewModel? profile)
    {
        if (profile is null || SelectedModel is null) return;
        var result = MessageBox.Show(
            Localization.Loc.F("DeleteProfileConfirm", profile.Name),
            Localization.Loc.T("DeleteProfileTitle"),
            MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (result != MessageBoxResult.OK) return;
        ProfileService.Delete(SelectedModel, profile.Name);
        LoadProfiles(SelectedModel);
        if (ActiveProfileName == profile.Name) ActiveProfileName = null;
        StatusText = Localization.Loc.F("ProfileDeleted", profile.Name);
    }
}
