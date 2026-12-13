namespace ServiceLib.Tests.CoreConfig.Singbox;

public class CoreConfigSingboxVmessInboundTests : CoreConfigSingboxServiceTestsBase
{
    private const string ClientId = "26a59650-f7e4-4466-a63d-64737de720b0";

    [Test]
    public async Task GeneratesVmessInboundWithAeadModeAndLocalAccessProtection()
    {
        var config = CoreConfigTestFactory.CreateConfig(ECoreType.sing_box);
        config.Inbound[0].VmessInbound = new VmessInboundItem
        {
            Enabled = true,
            Port = 8391,
            AllowLANConn = false,
            AllowLocalAccess = false,
            ClientId = ClientId,
        };
        CoreConfigTestFactory.BindAppManagerConfig(config);
        var node = CoreConfigTestFactory.CreateVmessNode(ECoreType.sing_box);
        var context = CoreConfigTestFactory.CreateContext(config, node, ECoreType.sing_box);
        var generated = GenerateConfig(context);

        var inbound = generated.inbounds.Single(item => item.tag == InboundRouteTagHelper.VmessTag);
        await inbound.type.Should().BeEqualTo("vmess");
        await inbound.listen.Should().BeEqualTo("127.0.0.1");
        await inbound.listen_port.Should().BeEqualTo(8391);
        await inbound.users!.Single().name.Should().BeEqualTo("v2rayN");
        await inbound.users.Single().uuid.Should().BeEqualTo(ClientId);
        await inbound.users.Single().alterId.Should().BeEqualTo(0);
        await generated.route.rules.Any(rule => rule.inbound?.Contains(InboundRouteTagHelper.VmessTag) == true
            && rule.action == "reject").Should().BeTrue();
    }
}
