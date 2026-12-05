using System.Text.Json;

namespace DecoyGuard.WindowsMonitor.Monitoring;

public sealed record BaselineDecoyEntry(
    Guid DecoyId,
    Guid MonitorId,
    string MonitorName,
    string RootPath,
    string RelativePath,
    string InitialSha256);

public sealed record BaselineSnapshot(
    DateTimeOffset UpdatedAtUtc,
    IReadOnlyList<BaselineDecoyEntry> Decoys);

public sealed class BaselineStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _baselineFilePath;

    public BaselineStore(string? baseAppDataDir = null)
    {
        var root = baseAppDataDir ?? GetDefaultAppDataRoot();
        var stateDir = Path.Combine(root, "state");
        Directory.CreateDirectory(stateDir);
        _baselineFilePath = Path.Combine(stateDir, "baseline.json");
    }

    public static string GetDefaultAppDataRoot()
        => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DecoyGuard");

    public async Task<BaselineSnapshot> LoadAsync(CancellationToken ct = default)
    {
        if (!File.Exists(_baselineFilePath))
        {
            return new BaselineSnapshot(DateTimeOffset.UtcNow, Array.Empty<BaselineDecoyEntry>());
        }

        await using var stream = File.OpenRead(_baselineFilePath);
        var snapshot = await JsonSerializer.DeserializeAsync<BaselineSnapshot>(stream, JsonOptions, ct);
        return snapshot ?? new BaselineSnapshot(DateTimeOffset.UtcNow, Array.Empty<BaselineDecoyEntry>());
    }

    public async Task SaveAsync(BaselineSnapshot snapshot, CancellationToken ct = default)
    {
        var tempPath = _baselineFilePath + ".tmp";
        await using (var stream = File.Create(tempPath))
        {
            await JsonSerializer.SerializeAsync(stream, snapshot, JsonOptions, ct);
        }

        File.Move(tempPath, _baselineFilePath, overwrite: true);
    }

    public static async Task<IReadOnlyList<BaselineDecoyEntry>> EnsureDemoFilesAsync(
        string? demoFilesRoot = null,
        CancellationToken ct = default)
    {
        var root = demoFilesRoot ?? Path.Combine(GetDefaultAppDataRoot(), "demo", "files");
        Directory.CreateDirectory(root);

        var specs = new[]
        {
            (
                FileName: "!_00_Moliya_Parollar_Tuzoq.txt",
                Content: "SINTETIK TUZOQ FAYL (DecoyGuard)\nXizmat: Demo-Bank\nLogin: synthetic_admin\nKalit: DG-DECOY-TXT-2026\n"
            ),
            (
                FileName: "!_01_Mijozlar_Hisoboti_Tuzoq.csv",
                Content: "id,ism,holat,izoh\n1,Sintetik Foydalanuvchi,Faol,DecoyGuard tuzoq yozuvi\n"
            )
        };

        var monitorId = Guid.Parse("33333333-3333-3333-3333-333333333301");
        var entries = new List<BaselineDecoyEntry>();

        for (int i = 0; i < specs.Length; i++)
        {
            var fullPath = Path.Combine(root, specs[i].FileName);
            if (!File.Exists(fullPath))
            {
                await File.WriteAllTextAsync(fullPath, specs[i].Content, ct);
            }

            var sha = await FileHasher.ComputeSha256Async(fullPath, ct);
            entries.Add(new BaselineDecoyEntry(
                Guid.Parse($"44444444-4444-4444-4444-44444444440{i + 1}"),
                monitorId,
                "Asosiy Demo Papka",
                Path.GetFullPath(root),
                specs[i].FileName,
                sha));
        }

        // Also create one normal non-decoy file for control testing if missing
        var normalFile = Path.Combine(root, "oddiy_eslatma.txt");
        if (!File.Exists(normalFile))
        {
            await File.WriteAllTextAsync(normalFile, "Bu oddiy nazorat fayli. Tuzoq emas.\n", ct);
        }

        return entries;
    }
}

