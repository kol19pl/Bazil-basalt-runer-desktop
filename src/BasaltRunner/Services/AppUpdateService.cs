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

    public async Task<AppReleaseInfo?> GetLatestAppReleaseAsync(CancellationToken ct = default)
    {
        var release = await http.GetFromJsonAsync<JsonElement>(
            $"https://api.github.com/repos/{Repo}/releases/latest", cancellationToken: ct);
        var tag = release.GetProperty("tag_name").GetString()!;
        foreach (var a in release.GetProperty("assets").EnumerateArray())
        {
            var name = a.GetProperty("name").GetString() ?? "";
            if (name.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
            {
                return new AppReleaseInfo(
                    tag,
                    a.GetProperty("browser_download_url").GetString()!,
                    a.GetProperty("size").GetInt64());
            }
        }
        return null;
    }

    /// <summary>Pobiera instalator MSI do pliku tymczasowego; zwraca ścieżkę.</summary>
    public async Task<string> DownloadMsiAsync(AppReleaseInfo release, IProgress<string> progress, CancellationToken ct = default)
    {
        var msiPath = Path.Combine(Path.GetTempPath(), $"Bazil-basalt-runer-{release.TagName}.msi");
        using (var resp = await http.GetAsync(release.MsiUrl, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            resp.EnsureSuccessStatusCode();
            var total = resp.Content.Headers.ContentLength ?? release.Size;
            using var fs = File.Create(msiPath);
            var buffer = new byte[81920];
            long done = 0;
            int lastPct = -1;
            await using var net = await resp.Content.ReadAsStreamAsync(ct);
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
        return msiPath;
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
    /// Uruchamia msiexec dla pobranego instalatora i kończy bieżący proces aplikacji.
    /// Zwraca true, gdy msiexec wystartował; przy niepowodzeniu aplikacja kontynuuje pracę.
    /// </summary>
    public static bool RunInstaller(string msiPath)
    {
        try
        {
            Process.Start(new ProcessStartInfo("msiexec", $"/i \"{msiPath}\" /passive") { UseShellExecute = true });
            // krótkie opóźnienie, żeby msiexec zdążył wystartować przed zamknięciem aplikacji
            Thread.Sleep(500);
            return true;
        }
        catch
        {
            return false;
        }
    }
}