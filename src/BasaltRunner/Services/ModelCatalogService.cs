using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BasaltRunner.Services;

public record CatalogFile(string FileName, long Size);

/// <summary>Wspólny interfejs pozycji katalogu — statyczna (lokalizowana) i dynamiczna (z Hugging Face).</summary>
public interface ICatalogEntry
{
    string RepoId { get; }
    string Title { get; }
    string Description { get; }
    string Details { get; }
    /// <summary>True dla modeli zalecanych (wydawca jesdga) — na górze listy katalogu.</summary>
    bool IsRecommended { get; }
    long Downloads { get; }
    long Likes { get; }
}

public record CatalogItem(string RepoId, string Title, string DescriptionKey, string DetailsKey) : ICatalogEntry
{
    /// <summary>Opis tłumaczony leniwie — zmiana języka od razu odświeża widok.</summary>
    public string Description => Localization.Loc.T(DescriptionKey);
    public string Details => Localization.Loc.T(DetailsKey);
    public bool IsRecommended => RepoId.StartsWith("jesdga/", StringComparison.OrdinalIgnoreCase);
    public long Downloads => 0;
    public long Likes => 0;
}

/// <summary>Pozycja katalogu pobrana dynamicznie z Hugging Face (statystyki, zalecane wg wydawcy).</summary>
public sealed record HfCatalogEntry(string RepoId, string Title, string? BaseModel, long Downloads, long Likes) : ICatalogEntry
{
    public bool IsRecommended => RepoId.StartsWith("jesdga/", StringComparison.OrdinalIgnoreCase);
    public string Description => string.IsNullOrWhiteSpace(BaseModel)
        ? Localization.Loc.T("CatDynamicDesc")
        : Localization.Loc.F("CatDynamicBaseModel", BaseModel);
    public string Details => Localization.Loc.T("CatDynamicDetails");
}
public class ModelCatalogService(HttpClient http)
{
    /// <summary>Opisy katalogu pod klucze lokalizacyjne (tłumaczone w locie wg bieżącego języka).</summary>
    public static CatalogItem[] Catalog =>
    [
        new("jesdga/Qwen4-35B-A3B-Basalt", "Qwen4-35B-A3B",
            "CatQwen4Desc", "CatQwen4Details"),
        new("jesdga/Qwen3.8-Flash-Next-Basalt", "Qwen3.8-Flash-Next",
            "CatQwen38FlashDesc", "CatQwen38FlashDetails"),
        new("jesdga/Qwen3.8-27B-Basalt", "Qwen3.8-27B",
            "CatQwen3827BDesc", "CatQwen3827BDetails"),
        new("jesdga/Qwen3.6-35B-A3B-Basalt", "Qwen3.6-35B-A3B",
            "CatQwen36Desc", "CatQwen36Details"),
        new("jesdga/DeepSeek-V4.1-Flash-1017-Basalt", "DeepSeek-V4.1-Flash",
            "CatDeepSeekDesc", "CatDeepSeekDetails"),
        new("jesdga/Hy4-flash-Basalt", "Hy4-flash",
            "CatHy4Desc", "CatHy4Details"),
        new("jesdga/Inkling-2-Mini-Basalt", "Inkling 2 Mini",
            "CatInklingDesc", "CatInklingDetails"),
        new("jesdga/Gemma-4-Basalt", "Gemma 4",
            "CatGemmaDesc", "CatGemmaDetails"),
        new("jesdga/Mistral-5-Nano-Basalt", "Mistral 5 Nano",
            "CatMistralDesc", "CatMistralDetails"),
        new("jesdga/Muse-Glimmer-1.5-Basalt", "Muse Glimmer 1.5",
            "CatMuseDesc", "CatMuseDetails"),
        new("florian862-art/ERNIE-5.5-Flash-Preview-Basalt", "ERNIE-5.5-Flash",
            "CatErnieDesc", "CatErnieDetails"),
    ];

    /// <summary>Pobiera dynamiczny katalog modeli z Hugging Face (search=basalt, malejąco wg pobrań).
    /// Modele wydawcy jesdga trafiają na początek listy jako zalecane.</summary>
    public async Task<List<ICatalogEntry>> FetchCatalogAsync(CancellationToken ct = default)
    {
        var json = await http.GetFromJsonAsync<JsonElement>(
            "https://huggingface.co/api/models?search=basalt&limit=100&sort=downloads&direction=-1", ct);
        var entries = new List<HfCatalogEntry>();
        if (json.ValueKind != JsonValueKind.Array) return entries.Cast<ICatalogEntry>().ToList();
        foreach (var el in json.EnumerateArray())
        {
            var id = el.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
            if (string.IsNullOrWhiteSpace(id)) continue;
            long downloads = el.TryGetProperty("downloads", out var dEl) && dEl.ValueKind == JsonValueKind.Number ? dEl.GetInt64() : 0;
            long likes = el.TryGetProperty("likes", out var lEl) && lEl.ValueKind == JsonValueKind.Number ? lEl.GetInt64() : 0;
            string? baseModel = null;
            if (el.TryGetProperty("cardData", out var card) && card.ValueKind == JsonValueKind.Object
                && card.TryGetProperty("base_model", out var bm) && bm.ValueKind == JsonValueKind.String)
                baseModel = bm.GetString();
            entries.Add(new HfCatalogEntry(id, id.Contains('/') ? id[(id.IndexOf('/') + 1)..] : id, baseModel, downloads, likes));
        }
        // zalecane (jesdga) najpierw, reszta wg popularności (API już zwraca malejąco wg pobrań)
        return entries
            .OrderByDescending(e => e.IsRecommended)
            .ThenByDescending(e => e.Downloads)
            .Cast<ICatalogEntry>()
            .ToList();
    }

    /// <summary>Pobiera opis modelu z Hugging Face (README.md) i czyści go z formatowania markdown.</summary>
    public async Task<string> FetchReadmeAsync(string repoId, CancellationToken ct = default)
    {
        var url = $"https://huggingface.co/{repoId}/raw/main/README.md";
        using var resp = await http.GetAsync(url, ct);
        if (!resp.IsSuccessStatusCode)
            return Localization.Loc.F("ReadmeNotFound", repoId);
        var raw = await resp.Content.ReadAsStringAsync(ct);
        var cleaned = CleanMarkdown(raw);
        return string.IsNullOrWhiteSpace(cleaned)
            ? Localization.Loc.F("ReadmeNotFound", repoId)
            : cleaned;
    }

    /// <summary>Czyści README z Hugging Face: usuwa frontmatter YAML, obrazy, linki, tagi HTML i znaczniki markdown.</summary>
    private static string CleanMarkdown(string raw)
    {
        var text = raw;
        // frontmatter YAML na początku pliku (--- ... ---)
        var first = text.IndexOf("---", StringComparison.Ordinal);
        if (first == 0)
        {
            var second = text.IndexOf("---", 3, StringComparison.Ordinal);
            if (second > 0) text = text[(second + 3)..];
        }
        text = Regex.Replace(text, @"!\[[^\]]*\]\([^)]*\)", " ");
        text = Regex.Replace(text, @"\[([^\]]+)\]\([^)]*\)", "$1");
        text = Regex.Replace(text, @"<[^>]+>", " ");
        text = Regex.Replace(text, @"(?m)^\s*#{1,6}\s*", "");
        text = Regex.Replace(text, @"(?m)^\s*[-*]\s+", "- ");
        text = Regex.Replace(text, @"`([^`]+)`", "$1");
        text = Regex.Replace(text, @"\*\*([^*]+)\*\*", "$1");
        text = text.Replace("|", " ");
        text = Regex.Replace(text, @"[ \t]+", " ");
        text = Regex.Replace(text, @"(\s*\n\s*)+", "\n");
        return text.Trim();
    }
    public async Task<List<CatalogFile>> GetBasaltFilesAsync(string repoId, CancellationToken ct = default)
    {
        var json = await http.GetFromJsonAsync<JsonElement>(
            $"https://huggingface.co/api/models/{repoId}?blobs=true", ct);
        var files = new List<CatalogFile>();
        if (json.TryGetProperty("siblings", out var siblings))
        {
            foreach (var s in siblings.EnumerateArray())
            {
                var path = s.GetProperty("rfilename").GetString() ?? "";
                if (!path.EndsWith(".basalt", StringComparison.OrdinalIgnoreCase)) continue;
                long size = s.TryGetProperty("size", out var sz) && sz.ValueKind == JsonValueKind.Number ? sz.GetInt64() : 0;
                files.Add(new CatalogFile(path, size));
            }
        }
        return files;
    }

    /// <summary>Pobiera plik z paskiem postępu (0-100). Wznowienie z pliku .part (HTTP Range). Zwraca ścieżkę docelową.</summary>
    public async Task<string> DownloadFileAsync(string repoId, CatalogFile file, string destPath,
        IProgress<(double pct, string speedText)> progress, CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
        // escapuj każdy segment ścieżki osobno — EscapeDataString zamieniłby "/" na "%2F"
        var encodedPath = string.Join('/', file.FileName.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.EscapeDataString));
        var url = $"https://huggingface.co/{repoId}/resolve/main/{encodedPath}";

        // osobny klient bez limitu czasu — pliki są wielogigabajtowe
        using var download = new HttpClient(new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        })
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        download.DefaultRequestHeaders.UserAgent.ParseAdd("BasaltRunner");

        var tmpPath = destPath + ".part";

        // wznowienie: jeśli .part istnieje i serwer akceptuje Range, kontynuujemy od tego offsetu
        long resumeFrom = 0;
        if (File.Exists(tmpPath))
        {
            var partLen = new FileInfo(tmpPath).Length;
            try
            {
                using var probe = new HttpRequestMessage(HttpMethod.Get, url);
                probe.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(partLen, null);
                using var probeResp = await download.SendAsync(probe, HttpCompletionOption.ResponseHeadersRead, ct);
                if (probeResp.StatusCode == System.Net.HttpStatusCode.PartialContent)
                    resumeFrom = partLen;
                // 200 lub inna odpowiedź: serwer nie wspiera Range — pobieramy od nowa
            }
            catch
            {
                // błąd sieci przy sondzie wznowienia nie może przerywać pobierania — start od nowa
                resumeFrom = 0;
            }
        }

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (resumeFrom > 0)
            req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(resumeFrom, null);

        var resp = await download.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        // 416 przy wznowieniu: .part jest uszkodzony lub pełny — usuwamy i pobieramy od nowa
        if (resp.StatusCode == System.Net.HttpStatusCode.RequestedRangeNotSatisfiable && resumeFrom > 0)
        {
            resp.Dispose();
            try { File.Delete(tmpPath); } catch { /* best effort */ }
            resumeFrom = 0;
            using var retryReq = new HttpRequestMessage(HttpMethod.Get, url);
            resp = await download.SendAsync(retryReq, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        using (resp)
        {
            resp.EnsureSuccessStatusCode();
            await WriteDownloadAsync(resp, tmpPath, destPath, resumeFrom, file.Size, progress, ct);
        }
        return destPath;
    }

    private static async Task WriteDownloadAsync(HttpResponseMessage resp, string tmpPath, string destPath,
        long resumeFrom, long expectedSize, IProgress<(double pct, string speedText)> progress, CancellationToken ct)
    {
        // przy 206 ContentLength to rozmiar fragmentu; przy 200 — pełny plik
        long total = resumeFrom + (resp.Content.Headers.ContentLength ?? Math.Max(expectedSize - resumeFrom, 0));

        long done = resumeFrom;
        var started = DateTime.UtcNow;
        var lastReport = started;
        int lastPct = -1;

        try
        {
            using (var fs = new FileStream(tmpPath, resumeFrom > 0 ? FileMode.Append : FileMode.Create,
                       FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await using var net = await resp.Content.ReadAsStreamAsync(ct);
                var buffer = new byte[81920];
                int read;
                while ((read = await net.ReadAsync(buffer, ct)) > 0)
                {
                    await fs.WriteAsync(buffer.AsMemory(0, read), ct);
                    done += read;

                    var now = DateTime.UtcNow;
                    if ((now - lastReport).TotalMilliseconds >= 500)
                    {
                        var secs = Math.Max((now - started).TotalSeconds, 0.1);
                        var mbps = (done - resumeFrom) / 1_048_576.0 / secs;
                        var eta = total > done && mbps > 0 ? TimeSpan.FromSeconds((total - done) / 1_048_576.0 / mbps) : (TimeSpan?)null;
                        var speed = eta is null
                            ? $"{mbps:0.0} MB/s"
                            : Localization.Loc.F("SpeedRemaining", $"{mbps:0.0}", $"{eta:mm\\:ss}");
                        progress.Report((total > 0 ? done * 100.0 / total : 0, speed));
                        lastReport = now;
                    }
                    else if (total > 0)
                    {
                        var pct = (int)(done * 100 / total);
                        if (pct != lastPct) { lastPct = pct; progress.Report((pct, "")); }
                    }
                }
            }
            File.Move(tmpPath, destPath, overwrite: true);
        }
        catch
        {
            // .part zostaje na dysku — kolejne pobranie wznowi od tego miejsca
            throw;
        }
    }
}
