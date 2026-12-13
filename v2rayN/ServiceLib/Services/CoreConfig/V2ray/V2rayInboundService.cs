namespace ServiceLib.Services.CoreConfig;

public partial class CoreConfigV2rayService
{
    private void GenInbounds()
    {
        try
        {
            var listenPort = AppManager.Instance.GetLocalPort(EInboundProtocol.socks);
            _coreConfig.inbounds = [];
            var inboundConf = _config.Inbound.First();
            var inbound = BuildInbound(inboundConf, EInboundProtocol.socks, true);
            var isUsingLocalMixedPort = _node.Address == Global.Loopback && _node.Port == listenPort;

            if (!context.IsTunEnabled || !isUsingLocalMixedPort)
            {
                _coreConfig.inbounds.Add(inbound);

                var additional = MixedInboundConfiguration.Get(inboundConf);
                inbound.listen = MixedInboundConfiguration.LocalAddress(inboundConf);
                if (inboundConf.LocalMixedAuthentication is { Enabled: true } localAuth)
                {
                    inbound.settings.auth = "password";
                    inbound.settings.accounts = [new() { user = localAuth.User, pass = localAuth.Password }];
                }
                if (additional is { Enabled: true })
                {
                    var extra = BuildInbound(inboundConf, EInboundProtocol.socks, true);
                    extra.tag = additional.RoutingTag;
                    extra.port = additional.Port;
                    extra.listen = additional.AllowLANConn ? "0.0.0.0" : Global.Loopback;
                    extra.settings.udp = additional.UdpEnabled;
                    extra.settings.auth = "password";
                    extra.settings.accounts = [new() { user = additional.User, pass = additional.Password }];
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
                var tunInbound =
                    JsonUtils.Deserialize<Inbounds4Ray>(EmbedUtils.GetEmbedText(Global.V2raySampleTunInbound)) ??
                    new Inbounds4Ray();
                tunInbound.settings.name = context.IsMacOS ? $"utun{Random.Shared.Next(99)}" : "xray_tun";
                tunInbound.settings.MTU = _config.TunModeItem.Mtu;

                var address = _config.TunModeItem.IPv4Address.NullIfEmpty() ?? Global.TunIPv4Address.First();
                tunInbound.settings.gateway = [address];
                // Without ::/0, IPv6 bypasses the tunnel. Skip it only when the host has no global IPv6
                // address and EnableIPv6Address is off; NAT66 hosts have only ULA addresses.
                var routeIPv6 = _config.TunModeItem.EnableIPv6Address || context.HasGlobalIPv6Address;
                tunInbound.settings.autoSystemRoutingTable = routeIPv6
                    ? ["0.0.0.0/0", "::/0"]
                    : ["0.0.0.0/0"];
                if (_config.TunModeItem.EnableIPv6Address == true)
                {
                    var address6 = _config.TunModeItem.IPv6Address.NullIfEmpty() ?? Global.TunIPv6Address.First();
                    tunInbound.settings.gateway.Add(address6);
                }

                var bindInterface = NetworkUtils.GetRealBindInterfaceName(_config.CoreBasicItem.BindInterface);
                if (!bindInterface.IsNullOrEmpty())
                {
                    tunInbound.settings.autoOutboundsInterface = bindInterface;
                }
                tunInbound.sniffing = JsonUtils.DeepCopy(inbound.sniffing);
                // tunInbound.sniffing.routeOnly = inbound.sniffing.routeOnly;
                tunInbound.sniffing.routeOnly = true;

                if (context.IsWindows && _config.TunModeItem.StrictRoute == true)
                {
                    tunInbound.settings.autoSystemWfpBlockLeak = ["dns", "misconfigtun"];
                }
                if (context.IsLinux)
                {
                    tunInbound.settings.autoSystemDnsToGateway = true;
                }

                if (_config.TunModeItem.RouteExcludeAddress is { Count: > 0 })
                {
                    var wholeInternet = IPNetwork2.Parse("0.0.0.0/0");
                    var wholeInternetV6 = IPNetwork2.Parse("::/0");

                    var excludeList = _config.TunModeItem.RouteExcludeAddress.Select(IPNetwork2.Parse)
                        .Where(x => x != null).ToList();

                    var includeList = new List<IPNetwork2> { wholeInternet };
                    var includeListV6 = routeIPv6
                        ? new List<IPNetwork2> { wholeInternetV6 }
                        : new List<IPNetwork2>();

                    foreach (var exclude in excludeList)
                    {
                        var temp = new List<IPNetwork2>();
                        if (exclude.AddressFamily == AddressFamily.InterNetwork)
                        {
                            foreach (var net in includeList)
                            {
                                temp.AddRange(net.Subtract(exclude));
                            }
                            includeList = temp;
                        }
                        else if (exclude.AddressFamily == AddressFamily.InterNetworkV6)
                        {
                            foreach (var net in includeListV6)
                            {
                                temp.AddRange(net.Subtract(exclude));
                            }
                            includeListV6 = temp;
                        }
                    }

                    includeList = IPNetwork2.Supernet(includeList.ToArray()).ToList();
                    includeListV6 = IPNetwork2.Supernet(includeListV6.ToArray()).ToList();

                    tunInbound.settings.autoSystemRoutingTable = includeList.Select(x => x.ToString())
                        .Concat(includeListV6.Select(x => x.ToString())).ToList();
                }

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

        var inbound = BuildInbound(inboundConf, EInboundProtocol.socks, true);
        inbound.tag = InboundRouteTagHelper.ShadowsocksTag;
        inbound.port = shadowsocks.Port;
        inbound.listen = shadowsocks.AllowLANConn ? "0.0.0.0" : Global.Loopback;
        inbound.protocol = InboundRouteTagHelper.ShadowsocksTag;
        inbound.settings = new Inboundsettings4Ray
        {
            method = shadowsocks.Method,
            password = shadowsocks.Password,
            network = shadowsocks.UdpEnabled ? "tcp,udp" : "tcp",
        };
        _coreConfig.inbounds.Add(inbound);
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

        var inbound = BuildInbound(inboundConf, EInboundProtocol.socks, true);
        inbound.tag = InboundRouteTagHelper.VmessTag;
        inbound.port = vmess.Port;
        inbound.listen = vmess.AllowLANConn ? "0.0.0.0" : Global.Loopback;
        inbound.protocol = InboundRouteTagHelper.VmessTag;
        inbound.settings = new Inboundsettings4Ray
        {
            users = [new() { id = vmess.ClientId, level = 0 }],
        };
        _coreConfig.inbounds.Add(inbound);
    }

    private Inbounds4Ray BuildInbound(InItem inItem, EInboundProtocol protocol, bool bSocks)
    {
        var result = EmbedUtils.GetEmbedText(Global.V2raySampleInbound);
        if (result.IsNullOrEmpty())
        {
            return new();
        }

        var inbound = JsonUtils.Deserialize<Inbounds4Ray>(result);
        if (inbound == null)
        {
            return new();
        }
        inbound.tag = protocol.ToString();
        inbound.port = inItem.LocalPort + (int)protocol;
        inbound.protocol = nameof(EInboundProtocol.mixed);
        inbound.settings.udp = inItem.UdpEnabled;
        inbound.sniffing.enabled = inItem.SniffingEnabled;
        inbound.sniffing.destOverride = inItem.DestOverride;
        inbound.sniffing.routeOnly = inItem.RouteOnly;

        if (_config.SimpleDNSItem.FakeIP == true)
        {
            if (inbound.sniffing.enabled == true)
            {
                // Ensure destOverride contains "fakedns" if FakeIP is enabled
                inbound.sniffing.destOverride ??= [];
                if (!inbound.sniffing.destOverride.Contains("fakedns"))
                {
                    inbound.sniffing.destOverride.Add("fakedns");
                }
            }
            else
            {
                inbound.sniffing = new()
                {
                    enabled = true,
                    destOverride = ["fakedns"],
                    metadataOnly = true,
                };
            }
        }

        return inbound;
    }
}
