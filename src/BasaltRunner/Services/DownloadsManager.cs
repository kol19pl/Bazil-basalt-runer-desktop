using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BasaltRunner.Services;

/// <summary>Stan pojedynczego pobierania śledzonego przez menedżera.</summary>
public enum DownloadKind { Model, Engine }

/// <summary>Pozycja listy pobrań w zakładce "Menedżer pobierania".</summary>
public partial class DownloadItemViewModel : ObservableObject
{
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private double _progress;
    [ObservableProperty] private bool _isActive;
    [ObservableProperty] private bool _isCompleted;
    [ObservableProperty] private bool _isError;
    /// <summary>Ścieżka .part do wznowienia (null gdy pobieranie zakończone albo nie ma czym wznawiać).</summary>
    [ObservableProperty] private string? _resumePath;

    public DownloadKind Kind { get; }
    public string SizeText { get; }
    /// <summary>Akcja wznowienia — ustawiana przez menedżera przy rejestracji.</summary>
    public Func<Task>? Resume { get; set; }

    public DownloadItemViewModel(DownloadKind kind, string name, string sizeText)
    {
        Kind = kind;
        _name = name;
        _status = "";
        SizeText = sizeText;
    }

    partial void OnIsActiveChanged(bool value) => OnPropertyChanged(nameof(CanResume));
    partial void OnIsCompletedChanged(bool value) => OnPropertyChanged(nameof(CanResume));
    partial void OnIsErrorChanged(bool value) => OnPropertyChanged(nameof(CanResume));

    /// <summary>Wznawianie ma sens tylko dla zatrzymanego/błędnego pobierania z częścią na dysku.</summary>
    public bool CanResume => !IsActive && !IsCompleted && ResumePath is not null;

    [RelayCommand]
    private async Task ResumeAsync()
    {
        if (Resume is null) return;
        await Resume();
    }
}

/// <summary>
/// Globalny menedżer pobrań: śledzi pobieranie modeli (z katalogu HF) i silnika,
/// prezentuje je w zakładce "Menedżer pobierania" i umożliwia wznawianie
/// przerwanych pobrań z pliku .part (Range request).
/// </summary>
public partial class DownloadsManager : ObservableObject
{
    /// <summary>Wszystkie pobrania (aktywne i zakończone) — źródło dla listy w UI.</summary>
    public ObservableCollection<DownloadItemViewModel> Items { get; } = [];

    private readonly Dictionary<string, DownloadItemViewModel> _byPath = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Rejestruje (lub znajduje) pobranie i zwraca jego pozycję na liście.</summary>
    public DownloadItemViewModel Register(DownloadKind kind, string name, string destPath, string sizeText)
    {
        if (_byPath.TryGetValue(destPath, out var existing))
        {
            existing.Name = name;
            return existing;
        }
        var item = new DownloadItemViewModel(kind, name, sizeText) { ResumePath = destPath + ".part" };
        _byPath[destPath] = item;
        Items.Add(item);
        return item;
    }

    /// <summary>Sidecar z metadanymi pobrania obok .part — pozwala wznowić po restarcie aplikacji.</summary>
    private record DownloadMeta(string RepoId, string FileName, long Size);

    private static string MetaPath(string destPath) => destPath + ".meta";

    /// <summary>
    /// Skanuje katalog modeli przy starcie: każdy plik .part (+ opcjonalnie .meta)
    /// staje się wierszem "przerwane — można wznowac" w menedżerze pobierania.
    /// </summary>
    public void ScanIncomplete(string modelsDir, Func<string, string, Task> resumeAction)
    {
        if (!Directory.Exists(modelsDir)) return;
        foreach (var part in Directory.GetFiles(modelsDir, "*.part"))
        {
            var dest = part[..^".part".Length];
            if (_byPath.ContainsKey(dest)) continue;
            var name = Path.GetFileName(dest);
            string sizeText = "";
            var meta = ReadMeta(part);
            if (meta is not null)
                sizeText = meta.Size > 0 ? SizeFormatter.Format(meta.Size) : "";
            else if (File.Exists(dest))
                sizeText = SizeFormatter.Format(new FileInfo(dest).Length);
            var item = Register(DownloadKind.Model, name, dest, sizeText);
            // akcja wznowienia: sidecar (repoId) lub fallback — dopasowanie po nazwie pliku
            if (meta is not null)
                item.Resume = () => resumeAction(meta.RepoId, name);
            else
                item.Resume = () => resumeAction("", name); // pusty repoId = fallback po nazwie
            try
            {
                var partLen = new FileInfo(part).Length;
                if (meta is { Size: > 0 })
                {
                    item.Progress = partLen * 100.0 / meta.Size;
                    item.Status = Localization.Loc.T("DownloadInterrupted");
                }
                else
                {
                    // bez sidecar-a nie znamy pełnego rozmiaru — pokaż rozmiar części
                    item.Progress = 0;
                    item.Status = Localization.Loc.F("DownloadInterruptedPartial", SizeFormatter.Format(partLen));
                }
            }
            catch { /* statystyka nie może wywrócić skanu */ }
        }
    }

    private static DownloadMeta? ReadMeta(string partPath)
    {
        try
        {
            var metaFile = partPath + ".meta";
            if (!File.Exists(metaFile)) return null;
            return JsonSerializer.Deserialize<DownloadMeta>(File.ReadAllText(metaFile));
        }
        catch
        {
            return null; // uszkodzony sidecar — wiersz bez akcji wznowienia
        }
    }

    /// <summary>Zapisuje sidecar z metadanymi przy rozpoczęciu pobierania (po rejestracji).</summary>
    public void WriteMeta(string destPath, string repoId, string fileName, long size)
    {
        try
        {
            File.WriteAllText(MetaPath(destPath), JsonSerializer.Serialize(new DownloadMeta(repoId, fileName, size)));
        }
        catch { /* best effort — bez sidecar-a pobranie po restarcie nie będzie miało akcji wznowienia */ }
    }

    /// <summary>Usuwa sidecar po zakończonym pobraniu.</summary>
    public void DeleteMeta(string destPath)
    {
        try { if (File.Exists(MetaPath(destPath))) File.Delete(MetaPath(destPath)); } catch { /* best effort */ }
    }

    /// <summary>Aktualizuje postęp pobierania (woływana z pętli pobierania).</summary>
    public void ReportProgress(string destPath, double pct, string status)
    {
        if (!_byPath.TryGetValue(destPath, out var item)) return;
        item.Progress = pct;
        item.Status = status;
    }

    public void MarkActive(string destPath, bool active)
    {
        if (_byPath.TryGetValue(destPath, out var item)) item.IsActive = active;
    }

    /// <summary>Czy dane pobranie jest już śledzone (nie duplikujemy wiersza przy wznowieniu).</summary>
    public bool IsTracked(string destPath) => _byPath.ContainsKey(destPath);

    public void MarkCompleted(string destPath)
    {
        if (!_byPath.TryGetValue(destPath, out var item)) return;
        item.IsActive = false;
        item.IsCompleted = true;
        item.Progress = 100;
        item.Status = Localization.Loc.T("Downloaded");
    }

    public void MarkError(string destPath, string message)
    {
        if (!_byPath.TryGetValue(destPath, out var item)) return;
        item.IsActive = false;
        item.IsError = true;
        item.Status = message;
    }

    public void MarkCancelled(string destPath)
    {
        if (!_byPath.TryGetValue(destPath, out var item)) return;
        item.IsActive = false;
        item.Status = Localization.Loc.T("DownloadCancelled");
    }

    /// <summary>Usuwa z listy wszystkie zakończone pozycje (przycisk "Wyczyść zakończone").</summary>
    [RelayCommand]
    private void ClearCompleted()
    {
        var done = Items.Where(i => i.IsCompleted).ToList();
        foreach (var item in done)
        {
            Items.Remove(item);
            // klucz w _byPath to docelowa ścieżka (bez ".part")
            var dest = item.ResumePath is null ? "" : item.ResumePath.EndsWith(".part", StringComparison.OrdinalIgnoreCase)
                ? item.ResumePath[..^".part".Length]
                : item.ResumePath;
            _byPath.Remove(dest);
        }
    }
}