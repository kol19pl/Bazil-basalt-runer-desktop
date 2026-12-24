using System.Collections.ObjectModel;
using BasaltRunner.Models;

namespace BasaltRunner.ViewModels;

/// <summary>Buduje listę wszystkich ustawień modelu (edytowalnych i nieedytowalnych) na podstawie ModelEntry.</summary>
public static class ModelSettings
{
    public static List<SettingRow> Build(ModelEntry m) =>
    [
        // --- Podstawowe ---
        new() { Key = "alias", Label = "Alias (nazwa w API)", Group = "Podstawowe", Kind = "text",
                Description = "Nazwa, pod którą model jest rozznawany w żądaniach API." },
        new() { Key = "path", Label = "Plik modelu", Group = "Podstawowe", Kind = "readonly",
                Description = "Ścieżka do pliku .basalt (zmień przez dodanie nowego modelu)." },
        new() { Key = "max-context", Label = "Maksymalny kontekst (tokeny)", Group = "Podstawowe", Kind = "slider",
                Min = 1024, Max = 1048576, Step = 1024,
                Description = "Limit kontekstu. Maksimum zależy od modelu (np. 262144 lub 1048576)." },
        new() { Key = "max-running", Label = "Maks. równoległych żądań", Group = "Podstawowe", Kind = "slider",
                Min = 1, Max = 16, Step = 1,
                Description = "Ile żądań model obsługuje jednocześnie." },

        // --- GPU ---
        new() { Key = "gpu", Label = "GPU", Group = "GPU", Kind = "combo",
                Options = ["0", "1", "2", "3", "all"],
                OptionLabels = ["Karta 0", "Karta 1", "Karta 2", "Karta 3", "Wszystkie karty"],
                Description = "Karta lub wszystkie karty (all) dla multi-GPU." },
        new() { Key = "gpu-mode", Label = "Tryb multi-GPU", Group = "GPU", Kind = "combo",
                Options = ["", "peer", "split", "tensor"],
                OptionLabels = ["Domyślny (pojedyncza karta)", "peer — eksperty na kartach równoległych", "split — podział warstw", "tensor — podział tensorów"],
                Description = "peer/split/tensor — tylko przy kilku kartach." },
        new() { Key = "min-free-vram-mib", Label = "Min. wolna VRAM (MiB)", Group = "GPU", Kind = "slider",
                Min = 0, Max = 8192, Step = 128,
                Description = "Ile VRAM zostawić systemowi." },

        // --- Pamiąć KV ---
        new() { Key = "kv", Label = "Kwantyzacja KV", Group = "Pamięć KV", Kind = "combo",
                Options = ["int8", "fp8", "fp16", "k8v4", "zha"],
                OptionLabels = ["int8 (zalecane)", "fp8", "fp16 (najwyższa jakość)", "k8v4 (długi kontekst)", "zha (eksperymentalne)"],
                Description = "int8/fp16 uniwersalne; fp8/k8v4/zha zależne od modelu." },
        new() { Key = "kv-pool", Label = "Pula KV", Group = "Pamięć KV", Kind = "text",
                Description = "Rozmiar puli KV (zaawansowane). Puste = zarządzana przez silnik." },

        // --- Wizja ---
        new() { Key = "vision", Label = "Obsługa obrazów", Group = "Wizja", Kind = "combo",
                Options = ["", "dynamic", "on", "off", "cpu"],
                OptionLabels = ["Domyślne (wg modelu)", "dynamic", "włączone", "wyłączone", "cpu — dekodowanie klatek na CPU"],
                Description = "dynamic = wg możliwości modelu; off wyłącza wizję; cpu = dekodowanie na CPU." },
        new() { Key = "video-max-tokens", Label = "Maks. tokenów wideo", Group = "Wizja", Kind = "slider",
                Min = 0, Max = 65536, Step = 1024,
                Description = "Limit tokenów dla wideo (wymaga FFmpeg). Suwak nietknięty = wartość silnika." },

        // --- Zachowanie serwera ---
        new() { Key = "idle-sleep", Label = "Uśpienie po bezczynności (s)", Group = "Zachowanie", Kind = "slider",
                Min = 0, Max = 3600, Step = 30,
                Description = "0 = nigdy nie usypiaj." },
        new() { Key = "idle-unload", Label = "Wyładowanie po bezczynności (s)", Group = "Zachowanie", Kind = "slider",
                Min = 0, Max = 7200, Step = 60,
                Description = "0 = nigdy nie wyładowuj. Suwak nietknięty = wartość silnika." },
        new() { Key = "reasoning-effort", Label = "Poziom rozumowania", Group = "Zachowanie", Kind = "combo",
                Options = ["", "none", "low", "medium", "high"],
                OptionLabels = ["Domyślny (z szablonu)", "none — bez myślenia", "low", "medium", "high"],
                Description = "Domyślny poziom myślenia modelu (jeśli template go wspiera)." },
        new() { Key = "grammar", Label = "Gramatyka", Group = "Zachowanie", Kind = "text",
                Description = "Wymuszona gramatyka BNF (zaawansowane). Puste = wyłączona." },

        // --- Próbkowanie ---
        new() { Key = "temperature", Label = "Temperature", Group = "Próbkowanie", Kind = "slider",
                Min = 0, Max = 2, Step = 0.05,
                Description = "0 = greedy (deterministyczne). Puste = wartość silnika." },
        new() { Key = "top_p", Label = "Top-p", Group = "Próbkowanie", Kind = "slider",
                Min = 0, Max = 1, Step = 0.01,
                Description = "1 = wyłączone. Puste = wartość silnika." },
        new() { Key = "top_k", Label = "Top-k", Group = "Próbkowanie", Kind = "slider",
                Min = 0, Max = 256, Step = 1,
                Description = "0 lub -1 = wyłączone. Puste = wartość silnika." },
        new() { Key = "min_p", Label = "Min-p", Group = "Próbkowanie", Kind = "slider",
                Min = 0, Max = 1, Step = 0.01,
                Description = "Odrzucaj tokeny poniżej min_p × p_max. Puste = wartość silnika." },
        new() { Key = "repetition_penalty", Label = "Kara za powtórzenia", Group = "Próbkowanie", Kind = "slider",
                Min = 1, Max = 2, Step = 0.01,
                Description = "1 = wyłączona. Puste = wartość silnika." },
        new() { Key = "penalty_last_n", Label = "Okno kar (tokenów)", Group = "Próbkowanie", Kind = "slider",
                Min = 0, Max = 4096, Step = 16,
                Description = "Okno dla kar za powtórzenia. Puste = 64 (wartość silnika)." },

        // --- Nieedytowalne (informacyjne) ---
        new() { Key = "fit-max-tokens", Label = "Dopasowanie tokenów", Group = "Informacje", Kind = "readonly",
                Description = "Ustawiane automatycznie przez silnik." },
        new() { Key = "kv-pool-note", Label = "Pula KV (silnik)", Group = "Informacje", Kind = "readonly",
                Description = "Zarządzana przez silnik wg dostępnej pamięci." },
    ];

    public static string Get(ModelEntry m, string key) => key switch
    {
        "alias" => m.Alias ?? "",
        "path" => m.Path,
        "max-context" => m.MaxContext?.ToString() ?? "",
        "max-running" => m.MaxRunning?.ToString() ?? "",
        "gpu" => m.Gpu?.ToString() ?? "",
        "gpu-mode" => m.GpuMode ?? "",
        "min-free-vram-mib" => m.MinFreeVramMib?.ToString() ?? "",
        "kv" => m.Kv ?? "",
        "kv-pool" => m.KvPool ?? "",
        "vision" => m.Vision ?? "",
        "video-max-tokens" => m.VideoMaxTokens?.ToString() ?? "",
        "idle-sleep" => m.IdleSleep?.ToString() ?? "",
        "idle-unload" => m.IdleUnload?.ToString() ?? "",
        "reasoning-effort" => m.ReasoningEffort ?? "",
        "grammar" => m.Grammar ?? "",
        "temperature" => m.Temperature?.ToString("0.##") ?? "",
        "top_p" => m.TopP?.ToString("0.##") ?? "",
        "top_k" => m.TopK?.ToString() ?? "",
        "min_p" => m.MinP?.ToString("0.##") ?? "",
        "repetition_penalty" => m.RepetitionPenalty?.ToString("0.##") ?? "",
        "penalty_last_n" => m.PenaltyLastN?.ToString() ?? "",
        _ => "",
    };

    public static void Apply(ModelEntry m, SettingRow row)
    {
        // suwak nietknięty przez użytkownika = pozostaw wartość silnika
        if (row.Kind == "slider" && !row.IsDirty) return;
        var v = row.Current;
        switch (row.Key)
        {
            case "alias": m.Alias = string.IsNullOrWhiteSpace(v) ? null : v; break;
            case "max-context": m.MaxContext = int.TryParse(v, out var mc) ? mc : null; break;
            case "max-running": m.MaxRunning = int.TryParse(v, out var mr) ? mr : null; break;
            case "gpu": m.Gpu = int.TryParse(v, out var g) ? g : null; break;
            case "gpu-mode": m.GpuMode = string.IsNullOrEmpty(v) ? null : v; break;
            case "min-free-vram-mib": m.MinFreeVramMib = int.TryParse(v, out var fv) ? fv : null; break;
            case "kv": m.Kv = string.IsNullOrEmpty(v) ? null : v; break;
            case "kv-pool": m.KvPool = string.IsNullOrWhiteSpace(v) ? null : v; break;
            case "vision": m.Vision = string.IsNullOrEmpty(v) ? null : v; break;
            case "video-max-tokens": m.VideoMaxTokens = int.TryParse(v, out var vmt) ? vmt : null; break;
            case "idle-sleep": m.IdleSleep = int.TryParse(v, out var isl) ? isl : null; break;
            case "idle-unload": m.IdleUnload = int.TryParse(v, out var iul) ? iul : null; break;
            case "grammar": m.Grammar = string.IsNullOrWhiteSpace(v) ? null : v; break;
            case "reasoning-effort": m.ReasoningEffort = string.IsNullOrEmpty(v) ? null : v; break;
            case "temperature": m.Temperature = double.TryParse(v, out var t) ? t : null; break;
            case "top_p": m.TopP = double.TryParse(v, out var tp) ? tp : null; break;
            case "top_k": m.TopK = int.TryParse(v, out var tk) ? tk : null; break;
            case "min_p": m.MinP = double.TryParse(v, out var mp) ? mp : null; break;
            case "repetition_penalty": m.RepetitionPenalty = double.TryParse(v, out var rp) ? rp : null; break;
            case "penalty_last_n": m.PenaltyLastN = int.TryParse(v, out var pl) ? pl : null; break;
        }
    }
}




