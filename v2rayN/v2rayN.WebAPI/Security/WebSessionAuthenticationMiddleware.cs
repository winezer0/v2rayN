using v2rayN.WebAPI.Contracts;

namespace v2rayN.WebAPI.Security;

public sealed class WebSessionAuthenticationMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, WebSessionService sessions)
    {
        var path = context.Request.Path;
        if (path == "/api/events")
        {
            if (!sessions.TryConsumeSseTicket(context.Request.Query["sse_ticket"].ToString(), out var eventSession))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(
                    ApiEnvelope<object>.Fail("unauthorized", ApiMessageKeys.CommonUnauthorized));
                return;
            }

            context.Items[WebSessionService.SessionSnapshotContextKey] = eventSession!;
            await next(context);
            return;
        }

        if (!path.StartsWithSegments("/api")
            || path == "/api/health"
            || path == "/api/setup/status"
            || path == "/api/setup"
            || path == "/api/auth/login"
            || path == "/api/auth/local-session")
        {
            await next(context);
            return;
        }

        var presentedToken = WebSessionService.ExtractPresentedToken(context);
        var isSseTicketRequest = path == "/api/auth/sse-ticket";
        if (!sessions.TryValidateWithoutRenewal(presentedToken, out var session)
            || session is null)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(
                ApiEnvelope<object>.Fail("unauthorized", ApiMessageKeys.CommonUnauthorized));
            return;
        }

        if (!isSseTicketRequest
            && (!sessions.TryValidateAndRenew(presentedToken, out session) || session is null))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(
                ApiEnvelope<object>.Fail("unauthorized", ApiMessageKeys.CommonUnauthorized));
            return;
        }

        context.Items[WebSessionService.SessionSnapshotContextKey] = session;

        await next(context);
    }
}
