using System.IO;
using System.Text.Json;
using BasaltRunner.Models;

namespace BasaltRunner.Services;

/// <summary>
/// Zapis/odczyt ustawień aplikacji (settings.json) — wyodrębnione z AppSettings,
/// żeby ścieżki katalogów danych mogły być wstrzyknięte w testach.
/// </summary>
public static class SettingsStore
{
    public static string SettingsPath(string dataDir) =>
        Path.Combine(dataDir, "settings.json");

    public static AppSettings Load(string dataDir)
    {
        var path = SettingsPath(dataDir);
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) ?? new AppSettings();
        }
        catch
        {
            // uszkodzony plik: zachowaj kopię i zacznij od domyślnych,
            // żeby użytkownik mógł odzyskać konfigurację z settings.json.corrupt
            try
            {
                if (File.Exists(path))
                    File.Copy(path, path + ".corrupt", overwrite: true);
            }
            catch { /* best effort */ }
        }
        return new AppSettings();
    }

    public static void Save(string dataDir, AppSettings settings)
    {
        Directory.CreateDirectory(dataDir);
        // atomowy zapis: najpierw plik tymczasowy, potem podmiana
        var path = SettingsPath(dataDir);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(settings, AppSettings.JsonOptions));
        File.Move(tmp, path, overwrite: true);
    }
}