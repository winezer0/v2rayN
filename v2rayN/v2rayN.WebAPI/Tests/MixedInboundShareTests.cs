using ServiceLib.Handler.Fmt;
using v2rayN.WebAPI.Contracts;
using v2rayN.WebAPI.Services;

namespace v2rayN.WebAPI.Tests;

[NotInParallel]
public class MixedInboundShareTests
{
    [Test]
    [Arguments("192.168.1.20")]
    [Arguments("proxy.example.com")]
    [Arguments("[2001:db8::20]")]
    public async Task ShareUsesExistingSocksEncoderAndPreservesCredentials(string address)
    {
        var result = V2rayRuntime.CreateMixedInboundShare(2081, "用户@name", "p:a#ss/@", new(address, " 我的代理 "));
        await result.Success.Should().BeTrue();
        var node = SocksFmt.Resolve(result.Data!.Url, out _)!;
        await node.Port.Should().BeEqualTo(2081);
        await node.Username.Should().BeEqualTo("用户@name");
        await node.Password.Should().BeEqualTo("p:a#ss/@");
        await node.Remarks.Should().BeEqualTo("我的代理");
    }

    [Test]
    public async Task UnauthenticatedShareDoesNotInventCredentials()
    {
        var result = V2rayRuntime.CreateMixedInboundShare(2080, "", "", new("127.0.0.1", null));
        var node = SocksFmt.Resolve(result.Data!.Url, out _)!;
        await node.Username.Should().BeEqualTo("");
        await node.Password.Should().BeEqualTo("");
    }

    [Test]
    [Arguments("0.0.0.0")]
    [Arguments("::")]
    [Arguments("https://example.com")]
    [Arguments("example.com:2080")]
    public async Task ShareRejectsUnusableClientAddresses(string address)
    {
        await V2rayRuntime.CreateMixedInboundShare(2080, "", "", new(address, null)).Success.Should().BeFalse();
    }

    [Test]
    public async Task ShareRejectsInvalidPortAndAmbiguousUsername()
    {
        await V2rayRuntime.CreateMixedInboundShare(0, "", "", new("localhost", null)).Success.Should().BeFalse();
        await V2rayRuntime.CreateMixedInboundShare(65536, "", "", new("localhost", null)).Success.Should().BeFalse();
        await V2rayRuntime.CreateMixedInboundShare(2080, "user:name", "pw", new("localhost", null)).Success.Should().BeFalse();
    }

    [Test]
    public async Task ExtraShareAlwaysUsesItsOwnAuthentication()
    {
        var config = SniffingSettingsIntegrationTests.CreateConfig();
        config.Inbound[0].AdditionalMixedInbound = new()
        {
            Enabled = true, Port = 2081, User = "extra", Password = "retained-secret", AuthenticationEnabled = true,
        };
        SniffingSettingsIntegrationTests.BindAppManagerConfig(config);
        var runtime = new V2rayRuntime(null!, null!, null!, null!, null!);
        var input = new InboundShareInput("localhost", null);
        var result = await runtime.CreateMixedInboundShareAsync("additional-mixed", input);
        await SocksFmt.Resolve(result.Data!.Url, out _)!.Password.Should().BeEqualTo("retained-secret");
        config.Inbound[0].AdditionalMixedInbound.AuthenticationEnabled = false;
        result = await runtime.CreateMixedInboundShareAsync("additional-mixed", input);
        await SocksFmt.Resolve(result.Data!.Url, out _)!.Password.Should().BeEqualTo("retained-secret");
        config.Inbound[0].AdditionalMixedInbound.Enabled = false;
        await (await runtime.CreateMixedInboundShareAsync("additional-mixed", input)).Success.Should().BeFalse();
        await (await runtime.CreateMixedInboundShareAsync("unknown", input)).Success.Should().BeFalse();
    }

    [Test]
    public async Task MihomoBaseShareReadsEffectiveInheritedAuthentication()
    {
        var yaml = YamlUtils.FromYaml("authentication:\n  - 'first:p:a:ss'\n  - 'second:secret'\n")!;
        var result = V2rayRuntime.ReadMihomoLocalShareCredentials(yaml);
        await result.User.Should().BeEqualTo("first");
        await result.Password.Should().BeEqualTo("p:a:ss");
        result = V2rayRuntime.ReadMihomoLocalShareCredentials(YamlUtils.FromYaml("authentication: []")!);
        await result.User.Should().BeEqualTo("");
        await result.Password.Should().BeEqualTo("");
    }
}
