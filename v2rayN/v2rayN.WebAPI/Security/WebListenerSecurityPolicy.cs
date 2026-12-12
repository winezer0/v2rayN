using System.Net;

namespace v2rayN.WebAPI.Security;

/// <summary>Checks server binding configuration, never request Host/forwarding headers.</summary>
public static class WebListenerSecurityPolicy
{
    public const string DefaultUrl = "http://127.0.0.1:5080";

    public const string MissingManagementKeyMessage =
        "Management Key is required for non-loopback Web listeners. Set V2RAYN_WEB_API_KEY before starting v2rayN.WebAPI, or bind only to 127.0.0.1, localhost, or [::1] for local first-run setup.";

    public static void ApplyDefault(WebApplicationBuilder builder)
    {
        if (string.IsNullOrWhiteSpace(builder.Configuration[WebHostDefaults.ServerUrlsKey])
            && string.IsNullOrWhiteSpace(builder.Configuration["http_ports"])
            && string.IsNullOrWhiteSpace(builder.Configuration["https_ports"]))
        {
            builder.WebHost.UseUrls(DefaultUrl);
        }
    }

    internal static WebListenerBindingOverride? ApplyLocalAuthLoopbackOverride(WebApplicationBuilder builder)
    {
        var configuration = builder.Configuration;
        var originalUrls = GetEffectiveUrls(configuration);
        var endpointSection = configuration.GetSection("Kestrel:Endpoints");
        var endpointEntries = endpointSection.GetChildren()
            .Where(endpoint => endpoint["Url"] is not null)
            .ToArray();
        var configuredUrls = Split(configuration[WebHostDefaults.ServerUrlsKey]);
        var httpPorts = Split(configuration["http_ports"]);
        var httpsPorts = Split(configuration["https_ports"]);

        // Rewrite every configured address source, including currently inactive
        // fallbacks, so a later precedence change cannot expose a wildcard listener.
        foreach (var endpoint in endpointEntries)
        {
            var key = $"Kestrel:Endpoints:{endpoint.Key}:Url";
            configuration[key] = RewriteLoopbackUrl(endpoint["Url"]!, key);
        }

        if (configuredUrls.Length == 0 && (httpPorts.Length > 0 || httpsPorts.Length > 0))
        {
            configuredUrls = httpPorts.Select(port => CreatePortUrl("http", port, "http_ports"))
                .Concat(httpsPorts.Select(port => CreatePortUrl("https", port, "https_ports")))
                .ToArray();
        }

        if (configuredUrls.Length > 0)
        {
            var rewrittenUrls = configuredUrls.Select(url => RewriteLoopbackUrl(url, WebHostDefaults.ServerUrlsKey)).ToArray();
            var urlsValue = string.Join(';', rewrittenUrls);
            configuration[WebHostDefaults.ServerUrlsKey] = urlsValue;
            configuration["http_ports"] = string.Empty;
            configuration["https_ports"] = string.Empty;
            builder.WebHost.UseUrls(rewrittenUrls);
        }

        var boundUrls = GetEffectiveUrls(configuration);
        return originalUrls.SequenceEqual(boundUrls, StringComparer.Ordinal)
            ? null
            : new WebListenerBindingOverride(originalUrls, boundUrls);
    }

    public static string? GetStartupError(IConfiguration configuration, string? managementKey) =>
        string.IsNullOrWhiteSpace(managementKey) && GetEffectiveUrls(configuration).Any(url => !IsLoopbackUrl(url))
            ? MissingManagementKeyMessage
            : null;

    public static IReadOnlyList<string> GetEffectiveUrls(IConfiguration configuration)
    {
        var urls = Split(configuration[WebHostDefaults.ServerUrlsKey]);
        if (urls.Length == 0)
        {
            // ASP.NET Core expands port-only bindings to wildcard addresses, not loopback.
            urls = Split(configuration["http_ports"]).Select(port => $"http://*:{port}")
                .Concat(Split(configuration["https_ports"]).Select(port => $"https://*:{port}"))
                .ToArray();
        }

        var endpoints = configuration.GetSection("Kestrel:Endpoints").GetChildren()
            .Select(endpoint => endpoint["Url"] ?? string.Empty).ToArray();
        // Kestrel endpoints override hosting URLs unless PreferHostingUrls is enabled.
        if (endpoints.Length > 0
            && !(bool.TryParse(configuration[WebHostDefaults.PreferHostingUrlsKey], out var preferUrls)
                && preferUrls && urls.Length > 0))
        {
            return endpoints;
        }

        return urls.Length > 0 ? urls : [DefaultUrl];
    }

    public static bool IsLoopbackUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }

        var host = uri.Host.Trim('[', ']');
        return host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address));
    }

    private static string RewriteLoopbackUrl(string url, string settingName)
    {
        var schemeSeparator = url.IndexOf("://", StringComparison.Ordinal);
        var scheme = schemeSeparator > 0 ? url[..schemeSeparator] : string.Empty;
        var address = schemeSeparator > 0 ? url[(schemeSeparator + 3)..] : string.Empty;
        var suffixIndex = address.IndexOfAny(['/', '?', '#']);
        var authority = suffixIndex >= 0 ? address[..suffixIndex] : address;
        var suffix = suffixIndex >= 0 ? address[suffixIndex..] : string.Empty;
        var portSuffix = GetPortSuffix(authority);
        if ((!scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                && !scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            || string.IsNullOrWhiteSpace(authority)
            || authority.Any(char.IsWhiteSpace)
            || authority.Contains('@')
            || (suffix.Length > 0 && suffix != "/")
            || portSuffix is null)
        {
            throw new InvalidOperationException(
                $"Cannot safely rebind {settingName} value '{url}' for local passwordless sign-in. Use a valid HTTP(S) listener URL without a path, query, or fragment.");
        }

        return $"{scheme}://{IPAddress.Loopback}{portSuffix}";
    }

    private static string? GetPortSuffix(string authority)
    {
        string host;
        string portSuffix;
        if (authority.Length > 0 && authority[0] == '[')
        {
            var closeBracket = authority.IndexOf(']');
            if (closeBracket < 0)
            {
                return null;
            }

            host = authority[..(closeBracket + 1)];
            var remainder = authority[(closeBracket + 1)..];
            if (remainder.Length == 0)
            {
                portSuffix = string.Empty;
            }
            else if (remainder[0] == ':' && IsValidPort(remainder[1..]))
            {
                portSuffix = remainder;
            }
            else
            {
                return null;
            }
        }
        else
        {
            var colon = authority.LastIndexOf(':');
            if (colon < 0)
            {
                host = authority;
                portSuffix = string.Empty;
            }
            else
            {
                if (colon != authority.IndexOf(':') || !IsValidPort(authority[(colon + 1)..]))
                {
                    return null;
                }

                host = authority[..colon];
                portSuffix = authority[colon..];
            }
        }

        return string.IsNullOrWhiteSpace(host) || !IsValidListenerHost(host) ? null : portSuffix;
    }

    private static bool IsValidListenerHost(string host)
    {
        if (host is "*" or "+")
        {
            return true;
        }

        if (host.Length >= 2 && host[0] == '[' && host[^1] == ']')
        {
            return IPAddress.TryParse(host[1..^1], out var address)
                && address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6;
        }

        return Uri.CheckHostName(host) != UriHostNameType.Unknown;
    }

    private static bool IsValidPort(string value) =>
        int.TryParse(value, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var port)
        && port is >= 0 and <= 65535;

    private static string CreatePortUrl(string scheme, string portValue, string settingName)
    {
        if (!int.TryParse(portValue, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var port)
            || port is < 0 or > 65535)
        {
            throw new InvalidOperationException(
                $"Cannot safely rebind {settingName} value '{portValue}' for local passwordless sign-in. Configure a valid port from 0 to 65535.");
        }

        return $"{scheme}://{IPAddress.Loopback}:{port}";
    }

    private static string[] Split(string? value) =>
        (value ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

internal sealed record WebListenerBindingOverride(
    IReadOnlyList<string> OriginalUrls,
    IReadOnlyList<string> BoundUrls);
