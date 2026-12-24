# Bazil-basalt-runer

Aplikacja desktopowa (.NET / WPF) do zarządzania modelami i uruchamiania silnika inferencyjnego [Basalt-Ampere](https://github.com/dunkman/Basalt-Ampere) (NVIDIA Ampere, RTX 30-series).

## Funkcje

- **Pobieranie silnika** — aplikacja pobiera najnowsze wydanie `basalt-*-windows-x64.zip` z GitHub Releases repozytorium dunkman/Basalt-Ampere, rozpakowuje je i zapisuje w `%AppData%\BasaltRunner\engine`.
- **Zarządzanie modelami** — dodawanie/usuwanie pakietów modeli `.basalt` (alias, KV, kontekst, próbkowanie); aplikacja generuje `basalt_config.json` w formacie w2.
- **Pobieranie z wznowieniem** — przerwane pobieranie modelu (.part) wznowia się od miejsca przerwy (HTTP Range); pobieranie można anulować.
- **Uruchamianie serwera** — start/stop procesu `basalt.exe serve --config ...` z podglądem logów na żywo.
- **Wbudowany monitoring** — przeglądarka WebView2 wbudowana w okno ładuje stronę Web UI serwera (`http://127.0.0.1:8080`); pasek statusu pokazuje stan `/health` (`loaded`).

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
