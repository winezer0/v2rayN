namespace ServiceLib.Services.CoreConfig;

public static class MixedInboundConfiguration
{
    public static bool ValidCredentials(string user, string password) =>
        !string.IsNullOrWhiteSpace(user) && !string.IsNullOrWhiteSpace(password)
        && !user.Contains(':') && System.Text.Encoding.UTF8.GetByteCount(user) <= 255
        && System.Text.Encoding.UTF8.GetByteCount(password) <= 255;

    public static int DefaultAdditionalPort(int localPort) => localPort is > 0 and < 65535 ? localPort + 1 : 0;

    public static bool NeedsChoice(InItem inbound) => inbound.AdditionalMixedInbound is null
        && inbound.SecondLocalPortEnabled && inbound.AllowLANConn && inbound.NewPort4LAN;

    public static string LocalAddress(InItem inbound) => inbound.AllowLANConn
        && (inbound.AdditionalMixedInbound is not null || !inbound.NewPort4LAN) ? "0.0.0.0" : Global.Loopback;

    public static AdditionalMixedInboundItem LegacyChoice(InItem inbound, string choice) => choice switch
    {
        "local-secondary" => new()
        {
            Enabled = true, Port = inbound.LocalPort + (int)EInboundProtocol.socks2,
            UdpEnabled = inbound.UdpEnabled, RoutingTag = nameof(EInboundProtocol.socks2),
            AuthenticationEnabled = true,
            User = inbound.User ?? string.Empty, Password = inbound.Pass ?? string.Empty,
        },
        "lan" => new()
        {
            Enabled = true, Port = inbound.LocalPort + (int)EInboundProtocol.socks3,
            AllowLANConn = true, UdpEnabled = inbound.UdpEnabled,
            AuthenticationEnabled = true,
            User = inbound.User ?? string.Empty, Password = inbound.Pass ?? string.Empty,
        },
        _ => throw new ArgumentException("Unknown legacy listener choice.", nameof(choice)),
    };

    public static bool Migrate(InItem inbound, string? choice = null)
    {
        if (inbound.AdditionalMixedInbound is { } existing)
        {
            if (existing.Port == 0) existing.Port = DefaultAdditionalPort(inbound.LocalPort);
            existing.AuthenticationEnabled = true;
            return true;
        }
        if (NeedsChoice(inbound) && choice is not ("local-secondary" or "lan")) return false;
        var separateLan = inbound.AllowLANConn && inbound.NewPort4LAN;
        inbound.AdditionalMixedInbound = choice is "local-secondary" or "lan"
            ? LegacyChoice(inbound, choice)
            : separateLan ? LegacyChoice(inbound, "lan")
            : inbound.SecondLocalPortEnabled ? LegacyChoice(inbound, "local-secondary")
            : new() { User = inbound.User ?? string.Empty, Password = inbound.Pass ?? string.Empty };
        // Automatic format migration must not create a new network-facing listener.
        // The explicit "lan" choice still honors a user's deliberate request.
        if (choice is null && separateLan)
            inbound.AdditionalMixedInbound.AllowLANConn = false;
        if (inbound.AdditionalMixedInbound.Port == 0)
            inbound.AdditionalMixedInbound.Port = DefaultAdditionalPort(inbound.LocalPort);
        inbound.AllowLANConn = inbound.AllowLANConn && !separateLan;
        inbound.SecondLocalPortEnabled = false;
        inbound.NewPort4LAN = false;
        inbound.User = string.Empty;
        inbound.Pass = string.Empty;
        return true;
    }

    public static AdditionalMixedInboundItem? Get(InItem inbound)
    {
        Migrate(inbound);
        return inbound.AdditionalMixedInbound;
    }
}
