namespace ServiceLib.Tests.CoreConfig;

public class VmessInboundSupportTests
{
    private const string ClientId = "26a59650-f7e4-4466-a63d-64737de720b0";

    [Test]
    public async Task SupportMatrixMatchesManagedShadowsocksInbounds()
    {
        await VmessInboundSupport.CoreTypes.ToHashSet()
            .SetEquals(ShadowsocksInboundSupport.CoreTypes)
            .Should().BeTrue();
        foreach (var coreType in new[] { ECoreType.Xray, ECoreType.sing_box, ECoreType.mihomo })
        {
            await VmessInboundSupport.Supports(coreType).Should().BeTrue();
        }
        foreach (var coreType in Enum.GetValues<ECoreType>())
        {
            await VmessInboundSupport.Supports(coreType).Should().BeEqualTo(VmessInboundSupport.CoreTypes.Contains(coreType));
        }
    }

    [Test]
    public async Task ClientIdRequiresCanonicalUuidFormat()
    {
        await VmessInboundSupport.IsValidClientId(ClientId).Should().BeTrue();
        await VmessInboundSupport.IsValidClientId(ClientId.ToUpperInvariant()).Should().BeTrue();
        await VmessInboundSupport.IsValidClientId("not-a-uuid").Should().BeFalse();
        await VmessInboundSupport.IsValidClientId("{26a59650-f7e4-4466-a63d-64737de720b0}").Should().BeFalse();
    }

    [Test]
    public async Task SocksRoutingTagExpansionIncludesOnlyMatchingManagedVmessListener()
    {
        var inbound = new InItem
        {
            AdditionalMixedInbound = new AdditionalMixedInboundItem
            {
                Enabled = true, Port = 20809, AllowLANConn = true, RoutingTag = "socks3",
            },
            VmessInbound = new VmessInboundItem { Enabled = true, AllowLANConn = true },
        };

        var expanded = InboundRouteTagHelper.ExpandForManagedInbounds(["socks3"], inbound);
        var loopbackOnlyInbound = new InItem
        {
            AdditionalMixedInbound = new AdditionalMixedInboundItem
            {
                Enabled = true, Port = 20809, AllowLANConn = true, RoutingTag = "socks3",
            },
            VmessInbound = new VmessInboundItem { Enabled = true, AllowLANConn = false },
        };
        var loopbackOnly = InboundRouteTagHelper.ExpandForManagedInbounds(["socks3"], loopbackOnlyInbound);

        await expanded.Should().Contain(InboundRouteTagHelper.VmessTag);
        await loopbackOnly.Should().NotContain(InboundRouteTagHelper.VmessTag);
    }
}
