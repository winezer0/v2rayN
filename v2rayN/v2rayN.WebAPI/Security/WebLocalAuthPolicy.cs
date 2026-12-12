namespace v2rayN.WebAPI.Security;

/// <summary>
/// Controls opt-in local passwordless session issuance and its request provenance.
/// </summary>
public sealed class WebLocalAuthPolicy
{
    public const string EnvironmentVariable = "V2RAYN_WEB_LOCAL_AUTH_BYPASS";

    public WebLocalAuthPolicy(string? configuredValue)
    {
        if (string.IsNullOrWhiteSpace(configuredValue))
        {
            Enabled = false;
            return;
        }

        if (!bool.TryParse(configuredValue, out var enabled))
        {
            throw new ArgumentException($"{EnvironmentVariable} must be 'true' or 'false'.", nameof(configuredValue));
        }

        Enabled = enabled;
    }

    public bool Enabled { get; }

    /// <summary>
    /// Request-level eligibility for local authentication and first-run setup.
    /// The loopback peer, loopback Host, forwarding-header and same-origin checks
    /// are shared with the existing first-run setup policy.
    /// </summary>
    public bool IsAllowedFromRequest(HttpContext context) =>
        Enabled
        && IsIpv4Loopback(context.Connection.RemoteIpAddress)
        && WebSetupAccessPolicy.IsAllowedFromRequest(context);

    /// <summary>
    /// Minting a session returns a session credential, so require a browser-supplied
    /// same-origin Origin in addition to the local request checks.
    /// </summary>
    public bool CanIssueSession(HttpContext context) =>
        IsAllowedFromRequest(context)
        && context.Request.Headers.Origin.Count == 1
        && WebCorsPolicy.IsSameOriginRequest(context.Request);

    public bool ShouldSuppressCoreAutostart(bool managementKeySetupRequired) =>
        managementKeySetupRequired && !Enabled;

    private static bool IsIpv4Loopback(System.Net.IPAddress? address) =>
        address is not null
        && (address.Equals(System.Net.IPAddress.Loopback)
            || (address.IsIPv4MappedToIPv6
                && address.MapToIPv4().Equals(System.Net.IPAddress.Loopback)));
}
