namespace BasaltRunner.Services;

/// <summary>
/// Porównuje numery wersji ("1.2.3", "v1.2.3", "1.2.3+hash").
/// Prefiks "v" jest ignorowany, część buildu po "+hash" odrzucana,
/// nienumeryczne fragmenty traktowane jak 0.
/// </summary>
public static class VersionComparer
{
    /// <summary>
    /// Porównuje wersje; &gt;0 gdy a nowsze niż b, &lt;0 gdy a starsze, 0 gdy równe.
    /// </summary>
    public static int Compare(string a, string b)
    {
        var pa = SplitVersion(a);
        var pb = SplitVersion(b);
        for (int i = 0; i < Math.Max(pa.Length, pb.Length); i++)
        {
            int.TryParse(i < pa.Length ? pa[i] : "0", out var na);
            int.TryParse(i < pb.Length ? pb[i] : "0", out var nb);
            if (na != nb) return na.CompareTo(nb);
        }
        return 0;
    }

    /// <summary>
    /// Porównuje tag wydania ("v1.2.3") z wersją zainstalowaną; &gt;0 gdy tag nowszy.
    /// </summary>
    public static int CompareTag(string tag, string installed) => Compare(tag, installed);

    /// <summary>Czyści wersję na części liczbowe: usuwa prefiks "v", hash "+commit" i białe znaki.</summary>
    private static string[] SplitVersion(string v)
    {
        v = v.Trim().TrimStart('v', 'V');
        var plus = v.IndexOf('+');
        if (plus >= 0) v = v[..plus];
        return v.Split('.');
    }
}