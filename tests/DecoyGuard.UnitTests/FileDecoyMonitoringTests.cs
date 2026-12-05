using DecoyGuard.Application.FileDecoys;
using DecoyGuard.Domain.Audit;
using DecoyGuard.Domain.FileDecoys;
using DecoyGuard.WindowsMonitor.Delivery;
using DecoyGuard.WindowsMonitor.Monitoring;
using Xunit;

namespace DecoyGuard.UnitTests;

public sealed class FileDecoyMonitoringTests
{
    [Theory]
    [InlineData("0x1", true)]
    [InlineData("0x3", true)]
    [InlineData("0x80", false)]
    public void Security4663Parser_OnlyAcceptsFileDataReads(string mask, bool expected)
    {
        var xml = $"""
            <Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event">
              <System><EventID>4663</EventID><TimeCreated SystemTime="2026-12-05T12:00:00Z"/><EventRecordID>42</EventRecordID></System>
              <EventData>
                <Data Name="SubjectUserSid">S-1-5-21-1</Data>
                <Data Name="ObjectType">File</Data>
                <Data Name="ObjectName">C:\decoys\bait.txt</Data>
                <Data Name="AccessMask">{mask}</Data>
                <Data Name="ProcessName">C:\Windows\notepad.exe</Data>
                <Data Name="ProcessId">0x1234</Data>
              </EventData>
            </Event>
            """;

        var parsed = SecurityReadAuditParser.Parse(xml);
        Assert.Equal(expected, parsed is not null);
        if (expected)
        {
            Assert.Equal(42, parsed!.RecordId);
            Assert.Equal("C:\\decoys\\bait.txt", parsed.ObjectName);
            Assert.Equal("C:\\Windows\\notepad.exe", parsed.ProcessName);
            var (outcome, severity) = FileDecoyService.ClassifyOutcomeAndSeverity(FileDecoyEventType.ReadAccess);
            Assert.Equal(AuditOutcome.Alert, outcome);
            Assert.Equal(DecoyGuard.Domain.Audit.AlertSeverity.High, severity);
        }
    }

    [Fact]
    public async Task DemoBaseline_PreservesOriginalHashAfterOfflineChange()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"dg-baseline-{Guid.NewGuid():N}");
        var stateRoot = Path.Combine(Path.GetTempPath(), $"dg-baseline-state-{Guid.NewGuid():N}");
        try
        {
            var store = new BaselineStore(stateRoot);
            var original = await store.LoadOrCreateDemoAsync(tempRoot);
            var decoyPath = Path.Combine(tempRoot, original[0].RelativePath);
            await File.WriteAllTextAsync(decoyPath, "offline modification");

            var reopened = await store.LoadOrCreateDemoAsync(tempRoot);
            var currentHash = await FileHasher.ComputeSha256Async(decoyPath, CancellationToken.None);

            Assert.Equal(original[0].InitialSha256, reopened[0].InitialSha256);
            Assert.NotEqual(currentHash, reopened[0].InitialSha256);

            using var http = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:59999") };
            var queue = new PendingEventQueue(http, stateRoot);
            queue.ConfigureAuth("test-monitor-key", null);
            await using var watcher = new DecoyFileWatcherService(queue);
            var notifications = new List<MonitorAlertNotification>();
            watcher.OnNotification += notifications.Add;
            await watcher.StartAsync(reopened);

            Assert.Contains(notifications, note =>
                note.EventType == FileDecoyEventType.RescanMismatch &&
                note.RelativePath == original[0].RelativePath);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            if (Directory.Exists(stateRoot)) Directory.Delete(stateRoot, recursive: true);
        }
    }

    [Fact]
    public async Task DemoBaseline_RejectsExistingDecoyWithoutSavedBaseline()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"dg-no-baseline-{Guid.NewGuid():N}");
        var stateRoot = Path.Combine(Path.GetTempPath(), $"dg-no-baseline-state-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(tempRoot);
            await File.WriteAllTextAsync(
                Path.Combine(tempRoot, "!_00_Moliya_Parollar_Tuzoq.txt"), "untrusted content");

            var store = new BaselineStore(stateRoot);
            await Assert.ThrowsAsync<InvalidDataException>(() => store.LoadOrCreateDemoAsync(tempRoot));
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            if (Directory.Exists(stateRoot)) Directory.Delete(stateRoot, recursive: true);
        }
    }

    [Fact]
    public async Task ComputeSha256Async_DetectsContentModification()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"dg-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var filePath = Path.Combine(tempDir, "decoy.txt");
            await File.WriteAllTextAsync(filePath, "initial-content");
            var hash1 = await FileHasher.ComputeSha256Async(filePath, CancellationToken.None);

            await File.WriteAllTextAsync(filePath, "modified-content");
            var hash2 = await FileHasher.ComputeSha256Async(filePath, CancellationToken.None);

            Assert.NotEqual(hash1, hash2);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void PathGuard_RejectsPathOutsideRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "DecoyRoot");
        var outside = Path.Combine(Path.GetTempPath(), "OtherFolder", "secret.txt");
        var inside = Path.Combine(root, "sub", "decoy.txt");

        Assert.False(PathGuard.IsInsideRoot(root, outside));
        Assert.True(PathGuard.IsInsideRoot(root, inside));
    }

    [Fact]
    public async Task BaselineStore_RejectsPathTraversal()
    {
        var stateRoot = Path.Combine(Path.GetTempPath(), $"dg-invalid-baseline-{Guid.NewGuid():N}");
        var fileRoot = Path.Combine(stateRoot, "files");
        try
        {
            var store = new BaselineStore(stateRoot);
            var entry = new BaselineDecoyEntry(
                Guid.NewGuid(), Guid.NewGuid(), "test", fileRoot,
                "..\\outside.txt", new string('A', 64));
            var json = System.Text.Json.JsonSerializer.Serialize(
                new BaselineSnapshot(DateTimeOffset.UtcNow, [entry]));
            await File.WriteAllTextAsync(Path.Combine(stateRoot, "state", "baseline.json"), json);

            await Assert.ThrowsAsync<InvalidDataException>(() => store.LoadAsync());
        }
        finally
        {
            if (Directory.Exists(stateRoot)) Directory.Delete(stateRoot, recursive: true);
        }
    }

    [Fact]
    public async Task PendingEventQueue_PersistsEventsLocallyWhenApiOffline()
    {
        var tempAppData = Path.Combine(Path.GetTempPath(), $"dg-queue-{Guid.NewGuid():N}");
        try
        {
            using var http = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:59999") };
            var queue = new PendingEventQueue(http, tempAppData);
            queue.ConfigureAuth("test-key", null);

            var req = new IngestFileDecoyEventRequest(
                "evt-1",
                Guid.NewGuid(),
                Guid.NewGuid(),
                FileDecoyEventType.ContentModified,
                "tuzoq.txt",
                null,
                "ABC",
                "DEF",
                DateTimeOffset.UtcNow,
                "Test");

            await queue.EnqueueAsync(req);
            Assert.Equal(1, queue.PendingCount);

            var flushed = await queue.FlushAsync();
            Assert.Equal(0, flushed);
            Assert.Equal(1, queue.PendingCount);
        }
        finally
        {
            if (Directory.Exists(tempAppData))
            {
                Directory.Delete(tempAppData, recursive: true);
            }
        }
    }

    [Fact]
    public void ClassifyOutcomeAndSeverity_MapsDeletedToCriticalAlert()
    {
        var (outcome, severity) = FileDecoyService.ClassifyOutcomeAndSeverity(FileDecoyEventType.Deleted);

        Assert.Equal(AuditOutcome.Alert, outcome);
        Assert.Equal(AlertSeverity.Critical, severity);
    }

    [Fact]
    public void ClassifyOutcomeAndSeverity_EscalatesEncryptionAndRansomwareExtensionToCritical()
    {
        var (_, encSeverity) = FileDecoyService.ClassifyOutcomeAndSeverity(
            FileDecoyEventType.ContentModified, suspectedEncryption: true);
        var (_, extSeverity) = FileDecoyService.ClassifyOutcomeAndSeverity(
            FileDecoyEventType.Renamed, ransomwareExtension: true);

        Assert.Equal(AlertSeverity.Critical, encSeverity);
        Assert.Equal(AlertSeverity.Critical, extSeverity);
    }

    [Fact]
    public async Task ComputeSha256AndEntropyAsync_DistinguishesPlainTextFromEncryptedBytes()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"dg-ent-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var plainPath = Path.Combine(tempDir, "plain.txt");
            await File.WriteAllTextAsync(plainPath, "Oddiy matnli hisobot. Oddiy matnli hisobot. 2026.");
            var (_, plainEntropy) = await FileHasher.ComputeSha256AndEntropyAsync(plainPath, CancellationToken.None);

            var encPath = Path.Combine(tempDir, "encrypted.bin");
            var randomBytes = System.Security.Cryptography.RandomNumberGenerator.GetBytes(16384);
            await File.WriteAllBytesAsync(encPath, randomBytes);
            var (_, encEntropy) = await FileHasher.ComputeSha256AndEntropyAsync(encPath, CancellationToken.None);

            Assert.True(plainEntropy < 5.5, $"Expected low plain text entropy, got {plainEntropy}");
            Assert.True(encEntropy >= FileHasher.EncryptionEntropyThreshold, $"Expected high encrypted entropy, got {encEntropy}");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task Watcher_DetectsRename_And_AtomicSafeWriteOverwrite()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"dg-watch-{Guid.NewGuid():N}");
        var tempQueue = Path.Combine(Path.GetTempPath(), $"dg-q-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            var decoyPath = Path.Combine(tempRoot, "!_00_tuzoq.txt");
            await File.WriteAllTextAsync(decoyPath, "initial-secret");
            var sha = await FileHasher.ComputeSha256Async(decoyPath, CancellationToken.None);

            var entry = new BaselineDecoyEntry(
                Guid.NewGuid(),
                Guid.NewGuid(),
                "TestMonitor",
                tempRoot,
                "!_00_tuzoq.txt",
                sha);

            using var http = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:59999") };
            var queue = new PendingEventQueue(http, tempQueue);
            await using var watcher = new DecoyFileWatcherService(queue);

            var events = new List<MonitorAlertNotification>();
            var gate = new SemaphoreSlim(0);
            watcher.OnNotification += note =>
            {
                lock (events) { events.Add(note); }
                gate.Release();
            };

            await watcher.StartAsync([entry]);

            // 1. Atomic safe-write overwrite (temp -> decoy)
            var tmpFile = Path.Combine(tempRoot, "temp_edit.tmp");
            await File.WriteAllTextAsync(tmpFile, "overwritten-secret");
            File.Move(tmpFile, decoyPath, overwrite: true);

            Assert.True(await gate.WaitAsync(TimeSpan.FromSeconds(3)));
            await Task.Delay(550);

            // 2. Rename decoy
            var renamedPath = Path.Combine(tempRoot, "renamed_tuzoq.txt");
            File.Move(decoyPath, renamedPath);

            Assert.True(await gate.WaitAsync(TimeSpan.FromSeconds(3)));

            lock (events)
            {
                Assert.Contains(events, e => e.EventType == FileDecoyEventType.ContentModified);
                Assert.Contains(events, e => e.EventType == FileDecoyEventType.Renamed);
            }
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            if (Directory.Exists(tempQueue)) Directory.Delete(tempQueue, recursive: true);
        }
    }
}

