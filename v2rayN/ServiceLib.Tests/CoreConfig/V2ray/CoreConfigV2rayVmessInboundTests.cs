namespace ServiceLib.Tests.CoreConfig.V2ray;

public class CoreConfigV2rayVmessInboundTests : CoreConfigV2rayServiceTestsBase
{
    private const string ClientId = "26a59650-f7e4-4466-a63d-64737de720b0";

    [Test]
    public async Task GeneratesVmessInboundWithStableUserAndLocalAccessProtection()
    {
        var config = CoreConfigTestFactory.CreateConfig(ECoreType.Xray);
        config.Inbound[0].VmessInbound = new VmessInboundItem
        {
            Enabled = true,
            Port = 8391,
            AllowLANConn = true,
            AllowLocalAccess = false,
            ClientId = ClientId,
        };
        var generated = await GenerateConfig(config);

        var inbound = generated.inbounds.Single(item => item.tag == InboundRouteTagHelper.VmessTag);
        await inbound.protocol.Should().BeEqualTo("vmess");
        await inbound.listen.Should().BeEqualTo("0.0.0.0");
        await inbound.port.Should().BeEqualTo(8391);
        await inbound.settings.users!.Single().id.Should().BeEqualTo(ClientId);
        await inbound.settings.users.Single().level.Should().BeEqualTo(0);
        await generated.routing.rules.Any(rule => rule.inboundTag?.Contains(InboundRouteTagHelper.VmessTag) == true
            && rule.outboundTag == Global.BlockTag).Should().BeTrue();
    }
}
