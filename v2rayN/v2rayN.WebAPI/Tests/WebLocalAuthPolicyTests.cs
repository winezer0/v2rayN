using System.Net;
using Microsoft.AspNetCore.Http;
using v2rayN.WebAPI.Security;

namespace v2rayN.WebAPI.Tests;

public class WebLocalAuthPolicyTests
{
    [Test]
    public async Task LocalSessionIssuanceRequiresEnabledSameOriginLoopbackRequest()
    {
        var policy = new WebLocalAuthPolicy("true");
        var context = CreateContext(IPAddress.Loopback, "localhost", "http://localhost:5080");

        await policy.CanIssueSession(context).Should().BeTrue();
    }

    [Test]
    public async Task LocalSessionIssuanceRejectsMissingOrMismatchedOrigin()
    {
        var policy = new WebLocalAuthPolicy("true");
        var missingOrigin = CreateContext(IPAddress.Loopback, "localhost", null);
        var mismatchedOrigin = CreateContext(IPAddress.Loopback, "localhost", "http://attacker.example");

        await policy.IsAllowedFromRequest(missingOrigin).Should().BeTrue();
        await policy.CanIssueSession(missingOrigin).Should().BeFalse();
        await policy.CanIssueSession(mismatchedOrigin).Should().BeFalse();
    }

    [Test]
    public async Task LocalSessionIssuanceRejectsNonIpv4PeersWrongHostAndForwardedHeaders()
    {
        var policy = new WebLocalAuthPolicy("true");
        var remotePeer = CreateContext(IPAddress.Parse("192.168.1.8"), "localhost", "http://localhost:5080");
        var ipv6LoopbackPeer = CreateContext(IPAddress.IPv6Loopback, "localhost", "http://localhost:5080");
        var wrongHost = CreateContext(IPAddress.Loopback, "127.0.0.2", "http://127.0.0.2:5080");
        var forwarded = CreateContext(IPAddress.Loopback, "localhost", "http://localhost:5080");
        forwarded.Request.Headers["X-Forwarded-For"] = "127.0.0.1";

        await policy.CanIssueSession(remotePeer).Should().BeFalse();
        await policy.CanIssueSession(ipv6LoopbackPeer).Should().BeFalse();
        await policy.CanIssueSession(wrongHost).Should().BeFalse();
        await policy.CanIssueSession(forwarded).Should().BeFalse();

        foreach (var forwardingHeader in new[]
                 {
                     "Via", "X-Original-Host", "X-Client-IP", "X-Cluster-Client-IP",
                     "X-ProxyUser-IP", "True-Client-IP", "CF-Connecting-IP", "X-Envoy-External-Address",
                 })
        {
            var proxied = CreateContext(IPAddress.Loopback, "localhost", "http://localhost:5080");
            proxied.Request.Headers[forwardingHeader] = "127.0.0.1";
            await policy.CanIssueSession(proxied).Should().BeFalse();
        }
    }

    [Test]
    public async Task LocalSessionAllowsIpv4MappedLoopbackPeer()
    {
        var policy = new WebLocalAuthPolicy("true");
        var context = CreateContext(IPAddress.Parse("::ffff:127.0.0.1"), "localhost", "http://localhost:5080");

        await policy.CanIssueSession(context).Should().BeTrue();
    }

    [Test]
    public async Task DisabledOrInvalidConfigurationNeverEnablesLocalAuth()
    {
        var disabled = new WebLocalAuthPolicy(null);
        var context = CreateContext(IPAddress.Loopback, "127.0.0.1", "http://127.0.0.1:5080");

        await disabled.Enabled.Should().BeFalse();
        await disabled.CanIssueSession(context).Should().BeFalse();
        var invalidValueRejected = false;
        try
        {
            _ = new WebLocalAuthPolicy("yes");
        }
        catch (ArgumentException)
        {
            invalidValueRejected = true;
        }
        await invalidValueRejected.Should().BeTrue();
    }

    [Test]
    public async Task LocalBypassAllowsConfiguredCoreAutostartWithoutManagementKey()
    {
        var enabled = new WebLocalAuthPolicy("true");
        var disabled = new WebLocalAuthPolicy("false");

        await enabled.ShouldSuppressCoreAutostart(managementKeySetupRequired: true).Should().BeFalse();
        await disabled.ShouldSuppressCoreAutostart(managementKeySetupRequired: true).Should().BeTrue();
        await disabled.ShouldSuppressCoreAutostart(managementKeySetupRequired: false).Should().BeFalse();
    }

    private static DefaultHttpContext CreateContext(IPAddress remoteAddress, string host, string? origin)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = remoteAddress;
        context.Request.Scheme = "http";
        context.Request.Host = new HostString(host, 5080);
        if (origin is not null)
        {
            context.Request.Headers.Origin = origin;
        }
        return context;
    }
}
