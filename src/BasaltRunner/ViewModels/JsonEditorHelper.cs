using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BasaltRunner.ViewModels;

/// <summary>
/// Logika edytora JSON w oknie ustawień modelu: walidacja na bieżąco,
/// wstawianie kluczy z podpowiedzi (klik), auto-dopasowanie listy podpowiedzi
/// do wpisywanego tekstu, formatowanie i wybór wartości dla kluczy enum.
/// </summary>
public partial class JsonEditorHelper : ObservableObject
{
    /// <summary>Wszystkie known klucze konfiguracyjne silnika (EngineModelMapper + ParamHintKeys).</summary>
    public static readonly string[] KnownKeys =
    [
        "model", "alias", "gpu", "gpu-mode", "gpu-share", "max-context", "kv", "kv-pool",
        "kv-resident", "kv-disk", "max-running", "min-free-vram-mib", "min-free-vram-wait",
        "idle-unload", "idle-sleep", "vision", "video-max-tokens", "temperature", "top-p",
        "top-k", "min-p", "repetition-penalty", "penalty-last-n", "presence-penalty",
        "frequency-penalty", "seed", "reasoning-effort", "reasoning-budget-tokens",
        "reasoning-wrap-up", "answer-room", "thinking-loop-tokens", "thinking-max-codeblocks",
        "grammar", "fit-max-tokens", "expert-profile", "expert-cache", "resident-experts",
        "resident-budget-gib", "mmap-experts", "spec", "drafter", "suffix-draft", "prefill",
        "script-filter", "stall-seconds", "prompt-cache", "thinking-temperature", "terse",
        "peer-reserve-mib", "vram-reserve-mib", "ram-reserve-mib",
    ];

    /// <summary>Klucze enum → dozwolone wartości (do dropdownu przy kliku w podpowiedź).</summary>
    public static readonly Dictionary<string, string[]> EnumValues = new(StringComparer.OrdinalIgnoreCase)
    {
        ["gpu-mode"] = ["split", "peer", "pool"],
        ["kv"] = ["fp16", "int8", "nvfp4", "k8v4", "k8v5"],
        ["vision"] = ["cpu", "dynamic"],
        ["reasoning-effort"] = ["low", "medium", "high"],
        ["reasoning-wrap-up"] = ["model", "bare"],
        ["expert-profile"] = [],
    };

    /// <summary>Domyślna wstawiana wartość dla klucza (gdy brak enum).</summary>
    public static string DefaultValueFor(string key) => key switch
    {
        "model" => "",
        "alias" => "",
        "gpu" => "0",
        "gpu-share" => "",
        "max-context" => "8192",
        "kv-pool" => "true",
        "kv-resident" => "auto",
        "max-running" => "1",
        "min-free-vram-mib" => "512",
        "min-free-vram-wait" => "0",
        "idle-unload" => "0",
        "idle-sleep" => "0",
        "video-max-tokens" => "0",
        "temperature" => "0.7",
        "top-p" => "1.0",
        "top-k" => "0",
        "min-p" => "0.0",
        "repetition-penalty" => "1.0",
        "penalty-last-n" => "0",
        "presence-penalty" => "0.0",
        "frequency-penalty" => "0.0",
        "seed" => "0",
        "reasoning-budget-tokens" => "0",
        "answer-room" => "auto",
        "thinking-loop-tokens" => "0",
        "thinking-max-codeblocks" => "0",
        "grammar" => "false",
        "fit-max-tokens" => "true",
        "terse" => "false",
        "resident-experts" => "false",
        "resident-budget-gib" => "0",
        "mmap-experts" => "false",
        "spec" => "0",
        "draft" => "",
        "drafter" => "",
        "suffix-draft" => "0",
        "prefill" => "",
        "script-filter" => "",
        "stall-seconds" => "0",
        "prompt-cache" => "0",
        "thinking-temperature" => "0.7",
        "peer-reserve-mib" => "0",
        "vram-reserve-mib" => "0",
        "ram-reserve-mib" => "0",
        "expert-cache" => "auto",
        _ => "",
    };

    private string _json = "";

    /// <summary>Treść edytora JSON (binding do TextBox).</summary>
    public string Json
    {
        get => _json;
        set
        {
            if (_json == value) return;
            _json = value;
            OnPropertyChanged();
            Validate();
            UpdateHintStates();
        }
    }

    /// <summary>Komunikat błędu walidacji (pusty = OK).</summary>
    [ObservableProperty] private string _validationError = "";

    /// <summary>Filtr wpisywanego tekstu dla listy podpowiedzi (autocomplete).</summary>
    [ObservableProperty] private string _hintFilter = "";

    /// <summary>Wszystkie podpowiedzi (pełna lista, bez filtra).</summary>
    public ObservableCollection<ParamHint> AllHints { get; } = [];

    /// <summary>Podpowiedzi widoczne po filtrze (binding do listy w UI).</summary>
    public ObservableCollection<ParamHint> FilteredHints { get; } = [];

    /// <summary>Klucz wybrany do wyboru wartości enum (null = brak).</summary>
    [ObservableProperty] private string? _enumPickerKey;

    /// <summary>Opcje dla <see cref="EnumPickerKey"/>.</summary>
    public string[] EnumPickerOptions { get; private set; } = [];

    public JsonEditorHelper()
    {
        foreach (var key in KnownKeys)
            AllHints.Add(new ParamHint(key, Localization.Loc.T("Hint_" + key.Replace('-', '_'))));
        UpdateHintStates();
    }

    /// <summary>Język się zmienił — odśwież teksty podpowiedzi.</summary>
    public void RefreshHints()
    {
        foreach (var hint in AllHints)
            hint.Hint = Localization.Loc.T("Hint_" + hint.Key.Replace('-', '_'));
        UpdateHintStates();
    }

    /// <summary>Walidacja składni JSON na bieżąco (bez raportowania błędu przy pustym polu).</summary>
    private void Validate()
    {
        if (string.IsNullOrWhiteSpace(Json))
        {
            ValidationError = "";
            return;
        }
        try
        {
            using var doc = JsonDocument.Parse(Json);
            ValidationError = "";
        }
        catch (JsonException ex)
        {
            ValidationError = Localization.Loc.F("JsonEditorInvalid", ex.Message);
        }
    }

    /// <summary>Czy klucz jest już obecny w bieżącym JSON-ie (dla badge "dodane" na karcie).</summary>
    public bool IsKeyPresent(string key)
    {
        if (string.IsNullOrWhiteSpace(Json)) return false;
        try
        {
            using var doc = JsonDocument.Parse(Json);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty(key, out _);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private void UpdateHintStates()
    {
        foreach (var hint in AllHints)
            hint.IsPresent = IsKeyPresent(hint.Key);
        ApplyFilter();
    }

    /// <summary>Odświeża stan kart podpowiedzi (wołane z VM po zmianie języka / otwarciu edytora).</summary>
    public void UpdateHintStatesPublic() => UpdateHintStates();

    /// <summary>Filtruje podpowiedzi po wpisywanym tekście (autocomplete).</summary>
    partial void OnHintFilterChanged(string value) => ApplyFilter();

    private void ApplyFilter()
    {
        FilteredHints.Clear();
        foreach (var hint in AllHints)
        {
            if (string.IsNullOrEmpty(HintFilter)
                || hint.Key.Contains(HintFilter, StringComparison.OrdinalIgnoreCase))
                FilteredHints.Add(hint);
        }
    }

    /// <summary>
    /// Wstawia (lub aktualizuje) klucz w JSON-ie — wywoływane po kliknięciu karty podpowiedzi.
    /// Klucze enum otwierają wybór wartości zamiast wstawiania pustego tekstu.
    /// </summary>
    [RelayCommand]
    private void InsertHint(ParamHint? hint)
    {
        if (hint is null) return;
        if (EnumValues.TryGetValue(hint.Key, out var options) && options.Length > 0)
        {
            EnumPickerKey = hint.Key;
            EnumPickerOptions = options;
            OnPropertyChanged(nameof(EnumPickerOptions));
            return;
        }
        InsertKey(hint.Key, DefaultValueFor(hint.Key));
    }

    /// <summary>Wybór wartości z dropdownu dla klucza enum.</summary>
    [RelayCommand]
    private void PickEnumValue(string? value)
    {
        if (EnumPickerKey is null || value is null) return;
        InsertKey(EnumPickerKey, value);
        EnumPickerKey = null;
    }

    /// <summary>Wstawia klucz: replace jeśli istnieje, append jeśli nie (z zachowaniem formatowania).</summary>
    private void InsertKey(string key, string value)
    {
        // próba parse i modyfikacji drzewa — zachowuje pozostałe klucze
        try
        {
            var root = string.IsNullOrWhiteSpace(Json)
                ? new JsonObject()
                : JsonSerializer.Deserialize<JsonObject>(Json) ?? new JsonObject();
            root[key] = TryParseValue(value);
            Json = JsonSerializer.Serialize(root, new JsonSerializerOptions { WriteIndented = true });
        }
        catch (JsonException)
        {
            // nieparsowalny JSON — wstawiamy tekstowo po ostatnim przecisku
            Json = AppendKeyTextually(key, value);
        }
    }

    private static JsonNode TryParseValue(string value)
    {
        // liczba/bool jako element JSON; reszta tekst jako string
        if (double.TryParse(value, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var num)
            && !value.Contains('e', StringComparison.OrdinalIgnoreCase) && !value.Contains('E'))
            return JsonValue.Create(num);
        if (bool.TryParse(value, out var b))
            return JsonValue.Create(b);
        return JsonValue.Create(value);
    }

    private string AppendKeyTextually(string key, string value)
    {
        var trimmed = Json.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return $"{{\n  \"{key}\": {FormatTextualValue(value)}\n}}";
        if (trimmed.StartsWith('{') && trimmed.EndsWith('}'))
        {
            var inner = trimmed[1..^1].TrimEnd();
            if (string.IsNullOrEmpty(inner))
                return $"{{\n  \"{key}\": {FormatTextualValue(value)}\n}}";
            if (!inner.EndsWith(',')) inner += ",";
            return inner + $"\n  \"{key}\": {FormatTextualValue(value)}\n}}";
        }
        return trimmed;
    }

    private static string FormatTextualValue(string value)
    {
        if (double.TryParse(value, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out _))
            return value;
        if (bool.TryParse(value, out _)) return value;
        return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    /// <summary>Formatuje (pretty-print) treść edytora.</summary>
    [RelayCommand]
    private void FormatJson()
    {
        if (string.IsNullOrWhiteSpace(Json)) return;
        try
        {
            using var doc = JsonDocument.Parse(Json);
            Json = JsonSerializer.Serialize(doc.RootElement,
                new JsonSerializerOptions { WriteIndented = true });
        }
        catch (JsonException)
        {
            // nieformatujemy nieparsowalnego JSON-a — walidacja pokaże błąd
        }
    }
}