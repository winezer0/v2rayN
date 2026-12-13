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
    public async Task ExplicitLanMixedRouteFilterAlsoMatchesShadowsocksInbound()
    {
        var config = CoreConfigTestFactory.CreateConfig(ECoreType.sing_box);
        CoreConfigTestFactory.BindAppManagerConfig(config);
        config.Inbound[0].AdditionalMixedInbound = new AdditionalMixedInboundItem
        {
            Enabled = true,
            Port = 2082,
            AllowLANConn = true,
            UdpEnabled = true,
            AuthenticationEnabled = true,
            User = "admin",
            Password = "test-password",
            RoutingTag = nameof(EInboundProtocol.socks3),
        };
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

    [Test]
    public async Task ManagedLocalAddressProtectionResolvesThenRejectsOnlyClosedInbound()
    {
        var config = CoreConfigTestFactory.CreateConfig(ECoreType.sing_box);
        CoreConfigTestFactory.BindAppManagerConfig(config);
        config.Inbound[0].AllowLocalAccess = false;
        config.Inbound[0].AdditionalMixedInbound = new AdditionalMixedInboundItem
        {
            Enabled = true,
            Port = 2082,
            AllowLANConn = true,
            AllowLocalAccess = true,
            RoutingTag = "socks3",
        };
        config.Inbound[0].ShadowsocksInbound = new ShadowsocksInboundItem
        {
            Enabled = true,
            Port = 8390,
            AllowLANConn = true,
            AllowLocalAccess = false,
            Method = "aes-256-gcm",
            Password = "test-password",
        };
        var node = CoreConfigTestFactory.CreateVmessNode(ECoreType.sing_box);
        var generated = GenerateConfig(CoreConfigTestFactory.CreateContext(config, node, ECoreType.sing_box));
        var resolveRule = generated.route.rules[0];
        var rejectRule = generated.route.rules[1];

        await resolveRule.action.Should().BeEqualTo("resolve");
        await (resolveRule.inbound ?? []).SequenceEqual([nameof(EInboundProtocol.socks)]).Should().BeTrue();
        await rejectRule.action.Should().BeEqualTo("reject");
        await (rejectRule.inbound ?? []).SequenceEqual([nameof(EInboundProtocol.socks)]).Should().BeTrue();
        await rejectRule.ip_cidr.Should().Contain("127.0.0.0/8");
        await rejectRule.ip_cidr.Should().Contain("::1/128");
        await generated.route.rules.Any(rule => rule.inbound?.Contains("socks3") == true && rule.ip_cidr?.Contains("127.0.0.0/8") == true).Should().BeFalse();
        await generated.route.rules.Any(rule => rule.inbound?.Contains(InboundRouteTagHelper.ShadowsocksTag) == true
            && rule.action == "reject" && rule.ip_cidr?.Contains("127.0.0.0/8") == true).Should().BeTrue();
    }

    [Test]
    public async Task ProtectionIsInsertedAheadOfRulesFromTheFullConfigTemplate()
    {
        var config = CoreConfigTestFactory.CreateConfig(ECoreType.sing_box);
        CoreConfigTestFactory.BindAppManagerConfig(config);
        config.Inbound[0].AllowLocalAccess = false;
        var node = CoreConfigTestFactory.CreateVmessNode(ECoreType.sing_box);
        var context = CoreConfigTestFactory.CreateContext(config, node, ECoreType.sing_box) with
        {
            FullConfigTemplate = new FullConfigTemplateItem
            {
                Enabled = true,
                Config = """{"inbounds":[{"tag":"socks"}],"outbounds":[],"route":{"rules":[{"action":"route","outbound":"direct"}]}}""",
            },
        };

        var generated = GenerateConfig(context);
        await generated.route.rules[0].action.Should().BeEqualTo("resolve");
        await generated.route.rules[1].action.Should().BeEqualTo("reject");
        await generated.route.rules[2].outbound.Should().BeEqualTo(Global.DirectTag);
    }
}
