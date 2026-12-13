using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using v2rayN.WebAPI.Launcher;
using v2rayN.WebAPI.Security;
using v2rayN.WebAPI.Services;

namespace v2rayN.WebAPI.Tests;

public class WebProbeUriResolverTests
{
    [Test]
    [Arguments("http://127.0.0.1:5080", "http://127.0.0.1:5080/api/health", "127.0.0.1")]
    [Arguments("http://localhost:5080", "http://127.0.0.1:5080/api/health", "127.0.0.1")]
    [Arguments("http://[::1]:5080", "http://[::1]:5080/api/health", "::1")]
    [Arguments("http://0.0.0.0:5080", "http://127.0.0.1:5080/api/health", "127.0.0.1")]
    [Arguments("http://[::]:5080", "http://[::1]:5080/api/health", "::1")]
    [Arguments("http://*:5080", "http://localhost:5080/api/health", "127.0.0.1")]
    [Arguments("http://+:5080", "http://localhost:5080/api/health", "127.0.0.1")]
    [Arguments("http://nas:5080", "http://127.0.0.1:5080/api/health", "127.0.0.1")]
    [Arguments("https://127.0.0.1:5443", "https://127.0.0.1:5443/api/health", "127.0.0.1")]
    [Arguments("https://[::1]:5443", "https://[::1]:5443/api/health", "::1")]
    [Arguments("https://0.0.0.0:5443", "https://127.0.0.1:5443/api/health", "127.0.0.1")]
    [Arguments("https://*:5443", "https://localhost:5443/api/health", "127.0.0.1")]
    [Arguments("https://nas.example:5443", "https://nas.example:5443/api/health", "127.0.0.1")]
    [Arguments("http://127.0.0.2:5080", null, null)]
    [Arguments("http://127.255.255.254:5080", null, null)]
    [Arguments("http://192.168.1.20:5080", null, null)]
    [Arguments("https://[2001:db8::1]:5443", null, null)]
    [Arguments("not-a-url", null, null)]
    [Arguments("", null, null)]
    public async Task ListenUrlsMapToLocalTargetsWithoutChangingTheConfiguredProtocol(
        string listenUrl,
        string? expectedUri,
        string? expectedConnectAddress)
    {
        var resolved = WebProbeUriResolver.TryCreateTarget(listenUrl, out var target);

        if (expectedUri is null)
        {
            await resolved.Should().BeFalse();
            return;
        }

        await resolved.Should().BeTrue();
        await target.HealthUri.ToString().Should().BeEqualTo(expectedUri);
        await target.ConnectAddress.Should().BeEqualTo(expectedConnectAddress);
        await target.RequestHost.Should().BeEqualTo("localhost");
    }

    [Test]
    public async Task DefaultAndHttpConfigurationsKeepTheirExistingProbeBehavior()
    {
        await WebProbeUriResolver.TryResolve(Config(), out var defaults).Should().BeTrue();
        await defaults.HealthProbeTarget.HealthUri.ToString().Should().BeEqualTo("http://127.0.0.1:5080/api/health");
        await defaults.HealthProbeTarget.ConnectAddress.Should().BeEqualTo("127.0.0.1");

        await WebProbeUriResolver.TryResolve(Config(("urls", "http://127.0.0.1:5090")), out var custom)
            .Should().BeTrue();
        await custom.HealthProbeTarget.HealthUri.ToString().Should().BeEqualTo("http://127.0.0.1:5090/api/health");

        await WebProbeUriResolver.TryResolve(Config(("http_ports", "6001")), out var ports).Should().BeTrue();
        await ports.HealthProbeTarget.HealthUri.ToString().Should().BeEqualTo("http://localhost:6001/api/health");
    }

    [Test]
    public async Task Ipv6AndMixedListenersKeepTheSelectedSchemeAndNeverProbeAnAlias()
    {
        await WebProbeUriResolver.TryResolve(Config(("urls", "http://[::1]:5090")), out var ipv6).Should().BeTrue();
        await ipv6.HealthProbeTarget.HealthUri.ToString().Should().BeEqualTo("http://[::1]:5090/api/health");

        await WebProbeUriResolver.TryResolve(
            Config(("urls", "http://192.168.1.20:5080;http://[::1]:5091")), out var mixed).Should().BeTrue();
        await mixed.HealthProbeTarget.HealthUri.ToString().Should().BeEqualTo("http://[::1]:5091/api/health");

        await WebProbeUriResolver.TryResolve(
            Config(("urls", "http://127.0.0.2:5080;http://127.0.0.1:5092")), out var aliasMixed)
            .Should().BeTrue();
        await aliasMixed.HealthProbeTarget.HealthUri.ToString().Should().BeEqualTo("http://127.0.0.1:5092/api/health");
    }

    [Test]
    public async Task KestrelEndpointsOverrideHostingUrlsUnlessPreferHostingUrlsIsSet()
    {
        var configuration = Config(
            ("urls", "http://127.0.0.1:5080"),
            ("Kestrel:Endpoints:Http:Url", "http://[::1]:5081"));
        await WebProbeUriResolver.TryResolve(configuration, out var kestrel).Should().BeTrue();
        await kestrel.HealthProbeTarget.HealthUri.ToString().Should().BeEqualTo("http://[::1]:5081/api/health");

        configuration["preferHostingUrls"] = "true";
        await WebProbeUriResolver.TryResolve(configuration, out var hosting).Should().BeTrue();
        await hosting.HealthProbeTarget.HealthUri.ToString().Should().BeEqualTo("http://127.0.0.1:5080/api/health");
    }

    [Test]
    public async Task HttpsOnlyAndMixedListenersResolveWithPinnedCertificateAndNoHttpFallback()
    {
        using var directory = new TemporaryDirectory();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = [],
            ContentRootPath = AppContext.BaseDirectory,
            EnvironmentName = "Production",
        });
        builder.Configuration["urls"] = "https://127.0.0.1:5443";
        using var certificate = WebTlsCertificateProvider.ConfigureAutomaticCertificate(builder, directory.Path);
        await (certificate is not null).Should().BeTrue();

        await WebProbeUriResolver.TryResolve(
            builder.Configuration,
            out var httpsOnly,
            directory.Path,
            AppContext.BaseDirectory).Should().BeTrue();
        await httpsOnly.HealthProbeTarget.HealthUri.ToString().Should().BeEqualTo("https://127.0.0.1:5443/api/health");
        await (httpsOnly.HealthProbeTarget.CertificateSha256 == WebTlsCertificateProvider.GetSha256(certificate!))
            .Should().BeTrue();

        builder.Configuration["urls"] = "https://127.0.0.1:5443;http://0.0.0.0:5080";
        await WebProbeUriResolver.TryResolve(
            builder.Configuration,
            out var httpsFirst,
            directory.Path,
            AppContext.BaseDirectory).Should().BeTrue();
        await httpsFirst.HealthProbeTarget.HealthUri.Scheme.Should().BeEqualTo(Uri.UriSchemeHttps);

        builder.Configuration["urls"] = "http://0.0.0.0:5080;https://127.0.0.1:5443";
        await WebProbeUriResolver.TryResolve(
            builder.Configuration,
            out var httpFirst,
            directory.Path,
            AppContext.BaseDirectory).Should().BeTrue();
        await httpFirst.HealthProbeTarget.HealthUri.Scheme.Should().BeEqualTo(Uri.UriSchemeHttp);
    }

    [Test]
    public async Task LauncherTargetUsesTheSameResolutionRules()
    {
        var health = Program.GetLauncherHealthProbeTarget(Config(("urls", "http://[::1]:5090")));
        await health!.HealthUri.ToString().Should().BeEqualTo("http://[::1]:5090/api/health");

        var unavailable = Program.GetLauncherHealthProbeTarget(Config(("urls", "https://127.0.0.1:5443")));
        await (unavailable is null).Should().BeTrue();
    }

    [Test]
    [Arguments("http://127.0.0.1:5080/api/health", "127.0.0.1", null, true)]
    [Arguments("https://localhost:5443/api/health", "127.0.0.1", null, false)]
    [Arguments("https://localhost:5443/api/health", "127.0.0.1", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", true)]
    [Arguments("http://127.0.0.1:5080/other", "127.0.0.1", null, false)]
    [Arguments("http://127.0.0.1:5080/api/health", "127.0.0.2", null, false)]
    [Arguments("http://192.168.1.20:5080/api/health", "127.0.0.1", null, false)]
    public async Task LifecycleTargetsRequireAHealthPathLoopbackConnectionAndTlsIdentity(
        string uri,
        string connectAddress,
        string? certificateSha256,
        bool expected)
    {
        var target = new WebHealthProbeTarget(new Uri(uri), connectAddress, "localhost", certificateSha256);
        await WebProbeUriResolver.IsProbeableTarget(target).Should().BeEqualTo(expected);
    }

    [Test]
    public async Task HealthDiagnosticsAcceptTheLoopbackPeerAndLocalHostUsedForBothProtocols()
    {
        await WebSetupAccessPolicy.IsLocalDiagnosticSource(IPAddress.Loopback, "localhost").Should().BeTrue();
        await WebSetupAccessPolicy.IsLocalDiagnosticSource(IPAddress.IPv6Loopback, "localhost").Should().BeTrue();
        await WebSetupAccessPolicy.IsLocalDiagnosticSource(IPAddress.Parse("192.168.1.20"), "localhost").Should().BeFalse();
        await WebSetupAccessPolicy.IsLocalDiagnosticSource(IPAddress.Loopback, "192.168.1.20").Should().BeFalse();
    }

    [Test]
    public async Task UpdateAndRestoreRemainUnavailableWhenHttpsCertificateIdentityCannotBeResolved()
    {
        var configuration = Config(("urls", "https://127.0.0.1:5443"));
        var unprobeable = new V2rayRuntime(null!, null!, configuration, null!, null!);
        await unprobeable.GetWebUpdateRuntimeInstallReason().Should().BeEqualTo("maintenance.webUpdateProbeUnavailable");

        var nonLoopback = new V2rayRuntime(null!, null!, Config(("urls", "http://192.168.1.20:5080")), null!, null!);
        await nonLoopback.GetWebUpdateRuntimeInstallReason().Should().BeEqualTo("maintenance.webUpdateProbeUnavailable");

        var probeable = new V2rayRuntime(null!, null!, Config(("urls", "http://localhost:5080")), null!, null!);
        await (probeable.GetWebUpdateRuntimeInstallReason() is null).Should().BeTrue();
    }

    private static IConfigurationRoot Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(item => item.Key, item => item.Value))
            .Build();

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"v2rayn-WebAPI-tls-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
