using DecoyGuard.Application.Audit;

namespace DecoyGuard.Api.Endpoints;

internal static class HealthEndpoints
{
    public static void MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/health/ready", async (
            IAuditRepository auditRepository,
            IConfiguration configuration,
            CancellationToken ct) =>
        {
            try
            {
                var dbReady = await auditRepository.CheckDatabaseReadyAsync(ct);
                if (!dbReady)
                {
                    return Results.Json(
                        new { status = "unavailable", database = "down" },
                        statusCode: StatusCodes.Status503ServiceUnavailable);
                }

                return Results.Ok(new
                {
                    status = "ready",
                    database = "up",
                    modules = new
                    {
                        fileDecoysEnabled = SessionContextHelper.IsModuleEnabled(
                            configuration, "FileDecoysEnabled", "DECOYGUARD_FILE_DECOYS_ENABLED"),
                        honeytokensEnabled = SessionContextHelper.IsModuleEnabled(
                            configuration, "HoneytokensEnabled", "DECOYGUARD_HONEYTOKENS_ENABLED")
                    }
                });
            }
            catch
            {
                return Results.Json(
                    new { status = "unavailable", database = "down" },
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        });
    }
}

