using v2rayN.WebAPI.Security;

namespace v2rayN.WebAPI.Services;

public sealed class V2rayHostedService(V2rayRuntime runtime, WebAuthService webAuth, WebLocalAuthPolicy localAuth) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) =>
        runtime.InitializeAsync(
            cancellationToken,
            suppressCoreAutostart: localAuth.ShouldSuppressCoreAutostart(webAuth.SetupRequired));

    public Task StopAsync(CancellationToken cancellationToken) => runtime.ShutdownAsync(cancellationToken);
}
