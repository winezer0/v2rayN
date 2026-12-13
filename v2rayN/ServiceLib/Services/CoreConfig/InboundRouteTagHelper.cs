namespace ServiceLib.Services.CoreConfig;

public static class InboundRouteTagHelper
{
    public const string ShadowsocksTag = "shadowsocks";
    public const string VmessTag = "vmess";

    public static List<string>? ExpandForManagedInbounds(IEnumerable<string>? inboundTags, InItem inbound)
    {
        if (inboundTags is null)
        {
            return null;
        }

        var expanded = inboundTags.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (expanded.Count == 0)
        {
            return null;
        }

        var additional = MixedInboundConfiguration.Get(inbound);
        var shadowsocks = inbound.ShadowsocksInbound;
        AddForSocksRoute(shadowsocks?.Enabled == true, shadowsocks?.AllowLANConn == true,
            ShadowsocksTag, additional, expanded);
        var vmess = inbound.VmessInbound;
        AddForSocksRoute(vmess?.Enabled == true, vmess?.AllowLANConn == true,
            VmessTag, additional, expanded);

        return expanded;
    }

    private static void AddForSocksRoute(bool enabled, bool allowLan, string tag,
        AdditionalMixedInboundItem? additional, List<string> expanded)
    {
        if (!enabled)
        {
            return;
        }

        var equivalentSocksTag = additional is { Enabled: true, AllowLANConn: true } && allowLan
            ? additional.RoutingTag
            : nameof(EInboundProtocol.socks);
        if (expanded.Contains(equivalentSocksTag, StringComparer.OrdinalIgnoreCase)
            && !expanded.Contains(tag, StringComparer.OrdinalIgnoreCase))
        {
            expanded.Add(tag);
        }
    }
}
