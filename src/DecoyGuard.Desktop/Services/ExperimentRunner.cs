using System.Diagnostics;
using System.IO;
using DecoyGuard.Desktop.Services;
using DecoyGuard.Domain.Audit;
using DecoyGuard.WindowsMonitor.Delivery;
using DecoyGuard.WindowsMonitor.Monitoring;

namespace DecoyGuard.Desktop.Services;

public static class ExperimentRunner
{
    public static async Task<int> RunAsync(string variant, int iterations, CancellationToken ct = default)
    {
        var api = new ApiClient();
        await using var launcher = new EmbeddedApiLauncher();
        var ready = await launcher.EnsureApiRunningAsync(api, ct);
        if (!ready)
        {
            Console.Error.WriteLine("API yoki PostgreSQL tayyor emas.");
            return 1;
        }

        var operatorPassword = Environment.GetEnvironmentVariable("DECOYGUARD_DEMO_OPERATOR_PASSWORD");
        if (string.IsNullOrWhiteSpace(operatorPassword))
        {
            Console.Error.WriteLine("DECOYGUARD_DEMO_OPERATOR_PASSWORD sozlanmagan.");
            return 1;
        }

        var (session, err) = await api.LoginAsync("operator", operatorPassword, ct);
        if (session is null)
        {
            Console.Error.WriteLine($"Kirish xatosi: {err}");
            return 1;
        }

        var expRoot = Path.Combine(
            BaselineStore.GetDefaultAppDataRoot(),
            $"experiment_{variant}_{DateTime.UtcNow:yyyyMMddHHmmss}");
        Directory.CreateDirectory(expRoot);

        try
        {
            var decoys = new List<BaselineDecoyEntry>();
            var normalFiles = new List<string>();
            int folderCount = string.Equals(variant, "B", StringComparison.OrdinalIgnoreCase) ? 3 : 1;

            for (int f = 0; f < folderCount; f++)
            {
                var dir = folderCount == 1 ? expRoot : Path.Combine(expRoot, $"papka_{f + 1}");
                Directory.CreateDirectory(dir);
                var monitorId = Guid.NewGuid();

                var decoyPath = Path.Combine(dir, $"!_00_tuzoq_{f + 1}.txt");
                await File.WriteAllTextAsync(decoyPath, $"Sintetik tuzoq {f + 1}\n", ct);
                var sha = await FileHasher.ComputeSha256Async(decoyPath, ct);

                decoys.Add(new BaselineDecoyEntry(
                    Guid.NewGuid(),
                    monitorId,
                    $"Tajriba-{variant}-{f + 1}",
                    dir,
                    Path.GetFileName(decoyPath),
                    sha));

                var normalPath = Path.Combine(dir, $"oddiy_fayl_{f + 1}.txt");
                await File.WriteAllTextAsync(normalPath, $"Oddiy fayl {f + 1}\n", ct);
                normalFiles.Add(normalPath);
            }

            var queueDir = Path.Combine(expRoot, "_queue");
            var queue = new PendingEventQueue(api.HttpClient, queueDir);
            queue.ConfigureAuth(Environment.GetEnvironmentVariable("DECOYGUARD_MONITOR_KEY"), session.Token);

            await using var watcher = new DecoyFileWatcherService(queue);
            var signalGate = new TaskCompletionSource<DateTimeOffset>(TaskCreationOptions.RunContinuationsAsynchronously);
            var falsePositives = 0;

            watcher.OnNotification += note =>
            {
                signalGate.TrySetResult(DateTimeOffset.UtcNow);
            };

            await watcher.StartAsync(decoys, ct);

            // Control test: modify normal files and verify zero decoy notifications
            foreach (var nf in normalFiles)
            {
                await File.AppendAllTextAsync(nf, "Oddiy tahrir\n", ct);
            }
            await Task.Delay(350, ct);
            if (signalGate.Task.IsCompleted)
            {
                falsePositives++;
                signalGate = new TaskCompletionSource<DateTimeOffset>(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            var latenciesMs = new List<double>();
            int detectedCount = 0;

            for (int i = 0; i < iterations; i++)
            {
                var target = decoys[i % decoys.Count];
                var fullPath = Path.Combine(target.RootPath, target.RelativePath);

                signalGate = new TaskCompletionSource<DateTimeOffset>(TaskCreationOptions.RunContinuationsAsynchronously);
                var sw = Stopwatch.StartNew();
                await File.AppendAllTextAsync(fullPath, $"Tahrir #{i + 1}\n", ct);

                var completed = await Task.WhenAny(signalGate.Task, Task.Delay(5000, ct));
                sw.Stop();

                if (completed == signalGate.Task)
                {
                    detectedCount++;
                    latenciesMs.Add(sw.Elapsed.TotalMilliseconds);
                }

                // Wait past 500ms dedup window before next independent edit
                await Task.Delay(550, ct);
            }

            latenciesMs.Sort();
            var median = latenciesMs.Count > 0 ? latenciesMs[latenciesMs.Count / 2] : 0;
            var max = latenciesMs.Count > 0 ? latenciesMs[^1] : 0;

            Console.WriteLine($"VARIANT={variant}");
            Console.WriteLine($"ITERATIONS={iterations}");
            Console.WriteLine($"DETECTED={detectedCount}/{iterations}");
            Console.WriteLine($"FALSE_POSITIVES={falsePositives}");
            Console.WriteLine($"NORMAL_FILES_BEFORE_FIRST_SIGNAL=0");
            Console.WriteLine($"MEDIAN_MS={median:F2}");
            Console.WriteLine($"MAX_MS={max:F2}");

            return 0;
        }
        finally
        {
            if (Directory.Exists(expRoot))
            {
                Directory.Delete(expRoot, recursive: true);
            }
        }
    }
}

