using System.IO;
using System.Text.Json;
using BasaltRunner.Models;

namespace BasaltRunner.Services;

/// <summary>
/// Per-model config files (basalt_&lt;alias&gt;_config.json) in the app data directory.
/// Lets users edit a single model's engine settings as raw JSON instead of sliders.
/// The file content is a single EngineModelConfig object (same schema as one entry
/// in basalt_config.json). When present, it overrides the values from settings.json
/// for that model when basalt_config.json is generated.
/// </summary>
public static class ModelConfigService
{
    /// <summary>Path to the per-model config file for the given model.</summary>
    public static string GetConfigPath(ModelEntry model)
    {
        var alias = string.IsNullOrWhiteSpace(model.Alias)
            ? Path.GetFileNameWithoutExtension(model.Path)
            : model.Alias;
        // sanitize alias for use in a filename
        foreach (var c in Path.GetInvalidFileNameChars())
            alias = alias.Replace(c, '_');
        return Path.Combine(AppSettings.DataDirSafe(), $"basalt_{alias}_config.json");
    }

    /// <summary>Reads the per-model config file, or returns null if it doesn't exist or is invalid.</summary>
    public static EngineModelConfig? Read(ModelEntry model)
    {
        var path = GetConfigPath(model);
        if (!File.Exists(path)) return null;
        try
        {
            return JsonSerializer.Deserialize<EngineModelConfig>(File.ReadAllText(path));
        }
        catch (JsonException)
        {
            // uszkodzony JSON — zwróć null; wywołujący mogą poinformować użytkownika
            return null;
        }
        catch (IOException)
        {
            // problem z dostępem do pliku — nie blokuj uruchomienia serwera
            return null;
        }
    }

    /// <summary>Writes the per-model config file (indented, null values omitted).</summary>
    public static void Write(ModelEntry model, EngineModelConfig config)
    {
        var path = GetConfigPath(model);
        Directory.CreateDirectory(AppSettings.DataDirSafe());
        File.WriteAllText(path, JsonSerializer.Serialize(config, AppSettings.JsonOptions));
    }

    /// <summary>Deletes the per-model config file if it exists.</summary>
    public static void Delete(ModelEntry model)
    {
        var path = GetConfigPath(model);
        if (File.Exists(path))
        {
            try { File.Delete(path); } catch { /* best effort */ }
        }
    }

    /// <summary>
    /// Serializes the model's current settings (as they would appear in basalt_config.json)
    /// to indented JSON for display in the editor.
    /// </summary>
    public static string ToJson(ModelEntry model)
    {
        var config = new EngineModelConfig
        {
            Path = model.Path.Replace('\\', '/'),
            Alias = string.IsNullOrWhiteSpace(model.Alias)
                ? Path.GetFileNameWithoutExtension(model.Path)
                : model.Alias,
            Gpu = model.GpuAll ? null : model.Gpu,
            GpuMode = model.GpuMode,
            Kv = model.Kv,
            MaxContext = model.MaxContext,
            MaxRunning = model.MaxRunning,
            Vision = model.Vision,
            IdleSleep = model.IdleSleep,
            MinFreeVramMib = model.MinFreeVramMib,
            KvPool = model.KvPool,
            VideoMaxTokens = model.VideoMaxTokens,
            IdleUnload = model.IdleUnload,
            Grammar = model.Grammar,
            ReasoningEffort = model.ReasoningEffort,
            ThinkingLoopTokens = model.ThinkingLoopTokens,
            ReasoningWrapUp = model.ReasoningWrapUp,
            Temperature = model.Temperature,
            TopP = model.TopP,
            TopK = model.TopK,
            MinP = model.MinP,
            RepetitionPenalty = model.RepetitionPenalty,
            PenaltyLastN = model.PenaltyLastN,
        };
        return JsonSerializer.Serialize(config, AppSettings.JsonOptions);
    }

    /// <summary>
    /// Parses JSON text into an EngineModelConfig. Throws JsonException on invalid input.
    /// </summary>
    public static EngineModelConfig Parse(string json)
    {
        return JsonSerializer.Deserialize<EngineModelConfig>(json)
            ?? throw new JsonException("Empty or invalid JSON.");
    }

    /// <summary>
    /// Applies a per-model config on top of the base config built from settings.json.
    /// The per-model file takes precedence for every property it defines (non-null).
    /// Called from WriteConfig() when a per-model config file exists.
    /// </summary>
    public static void Apply(EngineModelConfig baseConfig, EngineModelConfig override_)
    {
        // "model" (path) and "alias" are always taken from the override if set
        if (!string.IsNullOrEmpty(override_.Path)) baseConfig.Path = override_.Path;
        if (!string.IsNullOrEmpty(override_.Alias)) baseConfig.Alias = override_.Alias;
        if (override_.Gpu.HasValue) baseConfig.Gpu = override_.Gpu;
        if (override_.GpuMode is not null) baseConfig.GpuMode = override_.GpuMode;
        if (override_.Kv is not null) baseConfig.Kv = override_.Kv;
        if (override_.MaxContext.HasValue) baseConfig.MaxContext = override_.MaxContext;
        if (override_.MaxRunning.HasValue) baseConfig.MaxRunning = override_.MaxRunning;
        if (override_.Vision is not null) baseConfig.Vision = override_.Vision;
        if (override_.IdleSleep.HasValue) baseConfig.IdleSleep = override_.IdleSleep;
        if (override_.MinFreeVramMib.HasValue) baseConfig.MinFreeVramMib = override_.MinFreeVramMib;
        if (override_.KvPool is not null) baseConfig.KvPool = override_.KvPool;
        if (override_.VideoMaxTokens.HasValue) baseConfig.VideoMaxTokens = override_.VideoMaxTokens;
        if (override_.IdleUnload.HasValue) baseConfig.IdleUnload = override_.IdleUnload;
        if (override_.Grammar is not null) baseConfig.Grammar = override_.Grammar;
        if (override_.ReasoningEffort is not null) baseConfig.ReasoningEffort = override_.ReasoningEffort;
        if (override_.ThinkingLoopTokens.HasValue) baseConfig.ThinkingLoopTokens = override_.ThinkingLoopTokens;
        if (override_.ReasoningWrapUp is not null) baseConfig.ReasoningWrapUp = override_.ReasoningWrapUp;
        if (override_.Temperature.HasValue) baseConfig.Temperature = override_.Temperature;
        if (override_.TopP.HasValue) baseConfig.TopP = override_.TopP;
        if (override_.TopK.HasValue) baseConfig.TopK = override_.TopK;
        if (override_.MinP.HasValue) baseConfig.MinP = override_.MinP;
        if (override_.RepetitionPenalty.HasValue) baseConfig.RepetitionPenalty = override_.RepetitionPenalty;
        if (override_.PenaltyLastN.HasValue) baseConfig.PenaltyLastN = override_.PenaltyLastN;

        // thinking / reasoning
        if (override_.ReasoningBudgetTokens.HasValue) baseConfig.ReasoningBudgetTokens = override_.ReasoningBudgetTokens;
        if (override_.AnswerRoom is not null) baseConfig.AnswerRoom = override_.AnswerRoom;
        if (override_.ThinkingMaxCodeblocks.HasValue) baseConfig.ThinkingMaxCodeblocks = override_.ThinkingMaxCodeblocks;
        if (override_.Terse.HasValue) baseConfig.Terse = override_.Terse;

        // GPU / pamięć
        if (override_.GpuShare is not null) baseConfig.GpuShare = override_.GpuShare;
        if (override_.PeerReserveMib.HasValue) baseConfig.PeerReserveMib = override_.PeerReserveMib;
        if (override_.VramReserveMib.HasValue) baseConfig.VramReserveMib = override_.VramReserveMib;
        if (override_.RamReserveMib.HasValue) baseConfig.RamReserveMib = override_.RamReserveMib;
        if (override_.MinFreeVramWait.HasValue) baseConfig.MinFreeVramWait = override_.MinFreeVramWait;

        // KV cache
        if (override_.KvResident is not null) baseConfig.KvResident = override_.KvResident;
        if (override_.KvDisk is not null) baseConfig.KvDisk = override_.KvDisk;

        // eksperci / drafter
        if (override_.ExpertCache is not null) baseConfig.ExpertCache = override_.ExpertCache;
        if (override_.ResidentExperts.HasValue) baseConfig.ResidentExperts = override_.ResidentExperts;
        if (override_.ResidentBudgetGib.HasValue) baseConfig.ResidentBudgetGib = override_.ResidentBudgetGib;
        if (override_.MmapExperts.HasValue) baseConfig.MmapExperts = override_.MmapExperts;
        if (override_.Spec.HasValue) baseConfig.Spec = override_.Spec;
        if (override_.Drafter is not null) baseConfig.Drafter = override_.Drafter;
        if (override_.SuffixDraft.HasValue) baseConfig.SuffixDraft = override_.SuffixDraft;

        // prompt / sesja
        if (override_.Prefill is not null) baseConfig.Prefill = override_.Prefill;
        if (override_.FitMaxTokens.HasValue) baseConfig.FitMaxTokens = override_.FitMaxTokens;
        if (override_.ScriptFilter is not null) baseConfig.ScriptFilter = override_.ScriptFilter;
        if (override_.StallSeconds.HasValue) baseConfig.StallSeconds = override_.StallSeconds;
        if (override_.PromptCache.HasValue) baseConfig.PromptCache = override_.PromptCache;

        // próbkowanie (dodatkowe)
        if (override_.PresencePenalty.HasValue) baseConfig.PresencePenalty = override_.PresencePenalty;
        if (override_.FrequencyPenalty.HasValue) baseConfig.FrequencyPenalty = override_.FrequencyPenalty;
        if (override_.Seed.HasValue) baseConfig.Seed = override_.Seed;
        if (override_.ThinkingTemperature.HasValue) baseConfig.ThinkingTemperature = override_.ThinkingTemperature;
    }
}