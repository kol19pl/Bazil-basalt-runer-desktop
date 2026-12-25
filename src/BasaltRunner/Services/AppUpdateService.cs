using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace BasaltRunner.Services;

public record AppReleaseInfo(string TagName, string MsiUrl, long Size);

/// <summary>
/// Aktualizator aplikacji: sprawdza najnowsze wydanie repozytorium z instalatorem MSI,
/// pobiera go i uruchamia (msiexec podmienia starszą wersję przez MajorUpgrade).
/// </summary>
public class AppUpdateService(HttpClient http)
{
    private const string Repo = "kol19pl/Bazil-basalt-runer-desktop";

    /// <summary>Katalog na pobrane aktualizacje — sprzątany przy starcie aplikacji.</summary>
    public static string UpdateCacheDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BasaltRunner", "updates");

    public async Task<AppReleaseInfo?> GetLatestAppReleaseAsync(CancellationToken ct = default)
    {
        using var resp = await http.GetAsync($"https://api.github.com/repos/{Repo}/releases/latest", ct);
        if (!resp.IsSuccessStatusCode)
            throw new HttpRequestException(Localization.Loc.F("GitHubApiError", (int)resp.StatusCode, Repo));
        var release = await resp.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
        if (!release.TryGetProperty("tag_name", out var tagEl)) return null;
        var tag = tagEl.GetString() ?? "";
        // release bez assets (np. draft) nie ma tego pola — TryGetProperty zamiast GetProperty
        if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
        foreach (var a in assets.EnumerateArray())
        {
            if (!a.TryGetProperty("name", out var nameEl)) continue;
            var name = nameEl.GetString() ?? "";
            if (!name.EndsWith(".msi", StringComparison.OrdinalIgnoreCase)) continue;
            if (!a.TryGetProperty("browser_download_url", out var urlEl)) continue;
            var url = urlEl.GetString();
            if (string.IsNullOrWhiteSpace(url)) continue;
            var size = a.TryGetProperty("size", out var sizeEl) && sizeEl.TryGetInt64(out var s) ? s : 0L;
            return new AppReleaseInfo(tag, url, size);
        }
        return null;
    }

    /// <summary>
    /// Pobiera instalator MSI do katalogu aktualizacji; zwraca ścieżkę.
    /// Pisze do pliku .tmp i dopiero po sukcesie zamienia na docelowy,
    /// żeby nie zostawiać częściowego pliku przy błędzie lub anulowaniu.
    /// </summary>
    public async Task<string> DownloadMsiAsync(AppReleaseInfo release, IProgress<string> progress, CancellationToken ct = default)
    {
        var safeTag = string.Join('_', release.TagName.Split(Path.GetInvalidFileNameChars()));
        if (string.IsNullOrWhiteSpace(safeTag)) safeTag = "latest";
        Directory.CreateDirectory(UpdateCacheDir);
        var msiPath = Path.Combine(UpdateCacheDir, $"Bazil-basalt-runer-{safeTag}.msi");
        var tmpPath = msiPath + ".tmp";
        try
        {
            using (var resp = await http.GetAsync(release.MsiUrl, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                resp.EnsureSuccessStatusCode();
                var total = resp.Content.Headers.ContentLength ?? release.Size;
                await using (var fs = File.Create(tmpPath))
                await using (var net = await resp.Content.ReadAsStreamAsync(ct))
                {
                    var buffer = new byte[81920];
                    long done = 0;
                    int lastPct = -1;
                    int read;
                    while ((read = await net.ReadAsync(buffer, ct)) > 0)
                    {
                        await fs.WriteAsync(buffer.AsMemory(0, read), ct);
                        done += read;
                        var pct = total > 0 ? (int)(done * 100 / total) : 0;
                        if (pct != lastPct)
                        {
                            lastPct = pct;
                            progress.Report(Localization.Loc.F("DownloadingAppUpdate", pct, done / 1_048_576));
                        }
                    }
                }
            }
            // sukces — podmiana nazwy; plik z poprzedniego pobrania nadpisujemy
            if (File.Exists(msiPath)) File.Delete(msiPath);
            File.Move(tmpPath, msiPath);
        }
        catch
        {
            TryDelete(tmpPath);
            throw;
        }
        return msiPath;
    }

    /// <summary>Usuwa pobrane, ale niezainstalowane aktualizacje (starsze lub równe bieżącej wersji).</summary>
    public static void CleanupStaleDownloads()
    {
        try
        {
            if (!Directory.Exists(UpdateCacheDir)) return;
            var current = GetInstalledVersion();
            foreach (var file in Directory.GetFiles(UpdateCacheDir, "Bazil-basalt-runer-*.msi*"))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                var tag = name.StartsWith("Bazil-basalt-runer-", StringComparison.OrdinalIgnoreCase)
                    ? name["Bazil-basalt-runer-".Length..]
                    : "";
                if (string.IsNullOrEmpty(current) || string.IsNullOrEmpty(tag)) continue;
                if (CompareVersionTags(tag, current) <= 0) TryDelete(file);
            }
        }
        catch
        {
            // sprzątanie nie może wywrócić startu aplikacji
        }
    }

    /// <summary>Porównuje tag wydania ("v1.2.3") z wersją zainstalowaną; &gt;0 gdy tag nowszy.</summary>
    private static int CompareVersionTags(string tag, string installed)
    {
        var pa = tag.Trim().TrimStart('v', 'V').Split('.');
        var pb = installed.Split('.');
        for (int i = 0; i < Math.Max(pa.Length, pb.Length); i++)
        {
            int.TryParse(i < pa.Length ? pa[i] : "0", out var na);
            int.TryParse(i < pb.Length ? pb[i] : "0", out var nb);
            if (na != nb) return na.CompareTo(nb);
        }
        return 0;
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* best effort */ }
    }

    /// <summary>Wersja zainstalowanej aplikacji (z atrybutu wersji pliku EXE), np. "1.0.4".</summary>
    public static string GetInstalledVersion()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (exe is null || !File.Exists(exe)) return "";
            var vi = FileVersionInfo.GetVersionInfo(exe);
            var v = vi.FileVersion ?? vi.ProductVersion ?? "";
            // ProductVersion bywa "1.0.4+commit-hash" — odrzucamy hash
            var plus = v.IndexOf('+');
            if (plus >= 0) v = v[..plus];
            // ucinamy część buildu/rewizji: "1.0.4.0" → "1.0.4"
            var parts = v.Split('.');
            return parts.Length >= 3 ? string.Join('.', parts[..3]) : v;
        }
        catch
        {
            return "";
        }
    }

    /// <summary>
    /// Uruchamia msiexec dla pobranego instalatora. Zwraca true, gdy udało się
    /// zainicjować proces instalatora; o weryfikacji, czy instalacja faktycznie
    /// wystartowała, decyduje wywołujący (patrz MainViewModel).
    /// </summary>
    public static bool RunInstaller(string msiPath)
    {
        try
        {
            Process.Start(new ProcessStartInfo("msiexec", $"/i \"{msiPath}\" /passive") { UseShellExecute = true });
            return true;
        }
        catch
        {
            return false;
        }
    }
}