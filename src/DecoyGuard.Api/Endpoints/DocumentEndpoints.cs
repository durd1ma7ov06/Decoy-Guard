using DecoyGuard.Application.Authentication;
using DecoyGuard.Application.Honeytokens;

namespace DecoyGuard.Api.Endpoints;

internal static class DocumentEndpoints
{
    public static void MapDocumentEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/documents", async (
            HttpContext httpContext,
            AuthService authService,
            HoneytokenService honeytokenService,
            IConfiguration configuration,
            CancellationToken ct) =>
        {
            if (!SessionContextHelper.IsModuleEnabled(
                    configuration, "HoneytokensEnabled", "DECOYGUARD_HONEYTOKENS_ENABLED"))
            {
                return Results.Json(
                    new { message = "Honeytoken moduli hozir o‘chirilgan." },
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            var session = await SessionContextHelper.GetSessionAsync(httpContext, authService, ct);
            if (session is null)
            {
                return Results.Unauthorized();
            }

            var items = await honeytokenService.ListCatalogAsync(ct);
            return Results.Ok(items);
        });

        app.MapPost("/api/documents/{id:guid}/open", async (
            Guid id,
            HttpContext httpContext,
            AuthService authService,
            HoneytokenService honeytokenService,
            IConfiguration configuration,
            CancellationToken ct) =>
        {
            if (!SessionContextHelper.IsModuleEnabled(
                    configuration, "HoneytokensEnabled", "DECOYGUARD_HONEYTOKENS_ENABLED"))
            {
                return Results.Json(
                    new { message = "Honeytoken moduli hozir o‘chirilgan." },
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            var session = await SessionContextHelper.GetSessionAsync(httpContext, authService, ct);
            if (session is null)
            {
                return Results.Unauthorized();
            }

            try
            {
                var result = await honeytokenService.OpenDocumentAsync(session, id, ct);
                if (!result.Found)
                {
                    return Results.NotFound(new { message = result.Message });
                }

                if (!result.Allowed)
                {
                    return Results.Json(
                        new { message = result.Message },
                        statusCode: StatusCodes.Status403Forbidden);
                }

                return Results.Ok(new
                {
                    title = result.Title,
                    body = result.Body,
                    classification = result.Classification,
                    message = result.Message
                });
            }
            catch
            {
                return Results.Json(
                    new { message = "Audit yozuvini saqlashda xatolik yuz berdi. Hujjat ochilmadi." },
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        });
    }
}

