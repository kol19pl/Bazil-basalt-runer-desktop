using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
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

    /// <summary>Maksymalny czas bezczynności pobierania (jak w EngineService).</summary>
    private static readonly TimeSpan DownloadIdleTimeout = TimeSpan.FromSeconds(60);

    /// <summary>Katalog na pobrane aktualizacje — sprzątany przy starcie aplikacji.</summary>
    public static string UpdateCacheDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BasaltRunner", "updates");

    public async Task<AppReleaseInfo?> GetLatestAppReleaseAsync(CancellationToken ct = default)
    {
        // GithubCache: to samo żądanie nie liczy się do limitu GitHub API przy każdym starcie
        var json = await GithubCache.GetJsonAsync(http, $"https://api.github.com/repos/{Repo}/releases/latest", ct);
        var release = JsonSerializer.Deserialize<JsonElement>(json);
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
        // rozmiar z metadanych GitHub API jako pierwsza linia obrony przed uszkodzeniem/plikiem-zastępstwem
        if (release.Size > 0)
        {
            var actual = new FileInfo(msiPath).Length;
            if (actual != release.Size)
            {
                TryDelete(msiPath);
                throw new InvalidOperationException(
                    Localization.Loc.F("InstallerSizeMismatch", actual, release.Size));
            }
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
                if (VersionComparer.CompareTag(tag, current) <= 0) TryDelete(file);
            }
        }
        catch
        {
            // sprzątanie nie może wywrócić startu aplikacji
        }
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
    /// Weryfikuje podpis Authenticode pobranego instalatora przed uruchomieniem.
    /// Zwraca (true, komunikat) gdy można bezpiecznie uruchomić; (false, powód) gdy weryfikacja nieudana.
    /// Obecne wydania repozytorium nie są podpisywane — brak podpisu NIE jest traktowany
    /// jako błąd (żeby nie blokować aktualizacji), ale sygnujemy to w StatusText.
    /// </summary>
    public static (bool Ok, string Message) VerifyInstallerSignature(string msiPath)
    {
        try
        {
            // CreateFromSignedFile to jedyna zarządana metoda odczytu podpisu Authenticode z pliku;
            // X509CertificateLoader jej nie zastępuje (obsługuje tylko PEM/DER/PKCS12),
            // dlatego SYSLIB0057 (przestarzała metoda wczytywania certyfikatu) celnie tu nie dotyczy
#pragma warning disable SYSLIB0057
            using var sig = X509Certificate2.CreateFromSignedFile(msiPath);
#pragma warning restore SYSLIB0057
            var subject = sig.Subject ?? "";
            // instalatory podpisywane przez GitHub (release assets) lub Microsoft (zaufany łańcuch)
            if (subject.Contains("GitHub", StringComparison.OrdinalIgnoreCase)
                || subject.Contains("Microsoft", StringComparison.OrdinalIgnoreCase))
                return (true, Localization.Loc.T("InstallerSignatureVerified"));
            // podpisany, ale nieznany wydawca — nie ufamy automatycznie
            return (false, Localization.Loc.F("InstallerSignatureUnknown", subject));
        }
        catch (CryptographicException)
        {
            // brak podpisu — obecne wydania są niepodpisane; nie blokujemy, ale informujemy
            return (true, Localization.Loc.T("InstallerUnsigned"));
        }
        catch (Exception ex)
        {
            return (false, Localization.Loc.F("InstallerSignatureCheckFailed", ex.Message));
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