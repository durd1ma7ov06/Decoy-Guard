using System.Diagnostics;
using System.Runtime.InteropServices;
using DecoyGuard.WindowsMonitor.Delivery;
using DecoyGuard.WindowsMonitor.Monitoring;

namespace DecoyGuard.MonitorService;

internal static class Program
{
    private const string ServiceName = "DecoyGuardMonitor";
    private const uint ServiceWin32OwnProcess = 0x10;
    private const uint ServiceStopped = 1;
    private const uint ServiceStartPending = 2;
    private const uint ServiceStopPending = 3;
    private const uint ServiceRunning = 4;
    private const uint ServiceAcceptStop = 1;
    private const uint ServiceAcceptShutdown = 4;

    private static readonly ServiceMainDelegate ServiceMainCallback = ServiceMain;
    private static readonly ServiceControlDelegate ServiceControlCallback = ServiceControl;
    private static readonly CancellationTokenSource StopSignal = new();
    private static IntPtr _serviceStatusHandle;
    private static AgentOptions? _options;

    private static int Main(string[] args)
    {
        try
        {
            _options = AgentOptions.Parse(args);
            if (args.Contains("--prepare", StringComparer.OrdinalIgnoreCase))
            {
                var store = new BaselineStore(_options.DataRoot);
                store.LoadOrCreateDemoAsync(Path.Combine(_options.DataRoot, "demo", "files"))
                    .GetAwaiter().GetResult();
                return 0;
            }
            if (args.Contains("--service", StringComparer.OrdinalIgnoreCase))
            {
                var table = new[]
                {
                    new ServiceTableEntry { Name = ServiceName, Main = ServiceMainCallback },
                    new ServiceTableEntry()
                };
                if (!StartServiceCtrlDispatcher(table))
                {
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                }
                return Environment.ExitCode;
            }

            Console.CancelKeyPress += (_, e) => { e.Cancel = true; StopSignal.Cancel(); };
            Agent.RunAsync(_options, StopSignal.Token).GetAwaiter().GetResult();
            return 0;
        }
        catch (Exception ex)
        {
            Log($"Monitor ishga tushmadi: {ex}");
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static void ServiceMain(int argc, IntPtr argv)
    {
        _serviceStatusHandle = RegisterServiceCtrlHandlerEx(ServiceName, ServiceControlCallback, IntPtr.Zero);
        if (_serviceStatusHandle == IntPtr.Zero) return;

        SetStatus(ServiceStartPending);
        try
        {
            if (_options is null) throw new InvalidOperationException("Service parametrlari topilmadi.");
            SetStatus(ServiceRunning);
            Agent.RunAsync(_options, StopSignal.Token).GetAwaiter().GetResult();
            SetStatus(ServiceStopped);
        }
        catch (Exception ex)
        {
            Log($"Service xatosi: {ex}");
            Environment.ExitCode = 1;
            SetStatus(ServiceStopped, 1);
        }
    }

    private static uint ServiceControl(uint control, uint eventType, IntPtr eventData, IntPtr context)
    {
        if (control is 1 or 5)
        {
            SetStatus(ServiceStopPending);
            StopSignal.Cancel();
        }
        return 0;
    }

    private static void SetStatus(uint state, uint exitCode = 0)
    {
        if (_serviceStatusHandle == IntPtr.Zero) return;
        var status = new ServiceStatus
        {
            ServiceType = ServiceWin32OwnProcess,
            CurrentState = state,
            ControlsAccepted = state == ServiceRunning ? ServiceAcceptStop | ServiceAcceptShutdown : 0,
            Win32ExitCode = exitCode,
            WaitHint = state is ServiceStartPending or ServiceStopPending ? 30000u : 0u
        };
        if (!SetServiceStatus(_serviceStatusHandle, ref status))
        {
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    internal static void Log(string message)
    {
        try
        {
            var root = _options?.StateRoot ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "DecoyGuard");
            var logDir = Path.Combine(root, "logs");
            Directory.CreateDirectory(logDir);
            File.AppendAllText(Path.Combine(logDir, "monitor-service.log"),
                $"{DateTimeOffset.UtcNow:O} {message}{Environment.NewLine}");
        }
        catch { }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ServiceTableEntry
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string? Name;
        [MarshalAs(UnmanagedType.FunctionPtr)]
        public ServiceMainDelegate? Main;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public uint ServiceType;
        public uint CurrentState;
        public uint ControlsAccepted;
        public uint Win32ExitCode;
        public uint ServiceSpecificExitCode;
        public uint CheckPoint;
        public uint WaitHint;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void ServiceMainDelegate(int argc, IntPtr argv);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint ServiceControlDelegate(uint control, uint eventType, IntPtr eventData, IntPtr context);

    [DllImport("advapi32.dll", EntryPoint = "StartServiceCtrlDispatcherW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StartServiceCtrlDispatcher([In] ServiceTableEntry[] serviceTable);

    [DllImport("advapi32.dll", EntryPoint = "RegisterServiceCtrlHandlerExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr RegisterServiceCtrlHandlerEx(
        string serviceName, ServiceControlDelegate handler, IntPtr context);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetServiceStatus(IntPtr serviceStatusHandle, ref ServiceStatus serviceStatus);
}

internal sealed record AgentOptions(string DataRoot, string StateRoot, string EnvFile, string ApiExe)
{
    public static AgentOptions Parse(string[] args)
    {
        static string? Value(string[] values, string name)
        {
            var index = Array.FindIndex(values, a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
            return index >= 0 && index + 1 < values.Length ? values[index + 1] : null;
        }

        var dataRoot = Value(args, "--data-root") ?? BaselineStore.GetDefaultAppDataRoot();
        var stateRoot = Value(args, "--state-root") ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "DecoyGuard");
        var envFile = Value(args, "--env-file") ?? Path.Combine(stateRoot, "service.env");
        var apiExe = Value(args, "--api-exe") ?? Path.Combine(AppContext.BaseDirectory, "Api", "DecoyGuard.Api.exe");
        return new AgentOptions(Path.GetFullPath(dataRoot), Path.GetFullPath(stateRoot), Path.GetFullPath(envFile), Path.GetFullPath(apiExe));
    }
}

internal static class Agent
{
    public static async Task RunAsync(AgentOptions options, CancellationToken ct)
    {
        if (!File.Exists(options.EnvFile))
            throw new FileNotFoundException("Monitor .env fayli topilmadi.", options.EnvFile);

        var env = File.ReadLines(options.EnvFile)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#') && line.Contains('='))
            .Select(line => { var index = line.IndexOf('='); return (Key: line[..index].Trim(), Value: line[(index + 1)..].Trim()); })
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);

        if (!env.TryGetValue("DECOYGUARD_MONITOR_KEY", out var monitorKey) ||
            monitorKey.Length < 16 || monitorKey.StartsWith("CHANGE_ME_", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("DECOYGUARD_MONITOR_KEY to‘g‘ri sozlanmagan.");

        var apiUrl = env.GetValueOrDefault("DECOYGUARD_API_URL") ?? "http://127.0.0.1:5077";
        var uri = new Uri(apiUrl);
        if (!uri.IsLoopback || uri.Scheme != Uri.UriSchemeHttp)
            throw new InvalidDataException("Monitor API URL faqat lokal HTTP manzil bo‘lishi kerak.");

        // The service must trust the copy secured by the installer, not the
        // user's writable baseline. Otherwise a restart can bless tampered files.
        var baselineFile = Path.Combine(options.StateRoot, "state", "baseline.json");
        if (!File.Exists(baselineFile))
            throw new FileNotFoundException("Tuzoq baseline tayyorlanmagan. O‘rnatish skriptini ishga tushiring.", baselineFile);
        var baselineStore = new BaselineStore(options.StateRoot);
        var snapshot = await baselineStore.LoadAsync(ct);
        var decoys = snapshot.Decoys;
        if (decoys.Count == 0 || decoys.Any(d =>
                !string.Equals(Path.GetFullPath(d.RootPath), Path.Combine(options.DataRoot, "demo", "files"),
                    StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Tuzoq baseline bo‘sh yoki kuzatuv papkasi bilan mos emas.");
        using var http = new HttpClient { BaseAddress = uri, Timeout = TimeSpan.FromSeconds(5) };
        var queue = new PendingEventQueue(http, options.StateRoot);
        queue.ConfigureAuth(monitorKey, null);
        await using var fileWatcher = new DecoyFileWatcherService(queue);
        await using var readMonitor = new SecurityReadAuditMonitor(queue, decoys);

        fileWatcher.OnStatusChanged += Program.Log;
        readMonitor.OnStatusChanged += Program.Log;
        readMonitor.Start();
        await fileWatcher.StartAsync(decoys, ct);

        Process? apiProcess = null;
        try
        {
            var scanAt = DateTimeOffset.UtcNow;
            while (!ct.IsCancellationRequested)
            {
                if (readMonitor.HasFailed)
                    throw new IOException("Windows Security audit oqimi uzildi; xizmat qayta ishga tushadi.");
                var heartbeat = Path.Combine(options.StateRoot, "state", "monitor-service.heartbeat");
                Directory.CreateDirectory(Path.GetDirectoryName(heartbeat)!);
                File.WriteAllText(heartbeat, DateTimeOffset.UtcNow.ToString("O"));
                if (!await ApiReadyAsync(http, ct) && (apiProcess is null || apiProcess.HasExited))
                {
                    if (!File.Exists(options.ApiExe))
                        Program.Log($"API bajariluvchi fayli topilmadi: {options.ApiExe}");
                    else
                    {
                        var start = new ProcessStartInfo(options.ApiExe)
                        {
                            Arguments = $"--urls {apiUrl}",
                            WorkingDirectory = Path.GetDirectoryName(options.ApiExe)!,
                            UseShellExecute = false,
                            CreateNoWindow = true
                        };
                        foreach (var (key, value) in env) start.Environment[key] = value;
                        apiProcess = Process.Start(start);
                        Program.Log("API fon jarayoni ishga tushirildi.");
                    }
                }

                if (DateTimeOffset.UtcNow - scanAt >= TimeSpan.FromMinutes(1))
                {
                    await fileWatcher.RescanAllAsync(ct);
                    scanAt = DateTimeOffset.UtcNow;
                }
                await queue.FlushAsync(ct);
                await Task.Delay(TimeSpan.FromSeconds(15), ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally
        {
            var heartbeat = Path.Combine(options.StateRoot, "state", "monitor-service.heartbeat");
            if (File.Exists(heartbeat)) File.Delete(heartbeat);
            if (apiProcess is not null)
            {
                if (!apiProcess.HasExited) apiProcess.Kill(entireProcessTree: true);
                apiProcess.Dispose();
            }
        }
    }

    private static async Task<bool> ApiReadyAsync(HttpClient http, CancellationToken ct)
    {
        try
        {
            using var response = await http.GetAsync("/health/ready", ct);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException) { return false; }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return false; }
    }
}
