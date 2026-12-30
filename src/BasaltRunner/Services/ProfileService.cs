using System.IO;
using System.Text.Json;
using BasaltRunner.Models;

namespace BasaltRunner.Services;

/// <summary>Represents a named configuration profile for a model.</summary>
public record ConfigProfile(string Name, string Json, DateTime CreatedAt, bool IsActive);

/// <summary>
/// Manages named configuration profiles per model.
/// Profiles are stored as individual JSON files in a "profiles" subdirectory
/// under the app data directory, organized by model alias.
/// </summary>
public static class ProfileService
{
    /// <summary>Returns the profiles directory for the given model.</summary>
    public static string GetProfilesDir(ModelEntry model)
    {
        var alias = string.IsNullOrWhiteSpace(model.Alias)
            ? Path.GetFileNameWithoutExtension(model.Path)
            : model.Alias;
        foreach (var c in Path.GetInvalidFileNameChars())
            alias = alias.Replace(c, '_');
        return Path.Combine(AppSettings.DataDirSafe(), "profiles", alias);
    }

    /// <summary>Returns the file path for a named profile.</summary>
    public static string GetProfilePath(ModelEntry model, string name)
    {
        var safeName = name;
        foreach (var c in Path.GetInvalidFileNameChars())
            safeName = safeName.Replace(c, '_');
        return Path.Combine(GetProfilesDir(model), $"{safeName}.json");
    }

    /// <summary>Lists all profiles for the given model, sorted by name.</summary>
    public static List<ConfigProfile> List(ModelEntry model)
    {
        var dir = GetProfilesDir(model);
        if (!Directory.Exists(dir)) return [];
        var profiles = new List<ConfigProfile>();
        foreach (var file in Directory.GetFiles(dir, "*.json"))
        {
            try
            {
                var name = Path.GetFileNameWithoutExtension(file);
                var json = File.ReadAllText(file);
                var info = new FileInfo(file);
                var isActive = IsProfileActive(model, name);
                profiles.Add(new ConfigProfile(name, json, info.CreationTimeUtc, isActive));
            }
            catch { /* skip unreadable files */ }
        }
        return profiles.OrderBy(p => p.Name).ToList();
    }

    /// <summary>Saves a profile (creates or overwrites).</summary>
    public static void Save(ModelEntry model, string name, string json)
    {
        var dir = GetProfilesDir(model);
        Directory.CreateDirectory(dir);
        var path = GetProfilePath(model, name);
        File.WriteAllText(path, json);
    }

    /// <summary>Deletes a profile by name.</summary>
    public static void Delete(ModelEntry model, string name)
    {
        var path = GetProfilePath(model, name);
        try { if (File.Exists(path)) File.Delete(path); } catch { /* best effort */ }
        // also remove from active marker
        DeleteActiveMarker(model);
    }

    /// <summary>Marks a profile as the active one for this model.</summary>
    public static void SetActive(ModelEntry model, string name)
    {
        var dir = GetProfilesDir(model);
        Directory.CreateDirectory(dir);
        var markerPath = Path.Combine(dir, ".active");
        File.WriteAllText(markerPath, name);
    }

    /// <summary>Returns the name of the active profile, or null if none.</summary>
    public static string? GetActive(ModelEntry model)
    {
        var dir = GetProfilesDir(model);
        var markerPath = Path.Combine(dir, ".active");
        try
        {
            if (File.Exists(markerPath))
            {
                var name = File.ReadAllText(markerPath).Trim();
                return string.IsNullOrEmpty(name) ? null : name;
            }
        }
        catch { /* best effort */ }
        return null;
    }

    /// <summary>Checks if a profile is the active one.</summary>
    public static bool IsProfileActive(ModelEntry model, string name)
        => string.Equals(GetActive(model), name, StringComparison.OrdinalIgnoreCase);

    private static void DeleteActiveMarker(ModelEntry model)
    {
        var dir = GetProfilesDir(model);
        var markerPath = Path.Combine(dir, ".active");
        try { if (File.Exists(markerPath)) File.Delete(markerPath); } catch { }
    }

    /// <summary>Loads the active profile's JSON, or falls back to the per-model config file, or null.</summary>
    public static string? LoadActiveJson(ModelEntry model)
    {
        var activeName = GetActive(model);
        if (activeName is null) return null;
        var path = GetProfilePath(model, activeName);
        try
        {
            if (File.Exists(path)) return File.ReadAllText(path);
        }
        catch { }
        return null;
    }

    /// <summary>Applies the active profile to the per-model config file (so the engine picks it up).</summary>
    public static void ApplyActiveToConfig(ModelEntry model)
    {
        var json = LoadActiveJson(model);
        if (json is null) return;
        try
        {
            var config = JsonSerializer.Deserialize<EngineModelConfig>(json);
            if (config is not null)
                ModelConfigService.Write(model, config);
        }
        catch { /* invalid profile JSON — don't block */ }
    }
}