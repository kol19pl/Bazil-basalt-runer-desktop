using System.Collections;
using System.Globalization;
using System.IO;
using System.Resources;
using BasaltRunner.Localization;
using BasaltRunner.Models;
using BasaltRunner.Services;
using Xunit;

namespace BasaltRunner.Tests;

/// <summary>
/// Spójność kluczy lokalizacyjnych: każdy klucz używany w kodzie (i w XAML przez
/// TrKeyConverter/TrFormatConverter) musi istnieć w neutralnym Strings.resx.
/// Test czyta resx bezpośrednio (ResourceManager w testach nie ma satellite assemblies).
/// </summary>
public class LocalizationConsistencyTests
{
    private static string ResxPath(string lang)
    {
        // testy uruchamiamy z bin/Debug/... — .resx leży 4 pozioby wyżej w repo
        var dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && dir is not null; i++)
        {
            var candidate = Path.Combine(dir, "src", "BasaltRunner", "Localization", $"Strings{lang}.resx");
            if (File.Exists(candidate)) return candidate;
            var parent = Path.GetDirectoryName(dir)?.TrimEnd(Path.DirectorySeparatorChar);
            if (parent is null || parent == dir) break;
            dir = parent;
        }
        throw new FileNotFoundException($"Nie znaleziono Strings{lang}.resx od {AppContext.BaseDirectory}");
    }

    private static HashSet<string> ReadKeys(string path)
    {
        var doc = new System.Xml.XmlDocument();
        doc.Load(path);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (System.Xml.XmlElement data in doc.SelectNodes("//data")!)
            keys.Add(data.GetAttribute("name"));
        return keys;
    }

    [Fact]
    public void Neutral_resx_has_no_duplicate_keys()
    {
        var path = ResxPath("");
        var doc = new System.Xml.XmlDocument();
        doc.Load(path);
        var names = new List<string>();
        foreach (System.Xml.XmlElement data in doc.SelectNodes("//data")!)
            names.Add(data.GetAttribute("name"));
        var dupes = names.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.True(dupes.Count == 0, $"Zduplikowane klucze w Strings.resx: {string.Join(", ", dupes)}");
    }

    [Fact]
    public void Pl_and_en_have_same_keys_as_neutral()
    {
        var neutral = ReadKeys(ResxPath(""));
        var pl = ReadKeys(ResxPath(".pl"));
        var en = ReadKeys(ResxPath(".en"));
        var missingPl = neutral.Except(pl).ToList();
        var missingEn = neutral.Except(en).ToList();
        Assert.True(missingPl.Count == 0, $"Braki w Strings.pl.resx: {string.Join(", ", missingPl)}");
        Assert.True(missingEn.Count == 0, $"Braki w Strings.en.resx: {string.Join(", ", missingEn)}");
    }

    [Theory]
    [InlineData("ServerStopped")]
    [InlineData("EngineReady")]
    [InlineData("DownloadStalled")]
    [InlineData("GitHubRateLimited")]
    [InlineData("ModelAlreadyAdded")]
    [InlineData("Hint_model")]
    [InlineData("Hint_expert_profile")]
    [InlineData("InstallerSizeMismatch")]
    public void Recently_added_keys_exist_in_all_languages(string key)
    {
        Assert.True(ReadKeys(ResxPath("")).Contains(key), $"Brak klucza {key} w Strings.resx");
        Assert.True(ReadKeys(ResxPath(".pl")).Contains(key), $"Brak klucza {key} w Strings.pl.resx");
        Assert.True(ReadKeys(ResxPath(".en")).Contains(key), $"Brak klucza {key} w Strings.en.resx");
    }

    [Fact]
    public void Loc_T_falls_back_to_key_for_unknown()
    {
        // nieznany klucz → zwracany klucz (zachowanie Loc.T)
        Assert.Equal("TotallyUnknownKey123", Loc.T("TotallyUnknownKey123"));
    }
}