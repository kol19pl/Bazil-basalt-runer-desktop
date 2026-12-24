namespace BasaltRunner.Services;

/// <summary>Formatuje rozmiar bajtów na czytelną etykietę (TB/GB/MB).</summary>
public static class SizeFormatter
{
    public static string Format(long bytes) => bytes switch
    {
        >= 1024L * 1024 * 1024 * 1024 => $"{bytes / (1024.0 * 1024.0 * 1024.0 * 1024.0):N2} TB",
        >= 1024L * 1024 * 1024 => $"{bytes / (1024.0 * 1024.0 * 1024.0):N1} GB",
        _ => $"{bytes / (1024.0 * 1024.0):N0} MB",
    };
}