using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace BasaltRunner.Services;

public record CatalogFile(string FileName, long Size);

public record CatalogItem(string RepoId, string Title, string Description, string Details);

public class ModelCatalogService(HttpClient http)
{
    public static readonly CatalogItem[] Catalog =
    [
        new("jesdga/Qwen4-35B-A3B-Basalt", "Qwen4-35B-A3B",
            "Flagowy model MoE — 35B parametrów, ~3B aktywnych.",
            "Mixture-of-experts o łącznej wielkości 35B parametrów, z których tylko ~3B jest aktywnych na token — bardzo szybki decode nawet na kartach 8–16 GB VRAM (reszta ekspertów w RAM). Kontekst do 1M tokenów, obsługa obrazów i wideo, drafter DFlash 2 / MTP włączony domyślnie. Dostępne pakiety NVFP4 (optymalne dla Ady/Ampere) oraz STQ-Trellis v8 o mniejszym zużyciu VRAM/RAM."),
        new("jesdga/Qwen3.8-Flash-Next-Basalt", "Qwen3.8-Flash-Next",
            "Szybki model rodziny Qwen3.8 z długim kontekstem.",
            "Kontekst 262K tokenów (dłużej z YaRN), obsługa obrazów i wideo (dekodowanie klatek na GPU przez NVDEC), drafter MTP. Dobry wybór do aplikacji multimodalnych i długich rozmów."),
        new("jesdga/Qwen3.8-27B-Basalt", "Qwen3.8-27B",
            "Gęsty model 27B — wyższa jakość, mniejszy kontekst.",
            "Kontekst 262K tokenów, obrazy i wideo (dekodowanie klatek na CPU), drafter DFlash 2. Model gęsty — wymaga więcej VRAM/RAM niż warianty MoE, ale daje równomiernie wysoką jakość."),
        new("jesdga/Qwen3.6-35B-A3B-Basalt", "Qwen3.6-35B-A3B",
            "Poprzednik Qwen4 — MoE 35B (A3B).",
            "Mixture-of-experts 35B / ~3B aktywnych, kontekst 262K, obrazy, drafter MTP. Lżejszy od Qwen4 pod kątem wymagań VRAM przy podobnym profilu zastosowań."),
        new("jesdga/DeepSeek-V4.1-Flash-1017-Basalt", "DeepSeek-V4.1-Flash",
            "Model o ogromnym kontekście 1M tokenów.",
            "Kontekst 1M tokenów, obsługa obrazów, drafter DSpark. Wspierane pakiety NVFP4 oraz STQ-Trellis v8 (single GPU, split i peer multi-GPU) dla mniejszego zużycia VRAM/RAM."),
        new("jesdga/Hy4-flash-Basalt", "Hy4-flash",
            "Hybrydowy model od Taylora (Tencent).",
            "Kontekst 1M tokenów, obrazy, drafter DFly2. Dostępne pakiety hybrydowe społeczności."),
        new("jesdga/Inkling-2-Mini-Basalt", "Inkling 2 Mini",
            "Kompaktowy model od Thinking Machines Lab.",
            "Kontekst 1M tokenów, obrazy, drafter DSpark. Kompaktowa alternatywa do zadań ogólnych."),
        new("jesdga/Gemma-4-Basalt", "Gemma 4",
            "Rodzina Gemma od Google (warianty 26B A4B i 31B).",
            "Kontekst 262K tokenów, obrazy, asystujący drafter. Dostępna w kilku rozmiarach."),
        new("jesdga/Mistral-5-Nano-Basalt", "Mistral 5 Nano",
            "Najmniejszy model — Mistral 5 Nano.",
            "Kontekst 1M tokenów, obrazy, drafter MTP. Bardzo lekki — dobry na słabsze karty; wspiera tensor parallelism na dwóch kartach."),
        new("jesdga/Muse-Glimmer-1.5-Basalt", "Muse Glimmer 1.5",
            "Model multimodalny z wideo.",
            "Kontekst 1M tokenów, obrazy i wideo, drafter DFlash 2. Dostępne pakiety 8-bit MXFP8."),
        new("florian862-art/ERNIE-5.5-Flash-Preview-Basalt", "ERNIE-5.5-Flash",
            "Model od Baidu (ERNIE).",
            "Kontekst 1M tokenów, drafter DSpark. Bez obsługi obrazów."),
    ];

    public async Task<List<CatalogFile>> GetBasaltFilesAsync(string repoId, CancellationToken ct = default)
    {
        http.DefaultRequestHeaders.UserAgent.ParseAdd("BasaltRunner");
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
        var url = $"https://huggingface.co/{repoId}/resolve/main/{Uri.EscapeDataString(file.FileName)}";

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
            using var probe = new HttpRequestMessage(HttpMethod.Get, url);
            probe.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(partLen, null);
            using var probeResp = await download.SendAsync(probe, HttpCompletionOption.ResponseHeadersRead, ct);
            if (probeResp.StatusCode == System.Net.HttpStatusCode.PartialContent)
                resumeFrom = partLen;
            else if (probeResp.StatusCode == System.Net.HttpStatusCode.OK)
                resumeFrom = 0; // serwer nie wspiera Range — pobieramy od nowa
        }

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (resumeFrom > 0)
            req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(resumeFrom, null);

        using var resp = await download.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();

        // przy 206 ContentLength to rozmiar fragmentu; przy 200 — pełny plik
        long total = resumeFrom + (resp.Content.Headers.ContentLength ?? Math.Max(file.Size - resumeFrom, 0));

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
                        var speed = $"{mbps:0.0} MB/s" + (eta is null ? "" : $" — pozostało ~{eta:mm\\:ss}");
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
        return destPath;
    }
}
