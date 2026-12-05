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

static string RuntimeConnectionString(IConfiguration configuration)
{
    var connectionString = configuration.GetConnectionString("DefaultConnection");
    if (!string.IsNullOrWhiteSpace(connectionString)) return connectionString;

    var host = Environment.GetEnvironmentVariable("POSTGRES_HOST") ?? "127.0.0.1";
    var port = Environment.GetEnvironmentVariable("POSTGRES_PORT") ?? "5432";
    var db = Environment.GetEnvironmentVariable("POSTGRES_DB") ?? "decoyguard";
    var user = Environment.GetEnvironmentVariable("DECOYGUARD_RUNTIME_USER") ?? "app_runtime";
    var pass = Environment.GetEnvironmentVariable("DECOYGUARD_RUNTIME_PASSWORD");
    if (string.IsNullOrWhiteSpace(pass) || pass.StartsWith("CHANGE_ME_", StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException("DECOYGUARD_RUNTIME_PASSWORD sozlanmagan.");
    if (!int.TryParse(port, out var portNumber) || portNumber is < 1 or > 65535)
        throw new InvalidOperationException("POSTGRES_PORT yaroqsiz.");

    return new NpgsqlConnectionStringBuilder
    {
        Host = host,
        Port = portNumber,
        Database = db,
        Username = user,
        Password = pass
    }.ConnectionString;
}

builder.Services.AddSingleton(_ => new NpgsqlDataSourceBuilder(RuntimeConnectionString(builder.Configuration)).Build());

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
    DemoUserPasswords demoPasswords;
    try
    {
        demoPasswords = DemoUserPasswords.FromEnvironment();
    }
    catch (InvalidOperationException ex)
    {
        Console.Error.WriteLine(ex.Message);
        Environment.ExitCode = 1;
        return;
    }
    var ownerConn = Environment.GetEnvironmentVariable("DECOYGUARD_OWNER_CONNECTION");
    if (string.IsNullOrWhiteSpace(ownerConn))
    {
        var ownerPassword = Environment.GetEnvironmentVariable("POSTGRES_PASSWORD");
        if (string.IsNullOrWhiteSpace(ownerPassword))
            throw new InvalidOperationException("POSTGRES_PASSWORD sozlanmagan.");
        ownerConn = new NpgsqlConnectionStringBuilder
        {
            Host = Environment.GetEnvironmentVariable("POSTGRES_HOST") ?? "127.0.0.1",
            Port = int.Parse(Environment.GetEnvironmentVariable("POSTGRES_PORT") ?? "5432"),
            Database = Environment.GetEnvironmentVariable("POSTGRES_DB") ?? "decoyguard",
            Username = Environment.GetEnvironmentVariable("POSTGRES_USER") ?? "decoyguard_owner",
            Password = ownerPassword
        }.ConnectionString;
    }
    await using var ownerDs = new NpgsqlDataSourceBuilder(ownerConn).Build();
    var migrationsDir = Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, "..", "..", "db", "migrations"));
    if (Directory.Exists(migrationsDir))
    {
        await MigrationRunner.ApplyMigrationsAsync(ownerDs, migrationsDir);
    }
    var hasher = app.Services.GetRequiredService<IPasswordHasher>();
    await DemoDataSeeder.SeedAsync(ownerDs, hasher, demoPasswords);
    return;
}

app.MapHealthEndpoints();
app.MapSessionEndpoints();
app.MapDocumentEndpoints();
app.MapFileDecoyEndpoints();
app.MapAuditEndpoints();

app.Run();

public partial class Program;
