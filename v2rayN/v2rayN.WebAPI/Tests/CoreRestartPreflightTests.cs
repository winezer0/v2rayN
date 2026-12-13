using System.Net;
using System.Net.Sockets;
using ServiceLib.Handler.Builder;
using v2rayN.WebAPI.Contracts;
using v2rayN.WebAPI.Services;

namespace v2rayN.WebAPI.Tests;

public class CoreRestartPreflightTests
{
    [Test]
    [Arguments("migration", "inbound_mixed_migration_required")]
    [Arguments("unsupported", "inbound_mixed_unsupported")]
    [Arguments("credentials", "inbound_mixed_credentials_required")]
    [Arguments("local-credentials", "inbound_local_credentials_required")]
    [Arguments("local-lan-without-auth", "inbound_local_credentials_required")]
    [Arguments("port", "inbound_mixed_port_invalid")]
    [Arguments("conflict", "inbound_mixed_port_conflict")]
    public async Task InvalidMixedInboundDoesNotStopRunningCore(string scenario, string code)
    {
        var built = CreateBuiltContext();
        var context = built.MainResult.Context;
        context.AppConfig.Inbound = [new InItem { LocalPort = 2080, AdditionalMixedInbound = new() { Enabled = true, Port = 33890, User = "admin", Password = "secret" } }];
        var inbound = context.AppConfig.Inbound[0];
        if (scenario == "migration")
        {
            inbound.AdditionalMixedInbound = null;
            inbound.SecondLocalPortEnabled = true;
            inbound.AllowLANConn = true;
            inbound.NewPort4LAN = true;
        }
        if (scenario == "conflict") inbound.AdditionalMixedInbound!.Port = inbound.LocalPort;
        if (scenario == "credentials") inbound.AdditionalMixedInbound!.Password = "";
        if (scenario == "local-credentials") inbound.LocalMixedAuthentication.Enabled = true;
        if (scenario == "local-lan-without-auth") inbound.AllowLANConn = true;
        if (scenario == "port") inbound.AdditionalMixedInbound!.Port = 65536;
        if (scenario == "unsupported")
            built = built with { MainResult = built.MainResult with { Context = context with { Node = new ProfileItem { ConfigType = EConfigType.Custom }, RunCoreType = ECoreType.Xray } } };
        var preflight = CoreLaunchPreflight.Validate(new ProfileItem(), built, _ => null);
        await AssertRestartRejectedWithoutStoppingCore(preflight, code);
    }

    [Test]
    public async Task ListenerReadinessRequiresConfiguredBindingAndUdpSocket()
    {
        using var tcpOnly = new TcpListener(IPAddress.Loopback, 0);
        tcpOnly.Start();
        var tcpOnlyPort = ((IPEndPoint)tcpOnly.LocalEndpoint).Port;
        var listener = new RuntimeListenerSnapshot("shadowsocks", ["shadowsocks", "udp"], "127.0.0.1", tcpOnlyPort);
        await V2rayRuntime.IsListenerReady(listener).Should().BeFalse();

        var (tcp, udp) = CreateCompatibleTcpUdpLoopbackSockets();
        using (tcp)
        using (udp)
        {
            listener = listener with { Port = ((IPEndPoint)tcp.LocalEndpoint).Port };
            await V2rayRuntime.IsListenerReady(listener).Should().BeTrue();
            await V2rayRuntime.IsListenerReady(listener with { ListenAddress = "0.0.0.0" }).Should().BeFalse();
        }
    }

    private static (TcpListener Tcp, UdpClient Udp) CreateCompatibleTcpUdpLoopbackSockets()
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            var port = ((IPEndPoint)udp.Client.LocalEndPoint!).Port;
            var tcp = new TcpListener(IPAddress.Loopback, port);
            try
            {
                tcp.Start();
                return (tcp, udp);
            }
            catch (SocketException exception) when (
                exception.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied)
            {
                tcp.Stop();
                udp.Dispose();
            }
        }

        throw new InvalidOperationException("Could not allocate a compatible TCP/UDP loopback port for the readiness test.");
    }

    [Test]
    [Arguments(ECoreType.mihomo, EConfigType.Custom, "aes-256-gcm", true)]
    [Arguments(ECoreType.Xray, EConfigType.SOCKS, "aes-256-gcm", true)]
    [Arguments(ECoreType.sing_box, EConfigType.SOCKS, "aes-256-gcm", true)]
    [Arguments(ECoreType.Xray, EConfigType.Custom, "aes-256-gcm", false)]
    [Arguments(ECoreType.mihomo, EConfigType.Custom, "unsupported-method", false)]
    [Arguments(ECoreType.hysteria, EConfigType.Custom, "aes-256-gcm", false)]
    public async Task ShadowsocksCapabilityIsCheckedBeforeStoppingCore(ECoreType core, EConfigType type, string method, bool supported)
    {
        var built = CreateBuiltContext();
        built = built with
        {
            MainResult = built.MainResult with
            {
                Context = built.MainResult.Context with
                {
                    Node = new ProfileItem { ConfigType = type },
                    RunCoreType = core,
                    AppConfig = new Config
                    {
                        Inbound = [new InItem { ShadowsocksInbound = new() { Enabled = true, Method = method, Password = "test-password" } }],
                    },
                },
            },
        };
        var result = CoreLaunchPreflight.Validate(new ProfileItem(), built, _ => null);
        await result.Success.Should().BeEqualTo(supported);
        if (!supported)
        {
            await AssertRestartRejectedWithoutStoppingCore(result, "inbound_shadowsocks_unsupported");
        }
    }

    [Test]
    public async Task InvalidSs2022KeyIsRejectedBeforeStoppingCore()
    {
        var built = CreateBuiltContext();
        built.MainResult.Context.AppConfig.Inbound = [new InItem
        {
            ShadowsocksInbound = new() { Enabled = true, Method = "2022-blake3-aes-128-gcm", Password = "old-password" },
        }];
        var preflight = CoreLaunchPreflight.Validate(new ProfileItem(), built, _ => null);
        await AssertRestartRejectedWithoutStoppingCore(preflight, "inbound_shadowsocks_password_invalid");
    }

    [Test]
    public async Task RestartWithTunContextKeepsRunningCore()
    {
        var preflight = CoreLaunchPreflight.Validate(
            new ProfileItem(),
            CreateBuiltContext(isTunEnabled: true),
            _ => null);

        await AssertRestartRejectedWithoutStoppingCore(preflight, "tun_not_supported");
    }

    [Test]
    public async Task RestartWithInvalidContextKeepsRunningCore()
    {
        var binaryCheckCalled = false;
        var preflight = CoreLaunchPreflight.Validate(
            new ProfileItem(),
            CreateBuiltContext(valid: false),
            _ =>
            {
                binaryCheckCalled = true;
                return null;
            });

        await AssertRestartRejectedWithoutStoppingCore(preflight, "profile_validation_failed");
        await binaryCheckCalled.Should().BeFalse();
    }

    [Test]
    public async Task RestartWithMissingCoreBinaryKeepsRunningCore()
    {
        var preflight = CoreLaunchPreflight.Validate(
            new ProfileItem(),
            CreateBuiltContext(),
            coreType => OperationView.Fail("core_binary_missing", ApiMessageKeys.CoreBinaryMissing,
                new { coreType = coreType.ToString() }));

        await AssertRestartRejectedWithoutStoppingCore(preflight, "core_binary_missing");
    }

    [Test]
    public async Task ValidRestartStopsThenLaunchesThePreflightedContext()
    {
        var profile = new ProfileItem { IndexId = "profile-1" };
        var builtContext = CreateBuiltContext();
        var preflight = CoreLaunchPreflight.Validate(profile, builtContext, _ => null);
        var events = new List<string>();
        var coreRunning = true;
        CoreConfigContextBuilderAllResult? launchedContext = null;

        var result = await CoreRestartFlow.ExecuteAsync(
            () => Task.FromResult(preflight),
            () =>
            {
                events.Add("stop");
                coreRunning = false;
                return Task.CompletedTask;
            },
            () => { },
            plan =>
            {
                events.Add("launch");
                launchedContext = plan.BuiltContext;
                coreRunning = true;
                return Task.FromResult(OperationView.Ok(ApiMessageKeys.CoreStarted,
                    new { profileId = plan.Profile.IndexId }));
            });

        await events.Count.Should().BeEqualTo(2);
        await events[0].Should().BeEqualTo("stop");
        await events[1].Should().BeEqualTo("launch");
        await ReferenceEquals(launchedContext, builtContext).Should().BeTrue();
        await coreRunning.Should().BeTrue();
        await result.Success.Should().BeTrue();
        await result.MessageKey.Should().BeEqualTo(ApiMessageKeys.CoreRestarted);
    }

    [Test]
    public async Task UnrelatedListenerIsReportedUnavailableByTheNormalStartPreflightProbe()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        try
        {
            var target = new RuntimeListenerSnapshot("local", ["http", "socks"], "127.0.0.1", port);

            // With no Core owned by Web, the probe must reject the port before launch.
            var unavailableForUnrelatedOwner = await V2rayRuntime.IsProjectedListenerUnavailableAsync(
                target,
                runtimeOwned: [],
                CancellationToken.None);
            await unavailableForUnrelatedOwner.Should().BeTrue();

            // The same listener is fine while Web still owns the tracked Core process.
            var unavailableForOwnedListener = await V2rayRuntime.IsProjectedListenerUnavailableAsync(
                target,
                runtimeOwned: [target],
                CancellationToken.None);
            await unavailableForOwnedListener.Should().BeFalse();
        }
        finally
        {
            listener.Stop();
        }
    }

    private static async Task AssertRestartRejectedWithoutStoppingCore(
        CoreLaunchPreflightResult preflight,
        string expectedCode)
    {
        var coreRunning = true;
        var stopCalled = false;
        var launchCalled = false;

        var result = await CoreRestartFlow.ExecuteAsync(
            () => Task.FromResult(preflight),
            () =>
            {
                stopCalled = true;
                coreRunning = false;
                return Task.CompletedTask;
            },
            () => { },
            _ =>
            {
                launchCalled = true;
                return Task.FromResult(OperationView.Ok(ApiMessageKeys.CoreStarted));
            });

        await result.Code.Should().BeEqualTo(expectedCode);
        await stopCalled.Should().BeFalse();
        await launchCalled.Should().BeFalse();
        await coreRunning.Should().BeTrue();
    }

    private static CoreConfigContextBuilderAllResult CreateBuiltContext(
        bool isTunEnabled = false,
        bool valid = true)
    {
        var validator = valid
            ? NodeValidatorResult.Empty()
            : new NodeValidatorResult(["invalid"], []);
        return new CoreConfigContextBuilderAllResult(
            new CoreConfigContextBuilderResult(
                new CoreConfigContext
                {
                    Node = new ProfileItem(),
                    RunCoreType = ECoreType.Xray,
                    IsTunEnabled = isTunEnabled,
                },
                validator),
            null);
    }
}
