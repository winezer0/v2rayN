using YamlDotNet.RepresentationModel;

namespace ServiceLib.Tests.CoreConfig;

public class MihomoInboundTests
{
    [Test]
    public async Task GeneratesManagedVmessListenerWithUuidAndAeadMode()
    {
        var content = YamlUtils.FromYaml("rules: [MATCH,DIRECT]\n")!;
        var inbound = CreateInbound();
        inbound.VmessInbound = new VmessInboundItem
        {
            Enabled = true,
            Port = 33909,
            AllowLANConn = true,
            ClientId = "26a59650-f7e4-4466-a63d-64737de720b0",
        };

        MihomoInboundService.Apply(content, inbound);

        var vmess = Listeners(content).Single(item => Value(item, "name") == "v2rayn-vmess");
        await Value(vmess, "type").Should().BeEqualTo("vmess");
        await Value(vmess, "listen").Should().BeEqualTo("0.0.0.0");
        await Value(vmess, "port").Should().BeEqualTo("33909");
        await Value(vmess, "udp").Should().BeEqualTo("true");
        var user = (YamlMappingNode)((YamlSequenceNode)vmess["users"]).Children.Single();
        await Value(user, "uuid").Should().BeEqualTo("26a59650-f7e4-4466-a63d-64737de720b0");
        await Value(user, "alterId").Should().BeEqualTo("0");
    }

    [Test]
    public async Task SubscriptionAuthenticationIsPreservedForMixedListeners()
    {
        var content = YamlUtils.FromYaml("authentication: ['subscriber:password']\n")!;
        var inbound = CreateInbound();
        MihomoInboundService.Apply(content, inbound);
        await content["authentication"].ToString().Contains("subscriber:password").Should().BeTrue();
        await Listeners(content).Where(item => Value(item, "type") == "mixed")
            .All(item => !item.Children.ContainsKey(new YamlScalarNode("users"))).Should().BeTrue();
    }

    [Test]
    [Arguments(false, true)]
    [Arguments(true, false)]
    public async Task LanSwitchesRemainIndependent(bool mixedLan, bool ssLan)
    {
        var content = YamlUtils.FromYaml("rules: [MATCH,DIRECT]\n")!;
        var inbound = CreateInbound();
        inbound.AllowLANConn = mixedLan;
        inbound.ShadowsocksInbound.AllowLANConn = ssLan;
        MihomoInboundService.Apply(content, inbound);
        var listeners = Listeners(content);
        await listeners.Single(item => Value(item, "type") == "mixed")["listen"].ToString()
            .Should().BeEqualTo(mixedLan ? "0.0.0.0" : "127.0.0.1");
        await listeners.Single(item => Value(item, "type") == "shadowsocks")["listen"].ToString()
            .Should().BeEqualTo(ssLan ? "0.0.0.0" : "127.0.0.1");
    }

    [Test]
    public async Task LocalAccessRulesAreListenerScopedAndPrecedeSubscriptionRules()
    {
        var content = YamlUtils.FromYaml("rules:\n  - MATCH,chosen\n")!;
        var inbound = CreateInbound();
        inbound.AllowLANConn = true;
        inbound.AllowLocalAccess = false;
        inbound.AdditionalMixedInbound = new AdditionalMixedInboundItem
        {
            Enabled = true,
            Port = 33909,
            AllowLANConn = false,
            AllowLocalAccess = true,
            RoutingTag = "socks3",
        };
        inbound.ShadowsocksInbound.AllowLocalAccess = false;

        MihomoInboundService.Apply(content, inbound);
        LocalAccessProtectionService.ApplyMihomo(content, inbound);

        var rules = ((YamlSequenceNode)content["rules"]).Children.Select(rule => rule.ToString()).ToArray();
        var protectionRules = rules.Where(rule => rule.StartsWith("AND,", StringComparison.Ordinal)).ToArray();
        await protectionRules.Should().NotBeEmpty();
        await protectionRules.All(rule => rule.Contains("IN-NAME,v2rayn-local", StringComparison.Ordinal)
            || rule.Contains("IN-NAME,v2rayn-shadowsocks", StringComparison.Ordinal)).Should().BeTrue();
        await protectionRules.Any(rule => rule.Contains("127.0.0.0/8", StringComparison.Ordinal)).Should().BeTrue();
        await protectionRules.Any(rule => rule.Contains("::1/128", StringComparison.Ordinal)).Should().BeTrue();
        await protectionRules.All(rule => !rule.Contains("no-resolve", StringComparison.Ordinal)).Should().BeTrue();
        await rules[^1].Should().BeEqualTo("MATCH,chosen");
    }

    [Test]
    public async Task ReapplyPreservesSubscriptionAndRemovesDisabledManagedListeners()
    {
        var content = YamlUtils.FromYaml("listeners:\n  - name: user-listener\n    type: socks\n    port: 19001\nrules:\n  - MATCH,chosen\nproxy-groups:\n  - name: chosen\n    type: select\n    proxies: [DIRECT]\n")!;
        var originalRules = content["rules"].ToString();
        var originalGroups = content["proxy-groups"].ToString();
        var inbound = CreateInbound();
        MihomoInboundService.Apply(content, inbound);
        MihomoInboundService.Apply(content, inbound);
        await Listeners(content).Count.Should().BeEqualTo(3);
        inbound.ShadowsocksInbound.Enabled = false;
        MihomoInboundService.Apply(content, inbound);
        await Listeners(content).Count.Should().BeEqualTo(2);
        await content["rules"].ToString().Should().BeEqualTo(originalRules);
        await content["proxy-groups"].ToString().Should().BeEqualTo(originalGroups);
        await Listeners(content).Any(item => Value(item, "name") == "user-listener").Should().BeTrue();
    }

    [Test]
    public async Task AutomaticSeparatePortMigrationRetainsCredentialsAndStaysOnLoopback()
    {
        var content = new YamlMappingNode();
        var inbound = CreateInbound();
        inbound.AllowLANConn = true;
        inbound.NewPort4LAN = true;
        inbound.User = "admin";
        inbound.Pass = "test-password";
        inbound.UdpEnabled = false;
        MihomoInboundService.Apply(content, inbound);
        var listeners = Listeners(content);
        await listeners.Count.Should().BeEqualTo(3);
        var local = listeners.Single(item => Value(item, "name") == "v2rayn-local");
        var additional = listeners.Single(item => Value(item, "name") == "v2rayn-mixed");
        await Value(local, "listen").Should().BeEqualTo("127.0.0.1");
        await Value(local, "udp").Should().BeEqualTo("false");
        await Value(additional, "listen").Should().BeEqualTo("127.0.0.1");
        var user = (YamlMappingNode)((YamlSequenceNode)additional["users"]).Children.Single();
        await Value(user, "username").Should().BeEqualTo("admin");
    }

    [Test]
    [Arguments("listeners:\n  - name: existing\n    type: socks\n    port: 33900-33920\n")]
    [Arguments("socks-port: 33908\n")]
    public async Task ConflictingSubscriptionPortsAreRejected(string yaml)
    {
        var rejected = false;
        try
        {
            MihomoInboundService.Apply(YamlUtils.FromYaml(yaml)!, CreateInbound());
        }
        catch (InvalidOperationException exception)
        {
            rejected = exception.Message.Contains("33908");
        }
        await rejected.Should().BeTrue();
    }

    [Test]
    [Arguments("aes-128-gcm", false, true)]
    [Arguments("aes-256-gcm", false, true)]
    [Arguments("chacha20-ietf-poly1305", false, true)]
    [Arguments("aes-128-gcm", true, true)]
    [Arguments("aes-256-gcm", true, true)]
    [Arguments("chacha20-ietf-poly1305", true, true)]
    [Arguments("2022-blake3-aes-128-gcm", false, true)]
    [Arguments("2022-blake3-aes-128-gcm", true, true)]
    [Arguments("2022-blake3-aes-256-gcm", false, true)]
    [Arguments("2022-blake3-aes-256-gcm", true, true)]
    [Arguments("2022-blake3-chacha20-poly1305", false, true)]
    [Arguments("2022-blake3-chacha20-poly1305", true, true)]
    [Arguments("chacha20-ietf-poly1305", false, false)]
    public async Task FullCustomConfigGenerationPreservesRoutingAndExportsCoreFixture(string method, bool allowLan, bool udp)
    {
        var config = CoreConfigTestFactory.CreateConfig();
        config.Inbound = [CreateInbound()];
        config.ClashUIItem = new();
        config.Inbound[0].ShadowsocksInbound.Method = method;
        config.Inbound[0].ShadowsocksInbound.Password = Convert.ToBase64String(new byte[method == "2022-blake3-aes-128-gcm" ? 16 : 32]);
        config.Inbound[0].ShadowsocksInbound.AllowLANConn = allowLan;
        config.Inbound[0].ShadowsocksInbound.UdpEnabled = udp;
        CoreConfigTestFactory.BindAppManagerConfig(config);
        var directory = Path.Combine(Path.GetTempPath(), "v2rayn-mihomo-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var input = Path.Combine(directory, "subscription.yaml");
            var output = Path.Combine(directory, "generated.yaml");
            await File.WriteAllTextAsync(input, "mode: rule\nproxies: []\nproxy-groups:\n  - name: selected\n    type: select\n    proxies: [DIRECT]\nrules:\n  - MATCH,selected\n");
            var result = await new CoreConfigClashService(config, false).GenerateClientCustomConfig(
                new ProfileItem { Address = input, ConfigType = EConfigType.Custom, CoreType = ECoreType.mihomo }, output);
            await result.Success.Should().BeTrue();
            var generated = YamlUtils.FromYaml(await File.ReadAllTextAsync(output))!;
            await generated["rules"].ToString().Contains("MATCH,selected").Should().BeTrue();
            await Listeners(generated).Count.Should().BeEqualTo(2);
            var export = Environment.GetEnvironmentVariable("V2RAYN_MIHOMO_TEST_FIXTURES");
            if (!string.IsNullOrEmpty(export))
            {
                Directory.CreateDirectory(export);
                File.Copy(output, Path.Combine(export, method + (allowLan ? "-lan" : "-local") + (udp ? "" : "-tcp") + ".yaml"), true);
            }
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    private static InItem CreateInbound() => new()
    {
        LocalPort = 33880,
        UdpEnabled = true,
        ShadowsocksInbound = new()
        {
            Enabled = true, Port = 33908, UdpEnabled = true,
            Method = "aes-256-gcm", Password = "temporary-test-password",
        },
    };

    private static string Value(YamlMappingNode node, string key) => node[key].ToString();
    private static List<YamlMappingNode> Listeners(YamlMappingNode content) =>
        ((YamlSequenceNode)content["listeners"]).Children.OfType<YamlMappingNode>().ToList();
}
