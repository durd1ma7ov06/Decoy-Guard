using System.Net;
using DecoyGuard.Application.FileDecoys;
using DecoyGuard.Domain.FileDecoys;
using DecoyGuard.Domain.Honeytokens;
using DecoyGuard.Infrastructure.PostgreSql;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Npgsql;
using Xunit;

namespace DecoyGuard.IntegrationTests;

public sealed class PostgresAndApiIntegrationTests
{
    [RequiresPostgresFact]
    public async Task Migrations_AreIdempotent_And_HoneytokenTransactionWorks()
    {
        var connStr = TestDatabaseConnection.Resolve();
        if (string.IsNullOrWhiteSpace(connStr))
        {
            throw new InvalidOperationException(
                "PostgreSQL test bazasi sinov boshlanishidan oldin mavjud bo‘lmay qoldi.");
        }

        await using var dataSource = new NpgsqlDataSourceBuilder(connStr).Build();
        var migrationsDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "db", "migrations"));

        // Run migrations twice to verify idempotency
        await MigrationRunner.ApplyMigrationsAsync(dataSource, migrationsDir);
        await MigrationRunner.ApplyMigrationsAsync(dataSource, migrationsDir);

        var hasher = new DotNetPasswordHasher();
        var firstPasswords = new DemoUserPasswords(
            Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N"));
        await DemoDataSeeder.SeedAsync(
            dataSource,
            hasher,
            firstPasswords);

        var users = new PostgresUserRepository(dataSource);
        var sessions = new PostgresSessionRepository(dataSource);
        var operatorUser = (await users.GetByUsernameAsync("operator", CancellationToken.None))!;
        Assert.True(hasher.VerifyPassword(operatorUser.PasswordHash, firstPasswords.Operator));
        var sessionId = Guid.NewGuid();
        var tokenHash = Guid.NewGuid().ToString("N");
        await sessions.CreateSessionAsync(
            sessionId, operatorUser.Id, tokenHash,
            DateTimeOffset.UtcNow.AddHours(1), CancellationToken.None);

        var rotatedPasswords = new DemoUserPasswords(
            Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N"));
        await DemoDataSeeder.SeedAsync(dataSource, hasher, rotatedPasswords);
        operatorUser = (await users.GetByUsernameAsync("operator", CancellationToken.None))!;
        Assert.False(hasher.VerifyPassword(operatorUser.PasswordHash, firstPasswords.Operator));
        Assert.True(hasher.VerifyPassword(operatorUser.PasswordHash, rotatedPasswords.Operator));
        Assert.Null(await sessions.GetActiveByTokenHashAsync(tokenHash, CancellationToken.None));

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

        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(webBuilder =>
        {
            webBuilder.ConfigureLogging(logging => logging.ClearProviders());
            webBuilder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Monitor:ApiKey"] = "",
                    ["DECOYGUARD_MONITOR_KEY"] = "integration-monitor-key",
                    ["Modules:FileDecoysEnabled"] = "true"
                }));
            webBuilder.ConfigureTestServices(services =>
            {
                services.RemoveAll<NpgsqlDataSource>();
                services.AddSingleton(_ => new NpgsqlDataSourceBuilder(connStr).Build());
            });
        });
        using var client = factory.CreateClient();

        using var unauthorized = await client.GetAsync("/api/file-decoys");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);

        client.DefaultRequestHeaders.Add("X-Monitor-Key", "integration-monitor-key");
        using var authorized = await client.GetAsync("/api/file-decoys");
        Assert.Equal(HttpStatusCode.OK, authorized.StatusCode);
    }
}

