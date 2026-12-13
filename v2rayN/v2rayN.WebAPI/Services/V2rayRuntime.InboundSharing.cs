using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using ServiceLib.Handler.Fmt;
using v2rayN.WebAPI.Contracts;

namespace v2rayN.WebAPI.Services;

public sealed partial class V2rayRuntime
{
    public Task<InboundShareOptionsView> GetShadowsocksInboundShareOptionsAsync(CancellationToken cancellationToken = default) =>
        _mutations.RunAsync(() =>
        {
            var inbound = Config.Inbound[0].ShadowsocksInbound;
            var addresses = GetInboundShareAddresses();
            return Task.FromResult(new InboundShareOptionsView(
                inbound.AllowLANConn ? "0.0.0.0" : "127.0.0.1", inbound.Port, addresses));
        }, cancellationToken);

    public Task<InboundShareOptionsView> GetVmessInboundShareOptionsAsync(CancellationToken cancellationToken = default) =>
        _mutations.RunAsync(() =>
        {
            var inbound = Config.Inbound[0].VmessInbound;
            return Task.FromResult(new InboundShareOptionsView(
                inbound.AllowLANConn ? "0.0.0.0" : "127.0.0.1", inbound.Port, GetInboundShareAddresses()));
        }, cancellationToken);

    public Task<ApiEnvelope<InboundShareView>> CreateShadowsocksInboundShareAsync(
        InboundShareInput input, CancellationToken cancellationToken = default) =>
        _mutations.RunAsync(() => Task.FromResult(CreateShadowsocksInboundShare(
            Config.Inbound[0].ShadowsocksInbound, input)), cancellationToken);

    internal static ApiEnvelope<InboundShareView> CreateShadowsocksInboundShare(
        ShadowsocksInboundItem inbound, InboundShareInput input)
    {
        if (!inbound.Enabled)
        {
            return ApiEnvelope<InboundShareView>.Fail("inbound_shadowsocks_disabled", "settings.shadowsocksShareUnavailable");
        }
        if (inbound.Port is < 1 or > 65535)
        {
            return ApiEnvelope<InboundShareView>.Fail("inbound_invalid_port", ApiMessageKeys.SettingsInvalidPort);
        }
        if (!Global.SsInboundMethods.Contains(inbound.Method))
        {
            return ApiEnvelope<InboundShareView>.Fail("inbound_shadowsocks_invalid_method", ApiMessageKeys.SettingsInvalidShadowsocksMethod);
        }
        if (string.IsNullOrEmpty(inbound.Password))
        {
            return ApiEnvelope<InboundShareView>.Fail("inbound_shadowsocks_password_required", ApiMessageKeys.SettingsShadowsocksPasswordRequired);
        }
        if (!ServiceLib.Services.CoreConfig.ShadowsocksInboundSupport.IsPasswordValid(inbound.Method, inbound.Password))
        {
            return ApiEnvelope<InboundShareView>.Fail("inbound_shadowsocks_password_invalid", ApiMessageKeys.SettingsInvalidShadowsocksPassword);
        }
        // Reuse the same protocol formatter as outbound node exports, without persisting a node.
        var profile = new ProfileItem
        {
            ConfigType = EConfigType.Shadowsocks,
            Port = inbound.Port,
            Password = inbound.Password,
        };
        profile.SetProtocolExtra(profile.GetProtocolExtra() with { SsMethod = inbound.Method });
        return CreateInboundShare(profile, input, "Shadowsocks inbound");
    }

    public Task<ApiEnvelope<InboundShareView>> CreateVmessInboundShareAsync(
        InboundShareInput input, CancellationToken cancellationToken = default) =>
        _mutations.RunAsync(() => Task.FromResult(CreateVmessInboundShare(Config.Inbound[0].VmessInbound, input)), cancellationToken);

    internal static ApiEnvelope<InboundShareView> CreateVmessInboundShare(VmessInboundItem inbound, InboundShareInput input)
    {
        if (!inbound.Enabled)
        {
            return ApiEnvelope<InboundShareView>.Fail("inbound_vmess_disabled", "settings.vmessShareUnavailable");
        }
        if (inbound.Port is < 1 or > 65535)
        {
            return ApiEnvelope<InboundShareView>.Fail("inbound_invalid_port", ApiMessageKeys.SettingsInvalidPort);
        }
        if (!ServiceLib.Services.CoreConfig.VmessInboundSupport.IsValidClientId(inbound.ClientId))
        {
            return ApiEnvelope<InboundShareView>.Fail("inbound_vmess_client_id_invalid", ApiMessageKeys.SettingsVmessClientIdInvalid);
        }

        var profile = new ProfileItem
        {
            ConfigType = EConfigType.VMess,
            Port = inbound.Port,
            Password = inbound.ClientId,
            Network = nameof(ETransport.raw),
        };
        profile.SetProtocolExtra(profile.GetProtocolExtra() with { AlterId = "0", VmessSecurity = string.Empty });
        profile.SetTransportExtra(profile.GetTransportExtra() with { RawHeaderType = string.Empty });
        return CreateInboundShare(profile, input, "VMess inbound");
    }

    private static InboundShareAddressView[] GetInboundShareAddresses() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(nic => nic.OperationalStatus == OperationalStatus.Up)
            .SelectMany(nic => nic.GetIPProperties().UnicastAddresses
                .Where(address => address.Address.AddressFamily == AddressFamily.InterNetwork)
                .Select(address => new InboundShareAddressView(nic.Name, address.Address.ToString())))
            .DistinctBy(address => address.Address)
            .OrderBy(address => address.InterfaceName, StringComparer.Ordinal)
            .ThenBy(address => address.Address, StringComparer.Ordinal)
            .ToArray();

    public Task<InboundShareOptionsView> GetMixedInboundShareOptionsAsync(
        string kind, CancellationToken cancellationToken = default) =>
        _mutations.RunAsync(() =>
        {
            var inbound = Config.Inbound[0];
            ServiceLib.Services.CoreConfig.MixedInboundConfiguration.Migrate(inbound);
            var extra = inbound.AdditionalMixedInbound;
            var local = kind == "local";
            return Task.FromResult(new InboundShareOptionsView(
                local ? ServiceLib.Services.CoreConfig.MixedInboundConfiguration.LocalAddress(inbound)
                    : extra?.AllowLANConn == true ? "0.0.0.0" : Global.Loopback,
                local ? inbound.LocalPort : extra?.Port ?? 0, GetInboundShareAddresses()));
        }, cancellationToken);

    public Task<ApiEnvelope<InboundShareView>> CreateMixedInboundShareAsync(
        string kind, InboundShareInput input, CancellationToken cancellationToken = default) =>
        _mutations.RunAsync(async () =>
        {
            var inbound = Config.Inbound[0];
            if (!ServiceLib.Services.CoreConfig.MixedInboundConfiguration.Migrate(inbound))
                return ApiEnvelope<InboundShareView>.Fail("inbound_mixed_migration_required", ApiMessageKeys.SettingsMixedMigrationRequired);
            var extra = inbound.AdditionalMixedInbound;
            if (kind != "local" && (kind != "additional-mixed" || extra?.Enabled != true))
                return ApiEnvelope<InboundShareView>.Fail("inbound_mixed_share_unavailable", ApiMessageKeys.SettingsMixedShareUnavailable);
            var port = kind == "local" ? inbound.LocalPort : extra!.Port;
            var user = kind == "additional-mixed" ? extra!.User : "";
            var password = kind == "additional-mixed" ? extra!.Password : "";
            if (kind == "local" && inbound.LocalMixedAuthentication is { Enabled: true } localAuth)
            {
                if (!ServiceLib.Services.CoreConfig.MixedInboundConfiguration.ValidCredentials(localAuth.User, localAuth.Password))
                    return ApiEnvelope<InboundShareView>.Fail("inbound_local_credentials_required", ApiMessageKeys.SettingsLocalMixedCredentialsRequired);
                user = localAuth.User;
                password = localAuth.Password;
            }
            else if (kind == "local")
            {
                // The base Mihomo listener inherits subscription/mixin authentication.
                // Generate through the same pipeline so its share link uses effective credentials.
                var profile = await ConfigDbQuery.GetProfileItem(Config.IndexId);
                if (profile is { ConfigType: EConfigType.Custom, PreSocksPort: not > 0 }
                    && AppManager.Instance.GetCoreType(profile, profile.ConfigType) == ECoreType.mihomo)
                {
                    var path = Utils.GetTempPath("inbound-share-" + Guid.NewGuid().ToString("N") + ".yaml");
                    try
                    {
                        var generated = await new ServiceLib.Services.CoreConfig.CoreConfigClashService(Config, false)
                            .GenerateClientCustomConfig(profile, path);
                        if (!generated.Success)
                            return ApiEnvelope<InboundShareView>.Fail("inbound_mixed_share_unavailable", ApiMessageKeys.SettingsMixedShareUnavailable);
                        var yaml = YamlUtils.FromYaml(await File.ReadAllTextAsync(path, cancellationToken));
                        var credentials = ReadMihomoLocalShareCredentials(yaml!);
                        user = credentials.User;
                        password = credentials.Password;
                    }
                    finally
                    {
                        if (File.Exists(path)) File.Delete(path);
                    }
                }
            }
            if (kind == "additional-mixed"
                && !ServiceLib.Services.CoreConfig.MixedInboundConfiguration.ValidCredentials(user, password))
                return ApiEnvelope<InboundShareView>.Fail("inbound_mixed_credentials_required", ApiMessageKeys.SettingsMixedCredentialsRequired);
            return CreateMixedInboundShare(port, user, password, input);
        }, cancellationToken);

    internal static (string User, string Password) ReadMihomoLocalShareCredentials(YamlDotNet.RepresentationModel.YamlMappingNode yaml)
    {
        if (!yaml.Children.TryGetValue(new YamlDotNet.RepresentationModel.YamlScalarNode("authentication"), out var value)
            || value is not YamlDotNet.RepresentationModel.YamlSequenceNode users || users.Children.Count == 0)
            return ("", "");
        var parts = users.Children[0].ToString().Split(':', 2);
        if (parts.Length != 2 || string.IsNullOrWhiteSpace(parts[0]) || string.IsNullOrWhiteSpace(parts[1]))
            throw new InvalidOperationException("Invalid inherited Mihomo authentication.");
        return (parts[0], parts[1]);
    }

    internal static ApiEnvelope<InboundShareView> CreateMixedInboundShare(
        int port, string user, string password, InboundShareInput input)
    {
        if (port is < 1 or > 65535)
            return ApiEnvelope<InboundShareView>.Fail("inbound_invalid_port", ApiMessageKeys.SettingsInvalidPort);
        if (user.Contains(':'))
            return ApiEnvelope<InboundShareView>.Fail("inbound_share_invalid_input", ApiMessageKeys.CommonInvalidInput);
        return CreateInboundShare(new ProfileItem
        {
            ConfigType = EConfigType.SOCKS, Port = port, Username = user, Password = password,
        }, input, "SOCKS5 inbound");
    }

    private static ApiEnvelope<InboundShareView> CreateInboundShare(
        ProfileItem profile, InboundShareInput input, string defaultRemarks)
    {
        if (!TryNormalizeInboundShareAddress(input.Address, out var address))
        {
            return ApiEnvelope<InboundShareView>.Fail("inbound_share_invalid_address", "settings.shadowsocksShareInvalidAddress");
        }
        if (input.Remarks?.Length > 200)
        {
            return ApiEnvelope<InboundShareView>.Fail("inbound_share_invalid_remarks", ApiMessageKeys.CommonInvalidInput);
        }

        profile.Address = address;
        profile.Remarks = string.IsNullOrWhiteSpace(input.Remarks) ? defaultRemarks : input.Remarks.Trim();
        var url = FmtHandler.GetShareUri(profile);
        return string.IsNullOrEmpty(url)
            ? ApiEnvelope<InboundShareView>.Fail("inbound_share_generation_failed", ApiMessageKeys.CommonInvalidInput)
            : ApiEnvelope<InboundShareView>.Ok(new(url), ApiMessageKeys.CommonCompleted);
    }

    private static bool TryNormalizeInboundShareAddress(string? value, out string address)
    {
        address = value?.Trim() ?? string.Empty;
        if (address.StartsWith('[') && address.EndsWith(']'))
        {
            address = address[1..^1];
        }
        if (address.Length is 0 or > 253 || address.Any(char.IsWhiteSpace) || address.Contains('%'))
        {
            return false;
        }
        if (IPAddress.TryParse(address, out var ip))
        {
            if (ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) || ip.Equals(IPAddress.Broadcast))
            {
                return false;
            }
            address = ip.ToString();
            return true;
        }
        return Uri.CheckHostName(address) == UriHostNameType.Dns;
    }
}
