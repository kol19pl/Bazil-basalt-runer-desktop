using System.Collections.ObjectModel;
using BasaltRunner.Models;

namespace BasaltRunner.ViewModels;

/// <summary>Buduje listę wszystkich ustawień modelu (edytowalnych i nieedytowalnych) na podstawie ModelEntry.</summary>
public static class ModelSettings
{
    private static string L(string key) => Localization.Loc.T(key);

    public static List<SettingRow> Build(ModelEntry m) =>
    [
        // --- Podstawowe ---
        new() { Key = "alias", Label = L("SetAliasLabel"), Group = L("GroupBasic"), Kind = "text",
                Description = L("SetAliasDesc") },
        new() { Key = "path", Label = L("SetPathLabel"), Group = L("GroupBasic"), Kind = "readonly",
                Description = L("SetPathDesc") },
        new() { Key = "max-context", Label = L("SetMaxContextLabel"), Group = L("GroupBasic"), Kind = "slider",
                Min = 1024, Max = 1048576, Step = 1024,
                Description = L("SetMaxContextDesc") },
        new() { Key = "max-running", Label = L("SetMaxRunningLabel"), Group = L("GroupBasic"), Kind = "slider",
                Min = 1, Max = 16, Step = 1,
                Description = L("SetMaxRunningDesc") },

        // --- GPU ---
        new() { Key = "gpu", Label = L("SetGpuLabel"), Group = L("GroupGpu"), Kind = "combo",
                Options = ["0", "1", "2", "3", "all"],
                OptionLabels = [L("OptCard0"), L("OptCard1"), L("OptCard2"), L("OptCard3"), L("OptAllCards")],
                Description = L("SetGpuDesc") },
        new() { Key = "gpu-mode", Label = L("SetGpuModeLabel"), Group = L("GroupGpu"), Kind = "combo",
                Options = ["", "peer", "split", "tensor"],
                OptionLabels = [L("OptGpuDefault"), L("OptGpuPeer"), L("OptGpuSplit"), L("OptGpuTensor")],
                Description = L("SetGpuModeDesc") },
        new() { Key = "min-free-vram-mib", Label = L("SetMinFreeVramLabel"), Group = L("GroupGpu"), Kind = "slider",
                Min = 0, Max = 8192, Step = 128,
                Description = L("SetMinFreeVramDesc") },

        // --- Pamiąć KV ---
        new() { Key = "kv", Label = L("SetKvLabel"), Group = L("GroupKv"), Kind = "combo",
                Options = ["int8", "fp8", "fp16", "k8v4", "zha"],
                OptionLabels = [L("OptKvInt8"), "fp8", L("OptKvFp16"), L("OptKvK8v4"), L("OptKvZha")],
                Description = L("SetKvDesc") },
        new() { Key = "kv-pool", Label = L("SetKvPoolLabel"), Group = L("GroupKv"), Kind = "text",
                Description = L("SetKvPoolDesc") },

        // --- Wizja ---
        new() { Key = "vision", Label = L("SetVisionLabel"), Group = L("GroupVision"), Kind = "combo",
                Options = ["", "dynamic", "on", "off", "cpu"],
                OptionLabels = [L("OptVisionDefault"), "dynamic", L("OptVisionOn"), L("OptVisionOff"), L("OptVisionCpu")],
                Description = L("SetVisionDesc") },
        new() { Key = "video-max-tokens", Label = L("SetVideoMaxTokensLabel"), Group = L("GroupVision"), Kind = "slider",
                Min = 0, Max = 65536, Step = 1024,
                Description = L("SetVideoMaxTokensDesc") },

        // --- Zachowanie serwera ---
        new() { Key = "idle-sleep", Label = L("SetIdleSleepLabel"), Group = L("GroupBehavior"), Kind = "slider",
                Min = 0, Max = 3600, Step = 30,
                Description = L("SetIdleSleepDesc") },
        new() { Key = "idle-unload", Label = L("SetIdleUnloadLabel"), Group = L("GroupBehavior"), Kind = "slider",
                Min = 0, Max = 7200, Step = 60,
                Description = L("SetIdleUnloadDesc") },
        new() { Key = "reasoning-effort", Label = L("SetReasoningLabel"), Group = L("GroupBehavior"), Kind = "combo",
                Options = ["", "none", "low", "medium", "high"],
                OptionLabels = [L("OptReasoningDefault"), L("OptReasoningNone"), "low", "medium", "high"],
                Description = L("SetReasoningDesc") },
        new() { Key = "grammar", Label = L("SetGrammarLabel"), Group = L("GroupBehavior"), Kind = "text",
                Description = L("SetGrammarDesc") },

        // --- Próbkowanie ---
        new() { Key = "temperature", Label = "Temperature", Group = L("GroupSampling"), Kind = "slider",
                Min = 0, Max = 2, Step = 0.05,
                Description = L("SetTemperatureDesc") },
        new() { Key = "top_p", Label = "Top-p", Group = L("GroupSampling"), Kind = "slider",
                Min = 0, Max = 1, Step = 0.01,
                Description = L("SetTopPDesc") },
        new() { Key = "top_k", Label = "Top-k", Group = L("GroupSampling"), Kind = "slider",
                Min = 0, Max = 256, Step = 1,
                Description = L("SetTopKDesc") },
        new() { Key = "min_p", Label = "Min-p", Group = L("GroupSampling"), Kind = "slider",
                Min = 0, Max = 1, Step = 0.01,
                Description = L("SetMinPDesc") },
        new() { Key = "repetition_penalty", Label = L("SetRepPenaltyLabel"), Group = L("GroupSampling"), Kind = "slider",
                Min = 1, Max = 2, Step = 0.01,
                Description = L("SetRepPenaltyDesc") },
        new() { Key = "penalty_last_n", Label = L("SetPenaltyLastNLabel"), Group = L("GroupSampling"), Kind = "slider",
                Min = 0, Max = 4096, Step = 16,
                Description = L("SetPenaltyLastNDesc") },

        // --- Nieedytowalne (informacyjne) ---
        new() { Key = "fit-max-tokens", Label = L("SetFitMaxTokensLabel"), Group = L("GroupInfo"), Kind = "readonly",
                Description = L("SetFitMaxTokensDesc") },
        new() { Key = "kv-pool-note", Label = L("SetKvPoolNoteLabel"), Group = L("GroupInfo"), Kind = "readonly",
                Description = L("SetKvPoolNoteDesc") },
    ];

    public static string Get(ModelEntry m, string key) => key switch
    {
        "alias" => m.Alias ?? "",
        "path" => m.Path,
        "max-context" => m.MaxContext?.ToString() ?? "",
        "max-running" => m.MaxRunning?.ToString() ?? "",
        "gpu" => m.GpuAll ? "all" : m.Gpu?.ToString() ?? "",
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
            case "gpu":
                m.GpuAll = v == "all";
                m.Gpu = !m.GpuAll && int.TryParse(v, out var g) ? g : null;
                break;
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




