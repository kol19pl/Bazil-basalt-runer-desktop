using System.Collections.ObjectModel;
using System.IO;
using BasaltRunner.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BasaltRunner.ViewModels;

public partial class CatalogFileViewModel(CatalogFile file, CatalogItemViewModel parent) : ObservableObject
{
    public CatalogFile File { get; } = file;
    public string Name => File.FileName;
    public string SizeText => File.Size > 0 ? $"{File.Size / 1_073_741_824.0:0.0} GB" : "—";

    [ObservableProperty] private double _progress;
    [ObservableProperty] private bool _isDownloading;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _isDownloaded;

    public CatalogItemViewModel Parent { get; } = parent;

    public string DestPath => Path.Combine(Parent.ModelsDir, Name);

    /// <summary>Sprawdza faktyczny stan pliku na dysku: pełny rozmiar = pobrany, .part = w trakcie.</summary>
    public void RefreshLocalState()
    {
        if (IsDownloading) return;
        try
        {
            if (System.IO.File.Exists(DestPath))
            {
                var local = new FileInfo(DestPath).Length;
                IsDownloaded = File.Size <= 0 || local >= File.Size;
                Status = IsDownloaded ? "Pobrano" : $"Niekompletny ({local / 1_073_741_824.0:0.0} GB)";
                Progress = File.Size > 0 ? local * 100.0 / File.Size : 0;
            }
            else if (System.IO.File.Exists(DestPath + ".part"))
            {
                var part = new FileInfo(DestPath + ".part").Length;
                IsDownloaded = false;
                Status = "W trakcie (wznowienie ręczne)";
                Progress = File.Size > 0 ? part * 100.0 / File.Size : 0;
            }
            else
            {
                IsDownloaded = false;
                Status = "";
                Progress = 0;
            }
        }
        catch
        {
            IsDownloaded = false;
        }
    }
}

public partial class CatalogItemViewModel(CatalogItem item, ModelCatalogService catalog, string modelsDir) : ObservableObject
{
    public CatalogItem Item { get; } = item;
    public string RepoId => Item.RepoId;
    public string Title => Item.Title;
    public string Description => Item.Description;
    public string Details => Item.Details;
    public string HfUrl => $"https://huggingface.co/{Item.RepoId}";
    public string ModelsDir { get; set; } = modelsDir;

    [ObservableProperty] private bool _isLoadingFiles;
    [ObservableProperty] private string _status = "";

    public ObservableCollection<CatalogFileViewModel> Files { get; } = [];

    public async Task LoadFilesAsync(CancellationToken ct = default)
    {
        if (Files.Count > 0 || IsLoadingFiles) return;
        IsLoadingFiles = true;
        Status = "Pobieranie listy plików...";
        try
        {
            var files = await catalog.GetBasaltFilesAsync(Item.RepoId, ct);
            foreach (var f in files)
            {
                var vm = new CatalogFileViewModel(f, this);
                vm.RefreshLocalState();
                Files.Add(vm);
            }
            Status = files.Count == 0 ? "Brak plików .basalt w repozytorium." : "";
        }
        catch (Exception ex)
        {
            Status = $"Błąd: {ex.Message}";
        }
        finally
        {
            IsLoadingFiles = false;
        }
    }

    public void RefreshAllStates()
    {
        foreach (var f in Files) f.RefreshLocalState();
    }

    private CancellationTokenSource? _downloadCts;

    public async Task DownloadAsync(CatalogFileViewModel file, CancellationToken ct = default)
    {
        if (file.IsDownloading) return;
        file.IsDownloading = true;
        file.Status = "Łączenie...";
        file.Progress = 0;
        _downloadCts?.Dispose();
        _downloadCts = new CancellationTokenSource();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _downloadCts.Token);
        try
        {
            var progress = new Progress<(double pct, string speed)>(t =>
            {
                file.Progress = t.pct;
                if (t.speed.Length > 0) file.Status = $"{t.pct:0}% — {t.speed}";
            });
            await catalog.DownloadFileAsync(Item.RepoId, file.File, file.DestPath, progress, linked.Token);
            file.Status = "Pobrano";
            file.Progress = 100;
            file.IsDownloaded = true;
        }
        catch (OperationCanceledException)
        {
            file.Status = "Anulowano (plik .part zachowany — pobranie można wznowić).";
        }
        catch (Exception ex)
        {
            file.Status = $"Błąd: {ex.Message}";
        }
        finally
        {
            file.IsDownloading = false;
            _downloadCts?.Dispose();
            _downloadCts = null;
        }
    }

    public void CancelDownload(CatalogFileViewModel file)
    {
        if (file.IsDownloading) _downloadCts?.Cancel();
    }
}

