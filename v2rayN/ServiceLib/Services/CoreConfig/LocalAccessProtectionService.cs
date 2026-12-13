using System.Text.Json.Nodes;
using YamlDotNet.RepresentationModel;

namespace ServiceLib.Services.CoreConfig;

public sealed record ManagedInboundAccess(string Tag, string MihomoName, bool AllowLocalAccess);

/// <summary>Builds final, inbound-scoped rules that prevent managed listeners from reaching this host.</summary>
public static class LocalAccessProtectionService
{
    private const string XrayLocalAccessOutboundTag = "v2rayn-local-access-direct";

    public static IReadOnlyList<ManagedInboundAccess> GetManagedInbounds(InItem inbound)
    {
        var result = new List<ManagedInboundAccess>
        {
            new(nameof(EInboundProtocol.socks), "v2rayn-local", inbound.AllowLocalAccess),
        };

        if (MixedInboundConfiguration.Get(inbound) is { Enabled: true } additional)
        {
            result.Add(new(additional.RoutingTag, "v2rayn-mixed", additional.AllowLocalAccess));
        }

        if (inbound.ShadowsocksInbound is { Enabled: true } shadowsocks)
        {
            result.Add(new(InboundRouteTagHelper.ShadowsocksTag, "v2rayn-shadowsocks", shadowsocks.AllowLocalAccess));
        }

        if (inbound.VmessInbound is { Enabled: true } vmess)
        {
            result.Add(new(InboundRouteTagHelper.VmessTag, "v2rayn-vmess", vmess.AllowLocalAccess));
        }

        return result;
    }

    public static IReadOnlyList<string> CollectTargetIpCidrs()
    {
        var cidrs = new SortedSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "127.0.0.0/8",
            "::1/128",
        };

        foreach (var networkInterface in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (networkInterface.OperationalStatus != OperationalStatus.Up)
            {
                continue;
            }

            foreach (var unicastAddress in networkInterface.GetIPProperties().UnicastAddresses)
            {
                var address = unicastAddress.Address;
                if (address.AddressFamily is not (AddressFamily.InterNetwork or AddressFamily.InterNetworkV6))
                {
                    continue;
                }

                if (address.IsIPv4MappedToIPv6)
                {
                    address = address.MapToIPv4();
                }
                else if (address.AddressFamily == AddressFamily.InterNetworkV6)
                {
                    // Scope IDs identify an interface and are not valid in route CIDR fields.
                    address = new IPAddress(address.GetAddressBytes());
                }

                if (IPAddress.IsLoopback(address)
                    || address.Equals(IPAddress.Any)
                    || address.Equals(IPAddress.IPv6Any)
                    || address.IsIPv6Multicast)
                {
                    continue;
                }

                cidrs.Add($"{address}/{(address.AddressFamily == AddressFamily.InterNetwork ? 32 : 128)}");
            }
        }

        return cidrs.ToArray();
    }

    public static string ApplyXray(string content, InItem inbound, Outbounds4Ray? generatedBlockOutbound)
    {
        var root = JsonNode.Parse(content) as JsonObject
                   ?? throw new InvalidOperationException("Generated Xray configuration is not a JSON object.");
        var inboundTags = GetConfiguredTags(root["inbounds"] as JsonArray, "tag");
        var managedInbounds = GetManagedInbounds(inbound)
            .Where(item => inboundTags.Contains(item.Tag))
            .ToArray();
        if (managedInbounds.Length == 0)
        {
            return content;
        }

        var protectedInbounds = managedInbounds.Where(item => !item.AllowLocalAccess).ToArray();
        var allowedInbounds = managedInbounds.Where(item => item.AllowLocalAccess).ToArray();
        var routing = root["routing"] as JsonObject;
        if (routing is null)
        {
            routing = new JsonObject();
            root["routing"] = routing;
        }
        if (!string.IsNullOrWhiteSpace(routing["script"]?.ToString()))
        {
            throw new InvalidOperationException("Xray routing scripts bypass managed inbound local-access rules; remove the script to use these switches.");
        }

        var rules = EnsureArray(routing, "rules", "Xray routing.rules");
        var cidrs = CollectTargetIpCidrs();
        if (protectedInbounds.Length > 0)
        {
            routing["domainStrategy"] = Global.IPOnDemand;
            EnsureXrayBlockOutbound(root, generatedBlockOutbound);

            foreach (var item in protectedInbounds.Reverse())
            {
                var inboundTagsNode = new JsonArray();
                AddJsonString(inboundTagsNode, item.Tag);
                var cidrsNode = new JsonArray();
                foreach (var cidr in cidrs)
                {
                    AddJsonString(cidrsNode, cidr);
                }

                rules.Insert(0, new JsonObject
                {
                    ["type"] = "field",
                    ["inboundTag"] = inboundTagsNode,
                    ["ip"] = cidrsNode,
                    ["outboundTag"] = Global.BlockTag,
                });
            }
        }

        if (allowedInbounds.Length > 0)
        {
            var localAccessOutboundTag = AddXrayLocalAccessOutbound(root, cidrs);
            AddXrayLocalAccessRoutingRules(root, routing, rules,
                allowedInbounds.Select(item => item.Tag).ToArray(), localAccessOutboundTag);
        }

        return JsonUtils.Serialize(root);
    }

    public static string ApplySingbox(string content, InItem inbound)
    {
        var root = JsonNode.Parse(content) as JsonObject
                   ?? throw new InvalidOperationException("Generated sing-box configuration is not a JSON object.");
        var inboundTags = GetConfiguredTags(root["inbounds"] as JsonArray, "tag");
        var protectedInbounds = GetManagedInbounds(inbound)
            .Where(item => !item.AllowLocalAccess && inboundTags.Contains(item.Tag))
            .ToArray();
        if (protectedInbounds.Length == 0)
        {
            return content;
        }

        var route = root["route"] as JsonObject;
        if (route is null)
        {
            route = new JsonObject();
            root["route"] = route;
        }
        var rules = EnsureArray(route, "rules", "sing-box route.rules");
        var cidrs = CollectTargetIpCidrs();
        var additions = new List<JsonObject>();
        foreach (var item in protectedInbounds)
        {
            var inboundTagsNode = new JsonArray();
            AddJsonString(inboundTagsNode, item.Tag);
            additions.Add(new JsonObject
            {
                ["inbound"] = inboundTagsNode,
                ["action"] = "resolve",
            });

            var rejectInboundTags = new JsonArray();
            AddJsonString(rejectInboundTags, item.Tag);
            var cidrsNode = new JsonArray();
            foreach (var cidr in cidrs)
            {
                AddJsonString(cidrsNode, cidr);
            }
            additions.Add(new JsonObject
            {
                ["inbound"] = rejectInboundTags,
                ["ip_cidr"] = cidrsNode,
                ["action"] = "reject",
            });
        }

        for (var index = additions.Count - 1; index >= 0; index--)
        {
            rules.Insert(0, additions[index]);
        }

        return JsonUtils.Serialize(root);
    }

    public static void ApplyMihomo(YamlMappingNode content, InItem inbound)
    {
        var protectedInbounds = GetManagedInbounds(inbound)
            .Where(item => !item.AllowLocalAccess)
            .ToArray();
        if (protectedInbounds.Length == 0)
        {
            return;
        }

        var rulesNode = new YamlScalarNode("rules");
        if (content.Children.TryGetValue(rulesNode, out var existing) && existing is not YamlSequenceNode)
        {
            throw new InvalidOperationException("Mihomo rules must be a sequence to enforce managed inbound protection.");
        }

        var rules = existing as YamlSequenceNode ?? new YamlSequenceNode();
        var cidrs = CollectTargetIpCidrs();
        var newRules = (from item in protectedInbounds
                        from cidr in cidrs
                        select BuildMihomoRule(item.MihomoName, cidr)).ToArray();
        for (var index = newRules.Length - 1; index >= 0; index--)
        {
            rules.Children.Insert(0, new YamlScalarNode(newRules[index]));
        }
        content.Children[rulesNode] = rules;
    }

    private static string BuildMihomoRule(string listenerName, string cidr)
    {
        var ruleType = cidr.Contains(':') ? "IP-CIDR6" : "IP-CIDR";
        return $"AND,((IN-NAME,{listenerName}),({ruleType},{cidr})),REJECT";
    }

    private static HashSet<string> GetConfiguredTags(JsonArray? inbounds, string propertyName) =>
        (inbounds ?? [])
        .OfType<JsonObject>()
        .Select(item => item[propertyName]?.ToString())
        .Where(tag => !string.IsNullOrWhiteSpace(tag))
        .Select(tag => tag!)
        .ToHashSet(StringComparer.Ordinal);

    private static void AddJsonString(JsonArray array, string value) =>
        array.Add(JsonUtils.SerializeToNode(value));

    private static JsonArray EnsureArray(JsonObject owner, string propertyName, string description)
    {
        if (owner[propertyName] is JsonArray array)
        {
            return array;
        }
        if (owner[propertyName] is not null)
        {
            throw new InvalidOperationException($"{description} must be an array to enforce managed inbound protection.");
        }

        var result = new JsonArray();
        owner[propertyName] = result;
        return result;
    }

    private static void EnsureXrayBlockOutbound(JsonObject root, Outbounds4Ray? generatedBlockOutbound)
    {
        if (root["outbounds"] is not JsonArray outbounds)
        {
            throw new InvalidOperationException("Xray outbounds are required to enforce managed inbound protection.");
        }

        var block = outbounds.OfType<JsonObject>()
            .FirstOrDefault(item => item["tag"]?.ToString() == Global.BlockTag);
        if (block is not null && block["protocol"]?.ToString() == "blackhole")
        {
            return;
        }
        if (generatedBlockOutbound is null)
        {
            throw new InvalidOperationException("The generated Xray blackhole outbound is unavailable.");
        }

        var generated = JsonUtils.SerializeToNode(generatedBlockOutbound) as JsonObject
                        ?? throw new InvalidOperationException("The generated Xray blackhole outbound is invalid.");
        if (block is null)
        {
            outbounds.Add(generated);
        }
        else
        {
            outbounds[outbounds.IndexOf(block)] = generated;
        }
    }

    private static string AddXrayLocalAccessOutbound(JsonObject root, IReadOnlyList<string> cidrs)
    {
        if (root["outbounds"] is not JsonArray outbounds)
        {
            throw new InvalidOperationException("Xray outbounds are required to allow managed inbounds to access local IPs.");
        }

        var directOutbound = outbounds.OfType<JsonObject>()
            .FirstOrDefault(item => item["tag"]?.ToString() == Global.DirectTag);
        if (directOutbound is null || directOutbound["protocol"]?.ToString() != "freedom")
        {
            throw new InvalidOperationException("The generated Xray direct outbound must use Freedom to allow managed inbounds to access local IPs.");
        }

        var localAccessTag = GetUniqueXrayTag(root, XrayLocalAccessOutboundTag);
        var localAccessOutbound = directOutbound.DeepClone().AsObject();
        localAccessOutbound["tag"] = localAccessTag;

        var settings = localAccessOutbound["settings"] as JsonObject;
        if (settings is null)
        {
            if (localAccessOutbound["settings"] is not null)
            {
                throw new InvalidOperationException("The generated Xray Freedom settings must be an object to allow local IPs.");
            }

            settings = new JsonObject();
            localAccessOutbound["settings"] = settings;
        }

        var finalRules = EnsureArray(settings, "finalRules", "Xray Freedom settings.finalRules");
        var allowLocalTargets = new JsonArray();
        foreach (var cidr in cidrs)
        {
            AddJsonString(allowLocalTargets, cidr);
        }
        finalRules.Insert(0, new JsonObject
        {
            ["action"] = "allow",
            ["ip"] = allowLocalTargets,
        });

        var streamSettings = localAccessOutbound["streamSettings"] as JsonObject;
        if (streamSettings is null)
        {
            if (localAccessOutbound["streamSettings"] is not null)
            {
                throw new InvalidOperationException("The generated Xray Freedom streamSettings must be an object to resolve local target IPs.");
            }

            streamSettings = new JsonObject();
            localAccessOutbound["streamSettings"] = streamSettings;
        }
        streamSettings["sockopt"] ??= new JsonObject();
        if (streamSettings["sockopt"] is not JsonObject sockopt)
        {
            throw new InvalidOperationException("The generated Xray Freedom streamSettings.sockopt must be an object to resolve local target IPs.");
        }
        sockopt["domainStrategy"] = "UseIP";

        outbounds.Add(localAccessOutbound);
        return localAccessTag;
    }

    private static void AddXrayLocalAccessRoutingRules(JsonObject root, JsonObject routing, JsonArray rules,
        IReadOnlyList<string> allowedInboundTags, string localAccessOutboundTag)
    {
        var localAccessBalancerTags = new Dictionary<string, string>(StringComparer.Ordinal);
        if (root["outbounds"] is not JsonArray outbounds)
        {
            throw new InvalidOperationException("The generated Xray root configuration is unavailable for local-access routing.");
        }
        var outboundTags = GetConfiguredTags(outbounds, "tag");
        outboundTags.Remove(localAccessOutboundTag);
        var balancers = routing["balancers"] as JsonArray;
        if (balancers is null && routing["balancers"] is not null)
        {
            throw new InvalidOperationException("Xray routing.balancers must be an array to allow local IPs through managed inbounds.");
        }

        if (balancers is not null)
        {
            foreach (var balancer in balancers.OfType<JsonObject>().ToArray())
            {
                var originalTag = balancer["tag"]?.ToString();
                if (string.IsNullOrWhiteSpace(originalTag))
                {
                    continue;
                }

                var selector = balancer["selector"] as JsonArray;
                var hasDirectSelector = selector?.OfType<JsonValue>()
                    .Select(item => item.ToString())
                    .Any(item => outboundTags.Any(tag => tag.StartsWith(item, StringComparison.Ordinal)
                                                         && tag == Global.DirectTag)) == true;
                var hasDirectFallback = balancer["fallbackTag"]?.ToString() == Global.DirectTag;
                if (!hasDirectSelector && !hasDirectFallback)
                {
                    continue;
                }

                var clonedBalancer = balancer.DeepClone().AsObject();
                var clonedTag = GetUniqueXrayTag(root, $"{originalTag}-local-access");
                clonedBalancer["tag"] = clonedTag;
                if (selector is not null && hasDirectSelector)
                {
                    clonedBalancer["selector"] = RewriteXrayBalancerSelector(selector, outboundTags, localAccessOutboundTag);
                }
                if (hasDirectFallback)
                {
                    clonedBalancer["fallbackTag"] = localAccessOutboundTag;
                }

                balancers.Add(clonedBalancer);
                localAccessBalancerTags.Add(originalTag, clonedTag);
            }
        }

        for (var index = rules.Count - 1; index >= 0; index--)
        {
            if (rules[index] is not JsonObject originalRule)
            {
                continue;
            }

            JsonObject? localAccessRule = null;
            if (originalRule["outboundTag"]?.ToString() == Global.DirectTag)
            {
                localAccessRule = CreateInboundScopedRule(originalRule, allowedInboundTags);
                if (localAccessRule is not null)
                {
                    localAccessRule["outboundTag"] = localAccessOutboundTag;
                }
            }
            else if (originalRule["balancerTag"]?.ToString() is { } balancerTag
                     && localAccessBalancerTags.TryGetValue(balancerTag, out var localAccessBalancerTag))
            {
                localAccessRule = CreateInboundScopedRule(originalRule, allowedInboundTags);
                if (localAccessRule is not null)
                {
                    localAccessRule["balancerTag"] = localAccessBalancerTag;
                }
            }

            if (localAccessRule is not null)
            {
                rules.Insert(index, localAccessRule);
            }
        }
    }

    private static JsonArray RewriteXrayBalancerSelector(JsonArray selector, IReadOnlySet<string> outboundTags,
        string localAccessOutboundTag)
    {
        var rewritten = new JsonArray();
        var values = new HashSet<string>(StringComparer.Ordinal);
        foreach (var selectorValue in selector.OfType<JsonValue>())
        {
            var prefix = selectorValue.ToString();
            var matchedTags = outboundTags.Where(tag => tag.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
            if (matchedTags.Length == 0)
            {
                if (values.Add(prefix))
                {
                    AddJsonString(rewritten, prefix);
                }
                continue;
            }

            foreach (var tag in matchedTags)
            {
                var rewrittenTag = tag == Global.DirectTag ? localAccessOutboundTag : tag;
                if (values.Add(rewrittenTag))
                {
                    AddJsonString(rewritten, rewrittenTag);
                }
            }
        }

        return rewritten;
    }

    private static JsonObject? CreateInboundScopedRule(JsonObject originalRule, IReadOnlyList<string> allowedInboundTags)
    {
        var originalInboundTags = originalRule["inboundTag"] as JsonArray;
        if (originalRule["inboundTag"] is not null && originalInboundTags is null)
        {
            throw new InvalidOperationException("Xray routing rule inboundTag must be an array to scope local-access routing.");
        }

        var inboundTags = originalInboundTags is null
            ? allowedInboundTags.ToArray()
            : allowedInboundTags.Where(tag => originalInboundTags.Any(item => item?.ToString() == tag)).ToArray();
        if (inboundTags.Length == 0)
        {
            return null;
        }

        var clonedRule = originalRule.DeepClone().AsObject();
        var inboundTagsNode = new JsonArray();
        foreach (var inboundTag in inboundTags)
        {
            AddJsonString(inboundTagsNode, inboundTag);
        }
        clonedRule["inboundTag"] = inboundTagsNode;
        return clonedRule;
    }

    private static string GetUniqueXrayTag(JsonObject root, string baseTag)
    {
        var usedTags = GetConfiguredTags(root["outbounds"] as JsonArray, "tag");
        if (root["routing"]?["balancers"] is JsonArray balancers)
        {
            usedTags.UnionWith(GetConfiguredTags(balancers, "tag"));
        }

        var candidate = baseTag;
        for (var suffix = 1; usedTags.Contains(candidate); suffix++)
        {
            candidate = $"{baseTag}-{suffix}";
        }
        return candidate;
    }
}
