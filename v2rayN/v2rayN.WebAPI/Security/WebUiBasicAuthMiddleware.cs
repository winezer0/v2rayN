namespace v2rayN.WebAPI.Security;

/// <summary>
/// Challenges UI and API requests before static files or endpoints run whenever
/// the explicit Basic Auth option is enabled.
/// </summary>
public sealed class WebUiBasicAuthMiddleware(
    RequestDelegate next,
    WebUiBasicAuthPolicy basicAuth)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (!basicAuth.Enabled
            || HttpMethods.IsOptions(context.Request.Method)
            || IsHealthProbe(context.Request.Path)
            || basicAuth.IsAuthorized(context.Request.Headers.Authorization.ToString()))
        {
            await next(context);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.Headers["WWW-Authenticate"] = WebUiBasicAuthPolicy.Challenge;
        context.Response.Headers.CacheControl = "no-store";
    }

    private static bool IsHealthProbe(PathString path) =>
        path.Equals("/api/health", StringComparison.OrdinalIgnoreCase);
}
