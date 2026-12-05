using Npgsql;

namespace DecoyGuard.IntegrationTests;

internal static class TestDatabaseConnection
{
    public static string? Resolve()
    {
        var explicitConnection = Environment.GetEnvironmentVariable("DECOYGUARD_TEST_CONNECTION");
        if (!string.IsNullOrWhiteSpace(explicitConnection))
        {
            return explicitConnection;
        }

        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "DecoyGuard.sln")))
        {
            directory = directory.Parent;
        }

        if (directory is null)
        {
            return null;
        }

        var envPath = Path.Combine(directory.FullName, ".env");
        if (!File.Exists(envPath))
        {
            return null;
        }

        var settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in File.ReadLines(envPath))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }

            var separator = trimmed.IndexOf('=');
            if (separator > 0)
            {
                settings[trimmed[..separator].Trim()] = trimmed[(separator + 1)..].Trim();
            }
        }

        if (!settings.TryGetValue("DECOYGUARD_TEST_DB", out var testDb) ||
            string.IsNullOrWhiteSpace(testDb) ||
            !settings.TryGetValue("POSTGRES_USER", out var user) ||
            string.IsNullOrWhiteSpace(user) ||
            !settings.TryGetValue("POSTGRES_PASSWORD", out var password) ||
            string.IsNullOrWhiteSpace(password))
        {
            return null;
        }

        if (settings.TryGetValue("POSTGRES_DB", out var appDb) &&
            string.Equals(testDb, appDb, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "DECOYGUARD_TEST_DB asosiy POSTGRES_DB bilan bir xil bo‘lishi mumkin emas.");
        }

        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = settings.GetValueOrDefault("POSTGRES_HOST") ?? "127.0.0.1",
            Database = testDb,
            Username = user,
            Password = password
        };

        if (settings.TryGetValue("POSTGRES_PORT", out var portText) && !string.IsNullOrWhiteSpace(portText))
        {
            if (!int.TryParse(portText, out var port))
            {
                throw new InvalidOperationException("POSTGRES_PORT noto‘g‘ri formatda.");
            }

            builder.Port = port;
        }

        return builder.ConnectionString;
    }
}
