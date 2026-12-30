using System.Collections.ObjectModel;
using System.IO;
using BasaltRunner.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BasaltRunner.ViewModels;

public partial class CatalogFileViewModel(CatalogFile file, CatalogItemViewModel parent) : ObservableObject
{
    public CatalogFile File { get; } = file;
    public string Name => File.FileName;
    public string SizeText => File.Size > 0 ? SizeFormatter.Format(File.Size) : "—";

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
                Status = IsDownloaded
                    ? Localization.Loc.T("Downloaded")
                    : Localization.Loc.F("Incomplete", SizeFormatter.Format(local));
                Progress = File.Size > 0 ? local * 100.0 / File.Size : 0;
            }
            else if (System.IO.File.Exists(DestPath + ".part"))
            {
                var part = new FileInfo(DestPath + ".part").Length;
                IsDownloaded = false;
                Status = Localization.Loc.T("InProgressResume");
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

public partial class CatalogItemViewModel(ICatalogEntry item, ModelCatalogService catalog, string modelsDir, DownloadsManager downloads) : ObservableObject
{
    public ICatalogEntry Item { get; } = item;
    public string RepoId => Item.RepoId;
    public string Title => Item.Title;
    public string Description => Item.Description;
    public string Details => Item.Details;
    public string HfUrl => $"https://huggingface.co/{Item.RepoId}";
    public string ModelsDir { get; set; } = modelsDir;
    /// <summary>Globalny menedżer pobrań — wiersze postępu i wznawianie w zakładce "Menedżer pobierania".</summary>
    public DownloadsManager Downloads { get; } = downloads;

    /// <summary>True dla modeli zalecanych (wydawca jesdga) — odznaka na liście katalogu.</summary>
    public bool IsRecommended => Item.IsRecommended;

    /// <summary>Statystyki z Hugging Face (pobrania / polubienia); puste dla pozycji statycznych.</summary>
    public string StatsText => Item.Downloads > 0 || Item.Likes > 0
        ? Localization.Loc.F("CatStats", Item.Downloads.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), Item.Likes.ToString("N0", System.Globalization.CultureInfo.InvariantCulture))
        : "";

    [ObservableProperty] private bool _isLoadingFiles;
    [ObservableProperty] private string _status = "";
    private bool _filesLoaded;

    public ObservableCollection<CatalogFileViewModel> Files { get; } = [];

    public async Task LoadFilesAsync(CancellationToken ct = default)
    {
        // cache: nie pobieramy listy ponownie, nawet jeśli repozytorium nie ma plików .basalt
        if (_filesLoaded || IsLoadingFiles) return;
        IsLoadingFiles = true;
        Status = Localization.Loc.T("FetchingFileList");
        try
        {
            var files = await catalog.GetBasaltFilesAsync(Item.RepoId, ct);
            foreach (var f in files)
            {
                var vm = new CatalogFileViewModel(f, this);
                vm.RefreshLocalState();
                Files.Add(vm);
            }
            Status = files.Count == 0 ? Localization.Loc.T("NoBasaltFiles") : "";
            _filesLoaded = true;
        }
        catch (Exception ex)
        {
            Status = Localization.Loc.F("ErrorPrefix", ex.Message);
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

    /// <summary>Język się zmienił — odśwież komunikaty zależne od lokalizacji.</summary>
    public void RaiseLocalizedProperties()
    {
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(Details));
        OnPropertyChanged(nameof(StatsText));
        RefreshAllStates();
    }

    // --- opis z Hugging Face (README) ---

    [ObservableProperty] private bool _isLoadingReadme;
    [ObservableProperty] private string _hfDescription = "";
    [ObservableProperty] private bool _isHfDescriptionOpen;
    private bool _readmeLoaded;

    /// <summary>Pobiera opis modelu z Hugging Face (README.md) i otwiera nakładkę z opisem.</summary>
    public async Task LoadReadmeAsync(CancellationToken ct = default)
    {
        if (_readmeLoaded || IsLoadingReadme) { IsHfDescriptionOpen = true; return; }
        IsLoadingReadme = true;
        try
        {
            HfDescription = await catalog.FetchReadmeAsync(Item.RepoId, ct);
            _readmeLoaded = true;
            IsHfDescriptionOpen = true;
        }
        catch (Exception ex)
        {
            HfDescription = Localization.Loc.F("ErrorPrefix", ex.Message);
            IsHfDescriptionOpen = true;
        }
        finally
        {
            IsLoadingReadme = false;
        }
    }

    [RelayCommand]
    private void CloseHfDescription() => IsHfDescriptionOpen = false;

    // CTS per plik — pobieranie innego pliku nie może anulować trwającego
    private readonly Dictionary<CatalogFileViewModel, CancellationTokenSource> _downloadCts = [];

    public async Task DownloadAsync(CatalogFileViewModel file, CancellationToken ct = default)
    {
        if (file.IsDownloading) return;
        file.IsDownloading = true;
        file.Status = Localization.Loc.T("Connecting");
        file.Progress = 0;
        var cts = new CancellationTokenSource();
        _downloadCts[file] = cts;
        // śledzenie w menedżerze pobierań: wiersz postępu + wznawianie z .part
        var item = Downloads.Register(Services.DownloadKind.Model, file.Name, file.DestPath, file.SizeText);
        item.Resume = () => DownloadAsync(file);
        // sidecar z metadanymi — pobranie można wznowić także po restarcie aplikacji
        Downloads.WriteMeta(file.DestPath, Item.RepoId, file.Name, file.File.Size);
        Downloads.MarkActive(file.DestPath, true);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, cts.Token);
        try
        {
            var progress = new Progress<(double pct, string speed)>(t =>
            {
                file.Progress = t.pct;
                if (t.speed.Length > 0) file.Status = $"{t.pct:0}% — {t.speed}";
                Downloads.ReportProgress(file.DestPath, t.pct, file.Status);
            });
            await catalog.DownloadFileAsync(Item.RepoId, file.File, file.DestPath, progress, linked.Token);
            file.Status = Localization.Loc.T("Downloaded");
            file.Progress = 100;
            file.IsDownloaded = true;
            Downloads.MarkCompleted(file.DestPath);
            Downloads.DeleteMeta(file.DestPath);
        }
        catch (OperationCanceledException)
        {
            file.Status = Localization.Loc.T("DownloadCancelled");
            Downloads.MarkCancelled(file.DestPath);
        }
        catch (Exception ex)
        {
            file.Status = Localization.Loc.F("ErrorPrefix", ex.Message);
            Downloads.MarkError(file.DestPath, file.Status);
        }
        finally
        {
            file.IsDownloading = false;
            Downloads.MarkActive(file.DestPath, false);
            if (_downloadCts.Remove(file, out var old)) old.Dispose();
        }
    }

    public void CancelDownload(CatalogFileViewModel file)
    {
        if (file.IsDownloading && _downloadCts.TryGetValue(file, out var cts))
            cts.Cancel();
    }
}

