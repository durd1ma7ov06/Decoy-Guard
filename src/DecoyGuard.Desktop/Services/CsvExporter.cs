using System.IO;
using System.Text;
using DecoyGuard.Domain.Audit;
using DecoyGuard.WindowsMonitor.Monitoring;

namespace DecoyGuard.Desktop.Services;

public static class CsvExporter
{
    private static readonly char[] FormulaPrefixes = ['=', '+', '-', '@', '\t', '\r'];

    public static string SanitizeCsvCell(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var safe = FormulaPrefixes.Contains(value[0]) ? "'" + value : value;
        if (safe.Contains('"') || safe.Contains(',') || safe.Contains('\n') || safe.Contains('\r'))
        {
            return "\"" + safe.Replace("\"", "\"\"") + "\"";
        }

        return safe;
    }

    public static async Task<string> ExportAuditEventsAsync(
        IEnumerable<AuditEvent> events,
        string? exportsDirectory = null,
        CancellationToken ct = default)
    {
        var dir = exportsDirectory ?? Path.Combine(BaselineStore.GetDefaultAppDataRoot(), "exports");
        Directory.CreateDirectory(dir);

        var filePath = Path.Combine(dir, $"audit_jurnali_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
        var sb = new StringBuilder();
        sb.AppendLine("Id,SourceEventId,Manba,Amal,Natija,Subyekt,ObyektId,KuzatilganVaqtLokal,QabulVaqtLokal");

        foreach (var item in events)
        {
            var observedLocal = item.ObservedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
            var receivedLocal = item.ReceivedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");

            var line = string.Join(",",
                SanitizeCsvCell(item.Id.ToString()),
                SanitizeCsvCell(item.SourceEventId),
                SanitizeCsvCell(item.Source.ToString()),
                SanitizeCsvCell(item.EventType),
                SanitizeCsvCell(item.Outcome.ToString()),
                SanitizeCsvCell(item.ActorId),
                SanitizeCsvCell(item.TargetId?.ToString() ?? string.Empty),
                SanitizeCsvCell(observedLocal),
                SanitizeCsvCell(receivedLocal));

            sb.AppendLine(line);
        }

        await File.WriteAllTextAsync(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), ct);
        return filePath;
    }
}

