using YamlDotNet.RepresentationModel;

namespace ServiceLib.Tests.CoreConfig;

[NotInParallel]
public class LocalAccessProtectionMatrixTests
{
    private const string LoopbackV4Host = "local-access-loopback.test";
    private const string LoopbackV6Host = "local-access-loopback-v6.test";
    private const string InterfaceV4Host = "local-access-interface.test";
    private const string UserInboundTag = "user-test-inbound";
    private const string XrayLocalAccessOutboundTag = "v2rayn-local-access-direct";
    private const int MainPort = 33880;
    private const int AdditionalPort = 33890;
    private const int ShadowsocksPort = 33891;
    private const int UserInboundPort = 33892;

    [Test]
    [Arguments(ECoreType.Xray, 0)]
    [Arguments(ECoreType.Xray, 1)]
    [Arguments(ECoreType.Xray, 2)]
    [Arguments(ECoreType.Xray, 3)]
    [Arguments(ECoreType.Xray, 4)]
    [Arguments(ECoreType.Xray, 5)]
    [Arguments(ECoreType.Xray, 6)]
    [Arguments(ECoreType.Xray, 7)]
    [Arguments(ECoreType.sing_box, 0)]
    [Arguments(ECoreType.sing_box, 1)]
    [Arguments(ECoreType.sing_box, 2)]
    [Arguments(ECoreType.sing_box, 3)]
    [Arguments(ECoreType.sing_box, 4)]
    [Arguments(ECoreType.sing_box, 5)]
    [Arguments(ECoreType.sing_box, 6)]
    [Arguments(ECoreType.sing_box, 7)]
    [Arguments(ECoreType.mihomo, 0)]
    [Arguments(ECoreType.mihomo, 1)]
    [Arguments(ECoreType.mihomo, 2)]
    [Arguments(ECoreType.mihomo, 3)]
    [Arguments(ECoreType.mihomo, 4)]
    [Arguments(ECoreType.mihomo, 5)]
    [Arguments(ECoreType.mihomo, 6)]
    [Arguments(ECoreType.mihomo, 7)]
    public async Task GeneratedRulesMatchOnlyClosedManagedInbounds(ECoreType core, int accessMask)
    {
        var interfaceAddress = FindActiveInterfaceIPv4();
        var interfaceIPv6Address = FindActiveInterfaceIPv6();
        var inbound = CreateManagedInbound(accessMask);
        var config = CoreConfigTestFactory.CreateConfig(core);
        config.Inbound[0] = inbound;
        config.SimpleDNSItem.Hosts = string.Join(Environment.NewLine,
        [
            $"{LoopbackV4Host} 127.0.0.1",
            $"{LoopbackV6Host} ::1",
            $"{InterfaceV4Host} {interfaceAddress}",
        ]);
        // The synthetic .test names exist only in the core DNS hosts table; ask Xray freedom
        // to use those core-resolved addresses for direct outbound connections as well.
        config.SimpleDNSItem.Strategy4Freedom = "UseIP";
        config.TunModeItem.EnableTun = false;
        CoreConfigTestFactory.BindAppManagerConfig(config);

        var managed = LocalAccessProtectionService.GetManagedInbounds(inbound);
        var expectedProtected = managed.Where(item => !item.AllowLocalAccess).ToArray();
        var targetCidrs = LocalAccessProtectionService.CollectTargetIpCidrs();
        await targetCidrs.Should().Contain("127.0.0.0/8");
        await targetCidrs.Should().Contain("::1/128");
        await targetCidrs.Should().Contain($"{interfaceAddress}/32");
        if (interfaceIPv6Address is not null)
        {
            var normalizedIPv6 = new IPAddress(interfaceIPv6Address.GetAddressBytes());
            await targetCidrs.Should().Contain($"{normalizedIPv6}/128");
        }
        await targetCidrs.Any(cidr => cidr is "10.0.0.0/8" or "172.16.0.0/12" or "192.168.0.0/16")
            .Should().BeFalse();
        await targetCidrs.Any(cidr => cidr is "fc00::/7" or "fe80::/10")
            .Should().BeFalse();

        string text;
        if (core == ECoreType.mihomo)
        {
            var content = CreateMihomoConfig(interfaceAddress, targetCidrs);
            MihomoInboundService.Apply(content, inbound);
            LocalAccessProtectionService.ApplyMihomo(content, inbound);
            AssertMihomoRules(content, managed, expectedProtected, targetCidrs);
            text = SerializeYaml(content);
        }
        else
        {
            var node = CoreConfigTestFactory.CreateVmessNode(core);
            var context = CoreConfigTestFactory.CreateContext(config, node, core) with
            {
                RoutingItem = new RoutingItem
                {
                    Id = "local-access-matrix",
                    Remarks = "Local access protection matrix",
                    DomainStrategy = Global.AsIs,
                    DomainStrategy4Singbox = string.Empty,
                    RuleSet = JsonUtils.Serialize(CreateDirectRules(targetCidrs)),
                },
            };
            config.RoutingBasicItem.DomainStrategy = Global.AsIs;
            var generated = core == ECoreType.Xray
                ? new CoreConfigV2rayService(context).GenerateClientConfigContent()
                : new CoreConfigSingboxService(context).GenerateClientConfigContent();
            await generated.Success.Should().BeTrue();

            var root = JsonNode.Parse(generated.Data!.ToString())!.AsObject();
            AddUnmanagedInbound(root, core);
            if (core == ECoreType.Xray)
            {
                AssertXrayRules(root, expectedProtected, managed.Where(item => item.AllowLocalAccess).ToArray(), targetCidrs);
            }
            else
            {
                AssertSingboxRules(root, expectedProtected, targetCidrs);
            }
            text = JsonUtils.Serialize(root);
        }

        await ExportFixtureIfRequested(core, accessMask, text, interfaceAddress);
    }

    [Test]
    public void XrayDirectAndBalancerRoutesAreScopedToAllowedManagedInbounds()
    {
        var content = new JsonObject
        {
            ["inbounds"] = new JsonArray(
                new JsonObject { ["tag"] = nameof(EInboundProtocol.socks) },
                new JsonObject { ["tag"] = "socks3" },
                new JsonObject { ["tag"] = InboundRouteTagHelper.ShadowsocksTag },
                new JsonObject { ["tag"] = UserInboundTag }),
            ["outbounds"] = new JsonArray(
                new JsonObject
                {
                    ["tag"] = Global.DirectTag,
                    ["protocol"] = "freedom",
                    ["settings"] = new JsonObject(),
                },
                new JsonObject { ["tag"] = "proxy", ["protocol"] = "blackhole" },
                new JsonObject { ["tag"] = Global.BlockTag, ["protocol"] = "blackhole" }),
            ["routing"] = new JsonObject
            {
                ["rules"] = new JsonArray(
                    new JsonObject { ["balancerTag"] = "balance", ["domain"] = new JsonArray("full:local.test") },
                    new JsonObject { ["outboundTag"] = Global.DirectTag, ["port"] = "80" }),
                ["balancers"] = new JsonArray(new JsonObject
                {
                    ["tag"] = "balance",
                    ["selector"] = new JsonArray(Global.DirectTag, "proxy"),
                    ["fallbackTag"] = Global.DirectTag,
                    ["strategy"] = new JsonObject { ["type"] = "roundRobin" },
                }),
            },
        };

        var result = JsonNode.Parse(LocalAccessProtectionService.ApplyXray(
            JsonUtils.Serialize(content), CreateManagedInbound(1), null))!.AsObject();
        var outbounds = result["outbounds"]!.AsArray().OfType<JsonObject>().ToArray();
        var localOutbound = outbounds.Single(item => item["tag"]?.ToString().StartsWith(XrayLocalAccessOutboundTag, StringComparison.Ordinal) == true);
        var localOutboundTag = localOutbound["tag"]!.GetValue<string>();
        var finalRules = localOutbound["settings"]!["finalRules"]!.AsArray();
        Require(finalRules[0]!["action"]!.GetValue<string>() == "allow",
            "Xray local-access Freedom outbound is missing the leading allow rule.");
        Require(finalRules[0]!["ip"]!.AsArray().Count > 2,
            "Xray local-access Freedom outbound does not include the host IP ranges.");

        var routing = result["routing"]!.AsObject();
        var rules = routing["rules"]!.AsArray().OfType<JsonObject>().ToArray();
        var directClone = rules.Single(rule => rule["outboundTag"]?.ToString() == localOutboundTag);
        Require(directClone["inboundTag"]!.AsArray().Select(tag => tag!.GetValue<string>()).SequenceEqual([nameof(EInboundProtocol.socks)]),
            "Xray direct route clone is not scoped to only the allowed managed inbound.");

        var clonedBalancer = routing["balancers"]!.AsArray().OfType<JsonObject>()
            .Single(item => item["tag"]?.ToString() == "balance-local-access");
        Require(clonedBalancer["selector"]!.AsArray().Select(tag => tag!.GetValue<string>())
                .SequenceEqual([localOutboundTag, "proxy"]),
            "Xray local-access balancer did not replace only the direct outbound.");
        Require(clonedBalancer["fallbackTag"]?.ToString() == localOutboundTag,
            "Xray local-access balancer fallback does not use the scoped Freedom outbound.");
        var balancerClone = rules.Single(rule => rule["balancerTag"]?.ToString() == "balance-local-access");
        Require(balancerClone["inboundTag"]!.AsArray().Select(tag => tag!.GetValue<string>()).SequenceEqual([nameof(EInboundProtocol.socks)]),
            "Xray balancer route clone is not scoped to only the allowed managed inbound.");
        Require(!rules.Where(rule => rule["outboundTag"]?.ToString() == localOutboundTag
                                     || rule["balancerTag"]?.ToString() == "balance-local-access")
                .Any(rule => rule["inboundTag"]!.AsArray().Any(tag => tag?.ToString() == UserInboundTag)),
            "Xray local-access route clone includes an unmanaged inbound.");
    }

    private static InItem CreateManagedInbound(int accessMask) => new()
    {
        Protocol = nameof(EInboundProtocol.socks),
        LocalPort = MainPort,
        AllowLANConn = false,
        AllowLocalAccess = (accessMask & 1) != 0,
        UdpEnabled = false,
        SniffingEnabled = false,
        RouteOnly = false,
        DestOverride = [],
        AdditionalMixedInbound = new AdditionalMixedInboundItem
        {
            Enabled = true,
            Port = AdditionalPort,
            AllowLANConn = true,
            AllowLocalAccess = (accessMask & 2) != 0,
            UdpEnabled = false,
            AuthenticationEnabled = false,
            RoutingTag = "socks3",
        },
        ShadowsocksInbound = new ShadowsocksInboundItem
        {
            Enabled = true,
            Port = ShadowsocksPort,
            AllowLANConn = false,
            AllowLocalAccess = (accessMask & 4) != 0,
            UdpEnabled = false,
            Method = "aes-256-gcm",
            Password = "test-password",
        },
    };

    private static List<RulesItem> CreateDirectRules(IReadOnlyList<string> targetCidrs) =>
    [
        new()
        {
            Enabled = true,
            RuleType = ERuleType.Routing,
            Ip = targetCidrs.ToList(),
            OutboundTag = Global.DirectTag,
        },
        new()
        {
            Enabled = true,
            RuleType = ERuleType.Routing,
            Domain = [$"full:{LoopbackV4Host}", $"full:{LoopbackV6Host}", $"full:{InterfaceV4Host}"],
            OutboundTag = Global.DirectTag,
        },
    ];

    private static YamlMappingNode CreateMihomoConfig(IPAddress interfaceAddress, IReadOnlyList<string> targetCidrs)
    {
        var content = YamlUtils.FromYaml($"""
            mode: rule
            dns:
              enable: true
              ipv6: true
              enhanced-mode: redir-host
              nameserver:
                - 127.0.0.1:9
            rules:
              - MATCH,DIRECT
            """)!;
        var hosts = new YamlMappingNode
        {
            { LoopbackV4Host, "127.0.0.1" },
            { LoopbackV6Host, "::1" },
            { InterfaceV4Host, interfaceAddress.ToString() },
        };
        content.Children[new YamlScalarNode("hosts")] = hosts;
        var userRules = new YamlSequenceNode();
        foreach (var cidr in targetCidrs)
        {
            userRules.Add(new YamlScalarNode($"{(cidr.Contains(':') ? "IP-CIDR6" : "IP-CIDR")},{cidr},DIRECT"));
        }
        userRules.Add(new YamlScalarNode($"DOMAIN,{LoopbackV4Host},DIRECT"));
        userRules.Add(new YamlScalarNode($"DOMAIN,{LoopbackV6Host},DIRECT"));
        userRules.Add(new YamlScalarNode($"DOMAIN,{InterfaceV4Host},DIRECT"));
        userRules.Add(new YamlScalarNode("MATCH,DIRECT"));
        content.Children[new YamlScalarNode("rules")] = userRules;

        var userListener = new YamlMappingNode
        {
            { "name", "user-test-listener" },
            { "type", "mixed" },
            { "listen", "127.0.0.1" },
            { "port", UserInboundPort.ToString() },
            { "udp", "false" },
        };
        content.Children[new YamlScalarNode("listeners")] = new YamlSequenceNode(userListener);
        return content;
    }

    private static void AssertXrayRules(JsonObject root, IReadOnlyList<ManagedInboundAccess> protectedInbounds,
        IReadOnlyList<ManagedInboundAccess> allowedInbounds, IReadOnlyList<string> targetCidrs)
    {
        if (protectedInbounds.Count > 0)
        {
            Require(root["routing"]!["domainStrategy"]?.ToString() == Global.IPOnDemand,
                "Xray did not enable IP-on-demand matching for resolved local target domains.");
        }

        var rules = root["routing"]!["rules"]!.AsArray();
        for (var index = 0; index < protectedInbounds.Count; index++)
        {
            var rule = rules[index]!.AsObject();
            Require(rule["outboundTag"]!.GetValue<string>() == Global.BlockTag,
                $"Xray protection rule {index} does not block.");
            Require(rule["inboundTag"]!.AsArray().Select(tag => tag!.GetValue<string>())
                    .SequenceEqual([protectedInbounds[index].Tag]),
                $"Xray protection rule {index} has the wrong inbound scope.");
            Require(rule["ip"]!.AsArray().Select(cidr => cidr!.GetValue<string>()).SequenceEqual(targetCidrs),
                $"Xray protection rule {index} has incomplete target IPs.");
        }
        var protectionRules = rules.OfType<JsonObject>()
            .Where(rule => rule["outboundTag"]?.ToString() == Global.BlockTag && rule["ip"] is JsonArray)
            .ToArray();
        Require(protectionRules.Length == protectedInbounds.Count, "Xray generated unexpected protection rules.");
        Require(protectionRules.All(rule => rule["inboundTag"]!.AsArray().All(tag => tag?.ToString() != UserInboundTag)),
            "Xray protection unexpectedly includes the unmanaged inbound.");

        var directRules = rules.OfType<JsonObject>()
            .Where(rule => rule["outboundTag"]?.ToString() == Global.DirectTag)
            .ToArray();
        Require(directRules.Length > 0, "Xray user DIRECT rules are missing.");
        Require(rules.Skip(protectedInbounds.Count).OfType<JsonObject>()
            .Any(rule => rule["outboundTag"]?.ToString() == Global.DirectTag && rule["domain"] is JsonArray),
            "Xray original user DIRECT rules are missing after protection rules.");

        var localAccessOutbounds = root["outbounds"]!.AsArray().OfType<JsonObject>()
            .Where(item => item["tag"]?.ToString().StartsWith(XrayLocalAccessOutboundTag, StringComparison.Ordinal) == true)
            .ToArray();
        if (allowedInbounds.Count == 0)
        {
            Require(localAccessOutbounds.Length == 0, "Xray created a local-access outbound although all managed inbounds are protected.");
            return;
        }

        Require(localAccessOutbounds.Length == 1, "Xray must create exactly one scoped local-access Freedom outbound.");
        var localAccessOutbound = localAccessOutbounds[0];
        Require(localAccessOutbound["protocol"]?.ToString() == "freedom",
            "Xray local-access outbound must clone the Freedom direct outbound.");
        var localAccessTag = localAccessOutbound["tag"]!.GetValue<string>();
        var finalRules = localAccessOutbound["settings"]!["finalRules"]!.AsArray();
        Require(finalRules[0]!["action"]?.ToString() == "allow"
                && finalRules[0]!["ip"]!.AsArray().Select(cidr => cidr!.GetValue<string>()).SequenceEqual(targetCidrs),
            "Xray local-access Freedom outbound does not explicitly allow only the host IP ranges.");
        Require(localAccessOutbound["streamSettings"]!["sockopt"]!["domainStrategy"]?.ToString() == "UseIP",
            "Xray local-access Freedom outbound does not resolve domain targets to IPs.");

        var allowedTags = allowedInbounds.Select(item => item.Tag).ToArray();
        var cloneCandidates = directRules
            .Select(rule => new
            {
                Rule = rule,
                InboundTags = rule["inboundTag"] is JsonArray routeTags
                    ? allowedTags.Where(tag => routeTags.Any(routeTag => routeTag?.ToString() == tag)).ToArray()
                    : allowedTags,
            })
            .Where(candidate => candidate.InboundTags.Length > 0)
            .ToArray();
        var clonedRoutes = rules.OfType<JsonObject>()
            .Where(rule => rule["outboundTag"]?.ToString() == localAccessTag)
            .ToArray();
        Require(clonedRoutes.Length == cloneCandidates.Length,
            $"Xray cloned {clonedRoutes.Length} direct routes for {cloneCandidates.Length} routes that can match allowed managed inbounds.");
        for (var index = 0; index < clonedRoutes.Length; index++)
        {
            Require(clonedRoutes[index]["inboundTag"]!.AsArray().Select(tag => tag!.GetValue<string>())
                    .SequenceEqual(cloneCandidates[index].InboundTags),
                $"Xray direct route clone {index} has an unexpected inbound scope.");
            Require(rules.IndexOf(clonedRoutes[index]) < rules.IndexOf(cloneCandidates[index].Rule),
                $"Xray direct route clone {index} does not precede the original DIRECT rule.");
        }
        Require(clonedRoutes.All(rule => rule["inboundTag"]!.AsArray().All(tag => tag?.ToString() != UserInboundTag)),
            "Xray local-access route clone includes an unmanaged inbound.");
    }

    private static void AssertSingboxRules(JsonObject root, IReadOnlyList<ManagedInboundAccess> protectedInbounds,
        IReadOnlyList<string> targetCidrs)
    {
        var rules = root["route"]!["rules"]!.AsArray();
        for (var index = 0; index < protectedInbounds.Count; index++)
        {
            var resolve = rules[index * 2]!.AsObject();
            var reject = rules[index * 2 + 1]!.AsObject();
            Require(resolve["action"]!.GetValue<string>() == "resolve"
                    && resolve["inbound"]!.AsArray().Select(tag => tag!.GetValue<string>())
                        .SequenceEqual([protectedInbounds[index].Tag]),
                $"sing-box resolve rule {index} has the wrong inbound scope.");
            Require(reject["action"]!.GetValue<string>() == "reject"
                    && reject["inbound"]!.AsArray().Select(tag => tag!.GetValue<string>())
                        .SequenceEqual([protectedInbounds[index].Tag]),
                $"sing-box reject rule {index} has the wrong inbound scope.");
            Require(reject["ip_cidr"]!.AsArray().Select(cidr => cidr!.GetValue<string>()).SequenceEqual(targetCidrs),
                $"sing-box reject rule {index} has incomplete target IPs.");
        }
        var rejectRules = rules.OfType<JsonObject>()
            .Where(rule => rule["action"]?.ToString() == "reject"
                           && rule["ip_cidr"] is JsonArray
                           && rule["inbound"] is JsonArray)
            .ToArray();
        Require(rejectRules.Length == protectedInbounds.Count, "sing-box generated unexpected reject rules.");
        Require(rejectRules.All(rule => rule["inbound"]!.AsArray().All(tag => tag?.ToString() != UserInboundTag)),
            "sing-box protection unexpectedly includes the unmanaged inbound.");
        Require(rules.Skip(protectedInbounds.Count * 2).OfType<JsonObject>()
            .Any(rule => rule["outbound"]?.ToString() == Global.DirectTag && rule["domain"] is JsonArray)
            , $"sing-box user DIRECT rules are missing or precede protection. Rules: {DescribeRules(rules)}");
    }

    private static void AssertMihomoRules(YamlMappingNode content, IReadOnlyList<ManagedInboundAccess> managed,
        IReadOnlyList<ManagedInboundAccess> protectedInbounds, IReadOnlyList<string> targetCidrs)
    {
        var rules = ((YamlSequenceNode)content["rules"]).Children.Select(rule => rule.ToString()).ToArray();
        var expected = (from item in protectedInbounds
                        from cidr in targetCidrs
                        select $"AND,((IN-NAME,{item.MihomoName}),({(cidr.Contains(':') ? "IP-CIDR6" : "IP-CIDR")},{cidr})),REJECT")
            .ToArray();
        Require(rules.Take(expected.Length).SequenceEqual(expected), "Mihomo protection rules are incomplete or out of order.");
        Require(rules.Skip(expected.Length).First().StartsWith("IP-CIDR", StringComparison.Ordinal),
            "Mihomo protection rules do not precede subscription rules.");
        Require(rules.Skip(expected.Length).Any(rule => rule.StartsWith("DOMAIN,", StringComparison.Ordinal)),
            "Mihomo user domain rules are missing.");
        Require(!rules.Any(rule => rule.Contains("IN-NAME,user-test-listener", StringComparison.Ordinal)),
            "Mihomo protection unexpectedly includes the unmanaged inbound.");
        var presentManagedNames = managed.Select(item => item.MihomoName).ToHashSet(StringComparer.Ordinal);
        Require(rules.Take(expected.Length).All(rule => presentManagedNames.Any(name => rule.Contains($"IN-NAME,{name}", StringComparison.Ordinal))),
            "Mihomo protection includes an unmanaged listener name.");
    }

    private static void AddUnmanagedInbound(JsonObject root, ECoreType core)
    {
        var inbounds = root["inbounds"]!.AsArray();
        var inbound = core == ECoreType.Xray
            ? new JsonObject
            {
                ["tag"] = UserInboundTag,
                ["listen"] = "127.0.0.1",
                ["port"] = UserInboundPort,
                ["protocol"] = "socks",
                ["settings"] = new JsonObject { ["auth"] = "noauth", ["udp"] = false },
            }
            : new JsonObject
            {
                ["type"] = "socks",
                ["tag"] = UserInboundTag,
                ["listen"] = "127.0.0.1",
                ["listen_port"] = UserInboundPort,
            };
        inbounds.Add((JsonNode?)inbound);
    }

    private static IPAddress FindActiveInterfaceIPv4() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(networkInterface => networkInterface.OperationalStatus == OperationalStatus.Up)
            .SelectMany(networkInterface => networkInterface.GetIPProperties().UnicastAddresses)
            .Select(unicast => unicast.Address)
            .First(address => address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address));

    private static IPAddress? FindActiveInterfaceIPv6() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(networkInterface => networkInterface.OperationalStatus == OperationalStatus.Up)
            .SelectMany(networkInterface => networkInterface.GetIPProperties().UnicastAddresses)
            .Select(unicast => unicast.Address)
            .FirstOrDefault(address => address.AddressFamily == AddressFamily.InterNetworkV6
                                       && !address.IsIPv4MappedToIPv6
                                       && !IPAddress.IsLoopback(address)
                                       && !address.Equals(IPAddress.IPv6Any)
                                       && !address.IsIPv6Multicast);

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static string SerializeYaml(YamlMappingNode content)
    {
        var stream = new YamlStream(new YamlDocument(content));
        using var writer = new StringWriter();
        stream.Save(writer, false);
        return writer.ToString();
    }

    private static async Task ExportFixtureIfRequested(ECoreType core, int accessMask, string text, IPAddress interfaceAddress)
    {
        var directory = Environment.GetEnvironmentVariable("V2RAYN_LOCAL_ACCESS_TEST_FIXTURES");
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

        Directory.CreateDirectory(directory);
        var stem = $"{core}-flags-{accessMask}";
        var extension = core == ECoreType.mihomo ? "yaml" : "json";
        await File.WriteAllTextAsync(Path.Combine(directory, $"{stem}.{extension}"), text);
        var metadata = $"{{\"core\":\"{core}\",\"accessMask\":{accessMask},"
                        + $"\"mainAllowLocalAccess\":{((accessMask & 1) != 0).ToString().ToLowerInvariant()},"
                        + $"\"additionalAllowLocalAccess\":{((accessMask & 2) != 0).ToString().ToLowerInvariant()},"
                        + $"\"shadowsocksAllowLocalAccess\":{((accessMask & 4) != 0).ToString().ToLowerInvariant()},"
                        + $"\"interfaceIPv4\":\"{interfaceAddress}\"}}";
        await File.WriteAllTextAsync(Path.Combine(directory, $"{stem}.meta.json"),
            metadata);
    }

    private static string DescribeRules(JsonArray rules) => string.Join(" | ", rules.OfType<JsonObject>()
        .Select(rule => string.Join(",", rule.Select(property => $"{property.Key}={property.Value}"))));
}
