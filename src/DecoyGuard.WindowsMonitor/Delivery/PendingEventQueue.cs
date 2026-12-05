using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using DecoyGuard.Application.FileDecoys;
using DecoyGuard.WindowsMonitor.Monitoring;

namespace DecoyGuard.WindowsMonitor.Delivery;

public sealed class PendingEventQueue
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _queueDir;
    private readonly HttpClient _httpClient;
    private readonly SemaphoreSlim _flushLock = new(1, 1);
    private string? _monitorKey;
    private string? _bearerToken;

    public PendingEventQueue(HttpClient httpClient, string? baseAppDataDir = null)
    {
        _httpClient = httpClient;
        var root = baseAppDataDir ?? BaselineStore.GetDefaultAppDataRoot();
        _queueDir = Path.Combine(root, "state", "pending-events");
        Directory.CreateDirectory(_queueDir);
    }

    public int PendingCount
        => Directory.Exists(_queueDir) ? Directory.GetFiles(_queueDir, "*.json").Length : 0;

    public void ConfigureAuth(string? monitorKey, string? bearerToken)
    {
        _monitorKey = monitorKey;
        _bearerToken = bearerToken;
    }

    public async Task EnqueueAsync(IngestFileDecoyEventRequest request, CancellationToken ct = default)
    {
        var safeFileName = $"{request.ObservedAt:yyyyMMddHHmmssfff}_{SanitizeFileName(request.SourceEventId)}.json";
        var fullPath = Path.Combine(_queueDir, safeFileName);
        var tempPath = fullPath + ".tmp";

        await using (var stream = File.Create(tempPath))
        {
            await JsonSerializer.SerializeAsync(stream, request, JsonOptions, ct);
        }

        File.Move(tempPath, fullPath, overwrite: true);
    }

    public async Task<int> FlushAsync(CancellationToken ct = default)
    {
        await _flushLock.WaitAsync(ct);
        try
        {
            return await FlushCoreAsync(ct);
        }
        finally
        {
            _flushLock.Release();
        }
    }

    private async Task<int> FlushCoreAsync(CancellationToken ct)
    {
        if (!Directory.Exists(_queueDir))
        {
            return 0;
        }

        var files = Directory.GetFiles(_queueDir, "*.json")
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToArray();

        int delivered = 0;

        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();

            IngestFileDecoyEventRequest? payload;
            try
            {
                await using var stream = File.OpenRead(file);
                payload = await JsonSerializer.DeserializeAsync<IngestFileDecoyEventRequest>(stream, JsonOptions, ct);
            }
            catch
            {
                continue;
            }

            if (payload is null)
            {
                File.Delete(file);
                continue;
            }

            using var message = new HttpRequestMessage(HttpMethod.Post, "/api/file-decoys/events");
            message.Content = JsonContent.Create(payload, options: JsonOptions);

            if (!string.IsNullOrWhiteSpace(_monitorKey))
            {
                message.Headers.Add("X-Monitor-Key", _monitorKey);
            }
            else if (!string.IsNullOrWhiteSpace(_bearerToken))
            {
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _bearerToken);
            }
            else
            {
                // Cannot deliver without auth yet; keep in local queue
                break;
            }

            try
            {
                using var response = await _httpClient.SendAsync(message, ct);
                if (response.IsSuccessStatusCode)
                {
                    File.Delete(file);
                    delivered++;
                }
                else
                {
                    break;
                }
            }
            catch
            {
                // API offline; preserve local queue
                break;
            }
        }

        return delivered;
    }

    private static string SanitizeFileName(string input)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = input.Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        var clean = new string(chars);
        return clean.Length > 80 ? clean[..80] : clean;
    }
}

