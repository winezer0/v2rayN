using ServiceLib.Services.CoreConfig;
using v2rayN.WebAPI.Contracts;
using v2rayN.WebAPI.Services;

namespace v2rayN.WebAPI.Tests;

[NotInParallel]
public class AdditionalMixedInboundTests
{
    [Test]
    public async Task NewExtraDefaultsToAuthenticationAndExplicitOptOutIsRetained()
    {
        var inbound = new InItem { LocalPort = 2080 };
        MixedInboundConfiguration.Migrate(inbound);
        await inbound.AdditionalMixedInbound!.AuthenticationEnabled.Should().BeTrue();
        await inbound.LocalMixedAuthentication.Enabled.Should().BeFalse();
        inbound.AdditionalMixedInbound.AuthenticationEnabled = false;
        var restored = JsonUtils.Deserialize<InItem>(JsonUtils.Serialize(inbound))!;
        MixedInboundConfiguration.Migrate(restored);
        await restored.AdditionalMixedInbound!.AuthenticationEnabled.Should().BeFalse();
    }

    private static InboundSettingsInput Input(AdditionalMixedInboundSettingsInput? extra = null) =>
        new(2080, false, true, false, [], false, false, false, null, null, AdditionalMixed: extra);
    private static AdditionalMixedInboundSettingsInput Extra(int? port = 2081, bool auth = false, string? password = null) =>
        new(true, port, true, false, auth, "admin", password);

    [Test]
    public async Task ExtraSettingsAreIndependentAndSecretsAreRetainedAndMasked()
    {
        var config = SniffingSettingsIntegrationTests.CreateConfig();
        var inbound = config.Inbound[0];
        inbound.ShadowsocksInbound = new() { Enabled = true, Port = 20808, AllowLANConn = false, Password = "ss-secret" };
        var input = Input(Extra(auth: true, password: "mixed-secret"));
        await V2rayRuntime.ValidateInboundSettingsInput(input, inbound).Should().BeNull();
        V2rayRuntime.ApplyInboundSettings(inbound, input);
        await inbound.AllowLANConn.Should().BeFalse();
        await inbound.AdditionalMixedInbound!.AllowLANConn.Should().BeTrue();
        await inbound.AdditionalMixedInbound.UdpEnabled.Should().BeFalse();
        await inbound.ShadowsocksInbound.AllowLANConn.Should().BeFalse();
        var retained = Input(Extra(auth: true)) with { LocalPort = 3080 };
        V2rayRuntime.ApplyInboundSettings(inbound, retained);
        await inbound.AdditionalMixedInbound.Port.Should().BeEqualTo(2081);
        await inbound.AdditionalMixedInbound.Password.Should().BeEqualTo("mixed-secret");
        SniffingSettingsIntegrationTests.BindAppManagerConfig(config);
        var settings = await new V2rayRuntime(null!, null!, null!, null!, null!).GetSettingsAsync();
        await settings.Inbound.AdditionalMixed!.PasswordConfigured.Should().BeTrue();
        await JsonUtils.Serialize(settings).Should().NotContain("mixed-secret");
    }

    [Test]
    public async Task LocalAccessSwitchesAreIndependentAndOmittedValuesArePreserved()
    {
        var inbound = new InItem
        {
            LocalPort = 2080,
            AllowLocalAccess = true,
            AdditionalMixedInbound = new() { Enabled = true, Port = 2081, AllowLANConn = true, AllowLocalAccess = false },
            ShadowsocksInbound = new() { Enabled = true, Port = 20808, AllowLANConn = false, AllowLocalAccess = true, Password = "ss-secret" },
        };
        var oldClientInput = Input(Extra(port: 2081, auth: false)) with
        {
            Shadowsocks = new ShadowsocksInboundSettingsInput(true, 20808, true, "aes-256-gcm", null),
        };

        V2rayRuntime.ApplyInboundSettings(inbound, oldClientInput);
        await inbound.AllowLocalAccess.Should().BeTrue();
        await inbound.AdditionalMixedInbound!.AllowLocalAccess.Should().BeFalse();
        await inbound.ShadowsocksInbound.AllowLocalAccess.Should().BeTrue();

        var update = oldClientInput with
        {
            AllowLocalAccess = false,
            AdditionalMixed = Extra(port: 2081) with { AllowLocalAccess = true },
            Shadowsocks = oldClientInput.Shadowsocks! with { AllowLocalAccess = false },
        };
        V2rayRuntime.ApplyInboundSettings(inbound, update);
        await inbound.AllowLANConn.Should().BeFalse();
        await inbound.AllowLocalAccess.Should().BeFalse();
        await inbound.AdditionalMixedInbound.AllowLocalAccess.Should().BeTrue();
        await inbound.ShadowsocksInbound.AllowLocalAccess.Should().BeFalse();
    }

    [Test]
    [Arguments(2080)]
    [Arguments(2083)]
    [Arguments(2084)]
    [Arguments(2085)]
    public async Task ReservedPortCollisionsAreRejected(int port)
    {
        var result = V2rayRuntime.ValidateInboundSettingsInput(Input(Extra(port)), new());
        await result!.Code.Should().BeEqualTo("inbound_mixed_port_conflict");
    }

    [Test]
    [Arguments(0)]
    [Arguments(-1)]
    [Arguments(65536)]
    public async Task InvalidExtraPortsAreRejected(int port)
    {
        await (V2rayRuntime.ValidateInboundSettingsInput(Input(Extra(port)), new()) is not null).Should().BeTrue();
    }

    [Test]
    public async Task CredentialsMustBeCompleteAndSsPortsCannotCollide()
    {
        await V2rayRuntime.ValidateInboundSettingsInput(Input(Extra(auth: true)), new())!.Code.Should().BeEqualTo("inbound_mixed_credentials_required");
        var inbound = new InItem { ShadowsocksInbound = new() { Enabled = true, Port = 2081, Password = "secret" } };
        await V2rayRuntime.ValidateInboundSettingsInput(Input(Extra()), inbound)!.Code.Should().BeEqualTo("inbound_shadowsocks_port_conflict");
        inbound.AdditionalMixedInbound = new() { Enabled = true, Port = 2081, Password = "saved", User = "user", AuthenticationEnabled = true };
        var clear = Input(Extra(auth: true) with { ClearPassword = true });
        await V2rayRuntime.ValidateInboundSettingsInput(clear, inbound)!.Code.Should().BeEqualTo("inbound_mixed_credentials_required");
    }

    [Test]
    [Arguments("lan", 2082, true)]
    [Arguments("local-secondary", 2081, false)]
    public async Task BothLegacyInboundsRequireAnExplicitMigrationChoice(string choice, int port, bool lan)
    {
        var config = SniffingSettingsIntegrationTests.CreateConfig();
        var inbound = config.Inbound[0];
        inbound.LocalPort = 2080;
        inbound.AllowLANConn = true;
        inbound.NewPort4LAN = true;
        inbound.SecondLocalPortEnabled = true;
        inbound.User = "admin";
        inbound.Pass = "legacy-secret";
        await MixedInboundConfiguration.Migrate(inbound).Should().BeFalse();
        SniffingSettingsIntegrationTests.BindAppManagerConfig(config);
        var settings = await new V2rayRuntime(null!, null!, null!, null!, null!).GetSettingsAsync();
        await settings.Inbound.MixedMigrationChoices!.Count.Should().BeEqualTo(2);
        await JsonUtils.Serialize(settings).Should().NotContain("legacy-secret");
        await V2rayRuntime.ValidateInboundSettingsInput(Input(), inbound)!.Code.Should().BeEqualTo("inbound_mixed_migration_required");
        var input = Input() with { MixedMigrationChoice = choice };
        await V2rayRuntime.ValidateInboundSettingsInput(input, inbound).Should().BeNull();
        V2rayRuntime.ApplyInboundSettings(inbound, input);
        await inbound.AdditionalMixedInbound!.Port.Should().BeEqualTo(port);
        await inbound.AdditionalMixedInbound.AllowLANConn.Should().BeEqualTo(lan);
        await inbound.AllowLANConn.Should().BeFalse();
    }

    [Test]
    [Arguments(true, false, true, 2081, false)]
    [Arguments(false, true, true, 2082, true)]
    [Arguments(false, false, true, 2081, false)]
    public async Task LegacyMigrationIsIdempotentAndPreservesBindings(bool second, bool separate, bool baseLan, int port, bool extraLan)
    {
        var inbound = new InItem { LocalPort = 2080, SecondLocalPortEnabled = second, NewPort4LAN = separate, AllowLANConn = baseLan, User = "user", Pass = "saved" };
        await MixedInboundConfiguration.Migrate(inbound).Should().BeTrue();
        await inbound.AdditionalMixedInbound!.Port.Should().BeEqualTo(port);
        await inbound.AdditionalMixedInbound.AllowLANConn.Should().BeEqualTo(extraLan);
        await inbound.AllowLANConn.Should().BeEqualTo(baseLan && !separate);
        var json = JsonUtils.Serialize(inbound);
        await MixedInboundConfiguration.Migrate(inbound).Should().BeTrue();
        await JsonUtils.Serialize(inbound).Should().BeEqualTo(json);
        var restored = JsonUtils.Deserialize<InItem>(json)!;
        await restored.AdditionalMixedInbound!.Password.Should().BeEqualTo("saved");
        await restored.NewPort4LAN.Should().BeFalse();
        await restored.SecondLocalPortEnabled.Should().BeFalse();
    }
}
