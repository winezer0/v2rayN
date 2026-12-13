using YamlDotNet.RepresentationModel;

namespace ServiceLib.Services.CoreConfig;

/// <summary>Owns only v2rayN-managed listeners; subscription routing and other listeners remain intact.</summary>
public static class MihomoInboundService
{
    private static readonly string[] ManagedNames =
        ["v2rayn-local", "v2rayn-local-secondary", "v2rayn-lan", "v2rayn-mixed", "v2rayn-shadowsocks", "v2rayn-vmess"];

    public static void Apply(YamlMappingNode content, InItem inbound)
    {
        var key = new YamlScalarNode("listeners");
        if (content.Children.TryGetValue(key, out var existing) && existing is not YamlSequenceNode)
        {
            throw new InvalidOperationException("Mihomo listeners must be a sequence.");
        }
        var listeners = existing as YamlSequenceNode ?? new YamlSequenceNode();
        foreach (var item in listeners.Children.OfType<YamlMappingNode>().ToArray())
        {
            if (item.Children.TryGetValue(new YamlScalarNode("name"), out var name)
                && ManagedNames.Contains(name.ToString()))
            {
                listeners.Children.Remove(item);
            }
        }

        // Explicit listeners allow independent bind addresses, UDP and LAN authentication.
        content.Children[new YamlScalarNode("mixed-port")] = new YamlScalarNode("0");
        var additional = MixedInboundConfiguration.Get(inbound);
        var localAuth = inbound.LocalMixedAuthentication;
        AddMixed("v2rayn-local", inbound.LocalPort, MixedInboundConfiguration.LocalAddress(inbound),
            inbound.UdpEnabled, localAuth.Enabled, localAuth.User, localAuth.Password);
        if (additional is { Enabled: true })
        {
            AddMixed("v2rayn-mixed", additional.Port, additional.AllowLANConn ? "0.0.0.0" : Global.Loopback,
                additional.UdpEnabled, true, additional.User, additional.Password, true);
        }
        if (inbound.ShadowsocksInbound is { Enabled: true } ss)
        {
            if (!ShadowsocksInboundSupport.Supports(ECoreType.mihomo, ss.Method)
                || !ShadowsocksInboundSupport.IsPasswordValid(ss.Method, ss.Password))
            {
                throw new InvalidOperationException("Invalid managed Shadowsocks inbound settings.");
            }
            Add(new YamlMappingNode
            {
                { "name", "v2rayn-shadowsocks" },
                { "type", "shadowsocks" },
                { "listen", ss.AllowLANConn ? "0.0.0.0" : Global.Loopback },
                { "port", ss.Port.ToString() },
                { "cipher", ss.Method },
                { "password", ss.Password },
                { "udp", ss.UdpEnabled ? "true" : "false" },
            }, ss.Port);
        }
        if (inbound.VmessInbound is { Enabled: true } vmess)
        {
            if (!VmessInboundSupport.Supports(ECoreType.mihomo)
                || vmess.Port is <= 0 or > 65535
                || !VmessInboundSupport.IsValidClientId(vmess.ClientId))
            {
                throw new InvalidOperationException("Invalid managed VMess inbound settings.");
            }
            var users = new YamlSequenceNode
            {
                new YamlMappingNode
                {
                    { "username", "v2rayN" },
                    { "uuid", vmess.ClientId },
                    { "alterId", "0" },
                },
            };
            Add(new YamlMappingNode
            {
                { "name", "v2rayn-vmess" },
                { "type", "vmess" },
                { "listen", vmess.AllowLANConn ? "0.0.0.0" : Global.Loopback },
                { "port", vmess.Port.ToString() },
                { "users", users },
                { "udp", "true" },
            }, vmess.Port);
        }
        content.Children[key] = listeners;

        void AddMixed(string name, int port, string address, bool udp, bool authenticate, string user, string password, bool explicitAuthentication = false)
        {
            var users = new YamlSequenceNode();
            if (authenticate && !string.IsNullOrEmpty(user) && !string.IsNullOrEmpty(password))
            {
                users.Add(new YamlMappingNode { { "username", user }, { "password", password } });
            }
            var listener = new YamlMappingNode
            {
                { "name", name }, { "type", "mixed" }, { "listen", address },
                { "port", port.ToString() }, { "udp", udp ? "true" : "false" },
            };
            // Base listener inherits subscription authentication; the extra listener owns its authentication setting.
            if (users.Children.Count > 0 || explicitAuthentication)
            {
                listener.Add("users", users);
            }
            Add(listener, port);
        }

        void Add(YamlMappingNode listener, int port)
        {
            if (port is <= 0 or > 65535)
            {
                throw new InvalidOperationException("Invalid managed inbound port.");
            }
            foreach (var field in new[] { "port", "socks-port", "mixed-port", "redir-port", "tproxy-port" })
            {
                if (content.Children.TryGetValue(new YamlScalarNode(field), out var value) && ContainsPort(value, port))
                {
                    throw new InvalidOperationException($"Managed inbound port {port} conflicts with Mihomo {field}.");
                }
            }
            if (listeners.Children.OfType<YamlMappingNode>().Any(item =>
                item.Children.TryGetValue(new YamlScalarNode("port"), out var value) && ContainsPort(value, port)))
            {
                throw new InvalidOperationException($"Managed inbound port {port} conflicts with a Mihomo listener.");
            }
            listeners.Add(listener);
        }
    }

    private static bool ContainsPort(YamlNode value, int port)
    {
        foreach (var part in value.ToString().Split(','))
        {
            var range = part.Trim().Split('-');
            if (range.Length == 1 && int.TryParse(range[0], out var single) && single == port)
            {
                return true;
            }
            if (range.Length == 2 && int.TryParse(range[0], out var first)
                && int.TryParse(range[1], out var last) && port >= first && port <= last)
            {
                return true;
            }
        }
        return false;
    }
}
