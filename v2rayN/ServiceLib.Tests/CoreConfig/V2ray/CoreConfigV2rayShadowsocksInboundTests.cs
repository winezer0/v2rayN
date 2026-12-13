namespace ServiceLib.Tests.CoreConfig.V2ray;

public class CoreConfigV2rayShadowsocksInboundTests : CoreConfigV2rayServiceTestsBase
{
    [Test]
    public async Task GeneratesShadowsocksLanInboundWithoutExposingSocks()
    {
        var config = CreateEnabledInbound(
            allowLan: false,
            newLanPort: false,
            shadowsocksAllowLan: true,
            udpEnabled: false);
        var generated = await GenerateConfig(config);
        var inbound = generated.inbounds.Single(item => item.tag == InboundRouteTagHelper.ShadowsocksTag);
        var socksInbound = generated.inbounds.Single(item => item.tag == nameof(EInboundProtocol.socks));

        await socksInbound.listen.Should().BeEqualTo("127.0.0.1");
        await inbound.protocol.Should().BeEqualTo("shadowsocks");
        await inbound.listen.Should().BeEqualTo("0.0.0.0");
        await inbound.port.Should().BeEqualTo(8389);
        await inbound.settings.method.Should().BeEqualTo("aes-256-gcm");
        await inbound.settings.password.Should().BeEqualTo("test-password");
        await inbound.settings.network.Should().BeEqualTo("tcp");
    }

    [Test]
    public async Task SocksLanSwitchDoesNotExposeShadowsocks()
    {
        var config = CreateEnabledInbound(
            allowLan: true,
            newLanPort: false,
            shadowsocksAllowLan: false,
            udpEnabled: true);
        var generated = await GenerateConfig(config);
        var inbound = generated.inbounds.Single(item => item.tag == InboundRouteTagHelper.ShadowsocksTag);
        var socksInbound = generated.inbounds.Single(item => item.tag == nameof(EInboundProtocol.socks));

        await socksInbound.listen.Should().BeEqualTo("0.0.0.0");
        await inbound.listen.Should().BeEqualTo("127.0.0.1");
        await inbound.port.Should().BeEqualTo(8389);
        await inbound.settings.network.Should().BeEqualTo("tcp,udp");
    }

    [Test]
    public async Task ExplicitLanMixedRouteFilterAlsoMatchesShadowsocksInbound()
    {
        var config = CreateEnabledInbound(
            allowLan: true,
            newLanPort: true,
            shadowsocksAllowLan: true,
            udpEnabled: true);
        config.Inbound[0].AllowLANConn = false;
        config.Inbound[0].NewPort4LAN = false;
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
        CoreConfigTestFactory.BindAppManagerConfig(config);
        var context = CreateContext(config, [nameof(EInboundProtocol.socks3)]);

        var generated = GenerateConfig(context);
        var inboundRule = generated.routing.rules.Single(rule =>
            rule.domain?.Contains("full:lan-route.example") == true);

        await inboundRule.inboundTag.Should().Contain(InboundRouteTagHelper.ShadowsocksTag);
    }

    [Test]
    public async Task SocksLocalRouteFilterMatchesLoopbackOnlyShadowsocksWhenLanPortIsSeparate()
    {
        var config = CreateEnabledInbound(
            allowLan: true,
            newLanPort: true,
            shadowsocksAllowLan: false,
            udpEnabled: true);
        CoreConfigTestFactory.BindAppManagerConfig(config);
        var context = CreateContext(config, [nameof(EInboundProtocol.socks)]);

        var generated = GenerateConfig(context);
        var inboundRule = generated.routing.rules.Single(rule =>
            rule.domain?.Contains("full:lan-route.example") == true);

        await inboundRule.inboundTag.Should().Contain(InboundRouteTagHelper.ShadowsocksTag);
    }

    [Test]
    public async Task ManagedLocalAddressProtectionIsFirstAndIndependentOfLanAndInboundSwitches()
    {
        var config = CreateEnabledInbound(
            allowLan: true,
            newLanPort: true,
            shadowsocksAllowLan: false,
            udpEnabled: true);
        config.Inbound[0].AllowLocalAccess = false;
        config.Inbound[0].AdditionalMixedInbound = new AdditionalMixedInboundItem
        {
            Enabled = true,
            Port = 2082,
            AllowLANConn = true,
            AllowLocalAccess = true,
            RoutingTag = "socks3",
        };
        config.Inbound[0].ShadowsocksInbound.AllowLocalAccess = false;

        var generated = await GenerateConfig(config);
        var protectionRules = generated.routing.rules
            .Where(rule => rule.outboundTag == Global.BlockTag)
            .ToArray();
        var protectedTags = protectionRules
            .SelectMany(rule => rule.inboundTag ?? [])
            .Distinct()
            .ToArray();

        var expectedProtectedTags = new[] { nameof(EInboundProtocol.socks), InboundRouteTagHelper.ShadowsocksTag };
        await protectedTags.OrderBy(tag => tag, StringComparer.Ordinal)
            .SequenceEqual(expectedProtectedTags.OrderBy(tag => tag, StringComparer.Ordinal))
            .Should().BeTrue();
        await generated.routing.rules[0].outboundTag.Should().BeEqualTo(Global.BlockTag);
        await generated.routing.domainStrategy.Should().BeEqualTo(Global.IPOnDemand);
        var socksRule = protectionRules.Single(rule => rule.inboundTag?.Contains(nameof(EInboundProtocol.socks)) == true);
        await socksRule.ip.Should().Contain("127.0.0.0/8");
        await socksRule.ip.Should().Contain("::1/128");
        await socksRule.ip!.All(cidr => cidr.EndsWith("/8", StringComparison.Ordinal) || cidr.EndsWith("/32", StringComparison.Ordinal)
            || cidr.EndsWith("/128", StringComparison.Ordinal)).Should().BeTrue();
    }

    [Test]
    public async Task ProtectionIsInsertedAheadOfRulesFromTheFullConfigTemplate()
    {
        var config = CoreConfigTestFactory.CreateConfig(ECoreType.Xray);
        config.Inbound[0].AllowLocalAccess = false;
        config.TunModeItem.EnableTun = false;
        CoreConfigTestFactory.BindAppManagerConfig(config);
        var node = CoreConfigTestFactory.CreateVmessNode(ECoreType.Xray);
        var context = CoreConfigTestFactory.CreateContext(config, node, ECoreType.Xray) with
        {
            FullConfigTemplate = new FullConfigTemplateItem
            {
                Enabled = true,
                Config = """{"inbounds":[{"tag":"socks"}],"outbounds":[],"routing":{"rules":[{"type":"field","inboundTag":["socks"],"outboundTag":"direct"}]}}""",
            },
        };

        var generated = GenerateConfig(context);
        await generated.routing.rules[0].outboundTag.Should().BeEqualTo(Global.BlockTag);
        await generated.routing.rules[1].outboundTag.Should().BeEqualTo(Global.DirectTag);
        await generated.routing.domainStrategy.Should().BeEqualTo(Global.IPOnDemand);
        await generated.outbounds.Any(outbound => outbound.tag == Global.BlockTag && outbound.protocol == "blackhole").Should().BeTrue();
    }

    [Test]
    public async Task ProtectedInboundRejectsXrayScriptRouting()
    {
        var config = CoreConfigTestFactory.CreateConfig(ECoreType.Xray);
        config.Inbound[0].AllowLocalAccess = false;
        config.TunModeItem.EnableTun = false;
        CoreConfigTestFactory.BindAppManagerConfig(config);
        var node = CoreConfigTestFactory.CreateVmessNode(ECoreType.Xray);
        var context = CoreConfigTestFactory.CreateContext(config, node, ECoreType.Xray) with
        {
            FullConfigTemplate = new FullConfigTemplateItem
            {
                Enabled = true,
                Config = """{"inbounds":[{"tag":"socks"}],"outbounds":[],"routing":{"script":"return 'direct'"}}""",
            },
        };

        var result = new CoreConfigV2rayService(context).GenerateClientConfigContent();
        await result.Success.Should().BeFalse();
    }

    private static Config CreateEnabledInbound(
        bool allowLan,
        bool newLanPort,
        bool shadowsocksAllowLan,
        bool udpEnabled)
    {
        var config = CoreConfigTestFactory.CreateConfig(ECoreType.Xray);
        config.Inbound[0].AllowLANConn = allowLan;
        config.Inbound[0].NewPort4LAN = newLanPort;
        config.Inbound[0].ShadowsocksInbound = new ShadowsocksInboundItem
        {
            Enabled = true,
            Port = 8389,
            AllowLANConn = shadowsocksAllowLan,
            UdpEnabled = udpEnabled,
            Method = "aes-256-gcm",
            Password = "test-password",
        };
        CoreConfigTestFactory.BindAppManagerConfig(config);
        return config;
    }

    private static CoreConfigContext CreateContext(Config config, string[] inboundTags)
    {
        var node = CoreConfigTestFactory.CreateVmessNode(ECoreType.Xray);
        return CoreConfigTestFactory.CreateContext(config, node, ECoreType.Xray) with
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
                        InboundTag = inboundTags.ToList(),
                        OutboundTag = Global.DirectTag,
                        Domain = ["full:lan-route.example"],
                    },
                }),
                DomainStrategy = Global.AsIs,
                DomainStrategy4Singbox = string.Empty,
            },
        };
    }
}
