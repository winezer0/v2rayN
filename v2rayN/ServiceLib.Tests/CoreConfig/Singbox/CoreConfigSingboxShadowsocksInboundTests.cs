namespace ServiceLib.Tests.CoreConfig.Singbox;

public class CoreConfigSingboxShadowsocksInboundTests : CoreConfigSingboxServiceTestsBase
{
    [Test]
    public async Task GeneratesShadowsocksLanInboundWithoutExposingSocksAndPreservesUdpSetting()
    {
        var config = CoreConfigTestFactory.CreateConfig(ECoreType.sing_box);
        CoreConfigTestFactory.BindAppManagerConfig(config);
        config.Inbound[0].AllowLANConn = false;
        config.Inbound[0].NewPort4LAN = false;
        config.Inbound[0].ShadowsocksInbound = new ShadowsocksInboundItem
        {
            Enabled = true,
            Port = 8390,
            AllowLANConn = true,
            UdpEnabled = false,
            Method = "chacha20-ietf-poly1305",
            Password = "test-password",
        };

        var node = CoreConfigTestFactory.CreateVmessNode(ECoreType.sing_box);
        var context = CoreConfigTestFactory.CreateContext(config, node, ECoreType.sing_box);
        var generated = GenerateConfig(context);
        var inbound = generated.inbounds.Single(item => item.tag == InboundRouteTagHelper.ShadowsocksTag);
        var socksInbound = generated.inbounds.Single(item => item.tag == nameof(EInboundProtocol.socks));

        await socksInbound.listen.Should().BeEqualTo("127.0.0.1");
        await inbound.type.Should().BeEqualTo("shadowsocks");
        await inbound.listen.Should().BeEqualTo("0.0.0.0");
        await inbound.listen_port.Should().BeEqualTo(8390);
        await inbound.method.Should().BeEqualTo("chacha20-ietf-poly1305");
        await inbound.password.Should().BeEqualTo("test-password");
        await inbound.network.Should().BeEqualTo("tcp");
    }

    [Test]
    public async Task SocksLanSwitchDoesNotExposeShadowsocks()
    {
        var config = CoreConfigTestFactory.CreateConfig(ECoreType.sing_box);
        CoreConfigTestFactory.BindAppManagerConfig(config);
        config.Inbound[0].AllowLANConn = true;
        config.Inbound[0].ShadowsocksInbound = new ShadowsocksInboundItem
        {
            Enabled = true,
            Port = 8390,
            AllowLANConn = false,
            UdpEnabled = true,
            Method = "aes-256-gcm",
            Password = "test-password",
        };

        var node = CoreConfigTestFactory.CreateVmessNode(ECoreType.sing_box);
        var context = CoreConfigTestFactory.CreateContext(config, node, ECoreType.sing_box);
        var generated = GenerateConfig(context);
        var inbound = generated.inbounds.Single(item => item.tag == InboundRouteTagHelper.ShadowsocksTag);
        var socksInbound = generated.inbounds.Single(item => item.tag == nameof(EInboundProtocol.socks));

        await socksInbound.listen.Should().BeEqualTo("0.0.0.0");
        await inbound.listen.Should().BeEqualTo("127.0.0.1");
    }

    [Test]
    public async Task SocksLanRouteFilterAlsoMatchesShadowsocksInbound()
    {
        var config = CoreConfigTestFactory.CreateConfig(ECoreType.sing_box);
        CoreConfigTestFactory.BindAppManagerConfig(config);
        config.Inbound[0].AllowLANConn = true;
        config.Inbound[0].NewPort4LAN = true;
        config.Inbound[0].ShadowsocksInbound.Enabled = true;
        config.Inbound[0].ShadowsocksInbound.Port = 8390;
        config.Inbound[0].ShadowsocksInbound.AllowLANConn = true;
        config.Inbound[0].ShadowsocksInbound.Method = "aes-256-gcm";
        config.Inbound[0].ShadowsocksInbound.Password = "test-password";
        var node = CoreConfigTestFactory.CreateVmessNode(ECoreType.sing_box);
        var context = CoreConfigTestFactory.CreateContext(config, node, ECoreType.sing_box) with
        {
            RoutingItem = new RoutingItem
            {
                Id = "ss-lan-route",
                Remarks = "SS LAN route",
                RuleSet = JsonUtils.Serialize(new List<RulesItem>
                {
                    new()
                    {
                        Enabled = true,
                        RuleType = ERuleType.Routing,
                        InboundTag = [nameof(EInboundProtocol.socks3)],
                        OutboundTag = Global.DirectTag,
                        Domain = ["full:lan-route.example"],
                    },
                }),
                DomainStrategy = Global.AsIs,
                DomainStrategy4Singbox = string.Empty,
            },
        };

        var generated = GenerateConfig(context);
        var inboundRule = generated.route.rules.Single(rule =>
            rule.domain?.Contains("lan-route.example") == true);

        await inboundRule.inbound.Should().Contain(InboundRouteTagHelper.ShadowsocksTag);
    }
}
