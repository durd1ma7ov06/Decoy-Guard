using DecoyGuard.Application.FileDecoys;
using DecoyGuard.Domain.FileDecoys;
using DecoyGuard.Domain.Honeytokens;
using DecoyGuard.Infrastructure.PostgreSql;
using Npgsql;
using Xunit;

namespace DecoyGuard.IntegrationTests;

public sealed class PostgresAndApiIntegrationTests
{
    private static string? GetTestConnectionString()
        => Environment.GetEnvironmentVariable("DECOYGUARD_TEST_CONNECTION");

    [Fact]
    public async Task Migrations_AreIdempotent_And_HoneytokenTransactionWorks()
    {
        var connStr = GetTestConnectionString();
        if (string.IsNullOrWhiteSpace(connStr))
        {
            // Separate PostgreSQL test database not configured in current environment
            return;
        }

        await using var dataSource = new NpgsqlDataSourceBuilder(connStr).Build();
        var migrationsDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "db", "migrations"));

        // Run migrations twice to verify idempotency
        await MigrationRunner.ApplyMigrationsAsync(dataSource, migrationsDir);
        await MigrationRunner.ApplyMigrationsAsync(dataSource, migrationsDir);

        var hasher = new DotNetPasswordHasher();
        await DemoDataSeeder.SeedAsync(dataSource, hasher);

        var auditRepo = new PostgresAuditRepository(dataSource);
        var docRepo = new PostgresDocumentRepository(dataSource);

        var employeeSession = new UserSession(
            Guid.NewGuid(),
            Guid.Parse("11111111-1111-1111-1111-111111111101"),
            "xodim",
            UserRole.Employee,
            DateTimeOffset.UtcNow.AddHours(1),
            null);

        var honeytokenId = Guid.Parse("22222222-2222-2222-2222-222222222202");
        var openResult = await docRepo.OpenDocumentWithAuditTransactionAsync(
            employeeSession, honeytokenId, CancellationToken.None);

        Assert.True(openResult.Found);
        Assert.False(openResult.Allowed);
        Assert.Null(openResult.Body);

        // Verify duplicate file decoy event is ignored by (source, source_event_id)
        var decoyService = new FileDecoyService(new PostgresFileDecoyRepository(dataSource), auditRepo);
        var eventReq = new IngestFileDecoyEventRequest(
            $"int-test-{Guid.NewGuid():N}",
            Guid.NewGuid(),
            null,
            FileDecoyEventType.ContentModified,
            "test.txt",
            null,
            "111",
            "222",
            DateTimeOffset.UtcNow,
            "Integration test");

        var first = await decoyService.IngestEventAsync(eventReq, "test-actor", CancellationToken.None);
        var second = await decoyService.IngestEventAsync(eventReq, "test-actor", CancellationToken.None);

        Assert.True(first.Inserted);
        Assert.False(second.Inserted);
        Assert.True(second.DuplicateIgnored);
    }
}

