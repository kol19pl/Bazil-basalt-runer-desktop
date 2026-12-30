using System.Net;
using System.Net.Http;

namespace BasaltRunner.Services;

/// <summary>
/// Krótkotrwały cache odpowiedzi GitHub API — to samo żądanie powtórzone w ciągu
/// MaxAge nie trafia do sieci. Ogranicza to liczbę realnych wywołań api.github.com
/// (limit 60 żądań/godz. na IP) przy kilku uruchomieniach aplikacji.
/// </summary>
public static class GithubCache
{
    /// <summary>Cache per URL: treść JSON.</summary>
    private static readonly Dictionary<string, string> Cache =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Czas życia wpisu cache — po nim wymuszamy świeże pobranie.</summary>
    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(30);
    private static readonly Dictionary<string, DateTime> CachedAt = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Pobiera JSON z URL z krótkotrwałym cache in-memory — to samo żądanie
    /// powtórzone w ciągu MaxAge nie trafia do sieci.
    /// </summary>
    public static async Task<string> GetJsonAsync(HttpClient http, string url, CancellationToken ct = default)
    {
        if (Cache.TryGetValue(url, out var cached) && CachedAt.TryGetValue(url, out var at)
            && DateTime.UtcNow - at < MaxAge)
            return cached;

        using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!resp.IsSuccessStatusCode)
            throw ToException(resp, url);
        var json = await resp.Content.ReadAsStringAsync(ct);
        Cache[url] = json;
        CachedAt[url] = DateTime.UtcNow;
        return json;
    }

    private static HttpRequestException ToException(HttpResponseMessage resp, string url)
    {
        // rate limit GitHub: czytelny komunikat zamiast surowego 403/429
        if ((resp.StatusCode == HttpStatusCode.Forbidden || resp.StatusCode == HttpStatusCode.TooManyRequests)
            && resp.Headers.RetryAfter is null)
            return new HttpRequestException(Localization.Loc.T("GitHubRateLimited"));
        return new HttpRequestException(Localization.Loc.F("GitHubApiError", (int)resp.StatusCode, url));
    }
}