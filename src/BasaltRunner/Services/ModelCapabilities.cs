using BasaltRunner.Models;

namespace BasaltRunner.Services;

/// <summary>
/// Możliwości modelu ustalone statycznie na podstawie opisu katalogu.
/// Null = brak danych o możliwościach (nie blokujemy żadnych ustawień).
/// </summary>
public record ModelCapabilityInfo(bool Vision, bool Video, bool Reasoning, int? MaxContext);

/// <summary>
/// Tabela możliwości modeli z katalogu (klucz = RepoId repozytorium na Hugging Face).
/// Źródło: opisy katalogu w ModelCatalogService.Catalog oraz konfiguracja silnika.
/// Dla modeli nierozpoznanych (dodanych ręcznie) fallback: dopasowanie po nazwie pliku.
/// </summary>
public static class ModelCapabilities
{
    private static readonly Dictionary<string, ModelCapabilityInfo> ByRepo =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["jesdga/Qwen4-35B-A3B-Basalt"] = new(Vision: true, Video: true, Reasoning: true, MaxContext: 1_048_576),
            ["jesdga/Qwen3.5-Flash-Next-Basalt"] = new(Vision: true, Video: true, Reasoning: true, MaxContext: 262_144),
            ["jesdga/Qwen3.5-Plus-Basalt"] = new(Vision: true, Video: true, Reasoning: true, MaxContext: 262_144),
            ["jesdga/Qwen3.5-30B-A3B-Basalt"] = new(Vision: true, Video: false, Reasoning: true, MaxContext: 262_144),
            ["jesdga/Qwen3-Coder-30B-Basalt"] = new(Vision: false, Video: false, Reasoning: false, MaxContext: 262_144),
            ["jesdga/Qwen3.8-Flash-Next-Basalt"] = new(Vision: true, Video: true, Reasoning: false, MaxContext: 262_144),
            ["jesdga/Qwen3.8-27B-Basalt"] = new(Vision: true, Video: false, Reasoning: false, MaxContext: null),
            ["jesdga/Qwen3.6-35B-A3B-Basalt"] = new(Vision: true, Video: false, Reasoning: false, MaxContext: 262_144),
            ["jesdga/DeepSeek-V4.1-Flash-1017-Basalt"] = new(Vision: true, Video: false, Reasoning: false, MaxContext: 1_048_576),
            ["jesdga/Hy4-flash-Basalt"] = new(Vision: true, Video: false, Reasoning: false, MaxContext: 1_048_576),
            ["jesdga/Inkling-2-Mini-Basalt"] = new(Vision: true, Video: false, Reasoning: false, MaxContext: 1_048_576),
            ["jesdga/Gemma-4-Basalt"] = new(Vision: true, Video: false, Reasoning: false, MaxContext: 262_144),
            ["jesdga/Mistral-5-Nano-Basalt"] = new(Vision: true, Video: false, Reasoning: false, MaxContext: 1_048_576),
            ["jesdga/Muse-Glimmer-1.5-Basalt"] = new(Vision: true, Video: true, Reasoning: false, MaxContext: 1_048_576),
            ["florian862-art/ERNIE-5.5-Flash-Preview-Basalt"] = new(Vision: false, Video: false, Reasoning: false, MaxContext: 1_048_576),
        };

    /// <summary>Fallback dla modeli spoza katalogu: dopasowanie po nazwie pliku .basalt.</summary>
    private static readonly (string Needle, ModelCapabilityInfo Caps)[] ByFileName =
    [
        ("qwen4", new(Vision: true, Video: true, Reasoning: true, MaxContext: 1_048_576)),
        // "qwen3.5" PRZED "qwen3" — nazwa "qwen3.5-..." zawiera podłańcuch "qwen3",
        // a ogólny fallback nie może przechwycić wariantu 3.5 z błędnymi możliwościami.
        ("qwen3.5-flash", new(Vision: true, Video: true, Reasoning: true, MaxContext: 262_144)),
        ("qwen3.5-plus", new(Vision: true, Video: true, Reasoning: true, MaxContext: 262_144)),
        ("qwen3.5-30b", new(Vision: true, Video: false, Reasoning: true, MaxContext: 262_144)),
        ("qwen3.5", new(Vision: true, Video: false, Reasoning: true, MaxContext: 262_144)),
        ("qwen3-coder", new(Vision: false, Video: false, Reasoning: false, MaxContext: 262_144)),
        ("qwen3.8-flash", new(Vision: true, Video: true, Reasoning: false, MaxContext: 262_144)),
        ("qwen3.8-27b", new(Vision: true, Video: false, Reasoning: false, MaxContext: null)),
        ("qwen3.6", new(Vision: true, Video: false, Reasoning: false, MaxContext: 262_144)),
        ("deepseek", new(Vision: true, Video: false, Reasoning: false, MaxContext: 1_048_576)),
        ("hy4", new(Vision: true, Video: false, Reasoning: false, MaxContext: 1_048_576)),
        ("inkling", new(Vision: true, Video: false, Reasoning: false, MaxContext: 1_048_576)),
        ("gemma", new(Vision: true, Video: false, Reasoning: false, MaxContext: 262_144)),
        ("mistral", new(Vision: true, Video: false, Reasoning: false, MaxContext: 1_048_576)),
        ("muse", new(Vision: true, Video: true, Reasoning: false, MaxContext: 1_048_576)),
        ("ernie", new(Vision: false, Video: false, Reasoning: false, MaxContext: 1_048_576)),
    ];

    /// <summary>
    /// Zwraca możliwości modelu: najpierw po RepoId z katalogu, potem po nazwie pliku.
    /// Brak dopasowania = null (nie blokujemy ustawień).
    /// </summary>
    public static ModelCapabilityInfo? For(ModelEntry m, string? repoId = null)
    {
        if (!string.IsNullOrWhiteSpace(repoId) && ByRepo.TryGetValue(repoId, out var byRepo))
            return byRepo;

        var name = System.IO.Path.GetFileNameWithoutExtension(m.Path);
        if (!string.IsNullOrEmpty(name))
        {
            foreach (var (needle, caps) in ByFileName)
                if (name.Contains(needle, StringComparison.OrdinalIgnoreCase))
                    return caps;
        }
        return null;
    }
}