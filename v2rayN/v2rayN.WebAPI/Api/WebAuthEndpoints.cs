using v2rayN.WebAPI.Contracts;
using v2rayN.WebAPI.Security;

namespace v2rayN.WebAPI.Api;

public static class WebAuthEndpoints
{
    public static void MapWebAuthEndpoints(this WebApplication app)
    {
        app.MapPost("/api/auth/login", (WebLoginRequest request, WebAuthService auth, WebSessionService sessions) =>
        {
            if (string.IsNullOrEmpty(request.Key)
                || request.Key.Length > WebAuthService.MaximumKeyLength
                || !auth.ValidateManagementKey(request.Key))
            {
                return Results.Json(
                    ApiEnvelope<object>.Fail("management_key_invalid", ApiMessageKeys.CommonUnauthorized),
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            var session = sessions.CreateSession();
            return Results.Ok(new
            {
                success = true,
                data = new { token = session.Token, expiresAt = session.ExpiresAt, authentication = "management-key" },
            });
        }).RequireRateLimiting(WebAuthRateLimiting.LoginPolicy);

        app.MapPost("/api/auth/local-session", (HttpContext context, WebSessionService sessions, WebLocalAuthPolicy localAuth) =>
        {
            if (!localAuth.CanIssueSession(context))
            {
                return Results.Json(
                    ApiEnvelope<object>.Fail("local_auth_not_allowed", ApiMessageKeys.CommonUnauthorized),
                    statusCode: StatusCodes.Status403Forbidden);
            }

            var session = sessions.CreateSession();
            return Results.Ok(new
            {
                success = true,
                data = new { token = session.Token, expiresAt = session.ExpiresAt },
            });
        }).RequireRateLimiting(WebAuthRateLimiting.LocalSessionPolicy);

        app.MapPost("/api/auth/logout", (HttpContext context, WebSessionService sessions) =>
        {
            sessions.Revoke(WebSessionService.ExtractPresentedToken(context));
            return Results.Ok(new { success = true });
        });

        app.MapPost("/api/auth/sse-ticket", (HttpContext context, WebSessionService sessions) =>
        {
            if (!sessions.TryCreateSseTicket(WebSessionService.ExtractPresentedToken(context), out var ticket))
            {
                return Results.Json(
                    ApiEnvelope<object>.Fail("unauthorized", ApiMessageKeys.CommonUnauthorized),
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            return Results.Ok(new
            {
                success = true,
                data = new { ticket = ticket!.Token, expiresAt = ticket.ExpiresAt },
            });
        });
    }

    public sealed record WebLoginRequest(string? Key);
}
