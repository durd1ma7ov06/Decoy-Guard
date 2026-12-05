using System.Text.Json;
using DecoyGuard.Application.Audit;
using DecoyGuard.Domain.Audit;
using DecoyGuard.Domain.FileDecoys;

namespace DecoyGuard.Application.FileDecoys;

public sealed record IngestFileDecoyEventRequest(
    string SourceEventId,
    Guid MonitorId,
    Guid? DecoyId,
    FileDecoyEventType EventType,
    string RelativePath,
    string? NewRelativePath,
    string? PreviousSha256,
    string? CurrentSha256,
    DateTimeOffset ObservedAt,
    string? ExtraInfo,
    double? Entropy = null,
    bool? SuspectedEncryption = null,
    bool? RansomwareExtension = null);

public sealed record IngestFileDecoyEventResult(
    bool Inserted,
    bool DuplicateIgnored,
    Guid? AuditEventId);

public sealed record RegisterFileDecoyRequest(
    string MonitorName,
    string RootPath,
    string RelativePath,
    string InitialSha256);

public interface IFileDecoyRepository
{
    Task<IReadOnlyList<FileMonitor>> ListMonitorsAsync(CancellationToken ct);
    Task<IReadOnlyList<FileDecoy>> ListDecoysAsync(CancellationToken ct);
    Task<FileDecoy> UpsertDecoyAsync(RegisterFileDecoyRequest request, CancellationToken ct);
    Task<bool> MonitorExistsAsync(Guid monitorId, CancellationToken ct);
}

public sealed class FileDecoyService
{
    private readonly IFileDecoyRepository _decoys;
    private readonly IAuditRepository _audit;

    public FileDecoyService(IFileDecoyRepository decoys, IAuditRepository audit)
    {
        _decoys = decoys;
        _audit = audit;
    }

    public Task<IReadOnlyList<FileMonitor>> ListMonitorsAsync(CancellationToken ct)
        => _decoys.ListMonitorsAsync(ct);

    public Task<IReadOnlyList<FileDecoy>> ListDecoysAsync(CancellationToken ct)
        => _decoys.ListDecoysAsync(ct);

    public Task<FileDecoy> RegisterDecoyAsync(RegisterFileDecoyRequest request, CancellationToken ct)
        => _decoys.UpsertDecoyAsync(request, ct);

    public async Task<IngestFileDecoyEventResult> IngestEventAsync(
        IngestFileDecoyEventRequest request,
        string actorId,
        CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var (outcome, severity) = ClassifyOutcomeAndSeverity(
            request.EventType,
            request.SuspectedEncryption == true,
            request.RansomwareExtension == true);

        var details = JsonSerializer.Serialize(new
        {
            monitorId = request.MonitorId,
            relativePath = request.RelativePath,
            newRelativePath = request.NewRelativePath,
            previousSha256 = request.PreviousSha256,
            currentSha256 = request.CurrentSha256,
            entropy = request.Entropy,
            suspectedEncryption = request.SuspectedEncryption,
            ransomwareExtension = request.RansomwareExtension,
            extraInfo = request.ExtraInfo
        });

        var auditEvent = new AuditEvent(
            Guid.NewGuid(),
            request.SourceEventId,
            AuditSource.FileDecoy,
            request.EventType.ToString(),
            outcome,
            actorId,
            request.DecoyId,
            request.ObservedAt,
            now,
            details);

        var inserted = await _audit.RecordEventAndOptionalAlertAsync(auditEvent, severity, ct);
        return new IngestFileDecoyEventResult(
            inserted,
            !inserted,
            inserted ? auditEvent.Id : null);
    }

    public static (AuditOutcome Outcome, AlertSeverity? Severity) ClassifyOutcomeAndSeverity(
        FileDecoyEventType eventType,
        bool suspectedEncryption = false,
        bool ransomwareExtension = false)
    {
        if (suspectedEncryption || ransomwareExtension)
        {
            return (AuditOutcome.Alert, AlertSeverity.Critical);
        }

        return eventType switch
        {
            FileDecoyEventType.ContentModified => (AuditOutcome.Alert, AlertSeverity.High),
            FileDecoyEventType.Deleted => (AuditOutcome.Alert, AlertSeverity.Critical),
            FileDecoyEventType.Renamed => (AuditOutcome.Alert, AlertSeverity.High),
            FileDecoyEventType.MovedBetweenMonitors => (AuditOutcome.Alert, AlertSeverity.High),
            FileDecoyEventType.MovedOutOfScope => (AuditOutcome.Alert, AlertSeverity.Critical),
            FileDecoyEventType.RescanMismatch => (AuditOutcome.Alert, AlertSeverity.High),
            FileDecoyEventType.ReadAccess => (AuditOutcome.Alert, AlertSeverity.High),
            FileDecoyEventType.ReadError => (AuditOutcome.Error, AlertSeverity.Medium),
            FileDecoyEventType.WatcherBufferOverflow => (AuditOutcome.Error, AlertSeverity.Medium),
            FileDecoyEventType.MonitoringGap => (AuditOutcome.Info, null),
            _ => (AuditOutcome.Info, null)
        };
    }
}
