using ServiceLib.Handler.Builder;
using ServiceLib.Services.CoreConfig;
using v2rayN.WebAPI.Contracts;

namespace v2rayN.WebAPI.Services;

internal sealed record CoreLaunchPreflightResult(
    ProfileItem Profile,
    CoreConfigContextBuilderAllResult BuiltContext,
    OperationView? Failure)
{
    public bool Success => Failure is null;
}

internal static class CoreLaunchPreflight
{
    public static async Task<CoreLaunchPreflightResult> BuildAndValidateAsync(
        Config config,
        ProfileItem profile,
        Func<ECoreType, OperationView?> validateCoreBinary)
    {
        var built = await CoreConfigContextBuilder.BuildAll(config, profile);
        return Validate(profile, built, validateCoreBinary);
    }

    internal static CoreLaunchPreflightResult Validate(
        ProfileItem profile,
        CoreConfigContextBuilderAllResult built,
        Func<ECoreType, OperationView?> validateCoreBinary)
    {
        var tunRejection = GetTunLaunchRejection(built);
        if (tunRejection is not null)
        {
            return new CoreLaunchPreflightResult(profile, built, tunRejection);
        }

        if (!built.Success)
        {
            return new CoreLaunchPreflightResult(profile, built,
                OperationView.Fail("profile_validation_failed", ApiMessageKeys.ProfileInvalid));
        }

        var inboundContext = built.PreSocksResult?.Context ?? built.MainResult.Context;
        if (inboundContext.AppConfig.Inbound?.FirstOrDefault() is { } inbound)
        {
            if (!MixedInboundConfiguration.Migrate(inbound))
                return new(profile, built, OperationView.Fail("inbound_mixed_migration_required", ApiMessageKeys.SettingsMixedMigrationRequired));
            if (inbound.AllowLANConn && !V2rayRuntime.HasValidLocalMixedAuthentication(inbound))
                return new(profile, built, OperationView.Fail("inbound_local_credentials_required", ApiMessageKeys.SettingsLocalMixedCredentialsRequired));
            if (inbound.LocalMixedAuthentication is { Enabled: true } localAuth
                && !MixedInboundConfiguration.ValidCredentials(localAuth.User, localAuth.Password))
                return new(profile, built, OperationView.Fail("inbound_local_credentials_required", ApiMessageKeys.SettingsLocalMixedCredentialsRequired));
            if (inbound.AdditionalMixedInbound is { Enabled: true } extra)
            {
                if (inboundContext.Node.ConfigType == EConfigType.Custom && inboundContext.RunCoreType != ECoreType.mihomo
                    || inboundContext.RunCoreType is not (ECoreType.Xray or ECoreType.sing_box or ECoreType.mihomo))
                    return new(profile, built, OperationView.Fail("inbound_mixed_unsupported", ApiMessageKeys.SettingsMixedUnsupported));
                if (extra.Port is <= 0 or > 65535)
                    return new(profile, built, OperationView.Fail("inbound_mixed_port_invalid", ApiMessageKeys.SettingsMixedPortRequired));
                if (new[] { 0, (int)EInboundProtocol.pac, (int)EInboundProtocol.api, (int)EInboundProtocol.api2 }
                        .Any(offset => inbound.LocalPort + offset == extra.Port)
                    || inbound.ShadowsocksInbound is { Enabled: true } ssConflict && ssConflict.Port == extra.Port
                    || inbound.VmessInbound is { Enabled: true } vmessConflict && vmessConflict.Port == extra.Port)
                    return new(profile, built, OperationView.Fail("inbound_mixed_port_conflict", ApiMessageKeys.SettingsInboundPortConflict));
                if (!MixedInboundConfiguration.ValidCredentials(extra.User, extra.Password))
                    return new(profile, built, OperationView.Fail("inbound_mixed_credentials_required", ApiMessageKeys.SettingsMixedCredentialsRequired));
            }
        }

        if (inboundContext.AppConfig.Inbound?.FirstOrDefault()?.ShadowsocksInbound is { Enabled: true } ss
            && (inboundContext.Node.ConfigType == EConfigType.Custom && inboundContext.RunCoreType != ECoreType.mihomo
                || !ServiceLib.Services.CoreConfig.ShadowsocksInboundSupport.Supports(inboundContext.RunCoreType, ss.Method)))
        {
            return new CoreLaunchPreflightResult(profile, built,
                OperationView.Fail("inbound_shadowsocks_unsupported", ApiMessageKeys.SettingsShadowsocksCoreUnsupported,
                    new { coreType = inboundContext.RunCoreType.ToString(), method = ss.Method }));
        }

        if (inboundContext.AppConfig.Inbound?.FirstOrDefault()?.ShadowsocksInbound is { Enabled: true } inboundSs
            && !ServiceLib.Services.CoreConfig.ShadowsocksInboundSupport.IsPasswordValid(inboundSs.Method, inboundSs.Password))
        {
            return new CoreLaunchPreflightResult(profile, built,
                OperationView.Fail("inbound_shadowsocks_password_invalid", ApiMessageKeys.SettingsInvalidShadowsocksPassword));
        }

        if (inboundContext.AppConfig.Inbound?.FirstOrDefault()?.VmessInbound is { Enabled: true } vmess)
        {
            if (inboundContext.Node.ConfigType == EConfigType.Custom && inboundContext.RunCoreType != ECoreType.mihomo
                || !VmessInboundSupport.Supports(inboundContext.RunCoreType))
            {
                return new(profile, built, OperationView.Fail("inbound_vmess_unsupported", ApiMessageKeys.SettingsVmessCoreUnsupported,
                    new { coreType = inboundContext.RunCoreType.ToString() }));
            }
            if (vmess.Port is <= 0 or > 65535)
            {
                return new(profile, built, OperationView.Fail("inbound_vmess_port_invalid", ApiMessageKeys.SettingsInvalidPort));
            }
            if (!VmessInboundSupport.IsValidClientId(vmess.ClientId))
            {
                return new(profile, built, OperationView.Fail("inbound_vmess_client_id_invalid", ApiMessageKeys.SettingsVmessClientIdInvalid));
            }
            var localPort = inboundContext.AppConfig.Inbound?.FirstOrDefault()?.LocalPort ?? 0;
            var localPortConflict = new[] { 0, (int)EInboundProtocol.pac, (int)EInboundProtocol.api, (int)EInboundProtocol.api2 }
                .Any(offset => localPort + offset == vmess.Port);
            if (localPortConflict
                || inboundContext.AppConfig.Inbound?.FirstOrDefault()?.AdditionalMixedInbound is { Enabled: true } extraConflict && extraConflict.Port == vmess.Port
                || inboundContext.AppConfig.Inbound?.FirstOrDefault()?.ShadowsocksInbound is { Enabled: true } ssConflict && ssConflict.Port == vmess.Port)
            {
                return new(profile, built, OperationView.Fail("inbound_vmess_port_conflict", ApiMessageKeys.SettingsInboundPortConflict));
            }
        }

        var requiredCoreTypes = new[]
            {
                (ECoreType?)built.MainResult.Context.RunCoreType,
                built.PreSocksResult?.Context.RunCoreType,
            }
            .Where(coreType => coreType.HasValue)
            .Select(coreType => coreType!.Value)
            .Distinct();

        foreach (var coreType in requiredCoreTypes)
        {
            var failure = validateCoreBinary(coreType);
            if (failure is not null)
            {
                return new CoreLaunchPreflightResult(profile, built, failure);
            }
        }

        return new CoreLaunchPreflightResult(profile, built, null);
    }

    internal static OperationView? GetTunLaunchRejection(CoreConfigContextBuilderAllResult built) =>
        built.MainResult.Context.IsTunEnabled || built.PreSocksResult?.Context.IsTunEnabled == true
            ? OperationView.Fail("tun_not_supported", ApiMessageKeys.CoreTunNotSupported)
            : null;
}

internal static class CoreRestartFlow
{
    public static async Task<OperationView> ExecuteAsync(
        Func<Task<CoreLaunchPreflightResult>> buildAndValidate,
        Func<Task> stopCore,
        Action markCoreStopped,
        Func<CoreLaunchPreflightResult, Task<OperationView>> launch)
    {
        var preflight = await buildAndValidate();
        if (preflight.Failure is { } failure)
        {
            return failure;
        }

        await stopCore();
        markCoreStopped();
        var startResult = await launch(preflight);
        return startResult.Success
            ? OperationView.Ok(ApiMessageKeys.CoreRestarted, startResult.Data)
            : startResult;
    }
}
