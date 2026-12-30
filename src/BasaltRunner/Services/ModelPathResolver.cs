using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace BasaltRunner.Services;

/// <summary>
/// Czysta logika parsowania ścieżek i opisów modeli — wyodrębniona z MainViewModel,
/// żeby była testowalna bez uruchamiania WPF.
/// </summary>
public static class ModelPathResolver
{
    /// <summary>
    /// Znajduje rzeczywistą ścieżkę pliku modelu: pełna ścieżka, folder modeli lub katalog silnika.
    /// Zwraca null gdy plik nie istnieje w żadnej z lokalizacji.
    /// </summary>
    public static string? Resolve(string? modelPath, string modelsDir, string engineDir)
    {
        if (string.IsNullOrWhiteSpace(modelPath)) return null;
        if (Path.IsPathRooted(modelPath) && File.Exists(modelPath)) return modelPath;

        var candidates = new List<string>();
        var name = Path.GetFileName(modelPath);
        if (!string.IsNullOrEmpty(name))
        {
            candidates.Add(Path.Combine(modelsDir, name));
            candidates.Add(Path.Combine(engineDir, modelPath));
        }
        if (Path.IsPathRooted(modelPath)) candidates.Add(modelPath);
        return candidates.FirstOrDefault(File.Exists);
    }
}

/// <summary>
/// Wyciąganie maksymalnego kontekstu modelu z opisu katalogu, np. "Kontekst 262K tokenów" → 268288 (262*1024).
/// </summary>
public static class ContextParser
{
    /// <summary>
    /// Zwraca maksymalny kontekst w tokenach (K = *1024, M = *1024*1024) lub null gdy nie da się sparsować.
    /// </summary>
    public static int? Parse(string? description)
    {
        if (string.IsNullOrEmpty(description)) return null;
        var m = Regex.Match(description, @"(\d+(?:[.,]\d+)?)\s*[KkMm]");
        if (!m.Success) return null;
        // przecinek jako separator dziesiętny (np. "1,5K") — zamiana na kropkę,
        // bo NumberStyles.Number w kulturze invariant traktowałby go jako separator tysięcy
        var numText = m.Groups[1].Value.Replace(',', '.');
        if (!double.TryParse(numText, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return null;
        var unit = description[m.Index + m.Length - 1];
        var tokens = unit is 'K' or 'k' ? n * 1024 : n * 1024 * 1024;
        return tokens > int.MaxValue ? null : (int)tokens;
    }
}