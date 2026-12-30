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
    /// <summary>Dostępne źródła silnika — kolejność = kolejność na liście w UI (etykiety tłumaczone w locie).</summary>
    // repozytoria ustalone raz; etykiety/opisy tłumaczone leniwie, żeby zmiana języka
    // w UI od razu przekładała się na wyświetlane nazwy (rekordy są immutowalne)
    private static readonly (string Repo, string LabelKey, string DescKey)[] SourceDefs =
    [
        ("dunkman/Basalt-Ampere", "SrcAmpereLabel", "SrcAmpereDesc"),
        ("KurrynDev13/Basalt-Ada", "SrcAdaLabel", "SrcAdaDesc"),
        ("jesdga95/basalt", "SrcGeneralLabel", "SrcGeneralDesc"),
    ];

    /// <summary>Stabilne identyfikatory źródeł (niezależne od kolejności na liście w UI).</summary>
    public const string AmpereRepo = "dunkman/Basalt-Ampere";
    public const string AdaRepo = "KurrynDev13/Basalt-Ada";
    public const string GeneralRepo = "jesdga95/basalt";

    /// <summary>Zwraca źródło o podanym repozytorium; fallback = pierwsze źródło (najstarsze, ogólne).</summary>
    public static EngineSource SourceByRepo(string repo) =>
        Sources.FirstOrDefault(s => string.Equals(s.Repo, repo, StringComparison.OrdinalIgnoreCase))
        ?? Sources[^1];

    private static EngineSource[]? _cachedSources;
    private static string _cachedLang = "";

    public static EngineSource[] Sources
    {
        get
        {
            // cache per język: te same instancje w obrębie języka (referencje w UI
            // jak SelectedEngineSource pozostają ważne), odświeżane przy zmianie języka
            var lang = Localization.Loc.Lang;
            if (_cachedSources is null || _cachedLang != lang)
            {
                _cachedSources =
                [
                    ..SourceDefs.Select(d => new EngineSource(d.Repo, Localization.Loc.T(d.LabelKey), Localization.Loc.T(d.DescKey))),
                ];
                _cachedLang = lang;
            }
            return _cachedSources;
        }
    }

    public async Task<ReleaseInfo?> GetLatestWindowsReleaseAsync(string repo, CancellationToken ct = default)
    {
        var release = await GetJsonAsync<JsonElement>($"https://api.github.com/repos/{repo}/releases/latest", ct);
        return ToReleaseInfo(release);
    }

    /// <summary>Zwraca wszystkie wydania (od najnowszych) posiadające archiwum windows-x64.</summary>
    public async Task<List<ReleaseInfo>> GetWindowsReleasesAsync(string repo, CancellationToken ct = default)
    {
        var result = new List<ReleaseInfo>();
        const int perPage = 100;
        const int maxPages = 5; // safety limit: max 500 releases
        for (int page = 1; page <= maxPages; page++)
        {
            var releases = await GetJsonAsync<List<JsonElement>>(
                $"https://api.github.com/repos/{repo}/releases?per_page={perPage}&page={page}", ct) ?? [];
            if (releases.Count == 0) break; // no more pages
            foreach (var r in releases)
            {
                var info = ToReleaseInfo(r);
                if (info is not null) result.Add(info);
            }
            if (releases.Count < perPage) break; // last page
        }
        return result;
    }

    /// <summary>Żądanie do GitHub API z cache i czytelnym komunikatem przy błędzie (np. rate limit).</summary>
    private async Task<T> GetJsonAsync<T>(string url, CancellationToken ct)
    {
        // GithubCache ogranicza liczbę realnych żądań do api.github.com (limit 60/h na IP)
        var json = await GithubCache.GetJsonAsync(http, url, ct);
        return JsonSerializer.Deserialize<T>(json)
            ?? throw new HttpRequestException(Localization.Loc.T("GitHubApiErrorEmpty"));
    }

    private static ReleaseInfo? ToReleaseInfo(JsonElement release)
    {
        if (!release.TryGetProperty("tag_name", out var tagEl)) return null;
        var tag = tagEl.GetString() ?? "";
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

    /// <summary>Maksymalny czas bezczynności pobierania — brak bajtów przez tyle czasu
    /// oznacza zawieszone połączenie; przerywamy zamiast wisieć wiecznie.</summary>
    private static readonly TimeSpan DownloadIdleTimeout = TimeSpan.FromSeconds(60);

    /// <summary>Pobiera i rozpakowuje wydanie; raport postępu: procent (0-100) + komunikat.</summary>
    public async Task DownloadAndExtractAsync(ReleaseInfo release, string targetDir, IProgress<(int pct, string msg)> progress, CancellationToken ct = default)
    {
        // pobieramy i rozpakowujemy do katalogu tymczasowego; istniejącą instalację
        // podmieniamy dopiero po pełnym sukcesie (bezpieczny powrót przy błędzie)
        var stagingDir = targetDir + ".new-" + Guid.NewGuid().ToString("N")[..8];
        // tag z GitHuba trafia do nazwy pliku — sanityzacja znaków niedozwolonych na dysku
        var safeTag = string.Join('_', release.TagName.Split(Path.GetInvalidFileNameChars()));
        var zipPath = Path.Combine(Path.GetTempPath(), $"basalt-{safeTag}.zip");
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
                while (true)
                {
                    // timeout bezczynności: zawieszone połączenie nie może wisieć wiecznie
                    using var idleCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    idleCts.CancelAfter(DownloadIdleTimeout);
                    try
                    {
                        read = await net.ReadAsync(buffer, idleCts.Token);
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        throw new HttpRequestException(Localization.Loc.T("DownloadStalled"));
                    }
                    if (read <= 0) break;
                    await fs.WriteAsync(buffer.AsMemory(0, read), ct);
                    done += read;
                    var pct = total > 0 ? (int)(done * 100 / total) : 0;
                    if (pct != lastPct)
                    {
                        lastPct = pct;
                        progress.Report((pct, Localization.Loc.F("DownloadingEngine", pct, done / 1_048_576)));
                    }
                }
            }

            progress.Report((100, Localization.Loc.T("ExtractingArchive")));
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
                throw new InvalidOperationException(Localization.Loc.T("ArchiveInvalid"));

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
