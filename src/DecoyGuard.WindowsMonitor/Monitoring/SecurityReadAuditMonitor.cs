using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Runtime.Versioning;
using System.Threading.Channels;
using System.Xml.Linq;
using DecoyGuard.Application.FileDecoys;
using DecoyGuard.Domain.FileDecoys;
using DecoyGuard.WindowsMonitor.Delivery;

namespace DecoyGuard.WindowsMonitor.Monitoring;

public sealed record FileReadAuditEvent(
    long RecordId,
    DateTimeOffset ObservedAt,
    string ObjectName,
    string ProcessName,
    string ProcessId,
    string SubjectUserSid);

public static class SecurityReadAuditParser
{
    public static FileReadAuditEvent? Parse(string xml)
    {
        var document = XDocument.Parse(xml);
        var root = document.Root;
        if (root is null || root.Name.LocalName != "Event") return null;

        var system = root.Elements().FirstOrDefault(e => e.Name.LocalName == "System");
        var eventId = system?.Elements().FirstOrDefault(e => e.Name.LocalName == "EventID")?.Value;
        if (eventId != "4663") return null;

        var recordText = system?.Elements().FirstOrDefault(e => e.Name.LocalName == "EventRecordID")?.Value;
        if (!long.TryParse(recordText, NumberStyles.None, CultureInfo.InvariantCulture, out var recordId)) return null;

        var timeText = system?.Elements().FirstOrDefault(e => e.Name.LocalName == "TimeCreated")?.Attribute("SystemTime")?.Value;
        if (!DateTimeOffset.TryParse(timeText, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var observedAt)) return null;

        var eventData = root.Elements().FirstOrDefault(e => e.Name.LocalName == "EventData");
        if (eventData is null) return null;

        var data = eventData.Elements()
            .Where(e => e.Name.LocalName == "Data")
            .Where(e => e.Attribute("Name") is not null)
            .ToDictionary(e => e.Attribute("Name")!.Value, e => e.Value, StringComparer.Ordinal);

        if (!data.TryGetValue("ObjectType", out var objectType) || objectType != "File" ||
            !data.TryGetValue("ObjectName", out var objectName) || string.IsNullOrWhiteSpace(objectName) ||
            !data.TryGetValue("AccessMask", out var maskText)) return null;

        var hex = maskText.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? maskText[2..] : maskText;
        if (!uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var mask) ||
            (mask & 0x1) == 0) return null;

        return new FileReadAuditEvent(
            recordId,
            observedAt,
            objectName,
            data.GetValueOrDefault("ProcessName") ?? string.Empty,
            data.GetValueOrDefault("ProcessId") ?? string.Empty,
            data.GetValueOrDefault("SubjectUserSid") ?? string.Empty);
    }
}

[SupportedOSPlatform("windows")]
public sealed class SecurityReadAuditMonitor : IAsyncDisposable
{
    private readonly PendingEventQueue _queue;
    private readonly Dictionary<string, BaselineDecoyEntry> _decoys;
    private readonly Channel<IngestFileDecoyEventRequest> _events = Channel.CreateUnbounded<IngestFileDecoyEventRequest>(
        new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _cts = new();
    private EventLogWatcher? _watcher;
    private Task? _worker;
    private volatile bool _hasFailed;

    public event Action<string>? OnStatusChanged;
    public bool HasFailed => _hasFailed;

    public SecurityReadAuditMonitor(PendingEventQueue queue, IReadOnlyList<BaselineDecoyEntry> decoys)
    {
        _queue = queue;
        _decoys = decoys.ToDictionary(
            d => Path.GetFullPath(Path.Combine(d.RootPath, d.RelativePath)),
            StringComparer.OrdinalIgnoreCase);
    }

    public void Start()
    {
        if (_watcher is not null) return;

        var query = new EventLogQuery("Security", PathType.LogName, "*[System[(EventID=4663)]]");
        var watcher = new EventLogWatcher(query, null, readExistingEvents: false);
        watcher.EventRecordWritten += OnEventRecordWritten;
        try
        {
            watcher.Enabled = true;
            _watcher = watcher;
            _worker = Task.Run(() => DeliverAsync(_cts.Token));
            OnStatusChanged?.Invoke("Faylni o‘qish auditi faol");
        }
        catch
        {
            watcher.EventRecordWritten -= OnEventRecordWritten;
            watcher.Dispose();
            throw;
        }
    }

    private void OnEventRecordWritten(object? sender, EventRecordWrittenEventArgs args)
    {
        if (args.EventException is not null)
        {
            _hasFailed = true;
            OnStatusChanged?.Invoke($"Windows audit xatosi: {args.EventException.Message}");
            return;
        }

        using var record = args.EventRecord;
        if (record is null) return;
        try
        {
            var read = SecurityReadAuditParser.Parse(record.ToXml());
            if (read is null) return;

            var path = Path.GetFullPath(read.ObjectName);
            if (!_decoys.TryGetValue(path, out var decoy) ||
                !PathGuard.IsSafePath(decoy.RootPath, path)) return;

            var processIdText = read.ProcessId.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? read.ProcessId[2..]
                : read.ProcessId;
            if (uint.TryParse(processIdText, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var processId) &&
                processId == Environment.ProcessId) return;

            var request = new IngestFileDecoyEventRequest(
                $"security-4663-{Environment.MachineName}-{read.RecordId}",
                decoy.MonitorId,
                decoy.DecoyId,
                FileDecoyEventType.ReadAccess,
                decoy.RelativePath,
                null,
                decoy.InitialSha256,
                null,
                read.ObservedAt,
                $"Fayl o‘qildi. Jarayon: {read.ProcessName}; PID: {read.ProcessId}; SID: {read.SubjectUserSid}.");
            _events.Writer.TryWrite(request);
        }
        catch (Exception ex)
        {
            OnStatusChanged?.Invoke($"Windows audit hodisasi qayta ishlanmadi: {ex.Message}");
        }
    }

    private async Task DeliverAsync(CancellationToken ct)
    {
        await foreach (var request in _events.Reader.ReadAllAsync(ct))
        {
            await _queue.EnqueueAsync(request, ct);
            await _queue.FlushAsync(ct);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_watcher is not null)
        {
            _watcher.Enabled = false;
            _watcher.EventRecordWritten -= OnEventRecordWritten;
            _watcher.Dispose();
        }
        _events.Writer.TryComplete();
        _cts.CancelAfter(TimeSpan.FromSeconds(10));
        if (_worker is not null)
        {
            try { await _worker; } catch (OperationCanceledException) { }
        }
        _cts.Dispose();
    }
}
