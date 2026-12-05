namespace DecoyGuard.Domain.FileDecoys;

public enum FileDecoyEventType
{
    ContentModified,
    Renamed,
    MovedBetweenMonitors,
    MovedOutOfScope,
    Deleted,
    ReadError,
    WatcherBufferOverflow,
    RescanMismatch,
    MonitoringGap,
    ReadAccess
}

public sealed record FileMonitor(
    Guid Id,
    string Name,
    string RootPath,
    bool IsActive,
    DateTimeOffset CreatedAt);

public sealed record FileDecoy(
    Guid Id,
    Guid MonitorId,
    string RelativePath,
    string InitialSha256,
    bool IsActive,
    DateTimeOffset CreatedAt);

