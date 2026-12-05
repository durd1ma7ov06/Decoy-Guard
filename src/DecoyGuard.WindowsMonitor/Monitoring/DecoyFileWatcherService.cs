
using System.Collections.Concurrent;
using System.Threading.Channels;
using DecoyGuard.Application.FileDecoys;
using DecoyGuard.Domain.FileDecoys;
using DecoyGuard.WindowsMonitor.Delivery;

namespace DecoyGuard.WindowsMonitor.Monitoring;

public sealed record MonitorAlertNotification(
    FileDecoyEventType EventType,
    string RelativePath,
    DateTimeOffset ObservedAt,
    string Summary);

public sealed class DecoyFileWatcherService : IAsyncDisposable
{
    private sealed record RawWatchEvent(
        Guid MonitorId,
        string RootPath,
        WatcherChangeTypes ChangeType,
        string FullPath,
        string? OldFullPath,
        DateTimeOffset ObservedAt,
        bool IsError,
        string? ErrorMessage);

    private static readonly HashSet<string> KnownRansomwareExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".locked", ".enc", ".encrypted", ".crypt", ".cry", ".ransom",
        ".wcry", ".wncry", ".locky", ".cerber", ".zepto", ".ryuk", ".conti", ".akira"
    };

    private readonly PendingEventQueue _queue;
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly ConcurrentDictionary<string, BaselineDecoyEntry> _decoysByFullPath =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (DateTimeOffset Timestamp, string StateSignature)> _recentStates =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _lastRescanState =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (BaselineDecoyEntry Decoy, DateTimeOffset DeletedAt)> _recentlyDeletedBySha =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentQueue<DateTimeOffset> _burstTimestamps = new();

    private Channel<RawWatchEvent>? _channel;
    private CancellationTokenSource? _cts;
    private Task? _workerTask;
    private Task? _flushTask;

    public event Action<MonitorAlertNotification>? OnNotification;
    public event Action<string>? OnStatusChanged;

    public bool IsRunning { get; private set; }

    public DecoyFileWatcherService(PendingEventQueue queue)
    {
        _queue = queue;
    }

    public async Task StartAsync(
        IReadOnlyList<BaselineDecoyEntry> decoys,
        CancellationToken ct = default)
    {
        if (IsRunning)
        {
            return;
        }

        _decoysByFullPath.Clear();
        foreach (var d in decoys)
        {
            var fullPath = Path.GetFullPath(Path.Combine(d.RootPath, d.RelativePath));
            if (!PathGuard.IsSafePath(d.RootPath, fullPath))
                throw new InvalidDataException("Tuzoq fayl yo‘li xavfsiz emas.");
            _decoysByFullPath[fullPath] = d;
        }

        _channel = Channel.CreateUnbounded<RawWatchEvent>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });

        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);

        var roots = decoys
            .Select(d => (d.MonitorId, RootPath: Path.GetFullPath(d.RootPath)))
            .Distinct()
            .ToList();

        foreach (var (monitorId, rootPath) in roots)
        {
            Directory.CreateDirectory(rootPath);
            if (PathGuard.IsReparsePoint(rootPath))
            {
                throw new InvalidDataException("Kuzatuv papkasi symlink bo‘lishi mumkin emas.");
            }

            var watcher = new FileSystemWatcher(rootPath)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                InternalBufferSize = 65536
            };

            watcher.Changed += (_, e) => EnqueueRaw(monitorId, rootPath, e.ChangeType, e.FullPath, null, false, null);
            watcher.Created += (_, e) => EnqueueRaw(monitorId, rootPath, e.ChangeType, e.FullPath, null, false, null);
            watcher.Deleted += (_, e) => EnqueueRaw(monitorId, rootPath, e.ChangeType, e.FullPath, null, false, null);
            watcher.Renamed += (_, e) => EnqueueRaw(monitorId, rootPath, e.ChangeType, e.FullPath, e.OldFullPath, false, null);
            watcher.Error += (_, e) => EnqueueRaw(
                monitorId, rootPath, WatcherChangeTypes.All, rootPath, null, true, e.GetException().Message);

            watcher.EnableRaisingEvents = true;
            _watchers.Add(watcher);
        }

        IsRunning = true;
        OnStatusChanged?.Invoke("Kuzatuv faol");

        _workerTask = Task.Run(() => ProcessEventsLoopAsync(_cts.Token), _cts.Token);
        _flushTask = Task.Run(() => FlushLoopAsync(_cts.Token), _cts.Token);

        await RescanAllAsync(_cts.Token);
    }

    public async Task StopAsync()
    {
        if (!IsRunning)
        {
            return;
        }

        IsRunning = false;

        foreach (var watcher in _watchers)
        {
            watcher.EnableRaisingEvents = false;
            watcher.Dispose();
        }
        _watchers.Clear();

        _channel?.Writer.TryComplete();
        if (_cts is not null)
        {
            await _cts.CancelAsync();
        }

        if (_workerTask is not null)
        {
            try { await _workerTask; } catch (OperationCanceledException) { }
        }

        if (_flushTask is not null)
        {
            try { await _flushTask; } catch (OperationCanceledException) { }
        }

        OnStatusChanged?.Invoke("Kuzatuv to‘xtatilgan");
    }

    public async Task RescanAllAsync(CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;

        foreach (var (fullPath, decoy) in _decoysByFullPath)
        {
            ct.ThrowIfCancellationRequested();

            if (!PathGuard.IsSafePath(decoy.RootPath, fullPath))
            {
                continue;
            }

            if (!File.Exists(fullPath))
            {
                await EmitEventAsync(
                    decoy,
                    FileDecoyEventType.Deleted,
                    decoy.RelativePath,
                    null,
                    decoy.InitialSha256,
                    null,
                    now,
                    "Qayta tekshirishda tuzoq fayl topilmadi.",
                    ct,
                    isRescan: true);
                continue;
            }

            var (ok, sha, entropy, err) = await FileHasher.ComputeWithRetryAsync(fullPath, cancellationToken: ct);
            if (!ok)
            {
                await EmitEventAsync(
                    decoy,
                    FileDecoyEventType.ReadError,
                    decoy.RelativePath,
                    null,
                    decoy.InitialSha256,
                    null,
                    now,
                    err,
                    ct,
                    isRescan: true);
                continue;
            }

            if (!string.Equals(sha, decoy.InitialSha256, StringComparison.OrdinalIgnoreCase))
            {
                bool encrypted = entropy >= FileHasher.EncryptionEntropyThreshold;
                string note = encrypted
                    ? $"Qayta tekshirishda shifrlanish ehtimoli aniqlandi (entropiya: {entropy:F2}/8.0)."
                    : $"Qayta tekshirishda SHA-256 o‘zgarishi aniqlandi (entropiya: {entropy:F2}/8.0).";

                await EmitEventAsync(
                    decoy,
                    FileDecoyEventType.RescanMismatch,
                    decoy.RelativePath,
                    null,
                    decoy.InitialSha256,
                    sha,
                    now,
                    note,
                    ct,
                    entropy,
                    encrypted,
                    isRescan: true);
            }
            else
            {
                _lastRescanState.TryRemove(decoy.DecoyId.ToString("N"), out _);
            }
        }
    }

    private void EnqueueRaw(
        Guid monitorId,
        string rootPath,
        WatcherChangeTypes changeType,
        string fullPath,
        string? oldFullPath,
        bool isError,
        string? errorMessage)
    {
        _channel?.Writer.TryWrite(new RawWatchEvent(
            monitorId,
            rootPath,
            changeType,
            fullPath,
            oldFullPath,
            DateTimeOffset.UtcNow,
            isError,
            errorMessage));
    }

    private async Task ProcessEventsLoopAsync(CancellationToken ct)
    {
        if (_channel is null)
        {
            return;
        }

        await foreach (var raw in _channel.Reader.ReadAllAsync(ct))
        {
            if (raw.IsError)
            {
                OnStatusChanged?.Invoke($"Watcher bufer xatosi: {raw.ErrorMessage}");
                var overflowEvent = new IngestFileDecoyEventRequest(
                    $"overflow-{raw.MonitorId:N}-{raw.ObservedAt.ToUnixTimeMilliseconds()}",
                    raw.MonitorId,
                    null,
                    FileDecoyEventType.WatcherBufferOverflow,
                    ".",
                    null,
                    null,
                    null,
                    raw.ObservedAt,
                    raw.ErrorMessage);

                await _queue.EnqueueAsync(overflowEvent, ct);
                await RescanAllAsync(ct);
                continue;
            }

            if (raw.ChangeType == WatcherChangeTypes.Renamed && raw.OldFullPath is not null)
            {
                await HandleRenamedAsync(raw, ct);
                continue;
            }

            if (raw.ChangeType == WatcherChangeTypes.Created)
            {
                await HandleCreatedAsync(raw, ct);
                continue;
            }

            if (!_decoysByFullPath.TryGetValue(Path.GetFullPath(raw.FullPath), out var decoy))
            {
                // Ignore non-decoy files
                continue;
            }

            if (!PathGuard.IsSafePath(decoy.RootPath, raw.FullPath))
            {
                continue;
            }

            if (raw.ChangeType == WatcherChangeTypes.Deleted)
            {
                _recentlyDeletedBySha[decoy.InitialSha256] = (decoy, raw.ObservedAt);
                await Task.Delay(180, ct);

                if (_recentlyDeletedBySha.TryRemove(decoy.InitialSha256, out _) && !File.Exists(raw.FullPath))
                {
                    await EmitEventAsync(
                        decoy,
                        FileDecoyEventType.Deleted,
                        decoy.RelativePath,
                        null,
                        decoy.InitialSha256,
                        null,
                        raw.ObservedAt,
                        "Tuzoq fayl o‘chirildi yoki kuzatuv papkasidan chiqarildi.",
                        ct);
                }
                continue;
            }

            if (raw.ChangeType == WatcherChangeTypes.Changed)
            {
                // Short stabilization window to coalesce rapid editor bursts
                await Task.Delay(150, ct);

                if (!File.Exists(raw.FullPath))
                {
                    await EmitEventAsync(
                        decoy,
                        FileDecoyEventType.Deleted,
                        decoy.RelativePath,
                        null,
                        decoy.InitialSha256,
                        null,
                        raw.ObservedAt,
                        "Tahrirdan keyin fayl topilmadi.",
                        ct);
                    continue;
                }

                var (ok, currentSha, entropy, err) = await FileHasher.ComputeWithRetryAsync(raw.FullPath, cancellationToken: ct);
                if (!ok)
                {
                    await EmitEventAsync(
                        decoy,
                        FileDecoyEventType.ReadError,
                        decoy.RelativePath,
                        null,
                        decoy.InitialSha256,
                        null,
                        raw.ObservedAt,
                        err,
                        ct);
                    continue;
                }

                if (string.Equals(currentSha, decoy.InitialSha256, StringComparison.OrdinalIgnoreCase))
                {
                    // Metadata touch without content change
                    continue;
                }

                bool encrypted = entropy >= FileHasher.EncryptionEntropyThreshold;
                string note = encrypted
                    ? $"Shifrlangan mazmun aniqlandi (entropiya: {entropy:F2}/8.0)."
                    : $"Tuzoq fayl mazmuni o‘zgartirildi (entropiya: {entropy:F2}/8.0).";

                await EmitEventAsync(
                    decoy,
                    FileDecoyEventType.ContentModified,
                    decoy.RelativePath,
                    null,
                    decoy.InitialSha256,
                    currentSha,
                    raw.ObservedAt,
                    note,
                    ct,
                    entropy,
                    encrypted);
            }
        }
    }

    private async Task HandleRenamedAsync(RawWatchEvent raw, CancellationToken ct)
    {
        var oldFull = Path.GetFullPath(raw.OldFullPath!);
        var newFull = Path.GetFullPath(raw.FullPath);

        // Case 1: Atomic safe-write / replace onto a registered decoy (temp -> decoy)
        if (_decoysByFullPath.TryGetValue(newFull, out var targetDecoy) &&
            !_decoysByFullPath.ContainsKey(oldFull))
        {
            if (!PathGuard.IsSafePath(targetDecoy.RootPath, newFull)) return;
            await Task.Delay(150, ct);
            var (ok, sha, entropy, err) = await FileHasher.ComputeWithRetryAsync(newFull, cancellationToken: ct);
            if (!ok)
            {
                await EmitEventAsync(
                    targetDecoy,
                    FileDecoyEventType.ReadError,
                    targetDecoy.RelativePath,
                    null,
                    targetDecoy.InitialSha256,
                    null,
                    raw.ObservedAt,
                    err,
                    ct);
                return;
            }

            if (!string.Equals(sha, targetDecoy.InitialSha256, StringComparison.OrdinalIgnoreCase))
            {
                bool encrypted = entropy >= FileHasher.EncryptionEntropyThreshold;
                await EmitEventAsync(
                    targetDecoy,
                    FileDecoyEventType.ContentModified,
                    targetDecoy.RelativePath,
                    null,
                    targetDecoy.InitialSha256,
                    sha,
                    raw.ObservedAt,
                    $"Tuzoq fayl atomik almashtirish orqali o‘zgartirildi (entropiya: {entropy:F2}/8.0).",
                    ct,
                    entropy,
                    encrypted);
            }
            return;
        }

        // Case 2: Registered decoy was renamed or moved
        if (!_decoysByFullPath.TryGetValue(oldFull, out var decoy))
        {
            return;
        }

        var inside = PathGuard.IsSafePath(decoy.RootPath, newFull);
        if (!inside)
        {
            _decoysByFullPath.TryRemove(oldFull, out _);
            await EmitEventAsync(
                decoy,
                FileDecoyEventType.MovedOutOfScope,
                decoy.RelativePath,
                null,
                decoy.InitialSha256,
                null,
                raw.ObservedAt,
                "Tuzoq fayl kuzatuv papkasidan yo‘qoldi.",
                ct);
            return;
        }

        var newRel = PathGuard.GetNormalizedRelativePath(decoy.RootPath, newFull);
        var updatedDecoy = decoy with { RelativePath = newRel };
        _decoysByFullPath.TryRemove(oldFull, out _);
        _decoysByFullPath[newFull] = updatedDecoy;

        var newExt = Path.GetExtension(newFull);
        bool isRansomExt = !string.IsNullOrEmpty(newExt) && KnownRansomwareExtensions.Contains(newExt);
        string renameNote = isRansomExt
            ? $"Shubhali ransomware kengaytmasi ({newExt}) bilan qayta nomlandi: {decoy.RelativePath} -> {newRel}"
            : $"Qayta nomlandi: {decoy.RelativePath} -> {newRel}";

        await EmitEventAsync(
            decoy,
            FileDecoyEventType.Renamed,
            decoy.RelativePath,
            newRel,
            decoy.InitialSha256,
            null,
            raw.ObservedAt,
            renameNote,
            ct,
            ransomwareExtension: isRansomExt);
    }

    private async Task HandleCreatedAsync(RawWatchEvent raw, CancellationToken ct)
    {
        if (!PathGuard.IsSafePath(raw.RootPath, raw.FullPath) || !File.Exists(raw.FullPath))
        {
            return;
        }

        var (ok, sha, _, _) = await FileHasher.ComputeWithRetryAsync(raw.FullPath, cancellationToken: ct);
        if (!ok || sha is null)
        {
            return;
        }

        if (_recentlyDeletedBySha.TryRemove(sha, out var deletedInfo))
        {
            var newRel = PathGuard.GetNormalizedRelativePath(raw.RootPath, raw.FullPath);
            await EmitEventAsync(
                deletedInfo.Decoy,
                FileDecoyEventType.MovedBetweenMonitors,
                deletedInfo.Decoy.RelativePath,
                newRel,
                deletedInfo.Decoy.InitialSha256,
                sha,
                raw.ObservedAt,
                $"Boshqa kuzatuv papkasiga ko‘chirildi: {newRel}",
                ct);
        }
    }

    private async Task EmitEventAsync(
        BaselineDecoyEntry decoy,
        FileDecoyEventType eventType,
        string relativePath,
        string? newRelativePath,
        string? previousSha,
        string? currentSha,
        DateTimeOffset observedAt,
        string? extraInfo,
        CancellationToken ct,
        double? entropy = null,
        bool? suspectedEncryption = null,
        bool? ransomwareExtension = null,
        bool isRescan = false)
    {
        var signature = $"{eventType}:{relativePath}:{newRelativePath}:{currentSha}";
        var dedupKey = decoy.DecoyId.ToString("N");

        if (isRescan)
        {
            if (_lastRescanState.TryGetValue(dedupKey, out var lastSig) && lastSig == signature)
            {
                return;
            }
            _lastRescanState[dedupKey] = signature;
        }
        else
        {
            _lastRescanState[dedupKey] = signature;
        }

        if (_recentStates.TryGetValue(dedupKey, out var prev) &&
            prev.StateSignature == signature &&
            (observedAt - prev.Timestamp) < TimeSpan.FromMilliseconds(500))
        {
            return;
        }

        _recentStates[dedupKey] = (observedAt, signature);

        // Multi-decoy burst detection (5 second sliding window)
        _burstTimestamps.Enqueue(observedAt);
        while (_burstTimestamps.TryPeek(out var oldest) && (observedAt - oldest) > TimeSpan.FromSeconds(5))
        {
            _burstTimestamps.TryDequeue(out _);
        }
        if (_burstTimestamps.Count >= 2 && extraInfo is not null && !extraInfo.Contains("Ommaviy hujum"))
        {
            extraInfo += $" [Ommaviy hujum (Burst): 5 soniyada {_burstTimestamps.Count} ta tuzoq hodisasi]";
        }

        var sourceEventId = $"decoy-{decoy.DecoyId:N}-{eventType}-{observedAt.ToUnixTimeMilliseconds()}";
        var request = new IngestFileDecoyEventRequest(
            sourceEventId,
            decoy.MonitorId,
            decoy.DecoyId,
            eventType,
            relativePath,
            newRelativePath,
            previousSha,
            currentSha,
            observedAt,
            extraInfo,
            entropy,
            suspectedEncryption,
            ransomwareExtension);

        await _queue.EnqueueAsync(request, ct);
        OnNotification?.Invoke(new MonitorAlertNotification(
            eventType,
            relativePath,
            observedAt,
            extraInfo ?? eventType.ToString()));

        await _queue.FlushAsync(ct);
    }

    private async Task FlushLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(3), ct);
            if (_queue.PendingCount > 0)
            {
                await _queue.FlushAsync(ct);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        _cts?.Dispose();
    }
}

