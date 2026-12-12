using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
using v2rayN.WebAPI.Security;

namespace v2rayN.WebAPI.Tests;

public class WebUiBasicAuthTests
{
    private const string Username = "acceptance-user";
    private const string Password = "acceptance-password-long";

    [Test]
    public async Task BasicAuthenticationUsesExplicitSwitchAndRequiresCredentialsOnlyWhenEnabled()
    {
        var disabled = new WebUiBasicAuthPolicy("false", Username, Password);
        await disabled.Enabled.Should().BeFalse();

        var missingCredentialsRejected = false;
        var invalidSwitchRejected = false;
        try
        {
            _ = new WebUiBasicAuthPolicy("true", Username, null);
        }
        catch (ArgumentException)
        {
            missingCredentialsRejected = true;
        }

        try
        {
            _ = new WebUiBasicAuthPolicy("enabled", Username, Password);
        }
        catch (ArgumentException)
        {
            invalidSwitchRejected = true;
        }

        await missingCredentialsRejected.Should().BeTrue();
        await invalidSwitchRejected.Should().BeTrue();
    }

    [Test]
    public async Task AuthorizationBasicIsTheOnlyAcceptedOuterCredential()
    {
        const string shortPassword = "a";
        var policy = new WebUiBasicAuthPolicy("true", Username, shortPassword);
        var valid = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Username}:{shortPassword}"));
        var invalid = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Username}:wrong"));

        await policy.IsAuthorized(valid).Should().BeTrue();
        await policy.IsAuthorized(invalid).Should().BeFalse();
        await policy.IsAuthorized("Bearer " + Password).Should().BeFalse();
        await policy.IsAuthorized("Basic not-base64!").Should().BeFalse();
    }

    [Test]
    public async Task UiAndApiRequestsWithoutBasicCredentialsReceiveA401Challenge()
    {
        foreach (var path in new[] { "/", "/api/setup/status" })
        {
            var context = CreateContext(path);
            var nextCalled = false;
            var middleware = CreateMiddleware(() => nextCalled = true);

            await middleware.InvokeAsync(context);

            await (context.Response.StatusCode == StatusCodes.Status401Unauthorized).Should().BeTrue();
            await context.Response.Headers["WWW-Authenticate"].ToString()
                .StartsWith("Basic ", StringComparison.OrdinalIgnoreCase).Should().BeTrue();
            await nextCalled.Should().BeFalse();
        }
    }

    [Test]
    public async Task ValidBasicPassesAndHealthAndCorsPreflightStayPublic()
    {
        var valid = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Username}:{Password}"));
        var authorized = CreateContext("/api/setup/status");
        authorized.Request.Headers.Authorization = valid;
        var authorizedNextCalled = false;
        await CreateMiddleware(() => authorizedNextCalled = true).InvokeAsync(authorized);
        await authorizedNextCalled.Should().BeTrue();

        foreach (var (path, method) in new[] { ("/api/health", "GET"), ("/api/status", "OPTIONS") })
        {
            var context = CreateContext(path);
            context.Request.Method = method;
            var nextCalled = false;
            await CreateMiddleware(() => nextCalled = true).InvokeAsync(context);
            await nextCalled.Should().BeTrue();
        }
    }

    [Test]
    public async Task LoopbackRequestsAlsoRequireBasicCredentialsWhenBasicAuthIsEnabled()
    {
        foreach (var path in new[] { "/", "/api/setup/status" })
        {
            var local = CreateContext(path, "localhost", IPAddress.Loopback);
            var nextCalled = false;

            await CreateMiddleware(() => nextCalled = true).InvokeAsync(local);

            await (local.Response.StatusCode == StatusCodes.Status401Unauthorized).Should().BeTrue();
            await local.Response.Headers["WWW-Authenticate"].ToString()
                .StartsWith("Basic ", StringComparison.OrdinalIgnoreCase).Should().BeTrue();
            await nextCalled.Should().BeFalse();
        }
    }

    [Test]
    public async Task DisablingBasicAuthPassesRequestsWithoutAChallenge()
    {
        foreach (var context in new[]
                 {
                     CreateContext("/", "localhost", IPAddress.Loopback),
                     CreateContext("/", "dashboard.example", IPAddress.Parse("198.51.100.24")),
                 })
        {
            var nextCalled = false;
            await CreateMiddleware(() => nextCalled = true, basicAuthEnabled: false).InvokeAsync(context);

            await nextCalled.Should().BeTrue();
            await context.Response.Headers.ContainsKey("WWW-Authenticate").Should().BeFalse();
        }
    }

    private static WebUiBasicAuthMiddleware CreateMiddleware(Action onNext, bool basicAuthEnabled = true) =>
        new(_ =>
        {
            onNext();
            return Task.CompletedTask;
        }, new WebUiBasicAuthPolicy(basicAuthEnabled ? "true" : "false", Username, Password));

    private static DefaultHttpContext CreateContext(
        string path,
        string host = "dashboard.example",
        IPAddress? remoteAddress = null)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Request.Host = new HostString(host);
        context.Connection.RemoteIpAddress = remoteAddress ?? IPAddress.Parse("192.0.2.10");
        return context;
    }
}
