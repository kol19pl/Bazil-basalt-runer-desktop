using System.Collections.ObjectModel;
using BasaltRunner.Models;

namespace BasaltRunner.ViewModels;

/// <summary>Buduje listę wszystkich ustawień modelu (edytowalnych i nieedytowalnych) na podstawie ModelEntry.</summary>
public static class ModelSettings
{
    private static string L(string key) => Localization.Loc.T(key);

    private static string L(string key, params object?[] args) => Localization.Loc.F(key, args);

    public static List<SettingRow> Build(ModelEntry m)
    {
        var caps = m.Capabilities;
        var notSupported = L("SettingNotSupportedByModel");

        // Ograniczenie suwaka max-context do realnej pojemności kontekstu modelu.
        double ctxMax = caps?.MaxContext is int ctx && ctx > 0 ? Math.Min(1_048_576, ctx) : 1_048_576;

        var rows = new List<SettingRow>
        {
        // --- Podstawowe ---
        new() { Key = "alias", Label = L("SetAliasLabel"), Group = L("GroupBasic"), Kind = "text",
                Description = L("SetAliasDesc") },
        new() { Key = "path", Label = L("SetPathLabel"), Group = L("GroupBasic"), Kind = "readonly",
                Description = L("SetPathDesc") },
        new() { Key = "max-context", Label = L("SetMaxContextLabel"), Group = L("GroupBasic"), Kind = "slider",
                Min = 1024, Max = ctxMax, Step = 1024,
                Description = caps?.MaxContext is int ctxKnown
                    ? L("SetMaxContextDescMax", ctxKnown)
                    : L("SetMaxContextDesc") },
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

        // --- Pamięć KV ---
        new() { Key = "kv", Label = L("SetKvLabel"), Group = L("GroupKv"), Kind = "combo",
                Options = ["int8", "fp8", "fp16", "k8v4", "zha", "nvfp4"],
                OptionLabels = [L("OptKvInt8"), "fp8", L("OptKvFp16"), L("OptKvK8v4"), L("OptKvZha"), L("OptKvNvfp4")],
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
        new() { Key = "thinking-loop-tokens", Label = L("SetThinkingLoopLabel"), Group = L("GroupBehavior"), Kind = "slider",
                Min = 0, Max = 4096, Step = 16,
                Description = L("SetThinkingLoopDesc") },
        new() { Key = "reasoning-wrap-up", Label = L("SetReasoningWrapUpLabel"), Group = L("GroupBehavior"), Kind = "combo",
                Options = ["", "model", "forced"],
                OptionLabels = [L("OptReasoningWrapUpDefault"), L("OptReasoningWrapUpModel"), L("OptReasoningWrapUpForced")],
                Description = L("SetReasoningWrapUpDesc") },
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
        };

        // Blokuj ustawienia nieobsługiwane przez model.
        if (caps is not null)
        {
            if (!caps.Vision)
                foreach (var r in rows.Where(r => r.Key is "vision" or "video-max-tokens"))
                { r.IsEnabled = false; r.DisabledNote = notSupported; }
            if (!caps.Video)
                foreach (var r in rows.Where(r => r.Key == "video-max-tokens"))
                { r.IsEnabled = false; r.DisabledNote = notSupported; }
            if (!caps.Reasoning)
                foreach (var r in rows.Where(r => r.Key == "reasoning-effort"))
                { r.IsEnabled = false; r.DisabledNote = notSupported; }
        }

        return rows;
    }

    /// <summary>
    /// Wymusza wartości ustawień, których model nie obsługuje (np. zapisane wcześniej w settings.json
    /// albo dopisane ręcznie): nadpisuje nieobsługiwane opcje wartością domyślną (pustą)
    /// i przycina max-context do realnej pojemności kontekstu modelu.
    /// Zwraca true, gdy coś poprawiono — wywołujący wtedy zapisuje ustawienia na dysku.
    /// </summary>
    public static bool ClampToCapabilities(ModelEntry m)
    {
        var caps = m.Capabilities;
        if (caps is null) return false;
        bool changed = false;

        if (!caps.Vision)
        {
            if (!string.IsNullOrEmpty(m.Vision)) { m.Vision = null; changed = true; }
            if (m.VideoMaxTokens is > 0) { m.VideoMaxTokens = null; changed = true; }
        }
        if (!caps.Reasoning)
        {
            if (!string.IsNullOrEmpty(m.ReasoningEffort)) { m.ReasoningEffort = null; changed = true; }
            if (m.ThinkingLoopTokens is > 0) { m.ThinkingLoopTokens = null; changed = true; }
            if (!string.IsNullOrEmpty(m.ReasoningWrapUp)) { m.ReasoningWrapUp = null; changed = true; }
        }
        if (caps.MaxContext is int max && m.MaxContext > max)
        {
            m.MaxContext = max;
            changed = true;
        }
        return changed;
    }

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
        "thinking-loop-tokens" => m.ThinkingLoopTokens?.ToString() ?? "",
        "reasoning-wrap-up" => m.ReasoningWrapUp ?? "",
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
        // opcja nieobsługiwana przez model = nie zapisuj nic
        if (!row.IsEnabled) return;
        // suwak nietknięty przez użytkownika = pozostaw wartość silnika
        if (row.Kind == "slider" && !row.IsDirty) return;
        var v = row.Current;
        // wartości z suwaków są formatowane invariantnie — parsujemy tak samo,
        // niezależnie od kultury systemu (pl-PL używa przecinka dziesiętnego)
        static bool ParseInt(string s, out int result) =>
            int.TryParse(s, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out result);
        static bool ParseDouble(string s, out double result) =>
            double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out result);
        switch (row.Key)
        {
            case "alias": m.Alias = string.IsNullOrWhiteSpace(v) ? null : v; break;
            case "max-context": m.MaxContext = ParseInt(v, out var mc) ? mc : null;
                // safety net: suwak nie może przekroczyć realnej pojemności kontekstu modelu
                if (m.Capabilities?.MaxContext is int ctxCap && m.MaxContext > ctxCap)
                    m.MaxContext = ctxCap;
                break;
            case "max-running": m.MaxRunning = ParseInt(v, out var mr) ? mr : null; break;
            case "gpu":
                m.GpuAll = v == "all";
                m.Gpu = !m.GpuAll && ParseInt(v, out var g) ? g : null;
                break;
            case "gpu-mode": m.GpuMode = string.IsNullOrEmpty(v) ? null : v; break;
            case "min-free-vram-mib": m.MinFreeVramMib = ParseInt(v, out var fv) ? fv : null; break;
            case "kv": m.Kv = string.IsNullOrEmpty(v) ? null : v; break;
            case "kv-pool": m.KvPool = string.IsNullOrWhiteSpace(v) ? null : v; break;
            case "vision": m.Vision = string.IsNullOrEmpty(v) ? null : v; break;
            case "video-max-tokens": m.VideoMaxTokens = ParseInt(v, out var vmt) ? vmt : null; break;
            case "idle-sleep": m.IdleSleep = ParseInt(v, out var isl) ? isl : null; break;
            case "idle-unload": m.IdleUnload = ParseInt(v, out var iul) ? iul : null; break;
            case "grammar": m.Grammar = string.IsNullOrWhiteSpace(v) ? null : v; break;
            case "reasoning-effort": m.ReasoningEffort = string.IsNullOrEmpty(v) ? null : v; break;
            case "thinking-loop-tokens": m.ThinkingLoopTokens = ParseInt(v, out var tlt) ? tlt : null; break;
            case "reasoning-wrap-up": m.ReasoningWrapUp = string.IsNullOrEmpty(v) ? null : v; break;
            case "temperature": m.Temperature = ParseDouble(v, out var t) ? t : null; break;
            case "top_p": m.TopP = ParseDouble(v, out var tp) ? tp : null; break;
            case "top_k": m.TopK = ParseInt(v, out var tk) ? tk : null; break;
            case "min_p": m.MinP = ParseDouble(v, out var mp) ? mp : null; break;
            case "repetition_penalty": m.RepetitionPenalty = ParseDouble(v, out var rp) ? rp : null; break;
            case "penalty_last_n": m.PenaltyLastN = ParseInt(v, out var pl) ? pl : null; break;
        }
    }
}




