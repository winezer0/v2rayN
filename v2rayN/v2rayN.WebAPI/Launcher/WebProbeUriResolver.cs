using System.Net;
using v2rayN.WebAPI.Security;

namespace v2rayN.WebAPI.Launcher;

/// <summary>
/// Describes a local health request independently from the listener's bind address.
/// For HTTPS, the URI host supplies TLS SNI while the socket always connects to a
/// loopback address and the HTTP Host remains local for process diagnostics.
/// </summary>
public sealed record WebHealthProbeTarget(
    Uri HealthUri,
    string ConnectAddress,
    string RequestHost,
    string? CertificateSha256 = null);

/// <summary>Resolves a verifiable local health target for an effective Kestrel listener.</summary>
public static class WebProbeUriResolver
{
    public const string HealthPath = "/api/health";
    public const string DiagnosticRequestHost = "localhost";

    public sealed record WebProbeEndpoints(WebHealthProbeTarget HealthProbeTarget);

    public static bool IsProbeableTarget(WebHealthProbeTarget? target)
    {
        if (target is null
            || !Uri.TryCreate(target.HealthUri?.ToString(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || (uri.Scheme == Uri.UriSchemeHttp && !WebSetupAccessPolicy.IsLocalHost(uri.Host))
            || uri.Port is < 1 or > 65535
            || !string.Equals(uri.AbsolutePath, HealthPath, StringComparison.Ordinal)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment)
            || !IPAddress.TryParse(target.ConnectAddress, out var connectAddress)
            || (!connectAddress.Equals(IPAddress.Loopback)
                && !connectAddress.Equals(IPAddress.IPv6Loopback))
            || !WebSetupAccessPolicy.IsLocalHost(target.RequestHost))
        {
            return false;
        }

        return uri.Scheme != Uri.UriSchemeHttps
            || WebTlsCertificateProvider.IsSha256Fingerprint(target.CertificateSha256);
    }

    public static bool TryResolve(
        IConfiguration configuration,
        out WebProbeEndpoints endpoints,
        string? startupPath = null,
        string? contentRootPath = null)
    {
        startupPath ??= Utils.StartupPath();
        contentRootPath ??= AppContext.BaseDirectory;
        foreach (var listenUrl in WebListenerSecurityPolicy.GetEffectiveUrls(configuration))
        {
            if (!TryCreateTarget(listenUrl, out var target))
            {
                continue;
            }

            if (target.HealthUri.Scheme == Uri.UriSchemeHttps)
            {
                var certificateSha256 = WebTlsCertificateProvider.GetProbeCertificateSha256(
                    configuration,
                    listenUrl,
                    target.HealthUri.Host.Trim('[', ']'),
                    startupPath,
                    contentRootPath);
                target = target with { CertificateSha256 = certificateSha256 };
            }

            if (!IsProbeableTarget(target))
            {
                continue;
            }

            endpoints = new WebProbeEndpoints(target);
            return true;
        }

        endpoints = null!;
        return false;
    }

    public static bool TryCreateTarget(string listenUrl, out WebHealthProbeTarget target)
    {
        target = null!;
        var trimmed = listenUrl?.Trim() ?? string.Empty;
        var schemeSeparator = trimmed.IndexOf("://", StringComparison.Ordinal);
        if (schemeSeparator <= 0)
        {
            return false;
        }

        // Kestrel wildcard hosts are not valid System.Uri hosts. Use localhost for the
        // TLS identity and health Host header while connecting directly to loopback.
        var authorityStart = schemeSeparator + 3;
        var wildcard = authorityStart < trimmed.Length && trimmed[authorityStart] is '*' or '+';
        var normalized = wildcard
            ? string.Concat(trimmed.AsSpan(0, authorityStart), "localhost", trimmed.AsSpan(authorityStart + 1))
            : trimmed;
        if (!Uri.TryCreate(normalized, UriKind.Absolute, out var listener)
            || (listener.Scheme != Uri.UriSchemeHttp && listener.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }

        var connectAddress = MapToLoopbackAddress(listener.Host, wildcard);
        if (connectAddress is null)
        {
            return false;
        }

        // Keep a configured DNS name for HTTPS SNI/certificate validation. HTTP probes
        // use localhost so no listener hostname ever triggers an external DNS request.
        var requestUriHost = wildcard
            ? "localhost"
            : listener.Scheme == Uri.UriSchemeHttps
            && !IPAddress.TryParse(listener.Host.Trim('[', ']'), out _)
                ? listener.Host
                : connectAddress;
        var healthUri = new UriBuilder(listener.Scheme, requestUriHost, listener.Port, HealthPath).Uri;
        target = new WebHealthProbeTarget(healthUri, connectAddress, DiagnosticRequestHost);
        return true;
    }

    private static string? MapToLoopbackAddress(string host, bool wildcard)
    {
        if (wildcard)
        {
            return "127.0.0.1";
        }

        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            return IPAddress.Loopback.ToString();
        }

        var literal = host.Trim('[', ']');
        if (!IPAddress.TryParse(literal, out var address))
        {
            // A Kestrel DNS host is a wildcard bind. The original name is retained only
            // in the HTTPS URI; the TCP connection itself is explicitly loopback.
            return "127.0.0.1";
        }

        if (address.Equals(IPAddress.Any))
        {
            return IPAddress.Loopback.ToString();
        }

        if (address.Equals(IPAddress.IPv6Any))
        {
            return IPAddress.IPv6Loopback.ToString();
        }

        return address.Equals(IPAddress.Loopback) || address.Equals(IPAddress.IPv6Loopback)
            ? address.ToString()
            : null;
    }
}
