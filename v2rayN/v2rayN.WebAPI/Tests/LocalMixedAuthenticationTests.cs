using System.Net;
using ServiceLib.Handler.Fmt;
using ServiceLib.Helper;
using v2rayN.WebAPI.Contracts;
using v2rayN.WebAPI.Services;

namespace v2rayN.WebAPI.Tests;

[NotInParallel]
public class LocalMixedAuthenticationTests
{
    private static InboundSettingsInput Input(bool enabled, string? password = null, bool lan = false) =>
        new(2080, false, true, false, [], false, lan, false, null, null,
            LocalAuthentication: new(enabled, "local-user", password));

    [Test]
    public async Task LanAccessRequiresValidLocalMixedAuthentication()
    {
        var inbound = new InItem();
        await V2rayRuntime.ValidateInboundSettingsInput(Input(false), inbound).Should().BeNull();
        await V2rayRuntime.ValidateInboundSettingsInput(Input(false, lan: true), inbound)!.Code.Should().BeEqualTo("inbound_local_credentials_required");
        await V2rayRuntime.ValidateInboundSettingsInput(Input(true), inbound)!.Code.Should().BeEqualTo("inbound_local_credentials_required");
        await V2rayRuntime.ValidateInboundSettingsInput(Input(true, "secret", lan: true), inbound).Should().BeNull();
        await V2rayRuntime.ValidateInboundSettingsInput(Input(true, "secret") with
        {
            LocalAuthentication = new(true, "invalid:name", "secret"),
        }, inbound)!.Code.Should().BeEqualTo("inbound_local_credentials_required");
    }

    [Test]
    public async Task UnsafePersistedLanBindingFallsBackToLoopbackUnlessAuthenticationIsValid()
    {
        var inbound = new InItem { AllowLANConn = true };
        await V2rayRuntime.NormalizeUnauthenticatedLocalMixedLanBinding(inbound).Should().BeTrue();
        await inbound.AllowLANConn.Should().BeFalse();

        inbound.AllowLANConn = true;
        inbound.LocalMixedAuthentication = new() { Enabled = true, User = "local-user", Password = "secret" };
        await V2rayRuntime.NormalizeUnauthenticatedLocalMixedLanBinding(inbound).Should().BeFalse();
        await inbound.AllowLANConn.Should().BeTrue();
    }

    [Test]
    public async Task LocalSecretsAreRetainedMaskedAndSharedOnlyOnDemand()
    {
        var config = SniffingSettingsIntegrationTests.CreateConfig();
        var inbound = config.Inbound[0];
        inbound.AdditionalMixedInbound = new() { Enabled = true, Port = 2081, AuthenticationEnabled = true, User = "extra", Password = "extra-secret" };
        V2rayRuntime.ApplyInboundSettings(inbound, Input(true, "local-secret"));
        V2rayRuntime.ApplyInboundSettings(inbound, Input(true));
        await inbound.LocalMixedAuthentication.Password.Should().BeEqualTo("local-secret");
        await inbound.AdditionalMixedInbound.Password.Should().BeEqualTo("extra-secret");
        SniffingSettingsIntegrationTests.BindAppManagerConfig(config);
        var runtime = new V2rayRuntime(null!, null!, null!, null!, null!);
        var settings = await runtime.GetSettingsAsync();
        await settings.Inbound.LocalAuthentication!.PasswordConfigured.Should().BeTrue();
        await JsonUtils.Serialize(settings).Should().NotContain("local-secret");
        var share = await runtime.CreateMixedInboundShareAsync("local", new("localhost"));
        var node = SocksFmt.Resolve(share.Data!.Url, out _)!;
        await node.Username.Should().BeEqualTo("local-user");
        await node.Password.Should().BeEqualTo("local-secret");
        var proxy = HttpClientHelper.CreateLocalProxy();
        await ((NetworkCredential)proxy.Credentials!).Password.Should().BeEqualTo("local-secret");
        inbound.LocalMixedAuthentication.Password = "changed-secret";
        await ((NetworkCredential)HttpClientHelper.CreateLocalProxy().Credentials!).Password.Should().BeEqualTo("changed-secret");
        V2rayRuntime.ApplyInboundSettings(inbound, Input(false));
        await (HttpClientHelper.CreateLocalProxy().Credentials is null).Should().BeTrue();
        await inbound.LocalMixedAuthentication.Password.Should().BeEqualTo("changed-secret");
    }

    [Test]
    public async Task AdditionalPortIsInitializedOnceAndNeverTracksLaterLocalPortChanges()
    {
        var config = SniffingSettingsIntegrationTests.CreateConfig();
        var inbound = config.Inbound[0];
        inbound.LocalPort = 2080;
        inbound.AdditionalMixedInbound = new();
        SniffingSettingsIntegrationTests.BindAppManagerConfig(config);
        var runtime = new V2rayRuntime(null!, null!, null!, null!, null!);
        await (await runtime.GetSettingsAsync()).Inbound.AdditionalMixed!.Port.Should().BeEqualTo(2081);
        inbound.LocalPort = 3080;
        await (await runtime.GetSettingsAsync()).Inbound.AdditionalMixed!.Port.Should().BeEqualTo(2081);
    }
}
