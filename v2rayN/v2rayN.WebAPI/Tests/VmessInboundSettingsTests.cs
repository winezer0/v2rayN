using ServiceLib.Handler.Fmt;
using ServiceLib.Models.Configs;
using ServiceLib.Services.CoreConfig;
using v2rayN.WebAPI.Contracts;
using v2rayN.WebAPI.Services;

namespace v2rayN.WebAPI.Tests;

[NotInParallel]
public class VmessInboundSettingsTests
{
    private const string ClientId = "26a59650-f7e4-4466-a63d-64737de720b0";

    [Test]
    public async Task EnablingVmessGeneratesAndKeepsAStableClientId()
    {
        var inbound = SniffingSettingsIntegrationTests.CreateConfig().Inbound[0];
        var input = CreateInput(new(true, 20809, true));

        await V2rayRuntime.ValidateInboundSettingsInput(input, inbound).Should().BeNull();
        V2rayRuntime.ApplyInboundSettings(inbound, input);
        var clientId = inbound.VmessInbound.ClientId;
        await VmessInboundSupport.IsValidClientId(clientId).Should().BeTrue();

        V2rayRuntime.ApplyInboundSettings(inbound, input);

        await inbound.VmessInbound.ClientId.Should().BeEqualTo(clientId);
    }

    [Test]
    public async Task VmessInboundSettingsRejectMissingInvalidAndConflictingPorts()
    {
        var inbound = SniffingSettingsIntegrationTests.CreateConfig().Inbound[0];

        var missing = V2rayRuntime.ValidateInboundSettingsInput(CreateInput(new(true, null, false)), inbound);
        var invalid = V2rayRuntime.ValidateInboundSettingsInput(CreateInput(new(true, 65536, false)), inbound);
        var conflict = V2rayRuntime.ValidateInboundSettingsInput(CreateInput(new(true, inbound.LocalPort, false)), inbound);

        await missing!.Code.Should().BeEqualTo("inbound_vmess_port_required");
        await invalid!.Code.Should().BeEqualTo("inbound_vmess_port_invalid");
        await conflict!.Code.Should().BeEqualTo("inbound_vmess_port_conflict");
    }

    [Test]
    public async Task VmessInboundPortCannotConflictWithOtherManagedListeners()
    {
        var inbound = SniffingSettingsIntegrationTests.CreateConfig().Inbound[0];
        inbound.ShadowsocksInbound = new() { Enabled = true, Port = 20809, Method = "aes-256-gcm", Password = "secret" };
        var conflicting = V2rayRuntime.ValidateInboundSettingsInput(CreateInput(new(true, 20809, false)), inbound);
        var nonConflicting = V2rayRuntime.ValidateInboundSettingsInput(CreateInput(new(true, 20810, false)), inbound);

        await conflicting!.Code.Should().BeEqualTo("inbound_shadowsocks_port_conflict");
        await nonConflicting.Should().BeNull();
    }

    [Test]
    [Arguments("proxy.example.com")]
    [Arguments("[2001:db8::25]")]
    public async Task VmessShareUsesCanonicalV2RayLinkDefaults(string address)
    {
        var inbound = new VmessInboundItem
        {
            Enabled = true,
            Port = 20809,
            AllowLANConn = true,
            ClientId = ClientId,
        };

        var result = V2rayRuntime.CreateVmessInboundShare(inbound, new(address, "home VMess"));
        var parsed = VmessFmt.Resolve(result.Data!.Url, out _);

        await result.Success.Should().BeTrue();
        await parsed.Should().NotBeNull();
        await parsed!.Address.Trim('[', ']').Should().BeEqualTo(address.Trim('[', ']'));
        await parsed.Port.Should().BeEqualTo(20809);
        await parsed.Password.Should().BeEqualTo(ClientId);
        await parsed.Remarks.Should().BeEqualTo("home VMess");
        await parsed.GetProtocolExtra().AlterId.Should().BeEqualTo("0");
        await parsed.GetProtocolExtra().VmessSecurity.Should().BeEqualTo(Global.DefaultSecurity);
        await parsed.GetNetwork().Should().BeEqualTo(nameof(ETransport.raw));
        await parsed.StreamSecurity.Should().BeEmpty();
    }

    [Test]
    public async Task SettingsExposeOnlyWhetherVmessIdIsConfigured()
    {
        var config = SniffingSettingsIntegrationTests.CreateConfig();
        config.Inbound[0].VmessInbound = new() { Enabled = true, Port = 20809, ClientId = ClientId };
        SniffingSettingsIntegrationTests.BindAppManagerConfig(config);
        var runtime = new V2rayRuntime(null!, null!, null!, null!, null!);

        var settings = await runtime.GetSettingsAsync();
        var serialized = JsonUtils.Serialize(settings.Inbound.Vmess);

        await settings.Inbound.Vmess!.ClientIdConfigured.Should().BeTrue();
        await serialized.Should().NotContain(ClientId);
    }

    [Test]
    public async Task DisabledOrInvalidVmessInboundCannotBeShared()
    {
        var inbound = new VmessInboundItem { Port = 20809, ClientId = ClientId };
        var disabled = V2rayRuntime.CreateVmessInboundShare(inbound, new("192.0.2.10"));
        inbound.Enabled = true;
        inbound.ClientId = "invalid";
        var invalid = V2rayRuntime.CreateVmessInboundShare(inbound, new("192.0.2.10"));

        await disabled.Code.Should().BeEqualTo("inbound_vmess_disabled");
        await invalid.Code.Should().BeEqualTo("inbound_vmess_client_id_invalid");
        await disabled.Data.Should().BeNull();
        await invalid.Data.Should().BeNull();
    }

    private static InboundSettingsInput CreateInput(VmessInboundSettingsInput vmess) => new(
        10808, false, true, true, ["http", "tls"], false, false, false, null, null,
        Vmess: vmess);
}
