using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace BasaltRunner.Services;

public record CatalogFile(string FileName, long Size);

public record CatalogItem(string RepoId, string Title, string DescriptionKey, string DetailsKey)
{
    /// <summary>Opis tłumaczony leniwie — zmiana języka od razu odświeża widok.</summary>
    public string Description => Localization.Loc.T(DescriptionKey);
    public string Details => Localization.Loc.T(DetailsKey);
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
