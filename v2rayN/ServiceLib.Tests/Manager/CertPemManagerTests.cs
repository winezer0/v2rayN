using System.Security.Cryptography.X509Certificates;
using ServiceLib;

namespace ServiceLib.Tests.Manager;

public class CertPemManagerTests
{
    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task BuildCertificateChainPolicy_ShouldUseSystemTrustWithoutCustomProvider(
        bool initialize, bool hasGuiItem)
    {
        var manager = new CertPemManager();
        if (initialize)
        {
            await manager.Init(new Config
            {
                GuiItem = hasGuiItem ? new GUIItem() : null!,
            });
        }

        await manager.BuildCertificateChainPolicy().Should().BeNull();
    }

    [Test]
    public async Task BuildCertificateChainPolicy_ShouldUseSystemTrustWhenSystemProviderIsSelected()
    {
        var manager = new CertPemManager();
        await manager.Init(new Config
        {
            GuiItem = new GUIItem { RootCertProvider = Global.RootCertProviders.First() },
        });

        await manager.BuildCertificateChainPolicy().Should().BeNull();
    }

    [Test]
    [Arguments(Global.ChromeRootProvider)]
    [Arguments(Global.MozillaRootProvider)]
    public async Task BuildCertificateChainPolicy_ShouldUseSelectedCustomRootProvider(
        string rootCertProvider)
    {
        var manager = new CertPemManager();
        await manager.Init(new Config
        {
            GuiItem = new GUIItem { RootCertProvider = rootCertProvider },
        });

        var policy = manager.BuildCertificateChainPolicy();
        await policy.Should().NotBeNull();
        await policy!.TrustMode.Should().BeEqualTo(X509ChainTrustMode.CustomRootTrust);
    }
}
