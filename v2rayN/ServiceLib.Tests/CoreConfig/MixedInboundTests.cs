using System.Text.Json.Nodes;
using YamlDotNet.RepresentationModel;

namespace ServiceLib.Tests.CoreConfig;

[NotInParallel]
public class MixedInboundTests
{
    [Test]
    [Arguments(ECoreType.Xray, true, true)]
    [Arguments(ECoreType.Xray, true, false)]
    [Arguments(ECoreType.Xray, false, true)]
    [Arguments(ECoreType.Xray, false, false)]
    [Arguments(ECoreType.sing_box, true, true)]
    [Arguments(ECoreType.sing_box, true, false)]
    [Arguments(ECoreType.sing_box, false, true)]
    [Arguments(ECoreType.sing_box, false, false)]
    [Arguments(ECoreType.mihomo, true, true)]
    [Arguments(ECoreType.mihomo, true, false)]
    [Arguments(ECoreType.mihomo, false, true)]
    [Arguments(ECoreType.mihomo, false, false)]
    public async Task GeneratedMixedInboundsHaveIndependentBindingAuthenticationAndUdp(ECoreType core, bool auth, bool udp)
    {
        var config = CoreConfigTestFactory.CreateConfig(core);
        config.Inbound[0].LocalPort = 33880;
        config.Inbound[0].AllowLANConn = false;
        // These fixtures validate mixed listener behavior by connecting to local echo servers.
        // Keep that path explicitly enabled now that local-address access is protected by default.
        config.Inbound[0].AllowLocalAccess = true;
        config.Inbound[0].SniffingEnabled = false;
        config.Inbound[0].LocalMixedAuthentication = new() { Enabled = !auth, User = "qa-user", Password = "qa-password" };
        config.Inbound[0].AdditionalMixedInbound = new()
        {
            Enabled = true, Port = 33890, AllowLANConn = true,
            AllowLocalAccess = true,
            UdpEnabled = udp, AuthenticationEnabled = auth, User = "qa-user", Password = "qa-password",
        };
        CoreConfigTestFactory.BindAppManagerConfig(config);
        var export = Environment.GetEnvironmentVariable("V2RAYN_MIXED_TEST_FIXTURES");
        string text;
        if (core == ECoreType.mihomo)
        {
            var yaml = YamlUtils.FromYaml("mode: rule\nauthentication: ['subscription:secret']\nproxies: []\nrules:\n  - MATCH,DIRECT\n")!;
            MihomoInboundService.Apply(yaml, config.Inbound[0]);
            var listeners = ((YamlSequenceNode)yaml["listeners"]).Children.OfType<YamlMappingNode>().ToArray();
            await listeners[0]["listen"].ToString().Should().BeEqualTo("127.0.0.1");
            await listeners[1]["listen"].ToString().Should().BeEqualTo("0.0.0.0");
            await listeners[0].Children.ContainsKey(new YamlScalarNode("users")).Should().BeEqualTo(!auth);
            await listeners[1]["udp"].ToString().Should().BeEqualTo(udp ? "true" : "false");
            await ((YamlSequenceNode)listeners[1]["users"]).Children.Count.Should().BeEqualTo(auth ? 1 : 0);
            var stream = new YamlStream(new YamlDocument(yaml));
            using var writer = new StringWriter();
            stream.Save(writer, false);
            text = writer.ToString();
        }
        else
        {
            var node = CoreConfigTestFactory.CreateVmessNode(core);
            var context = CoreConfigTestFactory.CreateContext(config, node, core);
            context.RoutingItem.RuleSet = JsonUtils.Serialize(new List<RulesItem> { new() { Enabled = true, RuleType = ERuleType.Routing, Ip = ["127.0.0.1/32"], OutboundTag = Global.DirectTag } });
            var result = core == ECoreType.Xray
                ? new CoreConfigV2rayService(context).GenerateClientConfigContent()
                : new CoreConfigSingboxService(context).GenerateClientConfigContent();
            await result.Success.Should().BeTrue();
            text = result.Data!.ToString()!;
            var json = JsonNode.Parse(text)!;
            var listeners = json["inbounds"]!.AsArray();
            await listeners.Count.Should().BeEqualTo(2);
            await listeners[0]!["listen"]!.GetValue<string>().Should().BeEqualTo("127.0.0.1");
            await listeners[1]!["listen"]!.GetValue<string>().Should().BeEqualTo("0.0.0.0");
            await listeners[1]![core == ECoreType.Xray ? "port" : "listen_port"]!.GetValue<int>().Should().BeEqualTo(33890);
            if (core == ECoreType.Xray)
            {
                await (listeners[0]!["settings"]!["accounts"]?.AsArray().Count ?? 0).Should().BeEqualTo(auth ? 0 : 1);
                await listeners[1]!["settings"]!["udp"]!.GetValue<bool>().Should().BeEqualTo(udp);
                await (listeners[1]!["settings"]!["accounts"]?.AsArray().Count ?? 0).Should().BeEqualTo(auth ? 1 : 0);
            }
            else
            {
                await (listeners[0]!["users"]?.AsArray().Count ?? 0).Should().BeEqualTo(auth ? 0 : 1);
                await (listeners[1]!["users"]?.AsArray().Count ?? 0).Should().BeEqualTo(auth ? 1 : 0);
                await json["route"]!["rules"]!.AsArray().Any(rule => rule?["action"]?.ToString() == "reject"
                    && rule?["inbound"]?.AsArray().Any(tag => tag?.ToString() == "socks3") == true
                    && rule?["network"]?.AsArray().Any(network => network?.ToString() == "udp") == true).Should().BeEqualTo(!udp);
            }
        }
        if (!string.IsNullOrEmpty(export))
        {
            Directory.CreateDirectory(export);
            await File.WriteAllTextAsync(Path.Combine(export, $"{core}-{auth}-{udp}." + (core == ECoreType.mihomo ? "yaml" : "json")), text);
        }
    }
}
