using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace BasaltRunner.Services;

public record ReleaseInfo(string TagName, string ZipUrl, long Size);

/// <summary>Źródło silnika (repozytorium GitHub) wraz z opisem dla UI.</summary>
public record EngineSource(string Repo, string Label, string Description)
{
    public string RepoUrl => $"https://github.com/{Repo}";
}

public class EngineService(HttpClient http)
{
    /// <summary>Dostępne źródła silnika — kolejność = kolejność na liście w UI.</summary>
    public static readonly EngineSource[] Sources =
    [
        new("dunkman/Basalt-Ampere", "Basalt Ampere (RTX 30xx)",
            "Wariant zoptymalizowany dla kart NVIDIA Ampere (RTX 30-series, sm_86)."),
        new("KurrynDev13/Basalt-Ada", "Basalt Ada (RTX 40xx)",
            "Wariant dla kart NVIDIA Ada Lovelace (RTX 40-series, sm_89)."),
        new("jesdga95/basalt", "Basalt (ogólny)",
            "Ogólne wydanie silnika Basalt — dla pozostałych kart / brak detekcji."),
    ];

    public async Task<ReleaseInfo?> GetLatestWindowsReleaseAsync(string repo, CancellationToken ct = default)
    {
        http.DefaultRequestHeaders.UserAgent.ParseAdd("BasaltRunner");
        var release = await http.GetFromJsonAsync<JsonElement>($"https://api.github.com/repos/{repo}/releases/latest", cancellationToken: ct);
        return ToReleaseInfo(release);
    }

    /// <summary>Zwraca wszystkie wydania (od najnowszych) posiadające archiwum windows-x64.</summary>
    public async Task<List<ReleaseInfo>> GetWindowsReleasesAsync(string repo, CancellationToken ct = default)
    {
        http.DefaultRequestHeaders.UserAgent.ParseAdd("BasaltRunner");
        var releases = await http.GetFromJsonAsync<List<JsonElement>>(
            $"https://api.github.com/repos/{repo}/releases?per_page=30", cancellationToken: ct) ?? [];
        var result = new List<ReleaseInfo>();
        foreach (var r in releases)
        {
            var info = ToReleaseInfo(r);
            if (info is not null) result.Add(info);
        }
        return result;
    }

    private static ReleaseInfo? ToReleaseInfo(JsonElement release)
    {
        var tag = release.GetProperty("tag_name").GetString()!;
        JsonElement? asset = null;
        foreach (var a in release.GetProperty("assets").EnumerateArray())
        {
            var name = a.GetProperty("name").GetString() ?? "";
            if (name.Contains("windows-x64") && name.EndsWith(".zip"))
            {
                asset = a;
                break;
            }
        }
        if (asset is null) return null;
        return new ReleaseInfo(
            tag,
            asset.Value.GetProperty("browser_download_url").GetString()!,
            asset.Value.GetProperty("size").GetInt64());
    }

    public async Task DownloadAndExtractAsync(ReleaseInfo release, string targetDir, IProgress<string> progress, CancellationToken ct = default)
    {
        // pobieramy i rozpakowujemy do katalogu tymczasowego; istniejącą instalację
        // podmieniamy dopiero po pełnym sukcesie (bezpieczny powrót przy błędzie)
        var stagingDir = targetDir + ".new-" + Guid.NewGuid().ToString("N")[..8];
        var zipPath = Path.Combine(Path.GetTempPath(), $"basalt-{release.TagName}.zip");
        try
        {
            Directory.CreateDirectory(stagingDir);
            using (var resp = await http.GetAsync(release.ZipUrl, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                resp.EnsureSuccessStatusCode();
                var total = resp.Content.Headers.ContentLength ?? release.Size;
                using var fs = File.Create(zipPath);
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
                        progress.Report($"Pobieranie silnika: {pct}% ({done / 1_048_576} MB)");
                    }
                }
            }

            progress.Report("Rozpakowywanie archiwum...");
            ZipFile.ExtractToDirectory(zipPath, stagingDir);

            // archives unpack into a single top-level folder; flatten it
            var dirs = Directory.GetDirectories(stagingDir);
            if (dirs.Length == 1 && !File.Exists(Path.Combine(stagingDir, "bin", "basalt.exe")))
            {
                foreach (var entry in Directory.GetFileSystemEntries(dirs[0]))
                    Directory.Move(entry, Path.Combine(stagingDir, Path.GetFileName(entry)));
                Directory.Delete(dirs[0], true);
            }

            if (!File.Exists(Path.Combine(stagingDir, "bin", "basalt.exe")))
                throw new InvalidOperationException("Archiwum nie zawiera bin/basalt.exe — spróbuj pobrać silnik ponownie.");

            // atomowa podmiana: stara instalacja → .old, nowa → docelowa, stary katalog → usunięty
            var oldDir = targetDir + ".old";
            if (Directory.Exists(oldDir)) Directory.Delete(oldDir, true);
            if (Directory.Exists(targetDir)) Directory.Move(targetDir, oldDir);
            try
            {
                Directory.Move(stagingDir, targetDir);
            }
            catch
            {
                if (Directory.Exists(oldDir) && !Directory.Exists(targetDir))
                    Directory.Move(oldDir, targetDir);
                throw;
            }
            if (Directory.Exists(oldDir)) Directory.Delete(oldDir, true);
        }
        finally
        {
            try { File.Delete(zipPath); } catch { /* best effort */ }
            if (Directory.Exists(stagingDir))
            {
                try { Directory.Delete(stagingDir, true); } catch { /* best effort */ }
            }
        }
    }
}
