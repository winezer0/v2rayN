namespace ServiceLib.Services.CoreConfig;

public static class InboundRouteTagHelper
{
    public const string ShadowsocksTag = "shadowsocks";

    public static List<string>? ExpandForShadowsocks(IEnumerable<string>? inboundTags, InItem inbound)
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

        var shadowsocks = inbound.ShadowsocksInbound;
        if (shadowsocks is not { Enabled: true })
        {
            return expanded;
        }

        var additional = MixedInboundConfiguration.Get(inbound);
        var equivalentSocksTag = additional is { Enabled: true, AllowLANConn: true } && shadowsocks.AllowLANConn
            ? additional.RoutingTag
            : nameof(EInboundProtocol.socks);
        if (expanded.Contains(equivalentSocksTag, StringComparer.OrdinalIgnoreCase)
            && !expanded.Contains(ShadowsocksTag, StringComparer.OrdinalIgnoreCase))
        {
            expanded.Add(ShadowsocksTag);
        }

        return expanded;
    }
}
