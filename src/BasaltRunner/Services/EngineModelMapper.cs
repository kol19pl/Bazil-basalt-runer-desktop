using System.IO;
using BasaltRunner.Models;

namespace BasaltRunner.Services;

/// <summary>
/// Jedyne miejsce mapowania ModelEntry (settings.json) na EngineModelConfig (basalt_config.json).
/// Wcześniejsza duplikacja (WriteConfig + ModelConfigService.ToJson) groziła dryfem przy dodawaniu pól.
/// </summary>
public static class EngineModelMapper
{
    /// <summary>
    /// Mapuje model na wpis konfiguracyjny silnika.
    /// </summary>
    /// <param name="m">Model z ustawień aplikacji.</param>
    /// <param name="pathOverride">
    /// Ścieżka do pliku .basalt jak ma trafić do configu (już względem folderu silnika,
    /// z forward-slashami). Pominięta = użyta zostanie ścieżka z modelu po sanityzacji.
    /// </param>
    public static EngineModelConfig Map(ModelEntry m, string? pathOverride = null) => new()
    {
        Path = (pathOverride ?? m.Path).Replace('\\', '/'),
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
    };

    /// <summary>
    /// Zwraca ścieżkę pliku modelu względną względem folderu silnika, jeśli plik leży
    /// w nim lub pod nim (inaczej zwraca ścieżkę oryginalną z forward-slashami).
    /// </summary>
    public static string RelativePath(string path, string engineDir)
    {
        if (!Path.IsPathRooted(path)) return path.Replace('\\', '/');
        var engineFull = Path.GetFullPath(engineDir);
        var full = Path.GetFullPath(path);
        // prefiks z separatorem, żeby nie pasować do np. "...\engine2"
        if (full.StartsWith(engineFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return Path.GetRelativePath(engineFull, full).Replace('\\', '/');
        return path.Replace('\\', '/');
    }
}