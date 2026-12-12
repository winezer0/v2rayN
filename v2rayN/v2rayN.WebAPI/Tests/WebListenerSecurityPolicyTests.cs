using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using v2rayN.WebAPI.Security;

namespace v2rayN.WebAPI.Tests;

public class WebListenerSecurityPolicyTests
{
    [Test]
    [Arguments("http://127.0.0.1:5080", false)]
    [Arguments("http://localhost:5080", false)]
    [Arguments("http://[::1]:5080", false)]
    [Arguments("http://0.0.0.0:5080", true)]
    [Arguments("http://[::]:5080", true)]
    [Arguments("http://192.168.1.20:5080", true)]
    [Arguments("http://*:5080", true)]
    [Arguments("http://+:5080", true)]
    [Arguments("http://nas:5080", true)]
    [Arguments("http://localhost.example:5080", true)]
    [Arguments("http://127.0.0.1:5080;https://[::1]:5443", false)]
    [Arguments("http://localhost:5080;http://0.0.0.0:5081", true)]
    [Arguments("http://192.168.1.20:5080;http://localhost:5081", true)]
    [Arguments("not-a-url", true)]
    public async Task AllEffectiveListenersMustBeLoopbackWithoutKey(string urls, bool requiresKey)
    {
        var configuration = Config(("urls", urls));
        await (WebListenerSecurityPolicy.GetStartupError(configuration, null) is not null).Should().BeEqualTo(requiresKey);
        await (WebListenerSecurityPolicy.GetStartupError(configuration, " \t") is not null).Should().BeEqualTo(requiresKey);
        await WebListenerSecurityPolicy.GetStartupError(configuration, "configured-key").Should().BeNull();
    }

    [Test]
    [Arguments("http_ports")]
    [Arguments("https_ports")]
    public async Task PortOnlyConfigurationIsWildcardButUrlsTakePrecedence(string portsKey)
    {
        await WebListenerSecurityPolicy.GetStartupError(Config((portsKey, "5080;5081")), null)
            .Should().BeEqualTo(WebListenerSecurityPolicy.MissingManagementKeyMessage);
        await WebListenerSecurityPolicy.GetStartupError(Config((portsKey, "5080"), ("urls", "http://localhost:5081")), null)
            .Should().BeNull();
    }

    [Test]
    public async Task KestrelEndpointsAndPreferHostingUrlsRespectBindingPrecedence()
    {
        var configuration = Config(("urls", "http://localhost:5080"), ("Kestrel:Endpoints:Http:Url", "http://0.0.0.0:5081"));
        await WebListenerSecurityPolicy.GetStartupError(configuration, null)
            .Should().BeEqualTo(WebListenerSecurityPolicy.MissingManagementKeyMessage);
        configuration["preferHostingUrls"] = "true";
        await WebListenerSecurityPolicy.GetStartupError(configuration, null).Should().BeNull();
        configuration["urls"] = "http://0.0.0.0:5080";
        configuration["Kestrel:Endpoints:Http:Url"] = "http://[::1]:5081";
        await WebListenerSecurityPolicy.GetStartupError(configuration, null)
            .Should().BeEqualTo(WebListenerSecurityPolicy.MissingManagementKeyMessage);
        configuration["preferHostingUrls"] = "false";
        await WebListenerSecurityPolicy.GetStartupError(configuration, null).Should().BeNull();
        configuration["Kestrel:Endpoints:Other:Url"] = "http://192.168.1.20:5082";
        await WebListenerSecurityPolicy.GetStartupError(configuration, null)
            .Should().BeEqualTo(WebListenerSecurityPolicy.MissingManagementKeyMessage);
    }

    [Test]
    public async Task DefaultIsLoopbackAndDoesNotReplaceHttpsPorts()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [] });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection();
        WebListenerSecurityPolicy.ApplyDefault(builder);
        await builder.Configuration["urls"].Should().BeEqualTo(WebListenerSecurityPolicy.DefaultUrl);
        await WebListenerSecurityPolicy.GetStartupError(builder.Configuration, null).Should().BeNull();
        builder.Configuration["urls"] = "";
        builder.Configuration["https_ports"] = "5443";
        WebListenerSecurityPolicy.ApplyDefault(builder);
        await WebListenerSecurityPolicy.GetStartupError(builder.Configuration, null)
            .Should().BeEqualTo(WebListenerSecurityPolicy.MissingManagementKeyMessage);
    }

    [Test]
    public async Task LocalAuthOverrideRebindsUrlsAndKestrelEndpointsPreservingPortsAndSchemes()
    {
        var builder = CreateBuilder();
        builder.Configuration["urls"] = "http://0.0.0.0:5080;https://[::]:5443";
        builder.Configuration["Kestrel:Endpoints:Http:Url"] = "http://*:5081";
        builder.Configuration["Kestrel:Endpoints:Https:Url"] = "https://+:5444";

        var result = WebListenerSecurityPolicy.ApplyLocalAuthLoopbackOverride(builder);

        await result.Should().NotBeNull();
        await result!.OriginalUrls.Should().BeEquivalentTo(new[] { "http://*:5081", "https://+:5444" });
        await result.BoundUrls.Should().BeEquivalentTo(new[] { "http://127.0.0.1:5081", "https://127.0.0.1:5444" });
        await builder.Configuration["urls"].Should().BeEqualTo("http://127.0.0.1:5080;https://127.0.0.1:5443");
        await builder.Configuration["Kestrel:Endpoints:Http:Url"].Should().BeEqualTo("http://127.0.0.1:5081");
        await builder.Configuration["Kestrel:Endpoints:Https:Url"].Should().BeEqualTo("https://127.0.0.1:5444");
    }

    [Test]
    public async Task LocalAuthOverrideConvertsPortOnlyBindingsToLoopbackUrls()
    {
        var builder = CreateBuilder();
        builder.Configuration["http_ports"] = "5080;5081";
        builder.Configuration["https_ports"] = "5443";

        var result = WebListenerSecurityPolicy.ApplyLocalAuthLoopbackOverride(builder);

        await result.Should().NotBeNull();
        await builder.Configuration["urls"].Should().BeEqualTo(
            "http://127.0.0.1:5080;http://127.0.0.1:5081;https://127.0.0.1:5443");
        await builder.Configuration["http_ports"].Should().BeEqualTo(string.Empty);
        await builder.Configuration["https_ports"].Should().BeEqualTo(string.Empty);
        await result!.BoundUrls.Should().BeEquivalentTo(new[]
        {
            "http://127.0.0.1:5080", "http://127.0.0.1:5081", "https://127.0.0.1:5443",
        });
    }

    [Test]
    public async Task LocalAuthOverrideBindsActualPortOnlyListenerToIpv4Loopback()
    {
        var builder = CreateBuilder();
        builder.Configuration["http_ports"] = "0";
        WebListenerSecurityPolicy.ApplyLocalAuthLoopbackOverride(builder);
        var app = builder.Build();

        try
        {
            await app.StartAsync();
            var addresses = app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!.Addresses;

            await addresses.Should().HaveCount(1);
            await new Uri(addresses.Single()).Host.Should().BeEqualTo("127.0.0.1");
            await new Uri(addresses.Single()).Port.Should().BeGreaterThan(0);
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    [Test]
    public async Task LocalAuthOverrideRewritesCommandLineListenerUrls()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = ["--urls", "http://0.0.0.0:0"],
        });

        var result = WebListenerSecurityPolicy.ApplyLocalAuthLoopbackOverride(builder);

        await result.Should().NotBeNull();
        await result!.BoundUrls.Should().BeEquivalentTo(new[] { "http://127.0.0.1:0" });
        await builder.Configuration["urls"].Should().BeEqualTo("http://127.0.0.1:0");
        var app = builder.Build();

        try
        {
            await app.StartAsync();
            var addresses = app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!.Addresses;

            await addresses.Should().HaveCount(1);
            await new Uri(addresses.Single()).Host.Should().BeEqualTo("127.0.0.1");
            await new Uri(addresses.Single()).Port.Should().BeGreaterThan(0);
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    [Test]
    [Arguments("not-a-url")]
    [Arguments("http://[not-ip]:5080")]
    [Arguments("http://0.0.0.0:70000")]
    [Arguments("http://0.0.0.0:5080/path")]
    public async Task LocalAuthOverrideRejectsUnparseableListenerConfiguration(string urls)
    {
        var builder = CreateBuilder();
        builder.Configuration["urls"] = urls;

        var rejected = false;
        try
        {
            WebListenerSecurityPolicy.ApplyLocalAuthLoopbackOverride(builder);
        }
        catch (InvalidOperationException)
        {
            rejected = true;
        }

        await rejected.Should().BeTrue();
    }

    [Test]
    public async Task LocalAuthOverrideBindsActualKestrelListenerToIpv4Loopback()
    {
        var builder = CreateBuilder();
        builder.Configuration["urls"] = "http://*:0";
        WebListenerSecurityPolicy.ApplyLocalAuthLoopbackOverride(builder);
        var app = builder.Build();

        try
        {
            await app.StartAsync();
            var addresses = app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!.Addresses;

            await addresses.Should().HaveCount(1);
            await new Uri(addresses.Single()).Host.Should().BeEqualTo("127.0.0.1");
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    [Test]
    public async Task LocalAuthOverrideBindsActualKestrelEndpointToIpv4Loopback()
    {
        var builder = CreateBuilder();
        builder.Configuration["Kestrel:Endpoints:Http:Url"] = "http://+:0";
        WebListenerSecurityPolicy.ApplyLocalAuthLoopbackOverride(builder);
        var app = builder.Build();

        try
        {
            await app.StartAsync();
            var addresses = app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!.Addresses;

            await addresses.Should().HaveCount(1);
            await new Uri(addresses.Single()).Host.Should().BeEqualTo("127.0.0.1");
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    [Test]
    [Arguments("--urls", "http://localhost:5080", false)]
    [Arguments("--urls=http://0.0.0.0:5080", null, true)]
    [Arguments("--http_ports", "5080", true)]
    public async Task CommandLineOverridesPrefixedEnvironmentConfiguration(string argument, string? value, bool requiresKey)
    {
        // Same provider order as CreateBuilder: prefixed host configuration, then CLI.
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["urls"] = "http://192.168.1.20:5080" })
            .AddCommandLine(value is null ? [argument] : [argument, value]).Build();
        // URLs win over port-only configuration, so remove the URL for the ports-only case.
        if (argument == "--http_ports")
        {
            configuration["urls"] = "";
        }

        await (WebListenerSecurityPolicy.GetStartupError(configuration, null) is not null).Should().BeEqualTo(requiresKey);
    }

    private static IConfigurationRoot Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.ToDictionary(item => item.Key, item => item.Value)).Build();

    private static WebApplicationBuilder CreateBuilder()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [] });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection();
        return builder;
    }
}
