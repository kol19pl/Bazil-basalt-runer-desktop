using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BasaltRunner.Models;

public partial class ModelEntry : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    /// <summary>Ścieżka do pliku .basalt — w configu silnika klucz to "model".</summary>
    [JsonPropertyName("model")]
    public string Path { get; set; } = "";

    public string? Alias { get; set; }

    /// <summary>
    /// GPU jako liczba dla ustawień ("0".."3"); null = wartość silnika.
    /// Opcja "all" (wszystkie karty) jest zapisywana w GpuAll i nie trafia do configu silnika.
    /// </summary>
    public int? Gpu { get; set; }

    /// <summary>True gdy wybrano "all" (wszystkie karty GPU).</summary>
    public bool GpuAll { get; set; }

    [JsonPropertyName("gpu-mode")]
    public string? GpuMode { get; set; }

    public string? Kv { get; set; }

    private int? _maxContext;
    private int? _maxContextSupported;

    /// <summary>Ustawiony limit kontekstu (tokeny).</summary>
    [JsonPropertyName("max-context")]
    public int? MaxContext
    {
        get => _maxContext;
        set
        {
            if (SetProperty(ref _maxContext, value)) OnPropertyChanged(nameof(ContextInfo));
        }
    }

    /// <summary>Maksymalny kontekst wspierany przez model (informacyjnie, np. z opisu katalogu).</summary>
    [JsonIgnore]
    public int? MaxContextSupported
    {
        get => _maxContextSupported;
        set
        {
            if (SetProperty(ref _maxContextSupported, value)) OnPropertyChanged(nameof(ContextInfo));
        }
    }

    /// <summary>Etykieta kontekstu do listy "Pobrane modele": ustawiony / maksymalny.</summary>
    [JsonIgnore]
    public string ContextInfo
    {
        get
        {
            var set = MaxContext.HasValue ? MaxContext.Value.ToString("N0") : Localization.Loc.T("ContextDefault");
            var max = MaxContextSupported.HasValue ? Localization.Loc.F("ContextMax", MaxContextSupported.Value) : "";
            return Localization.Loc.F("ContextInfo", set, max);
        }
    }

    /// <summary>Odświeża etykietę kontekstu po zmianie języka interfejsu.</summary>
    public void RefreshContextInfo() => OnPropertyChanged(nameof(ContextInfo));

    [JsonPropertyName("max-running")]
    public int? MaxRunning { get; set; }

    public string? Vision { get; set; }

    [JsonPropertyName("idle-sleep")]
    public int? IdleSleep { get; set; }

    [JsonPropertyName("min-free-vram-mib")]
    public int? MinFreeVramMib { get; set; }

    [JsonPropertyName("kv-pool")]
    public string? KvPool { get; set; }

    [JsonPropertyName("video-max-tokens")]
    public int? VideoMaxTokens { get; set; }

    [JsonPropertyName("idle-unload")]
    public int? IdleUnload { get; set; }

    [JsonPropertyName("grammar")]
    public string? Grammar { get; set; }

    [JsonPropertyName("reasoning-effort")]
    public string? ReasoningEffort { get; set; }

    [JsonPropertyName("thinking-loop-tokens")]
    public int? ThinkingLoopTokens { get; set; }

    [JsonPropertyName("reasoning-wrap-up")]
    public string? ReasoningWrapUp { get; set; }

    // próbkowanie — null = nie ustawione (silnik używa swoich wartości)
    public double? Temperature { get; set; }
    public double? TopP { get; set; }
    public int? TopK { get; set; }
    public double? MinP { get; set; }

    [JsonPropertyName("repetition_penalty")]
    public double? RepetitionPenalty { get; set; }

    [JsonPropertyName("penalty_last_n")]
    public int? PenaltyLastN { get; set; }

    /// <summary>Możliwości modelu (vision, reasoning, maks. kontekst) - ustawiana przy dodawaniu modelu.</summary>
    [JsonIgnore]
    public Services.ModelCapabilityInfo? Capabilities { get; set; }
}

public class BasaltConfig
{
    [JsonPropertyName("version")]
    public int Version { get; set; } = 2;

    [JsonPropertyName("models")]
    public List<EngineModelConfig> Models { get; set; } = new();

    [JsonPropertyName("server")]
    public ServerSection Server { get; set; } = new();
}

public class ServerSection
{
    [JsonPropertyName("port")]
    public int Port { get; set; } = 8080;

    /// <summary>Maksymalna liczba modeli jednocześnie załadowanych w pamięci.</summary>
    [JsonPropertyName("max-loaded-models")]
    public int MaxLoadedModels { get; set; } = 1;
}

/// <summary>
/// Model w konfiguracji silnika (basalt_config.json).
/// Silnik oczekuje małych liter / snake_case — nazwy kluczy jawne przez JsonPropertyName.
/// </summary>
public class EngineModelConfig
{
    [JsonPropertyName("model")]
    public string Path { get; set; } = "";

    [JsonPropertyName("alias")]
    public string? Alias { get; set; }

    [JsonPropertyName("gpu")]
    public int? Gpu { get; set; }

    [JsonPropertyName("gpu-mode")]
    public string? GpuMode { get; set; }

    [JsonPropertyName("kv")]
    public string? Kv { get; set; }

    [JsonPropertyName("max-context")]
    public int? MaxContext { get; set; }

    [JsonPropertyName("max-running")]
    public int? MaxRunning { get; set; }

    [JsonPropertyName("vision")]
    public string? Vision { get; set; }

    [JsonPropertyName("idle-sleep")]
    public int? IdleSleep { get; set; }

    [JsonPropertyName("min-free-vram-mib")]
    public int? MinFreeVramMib { get; set; }

    [JsonPropertyName("kv-pool")]
    public string? KvPool { get; set; }

    [JsonPropertyName("video-max-tokens")]
    public int? VideoMaxTokens { get; set; }

    [JsonPropertyName("idle-unload")]
    public int? IdleUnload { get; set; }

    [JsonPropertyName("grammar")]
    public string? Grammar { get; set; }

    [JsonPropertyName("reasoning-effort")]
    public string? ReasoningEffort { get; set; }

    [JsonPropertyName("thinking-loop-tokens")]
    public int? ThinkingLoopTokens { get; set; }

    [JsonPropertyName("reasoning-wrap-up")]
    public string? ReasoningWrapUp { get; set; }

    [JsonPropertyName("temperature")]
    public double? Temperature { get; set; }

    [JsonPropertyName("top_p")]
    public double? TopP { get; set; }

    [JsonPropertyName("top_k")]
    public int? TopK { get; set; }

    [JsonPropertyName("min_p")]
    public double? MinP { get; set; }

    [JsonPropertyName("repetition_penalty")]
    public double? RepetitionPenalty { get; set; }

    [JsonPropertyName("penalty_last_n")]
    public int? PenaltyLastN { get; set; }
}

public class AppSettings
{
    public string EngineVersion { get; set; } = "";
    public int Port { get; set; } = 8080;
    public string ModelsDir { get; set; } = "";
    public List<ModelEntry> Models { get; set; } = new();

    /// <summary>Ścieżka ostatnio uruchomionego modelu — przywracana po restarcie aplikacji.</summary>
    public string? LastModelPath { get; set; }

    /// <summary>Repozytorium źródłowe silnika (dunkman/Basalt-Ampere, KurrynDev13/Basalt-Ada, jesdga95/basalt).</summary>
    public string? EngineSourceRepo { get; set; }

    /// <summary>Język interfejsu ("pl" / "en"); null = wykryty z języka systemu.</summary>
    public string? Language { get; set; }

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath)) ?? new AppSettings();
        }
        catch
        {
            // uszkodzony plik: zachowaj kopię i zacznij od domyślnych,
            // żeby użytkownik mógł odzyskać konfigurację z settings.json.corrupt
            try
            {
                if (File.Exists(SettingsPath))
                    File.Copy(SettingsPath, SettingsPath + ".corrupt", overwrite: true);
            }
            catch { /* best effort */ }
        }
        return new AppSettings();
    }

    public void Save()
    {
        // katalog ustawień może nie istnieć przy pierwszym uruchomieniu
        Directory.CreateDirectory(DataDir);
        // atomowy zapis: najpierw plik tymczasowy, potem podmiana
        var tmp = SettingsPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOptions));
        File.Move(tmp, SettingsPath, overwrite: true);
    }

    public static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BasaltRunner", "settings.json");

    /// <summary>Katalog danych aplikacji (settings.json, engine, config) — dostępny bez instancji.</summary>
    public static string DataDirSafe() => Path.GetDirectoryName(SettingsPath)!;

    public string DataDir => DataDirSafe();

    public string EngineDir => Path.Combine(DataDir, "engine");

    public string BasaltExe => Path.Combine(EngineDir, "bin", "basalt.exe");

    public string ConfigPath => Path.Combine(DataDir, "basalt_config.json");
}
