using System.Diagnostics;
using System.IO;
using DecoyGuard.WindowsMonitor.Monitoring;

namespace DecoyGuard.Desktop.Services;

public sealed class EmbeddedApiLauncher : IAsyncDisposable
{
    private Process? _apiProcess;

    public async Task<bool> EnsureApiRunningAsync(ApiClient apiClient, CancellationToken ct = default)
    {
        if (await apiClient.IsReadyAsync(ct))
        {
            return true;
        }

        var apiExe = FindApiExecutable();
        if (apiExe is null)
        {
            return false;
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = apiExe,
            Arguments = "--urls http://127.0.0.1:5077",
            WorkingDirectory = Path.GetDirectoryName(apiExe)!,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        LoadEnvIntoProcess(startInfo, Path.GetDirectoryName(apiExe)!);
        LoadEnvIntoProcess(startInfo, AppContext.BaseDirectory);
        LoadEnvIntoProcess(startInfo, BaselineStore.GetDefaultAppDataRoot());

        _apiProcess = Process.Start(startInfo);
        if (_apiProcess is null)
        {
            return false;
        }

        for (int i = 0; i < 20; i++)
        {
            ct.ThrowIfCancellationRequested();
            await Task.Delay(350, ct);
            if (await apiClient.IsReadyAsync(ct))
            {
                return true;
            }
        }

        return false;
    }

    private static string? FindApiExecutable()
    {
        var baseDir = AppContext.BaseDirectory;
        var candidates = new[]
        {
            Path.Combine(baseDir, "Api", "DecoyGuard.Api.exe"),
            Path.Combine(baseDir, "DecoyGuard.Api.exe"),
            Path.GetFullPath(Path.Combine(baseDir, "..", "Api", "DecoyGuard.Api.exe"))
        };

        return candidates.FirstOrDefault(File.Exists);
    }

    private static void LoadEnvIntoProcess(ProcessStartInfo startInfo, string directory)
    {
        var envPath = Path.Combine(directory, ".env");
        if (!File.Exists(envPath))
        {
            return;
        }

        foreach (var line in File.ReadAllLines(envPath))
        {
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('#'))
            {
                continue;
            }

            var idx = trimmed.IndexOf('=');
            if (idx <= 0)
            {
                continue;
            }

            var key = trimmed[..idx].Trim();
            var value = trimmed[(idx + 1)..].Trim();
            startInfo.Environment[key] = value;
        }
    }

    public ValueTask DisposeAsync()
    {
        if (_apiProcess is not null)
        {
            try
            {
                if (!_apiProcess.HasExited)
                {
                    _apiProcess.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // Ignore cleanup error
            }
            finally
            {
                _apiProcess.Dispose();
                _apiProcess = null;
            }
        }

        return ValueTask.CompletedTask;
    }
}

