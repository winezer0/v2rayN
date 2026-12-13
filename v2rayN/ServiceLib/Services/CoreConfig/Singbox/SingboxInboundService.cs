namespace ServiceLib.Services.CoreConfig;

public partial class CoreConfigSingboxService
{
    private void GenInbounds()
    {
        try
        {
            var listenPort = AppManager.Instance.GetLocalPort(EInboundProtocol.socks);
            var isUsingLocalMixedPort = _node.Address == Global.Loopback && _node.Port == listenPort;
            _coreConfig.inbounds = [];

            if (!context.IsTunEnabled || !isUsingLocalMixedPort)
            {
                var inbound = new Inbound4Sbox()
                {
                    type = nameof(EInboundProtocol.mixed),
                    tag = nameof(EInboundProtocol.socks),
                    listen = Global.Loopback,
                };
                _coreConfig.inbounds.Add(inbound);

                var inboundConf = _config.Inbound.First();
                inbound.listen_port = listenPort;

                var additional = MixedInboundConfiguration.Get(inboundConf);
                inbound.listen = MixedInboundConfiguration.LocalAddress(inboundConf);
                if (inboundConf.LocalMixedAuthentication is { Enabled: true } localAuth)
                    inbound.users = [new() { username = localAuth.User, password = localAuth.Password }];
                if (additional is { Enabled: true })
                {
                    var extra = BuildInbound(inbound, EInboundProtocol.socks, true);
                    extra.tag = additional.RoutingTag;
                    extra.listen_port = additional.Port;
                    extra.listen = additional.AllowLANConn ? "0.0.0.0" : Global.Loopback;
                    extra.users = [new() { username = additional.User, password = additional.Password }];
                    _coreConfig.inbounds.Add(extra);
                }

                AddShadowsocksInbound(inboundConf);
                AddVmessInbound(inboundConf);
            }

            if (context.IsTunEnabled)
            {
                if (_config.TunModeItem.Mtu <= 0)
                {
                    _config.TunModeItem.Mtu = Global.TunMtus.First();
                }
                if (_config.TunModeItem.Stack.IsNullOrEmpty())
                {
                    _config.TunModeItem.Stack = Global.TunStacks.First();
                }

                var tunInbound = JsonUtils.Deserialize<Inbound4Sbox>(EmbedUtils.GetEmbedText(Global.TunSingboxInboundFileName)) ?? new Inbound4Sbox { };
                tunInbound.interface_name = context.IsMacOS ? null : "singbox_tun";
                tunInbound.mtu = _config.TunModeItem.Mtu;
                tunInbound.auto_route = _config.TunModeItem.AutoRoute;
                tunInbound.strict_route = _config.TunModeItem.StrictRoute;
                tunInbound.stack = _config.TunModeItem.Stack;
                tunInbound.dns_mode = _config.TunModeItem.DnsMode == Global.TunDnsModeDefault
                    ? null
                    : _config.TunModeItem.DnsMode.NullIfEmpty();

                var address = _config.TunModeItem.IPv4Address.NullIfEmpty() ?? Global.TunIPv4Address.First();
                tunInbound.address = [address];
                if (_config.TunModeItem.EnableIPv6Address == true)
                {
                    var address6 = _config.TunModeItem.IPv6Address.NullIfEmpty() ?? Global.TunIPv6Address.First();
                    tunInbound.address.Add(address6);
                }
                tunInbound.route_exclude_address = _config.TunModeItem.RouteExcludeAddress;

                _coreConfig.inbounds.Add(tunInbound);
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
        }
    }

    private void AddShadowsocksInbound(InItem inboundConf)
    {
        var shadowsocks = inboundConf.ShadowsocksInbound;
        if (shadowsocks?.Enabled != true)
        {
            return;
        }

        _coreConfig.inbounds.Add(new Inbound4Sbox
        {
            type = InboundRouteTagHelper.ShadowsocksTag,
            tag = InboundRouteTagHelper.ShadowsocksTag,
            listen = shadowsocks.AllowLANConn ? "0.0.0.0" : Global.Loopback,
            listen_port = shadowsocks.Port,
            method = shadowsocks.Method,
            password = shadowsocks.Password,
            network = shadowsocks.UdpEnabled ? null : "tcp",
        });
    }

    private void AddVmessInbound(InItem inboundConf)
    {
        var vmess = inboundConf.VmessInbound;
        if (vmess?.Enabled != true)
        {
            return;
        }
        if (vmess.Port is <= 0 or > 65535 || !VmessInboundSupport.IsValidClientId(vmess.ClientId))
        {
            throw new InvalidOperationException("Invalid managed VMess inbound settings.");
        }

        _coreConfig.inbounds.Add(new Inbound4Sbox
        {
            type = InboundRouteTagHelper.VmessTag,
            tag = InboundRouteTagHelper.VmessTag,
            listen = vmess.AllowLANConn ? "0.0.0.0" : Global.Loopback,
            listen_port = vmess.Port,
            users = [new() { name = "v2rayN", uuid = vmess.ClientId, alterId = 0 }],
        });
    }

    private Inbound4Sbox BuildInbound(Inbound4Sbox inItem, EInboundProtocol protocol, bool bSocks)
    {
        var inbound = JsonUtils.DeepCopy(inItem);
        inbound.tag = protocol.ToString();
        inbound.listen_port = inItem.listen_port + (int)protocol;
        inbound.type = nameof(EInboundProtocol.mixed);
        return inbound;
    }
}
