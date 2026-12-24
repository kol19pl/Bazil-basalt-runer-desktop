# Bazil-basalt-runer

**PL** | [**EN**](#english)

Aplikacja desktopowa (.NET / WPF) do zarządzania modelami i uruchamiania silnika inferencyjnego [Basalt-Ampere](https://github.com/dunkman/Basalt-Ampere) (NVIDIA Ampere, RTX 30-series).

## Zrzuty ekranu

| Monitor serwera | Pobrane modele |
|---|---|
| ![Monitor serwera](docs/screenshots/monitor-serwera.png) | ![Pobrane modele](docs/screenshots/pobrane-modele.png) |

| Katalog modeli | Ustawienia |
|---|---|
| ![Katalog modeli](docs/screenshots/katalog-modeli.png) | ![Ustawienia](docs/screenshots/ustawienia.png) |

## Funkcje

- **Pobieranie silnika** — aplikacja pobiera najnowsze wydanie `basalt-*-windows-x64.zip` z GitHub Releases repozytorium dunkman/Basalt-Ampere, rozpakowuje je i zapisuje w `%AppData%\BasaltRunner\engine`.
- **Zarządzanie modelami** — dodawanie/usuwanie pakietów modeli `.basalt` (alias, KV, kontekst, próbkowanie); aplikacja generuje `basalt_config.json` w formacie w2.
- **Katalog modeli** — wbudowana lista popularnych modeli (Qwen, DeepSeek, Hy4, Inkling) z opisami i skrótem komendy pobierania.
- **Pobieranie z wznowieniem** — przerwane pobieranie modelu (.part) wznowia się od miejsca przerwy (HTTP Range); pobieranie można anulować.
- **Uruchamianie serwera** — start/stop procesu `basalt.exe serve --config ...` z podglądem logów na żywo.
- **Wbudowany monitoring** — przeglądarka WebView2 wbudowana w okno ładuje stronę Web UI serwera (`http://127.0.0.1:8080`); pasek statusu pokazuje stan `/health` (`loaded`).
- **Lokalizacja** — interfejs w języku polskim i angielskim.

## Wymagania

- Windows 10 1903+ x64, karta NVIDIA Ampere (RTX 30-series, sm_86/sm_80), sterowniki R580+
- CUDA 13 (cuBLAS DLL obok `basalt.exe` lub w PATH)
- .NET SDK 11 do zbudowania aplikacji; WebView2 Runtime (domyślnie na Windows 11)

## Uruchomienie

```powershell
dotnet run --project src\BasaltRunner
```

Albo zbuduj i uruchom:

```powershell
dotnet build src\BasaltRunner -c Release
.\src\BasaltRunner\bin\Release\net11.0-windows\BasaltRunner.exe
```

## Uwaga o modelach

Pakiety `.basalt` pobierz ręcznie np. komendą `hf download jesdga/Qwen4-35B-A3B-Basalt Qwen4-35B-A3B-NVFP4.basalt --local-dir models` (patrz [dokumentacja modeli](https://github.com/dunkman/Basalt-Ampere/tree/main/docs/models)), a następnie dodaj je w aplikacji.

## Struktura

- `src/BasaltRunner/Services/EngineService.cs` — pobieranie i rozpakowywanie silnika z GitHub Releases
- `src/BasaltRunner/Services/BasaltServerService.cs` — cykl życia procesu `basalt serve` + sprawdzanie `/health`
- `src/BasaltRunner/ViewModels/MainViewModel.cs` — logika UI (MVVM, CommunityToolkit.Mvvm)
- `src/BasaltRunner/MainWindow.xaml` — interfejs: panel silnika/modeli + WebView2 monitor + logi

## Licencja

Projekt dostępny na licencji [Mozilla Public License 2.0](LICENSE) (MPL-2.0).

---

<a id="english"></a>

# Bazil-basalt-runer

[**PL**](#bazil-basalt-runer) | **EN**

A desktop application (.NET / WPF) for managing models and running the [Basalt-Ampere](https://github.com/dunkman/Basalt-Ampere) inference engine (NVIDIA Ampere, RTX 30-series).

## Screenshots

| Server monitor | Downloaded models |
|---|---|
| ![Server monitor](docs/screenshots/monitor-serwera.png) | ![Downloaded models](docs/screenshots/pobrane-modele.png) |

| Model catalog | Settings |
|---|---|
| ![Model catalog](docs/screenshots/katalog-modeli.png) | ![Settings](docs/screenshots/ustawienia.png) |

## Features

- **Engine download** — the app downloads the latest `basalt-*-windows-x64.zip` release from the dunkman/Basalt-Ampere GitHub Releases, extracts it and stores it in `%AppData%\BasaltRunner\engine`.
- **Model management** — add/remove `.basalt` model packages (alias, KV, context, sampling); the app generates `basalt_config.json` in w2 format.
- **Model catalog** — built-in list of popular models (Qwen, DeepSeek, Hy4, Inkling) with descriptions and download command snippets.
- **Resumable downloads** — interrupted model downloads (.part) resume from where they stopped (HTTP Range); downloads can be cancelled.
- **Server control** — start/stop the `basalt.exe serve --config ...` process with a live log preview.
- **Built-in monitoring** — a WebView2 browser embedded in the window loads the server Web UI (`http://127.0.0.1:8080`); the status bar shows the `/health` state (`loaded`).
- **Localization** — UI available in Polish and English.

## Requirements

- Windows 10 1903+ x64, NVIDIA Ampere GPU (RTX 30-series, sm_86/sm_80), R580+ drivers
- CUDA 13 (cuBLAS DLL next to `basalt.exe` or in PATH)
- .NET SDK 11 to build the app; WebView2 Runtime (built-in on Windows 11)

## Running

```powershell
dotnet run --project src\BasaltRunner
```

Or build and run:

```powershell
dotnet build src\BasaltRunner -c Release
.\src\BasaltRunner\bin\Release\net11.0-windows\BasaltRunner.exe
```

## Note on models

Download `.basalt` packages manually, e.g. with `hf download jesdga/Qwen4-35B-A3B-Basalt Qwen4-35B-A3B-NVFP4.basalt --local-dir models` (see the [model documentation](https://github.com/dunkman/Basalt-Ampere/tree/main/docs/models)), then add them in the app.

## Structure

- `src/BasaltRunner/Services/EngineService.cs` — engine download and extraction from GitHub Releases
- `src/BasaltRunner/Services/BasaltServerService.cs` — `basalt serve` process lifecycle + `/health` checks
- `src/BasaltRunner/ViewModels/MainViewModel.cs` — UI logic (MVVM, CommunityToolkit.Mvvm)
- `src/BasaltRunner/MainWindow.xaml` — UI: engine/model panel + WebView2 monitor + logs

## License

Available under the [Mozilla Public License 2.0](LICENSE) (MPL-2.0).