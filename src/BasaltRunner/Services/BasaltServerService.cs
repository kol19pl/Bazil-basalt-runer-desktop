using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace BasaltRunner.Services;

public class BasaltServerService
{
    private Process? _process;

    public bool IsRunning => _process is { HasExited: false };

    public event Action<string>? LogReceived;
    public event Action? Stopped;

    public void Start(string exePath, string workingDir, string configPath)
    {
        if (IsRunning) throw new InvalidOperationException(Localization.Loc.T("ServerAlreadyRunning"));
        if (!File.Exists(exePath)) throw new FileNotFoundException(Localization.Loc.T("BasaltExeMissing"));

        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = $"serve --config \"{configPath}\"",
            WorkingDirectory = workingDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        var proc = Process.Start(psi) ?? throw new InvalidOperationException(Localization.Loc.T("ProcessStartFailed"));
        _process = proc;
        // bez EnableRaisingEvents zdarzenie Exited nigdy nie zostanie wyzwolone
        proc.EnableRaisingEvents = true;
        proc.OutputDataReceived += (_, e) => { if (e.Data != null) LogReceived?.Invoke(e.Data); };
        proc.ErrorDataReceived += (_, e) => { if (e.Data != null) LogReceived?.Invoke(e.Data); };
        proc.Exited += (_, _) =>
        {
            int? exitCode = null;
            try { exitCode = proc.ExitCode; } catch { /* process may be gone */ }
            LogReceived?.Invoke(Localization.Loc.F("ProcessExited", exitCode));
            // nie czyść stanu, jeśli w międzyczasie startowaliśmy nowy proces
            if (ReferenceEquals(_process, proc)) _process = null;
            Stopped?.Invoke();
        };
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
    }

    public void Stop()
    {
        var proc = _process;
        if (proc is not { HasExited: false }) return;
        try
        {
            if (!proc.WaitForExit(5000))
                proc.Kill(entireProcessTree: true);
            // dajmy handlerowi Exited czas na sprzątanie, zanim wyczyścimy stan
            proc.WaitForExit(2000);
        }
        catch { /* process may have exited already */ }
        finally
        {
            _process = null;
        }
    }

    public record HealthInfo(bool Loaded, bool Loading, string Raw);

    // współdzielony klient — bez tworzenia nowego HttpClient przy każdym odczycie
    private static readonly HttpClient HealthHttp = new() { Timeout = TimeSpan.FromSeconds(3) };

    public static async Task<HealthInfo?> CheckHealthAsync(int port, CancellationToken ct = default)
    {
        try
        {
            var json = await HealthHttp.GetStringAsync($"http://127.0.0.1:{port}/health", ct);
            using var doc = JsonDocument.Parse(json);
            var loaded = doc.RootElement.TryGetProperty("loaded", out var l) && l.ValueKind == JsonValueKind.True;
            var loading = doc.RootElement.TryGetProperty("loading", out var ln) && ln.ValueKind == JsonValueKind.True;
            return new HealthInfo(loaded, loading, json);
        }
        catch
        {
            return null;
        }
    }
}
