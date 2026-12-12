using ServiceLib.Models.Configs;
using ServiceLib.Services.CoreConfig;
using ServiceLib.Handler.Fmt;
using v2rayN.WebAPI.Contracts;
using v2rayN.WebAPI.Services;

namespace v2rayN.WebAPI.Tests;

[NotInParallel]
public class ShadowsocksInboundSettingsTests
{
    [Test]
    [Arguments("2022-blake3-aes-128-gcm", 16)]
    [Arguments("2022-blake3-aes-256-gcm", 32)]
    [Arguments("2022-blake3-chacha20-poly1305", 32)]
    public async Task Ss2022ValidatesReplacementAndRetainedKeysAndSharesThem(string method, int length)
    {
        var inbound = SniffingSettingsIntegrationTests.CreateConfig().Inbound[0];
        var key = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(length));
        var input = CreateInput(new(true, 20808, true, method, key));
        await V2rayRuntime.ValidateInboundSettingsInput(input, inbound).Should().BeNull();
        V2rayRuntime.ApplyInboundSettings(inbound, input);
        var retained = input with { Shadowsocks = input.Shadowsocks! with { Password = null } };
        await V2rayRuntime.ValidateInboundSettingsInput(retained, inbound).Should().BeNull();
        var share = V2rayRuntime.CreateShadowsocksInboundShare(inbound.ShadowsocksInbound, new("127.0.0.1"));
        await share.Success.Should().BeTrue();
        await ShadowsocksFmt.Resolve(share.Data!.Url, out _)!.Password.Should().BeEqualTo(key);

        foreach (var invalid in new[] { "not-base64", Convert.ToBase64String(new byte[length == 16 ? 32 : 16]), key + "\n" })
        {
            var rejected = input with { Shadowsocks = input.Shadowsocks! with { Password = invalid } };
            await V2rayRuntime.ValidateInboundSettingsInput(rejected, inbound)!.Code.Should().BeEqualTo("inbound_shadowsocks_password_invalid");
        }
        inbound.ShadowsocksInbound.Password = "old-password";
        await V2rayRuntime.ValidateInboundSettingsInput(retained, inbound)!.Code.Should().BeEqualTo("inbound_shadowsocks_password_invalid");
        await V2rayRuntime.CreateShadowsocksInboundShare(inbound.ShadowsocksInbound, new("127.0.0.1")).Success.Should().BeFalse();
    }

    [Test]
    public async Task OmittedShadowsocksSettingsStillValidateExistingPortConflicts()
    {
        var inbound = SniffingSettingsIntegrationTests.CreateConfig().Inbound[0];
        inbound.ShadowsocksInbound = new() { Enabled = true, Port = 10808, Password = "secret" };
        var input = CreateInput(new(false, null, false, null, null)) with { Shadowsocks = null };

        var result = V2rayRuntime.ValidateInboundSettingsInput(input, inbound);

        await result!.Code.Should().BeEqualTo("inbound_shadowsocks_port_conflict");
    }

    [Test]
    public async Task AcceptedMixedCaseMethodIsSavedInCoreCompatibleForm()
    {
        var inbound = SniffingSettingsIntegrationTests.CreateConfig().Inbound[0];
        var input = CreateInput(new(true, 20808, true, "AES-256-GCM", "secret"));

        await V2rayRuntime.ValidateInboundSettingsInput(input, inbound).Should().BeNull();
        V2rayRuntime.ApplyInboundSettings(inbound, input);

        await inbound.ShadowsocksInbound.Method.Should().BeEqualTo("aes-256-gcm");
        await V2rayRuntime.CreateShadowsocksInboundShare(inbound.ShadowsocksInbound, new("127.0.0.1")).Success.Should().BeTrue();
    }

    [Test]
    [Arguments("192.168.20.5")]
    [Arguments("198.51.100.25")]
    [Arguments("proxy.example.com")]
    [Arguments("2001:db8::25")]
    [Arguments("[2001:db8::25]")]
    public async Task SharingRoundTripsSavedCredentialsAndAnExplicitConnectionAddress(string address)
    {
        var config = SniffingSettingsIntegrationTests.CreateConfig();
        var inbound = config.Inbound[0].ShadowsocksInbound;
        inbound.Enabled = true;
        inbound.AllowLANConn = true;
        inbound.Port = 20808;
        inbound.Method = "chacha20-ietf-poly1305";
        inbound.Password = "密钥:@/#? with spaces";
        SniffingSettingsIntegrationTests.BindAppManagerConfig(config);
        var runtime = new V2rayRuntime(null!, null!, null!, null!, null!);

        var result = await runtime.CreateShadowsocksInboundShareAsync(new(address, "多网卡 SS #1"));
        var parsed = ShadowsocksFmt.Resolve(result.Data!.Url, out _)!;

        await result.Success.Should().BeTrue();
        await parsed.Address.Trim('[', ']').Should().BeEqualTo(address.Trim('[', ']'));
        await parsed.Port.Should().BeEqualTo(inbound.Port);
        await parsed.Password.Should().BeEqualTo(inbound.Password);
        await parsed.GetProtocolExtra().SsMethod.Should().BeEqualTo(inbound.Method);
        await parsed.Remarks.Should().BeEqualTo("多网卡 SS #1");
        var settings = await runtime.GetSettingsAsync();
        await JsonUtils.Serialize(settings.Inbound.Shadowsocks).Should().NotContain(inbound.Password);
    }

    [Test]
    [Arguments("")]
    [Arguments("0.0.0.0")]
    [Arguments("::")]
    [Arguments("[::]")]
    [Arguments("255.255.255.255")]
    [Arguments("http://192.168.1.1")]
    [Arguments("192.168.1.1:20808")]
    [Arguments("user@example.com")]
    [Arguments("example.com/path")]
    [Arguments("example.com#fragment")]
    public async Task SharingRejectsWildcardAndMalformedAddresses(string address)
    {
        var inbound = new ShadowsocksInboundItem { Enabled = true, Port = 20808, Password = "secret", Method = "aes-256-gcm" };

        var result = V2rayRuntime.CreateShadowsocksInboundShare(inbound, new(address));

        await result.Success.Should().BeFalse();
        await result.Code.Should().BeEqualTo("inbound_share_invalid_address");
        await result.Data.Should().BeNull();
    }

    [Test]
    public async Task SharingRejectsDisabledOrIncompleteSavedConfiguration()
    {
        var inbound = new ShadowsocksInboundItem { Port = 20808, Method = "aes-256-gcm", Password = "secret" };
        var disabled = V2rayRuntime.CreateShadowsocksInboundShare(inbound, new("192.168.1.2"));
        inbound.Enabled = true;
        inbound.Password = "";
        var passwordMissing = V2rayRuntime.CreateShadowsocksInboundShare(inbound, new("192.168.1.2"));

        await disabled.Code.Should().BeEqualTo("inbound_shadowsocks_disabled");
        await passwordMissing.Code.Should().BeEqualTo("inbound_shadowsocks_password_required");
        await disabled.Data.Should().BeNull();
        await passwordMissing.Data.Should().BeNull();
    }

    [Test]
    public async Task SettingsViewReportsPasswordConfiguredWithoutReturningTheSecret()
    {
        var config = SniffingSettingsIntegrationTests.CreateConfig();
        config.Inbound[0].ShadowsocksInbound.Password = "shadowsocks-secret";
        SniffingSettingsIntegrationTests.BindAppManagerConfig(config);

        var runtime = new V2rayRuntime(null!, null!, null!, null!, null!);
        var settings = await runtime.GetSettingsAsync();
        var serialized = JsonUtils.Serialize(settings);

        await settings.Inbound.Shadowsocks.PasswordConfigured.Should().BeTrue();
        await settings.Inbound.Shadowsocks.PasswordCompatibleMethods!.Count.Should().BeEqualTo(3);
        await settings.Inbound.Shadowsocks.PasswordCompatibleMethods.Contains("2022-blake3-aes-128-gcm").Should().BeFalse();
        await serialized.Should().NotContain("shadowsocks-secret");
    }

    [Test]
    [Arguments(16, "2022-blake3-aes-128-gcm", "2022-blake3-aes-256-gcm")]
    [Arguments(32, "2022-blake3-aes-256-gcm", "2022-blake3-aes-128-gcm")]
    public async Task SavedPasswordCompatibilityReflectsActualKeyWithoutExposingIt(int bytes, string compatible, string incompatible)
    {
        var config = SniffingSettingsIntegrationTests.CreateConfig();
        var password = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(bytes));
        config.Inbound[0].ShadowsocksInbound.Password = password;
        SniffingSettingsIntegrationTests.BindAppManagerConfig(config);
        var settings = await new V2rayRuntime(null!, null!, null!, null!, null!).GetSettingsAsync();
        await settings.Inbound.Shadowsocks.PasswordCompatibleMethods!.Contains(compatible).Should().BeTrue();
        await settings.Inbound.Shadowsocks.PasswordCompatibleMethods.Contains(incompatible).Should().BeFalse();
        await JsonUtils.Serialize(settings.Inbound.Shadowsocks).Should().NotContain(password);
    }

    [Test]
    public async Task SettingsViewReportsShadowsocksLanPermissionIndependently()
    {
        var config = SniffingSettingsIntegrationTests.CreateConfig();
        config.Inbound[0].AllowLANConn = false;
        config.Inbound[0].ShadowsocksInbound.AllowLANConn = true;
        SniffingSettingsIntegrationTests.BindAppManagerConfig(config);

        var runtime = new V2rayRuntime(null!, null!, null!, null!, null!);
        var settings = await runtime.GetSettingsAsync();

        await settings.Inbound.AllowLANConn.Should().BeFalse();
        await settings.Inbound.Shadowsocks.AllowLANConn.Should().BeTrue();
    }

    [Test]
    public async Task ApplyingInboundSettingsPreservesAnExistingPasswordWhenNoReplacementIsSent()
    {
        var config = SniffingSettingsIntegrationTests.CreateConfig();
        var inbound = config.Inbound[0];
        inbound.ShadowsocksInbound.Password = "existing-secret";
        var input = CreateInput(new ShadowsocksInboundSettingsInput(
            true, 8389, true, "aes-256-gcm", null, AllowLANConn: true));

        V2rayRuntime.ApplyInboundSettings(inbound, input);

        await inbound.ShadowsocksInbound.Password.Should().BeEqualTo("existing-secret");
        await inbound.ShadowsocksInbound.Enabled.Should().BeTrue();
        await inbound.ShadowsocksInbound.Port.Should().BeEqualTo(8389);
        await inbound.AllowLANConn.Should().BeFalse();
        await inbound.ShadowsocksInbound.AllowLANConn.Should().BeTrue();
    }

    [Test]
    public async Task DisablingShadowsocksLanPermissionDoesNotDisableSocksLanPermission()
    {
        var config = SniffingSettingsIntegrationTests.CreateConfig();
        var inbound = config.Inbound[0];
        inbound.AllowLANConn = true;
        inbound.ShadowsocksInbound.AllowLANConn = true;
        var input = CreateInput(new ShadowsocksInboundSettingsInput(
            true, 8389, true, "aes-256-gcm", null, AllowLANConn: false), allowLan: true);

        V2rayRuntime.ApplyInboundSettings(inbound, input);

        await inbound.AllowLANConn.Should().BeTrue();
        await inbound.ShadowsocksInbound.AllowLANConn.Should().BeFalse();
    }

    [Test]
    public async Task InboundValidationRequiresPasswordAndRejectsPortCollisions()
    {
        var currentInbound = SniffingSettingsIntegrationTests.CreateConfig().Inbound[0];
        var missingPassword = V2rayRuntime.ValidateInboundSettingsInput(
            CreateInput(new ShadowsocksInboundSettingsInput(true, 8389, true, "aes-256-gcm", null)),
            currentInbound);
        var collidingPort = V2rayRuntime.ValidateInboundSettingsInput(
            CreateInput(new ShadowsocksInboundSettingsInput(true, 10812, true, "aes-256-gcm", "secret")),
            currentInbound);
        var valid = V2rayRuntime.ValidateInboundSettingsInput(
            CreateInput(new ShadowsocksInboundSettingsInput(true, 8389, true, "aes-256-gcm", "secret")),
            currentInbound);

        await missingPassword!.Code.Should().BeEqualTo("inbound_shadowsocks_password_required");
        await collidingPort!.Code.Should().BeEqualTo("inbound_shadowsocks_port_conflict");
        await valid.Should().BeNull();
    }

    [Test]
    public async Task LanOnlyMixedPortCollisionIsRejectedWhenLanPortIsSeparate()
    {
        var currentInbound = SniffingSettingsIntegrationTests.CreateConfig().Inbound[0];
        var input = CreateInput(
            new ShadowsocksInboundSettingsInput(true, 10810, true, "aes-256-gcm", "secret"),
            allowLan: true,
            newLanPort: true,
            user: "legacy-user",
            pass: "legacy-password");

        var result = V2rayRuntime.ValidateInboundSettingsInput(input, currentInbound);

        await result!.Code.Should().BeEqualTo("inbound_shadowsocks_port_conflict");
    }

    private static InboundSettingsInput CreateInput(
        ShadowsocksInboundSettingsInput shadowsocks,
        bool allowLan = false,
        bool newLanPort = false,
        string user = "",
        string pass = "") => new(
            10808,
            false,
            true,
            true,
            ["http", "tls"],
            false,
            allowLan,
            newLanPort,
            user,
            pass,
            shadowsocks);
}
