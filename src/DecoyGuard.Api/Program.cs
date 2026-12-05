using System.Text.Json.Serialization;
using DecoyGuard.Api.Endpoints;
using DecoyGuard.Application.Audit;
using DecoyGuard.Application.Authentication;
using DecoyGuard.Application.FileDecoys;
using DecoyGuard.Application.Honeytokens;
using DecoyGuard.Infrastructure.PostgreSql;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString))
{
    var host = Environment.GetEnvironmentVariable("POSTGRES_HOST") ?? "127.0.0.1";
    var port = Environment.GetEnvironmentVariable("POSTGRES_PORT") ?? "5432";
    var db = Environment.GetEnvironmentVariable("POSTGRES_DB") ?? "decoyguard";
    var user = Environment.GetEnvironmentVariable("DECOYGUARD_RUNTIME_USER")
               ?? Environment.GetEnvironmentVariable("POSTGRES_USER")
               ?? "app_runtime";
    var pass = Environment.GetEnvironmentVariable("DECOYGUARD_RUNTIME_PASSWORD")
               ?? Environment.GetEnvironmentVariable("POSTGRES_PASSWORD")
               ?? string.Empty;

    connectionString = $"Host={host};Port={port};Database={db};Username={user};Password={pass}";
}

builder.Services.AddSingleton(_ => new NpgsqlDataSourceBuilder(connectionString).Build());

builder.Services.AddSingleton<IPasswordHasher, DotNetPasswordHasher>();
builder.Services.AddScoped<IAuditRepository, PostgresAuditRepository>();
builder.Services.AddScoped<IUserRepository, PostgresUserRepository>();
builder.Services.AddScoped<ISessionRepository, PostgresSessionRepository>();
builder.Services.AddScoped<IDocumentRepository, PostgresDocumentRepository>();
builder.Services.AddScoped<IFileDecoyRepository, PostgresFileDecoyRepository>();

builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<HoneytokenService>();
builder.Services.AddScoped<FileDecoyService>();

var app = builder.Build();

if (args.Contains("--seed", StringComparer.OrdinalIgnoreCase))
{
    var ownerConn = Environment.GetEnvironmentVariable("DECOYGUARD_OWNER_CONNECTION") ?? connectionString;
    await using var ownerDs = new NpgsqlDataSourceBuilder(ownerConn).Build();
    var migrationsDir = Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, "..", "..", "db", "migrations"));
    if (Directory.Exists(migrationsDir))
    {
        await MigrationRunner.ApplyMigrationsAsync(ownerDs, migrationsDir);
    }
    var hasher = app.Services.GetRequiredService<IPasswordHasher>();
    await DemoDataSeeder.SeedAsync(ownerDs, hasher);
    return;
}

app.MapHealthEndpoints();
app.MapSessionEndpoints();
app.MapDocumentEndpoints();
app.MapFileDecoyEndpoints();
app.MapAuditEndpoints();

app.Run();

public partial class Program;
