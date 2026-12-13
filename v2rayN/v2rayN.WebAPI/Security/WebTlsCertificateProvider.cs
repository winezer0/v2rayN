using System.Net;
using System.Net.NetworkInformation;
using System.Globalization;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using v2rayN.WebAPI.Launcher;

namespace v2rayN.WebAPI.Security;

/// <summary>
/// Supplies a persistent self-signed certificate only when HTTPS is configured without
/// an explicit Kestrel certificate. Configured certificates remain owned by Kestrel.
/// </summary>
public static class WebTlsCertificateProvider
{
    public const string AutomaticCertificateFileName = "webapi-https.pfx";

    public static X509Certificate2? ConfigureAutomaticCertificate(
        WebApplicationBuilder builder,
        string startupPath)
    {
        var httpsListeners = WebListenerSecurityPolicy.GetEffectiveUrls(builder.Configuration)
            .Where(IsHttpsUrl)
            .ToArray();
        if (httpsListeners.Length == 0
            || httpsListeners.All(url => HasExplicitCertificateConfiguration(builder.Configuration, url)))
        {
            return null;
        }

        var certificate = LoadOrCreateAutomaticCertificate(
            builder.Configuration,
            Path.Combine(startupPath, "WebAPIData"));
        builder.WebHost.ConfigureKestrel(options => options.ConfigureHttpsDefaults(https =>
            https.ServerCertificate = certificate));
        return certificate;
    }

    public static X509Certificate2? LoadExistingAutomaticCertificate(string startupPath)
    {
        var path = Path.Combine(startupPath, "WebAPIData", AutomaticCertificateFileName);
        return File.Exists(path) ? LoadPkcs12(path) : null;
    }

    public static string? GetProbeCertificateSha256(
        IConfiguration configuration,
        string listenUrl,
        string tlsServerName,
        string startupPath,
        string contentRootPath)
    {
        if (!IsHttpsUrl(listenUrl))
        {
            return null;
        }

        var endpoint = FindEndpoint(configuration, listenUrl);
        var endpointCertificate = endpoint?.GetSection("Certificate");
        if (endpointCertificate is not null && HasValues(endpointCertificate))
        {
            return TryGetCertificateSha256(endpointCertificate, contentRootPath);
        }

        var sni = endpoint?.GetSection("Sni");
        if (sni is not null && HasValues(sni))
        {
            var selected = FindSniCertificate(sni, tlsServerName);
            if (selected is not null)
            {
                return TryGetCertificateSha256(selected, contentRootPath);
            }
        }

        var defaultCertificate = configuration.GetSection("Kestrel:Certificates:Default");
        if (HasValues(defaultCertificate))
        {
            return TryGetCertificateSha256(defaultCertificate, contentRootPath);
        }

        var automaticPath = Path.Combine(startupPath, "WebAPIData", AutomaticCertificateFileName);
        if (!File.Exists(automaticPath))
        {
            return null;
        }

        try
        {
            using var automaticCertificate = LoadPkcs12(automaticPath);
            return GetSha256(automaticCertificate);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or CryptographicException or ArgumentException)
        {
            return null;
        }
    }

    public static bool IsValidPinnedCertificate(
        X509Certificate? certificate,
        string? expectedSha256,
        SslPolicyErrors errors)
    {
        if (certificate is null
            || !IsSha256Fingerprint(expectedSha256)
            || (errors & SslPolicyErrors.RemoteCertificateNotAvailable) != 0)
        {
            return false;
        }

        try
        {
            using var actual = new X509Certificate2(certificate);
            var now = DateTime.UtcNow;
            return now >= actual.NotBefore.ToUniversalTime()
                && now <= actual.NotAfter.ToUniversalTime()
                && CryptographicOperations.FixedTimeEquals(
                    Convert.FromHexString(GetSha256(actual)),
                    Convert.FromHexString(expectedSha256!));
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException)
        {
            return false;
        }
    }

    public static string GetSha256(X509Certificate2 certificate) =>
        Convert.ToHexString(SHA256.HashData(certificate.RawData));

    public static bool IsSha256Fingerprint(string? value) =>
        value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private static X509Certificate2 LoadOrCreateAutomaticCertificate(
        IConfiguration configuration,
        string dataDirectory)
    {
        Directory.CreateDirectory(dataDirectory);
        SetPrivateDirectoryPermissions(dataDirectory);
        var certificatePath = Path.Combine(dataDirectory, AutomaticCertificateFileName);
        if (File.Exists(certificatePath))
        {
            return LoadPkcs12(certificatePath);
        }

        var temporaryPath = certificatePath + $".{Guid.NewGuid():N}.tmp";
        try
        {
            using var generated = CreateSelfSignedCertificate(configuration);
            File.WriteAllBytes(temporaryPath, generated.Export(X509ContentType.Pkcs12));
            SetPrivateFilePermissions(temporaryPath);
            try
            {
                File.Move(temporaryPath, certificatePath);
            }
            catch (IOException) when (File.Exists(certificatePath))
            {
                // Another concurrent launcher generated the persistent certificate first.
            }

            SetPrivateFilePermissions(certificatePath);
            return LoadPkcs12(certificatePath);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private static X509Certificate2 CreateSelfSignedCertificate(IConfiguration configuration)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=localhost",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,
            true));
        var enhancedKeyUsage = new OidCollection
        {
            new("1.3.6.1.5.5.7.3.1"), // TLS Web Server Authentication
        };
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(enhancedKeyUsage, true));

        var subjectAlternativeNames = new SubjectAlternativeNameBuilder();
        var dnsNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ipAddresses = new HashSet<IPAddress> { IPAddress.Loopback, IPAddress.IPv6Loopback };
        AddDnsName(dnsNames, Dns.GetHostName());
        foreach (var listener in WebListenerSecurityPolicy.GetEffectiveUrls(configuration))
        {
            if (!IsHttpsUrl(listener) || !TryCreateListenerUri(listener, out var uri))
            {
                continue;
            }

            var host = uri.Host.Trim('[', ']');
            if (IPAddress.TryParse(host, out var address))
            {
                if (!address.Equals(IPAddress.Any) && !address.Equals(IPAddress.IPv6Any))
                {
                    ipAddresses.Add(address);
                }
            }
            else if (host is not ("*" or "+") && Uri.CheckHostName(host) == UriHostNameType.Dns)
            {
                AddDnsName(dnsNames, host);
            }
        }

        try
        {
            foreach (var networkInterface in NetworkInterface.GetAllNetworkInterfaces()
                         .Where(item => item.OperationalStatus == OperationalStatus.Up))
            {
                foreach (var unicastAddress in networkInterface.GetIPProperties().UnicastAddresses)
                {
                    var address = unicastAddress.Address;
                    if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
                        || (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6
                            && !address.IsIPv6LinkLocal && !address.IsIPv6Multicast))
                    {
                        ipAddresses.Add(address);
                    }
                }
            }
        }
        catch (NetworkInformationException)
        {
            // Loopback and configured listener identities are sufficient when the
            // platform cannot enumerate network adapters during first start.
        }

        dnsNames.Add("localhost");
        foreach (var dnsName in dnsNames)
        {
            subjectAlternativeNames.AddDnsName(dnsName);
        }
        foreach (var ipAddress in ipAddresses)
        {
            subjectAlternativeNames.AddIpAddress(ipAddress);
        }
        request.CertificateExtensions.Add(subjectAlternativeNames.Build());

        var now = DateTimeOffset.UtcNow;
        return request.CreateSelfSigned(now.AddMinutes(-5), now.AddYears(5));
    }

    private static void AddDnsName(HashSet<string> names, string value)
    {
        if (Uri.CheckHostName(value) != UriHostNameType.Dns)
        {
            return;
        }

        try
        {
            names.Add(new IdnMapping().GetAscii(value));
        }
        catch (ArgumentException)
        {
            // An invalid configured host is rejected by Kestrel; it is not a cert SAN.
        }
    }

    private static bool HasExplicitCertificateConfiguration(IConfiguration configuration, string listenUrl)
    {
        var endpoint = FindEndpoint(configuration, listenUrl);
        if (endpoint is not null && HasValues(endpoint.GetSection("Certificate")))
        {
            return true;
        }

        var defaultCertificate = configuration.GetSection("Kestrel:Certificates:Default");
        if (HasValues(defaultCertificate))
        {
            return true;
        }

        if (endpoint is null || !TryCreateListenerUri(listenUrl, out var uri))
        {
            return false;
        }

        var tlsServerName = uri.Host.Trim('[', ']');
        if (tlsServerName is "0.0.0.0" or "::")
        {
            tlsServerName = "localhost";
        }
        var sni = endpoint.GetSection("Sni");
        return sni is not null && FindSniCertificate(sni, tlsServerName) is not null;
    }

    private static IConfigurationSection? FindEndpoint(IConfiguration configuration, string listenUrl)
    {
        if (!TryCreateListenerUri(listenUrl, out var target))
        {
            return null;
        }

        return configuration.GetSection("Kestrel:Endpoints").GetChildren()
            .FirstOrDefault(endpoint => TryCreateListenerUri(endpoint["Url"], out var candidate)
                && candidate.Scheme.Equals(target.Scheme, StringComparison.OrdinalIgnoreCase)
                && candidate.Host.Equals(target.Host, StringComparison.OrdinalIgnoreCase)
                && candidate.Port == target.Port);
    }

    private static bool TryCreateListenerUri(string? value, out Uri uri)
    {
        uri = null!;
        var trimmed = value?.Trim() ?? string.Empty;
        var schemeSeparator = trimmed.IndexOf("://", StringComparison.Ordinal);
        if (schemeSeparator <= 0)
        {
            return false;
        }

        var hostStart = schemeSeparator + 3;
        var wildcard = hostStart < trimmed.Length && trimmed[hostStart] is '*' or '+';
        var normalized = wildcard
            ? string.Concat(trimmed.AsSpan(0, hostStart), "localhost", trimmed.AsSpan(hostStart + 1))
            : trimmed;
        if (!Uri.TryCreate(normalized, UriKind.Absolute, out var parsed))
        {
            return false;
        }

        uri = parsed;
        return true;
    }

    private static IConfigurationSection? FindSniCertificate(
        IConfigurationSection sni,
        string tlsServerName)
    {
        var exact = sni.GetChildren().FirstOrDefault(entry =>
            entry.Key.Equals(tlsServerName, StringComparison.OrdinalIgnoreCase));
        if (exact is not null && HasValues(exact.GetSection("Certificate")))
        {
            return exact.GetSection("Certificate");
        }

        var wildcard = sni.GetChildren().FirstOrDefault(entry =>
            entry.Key.StartsWith("*.", StringComparison.Ordinal)
            && tlsServerName.EndsWith(entry.Key[1..], StringComparison.OrdinalIgnoreCase));
        return wildcard is not null && HasValues(wildcard.GetSection("Certificate"))
            ? wildcard.GetSection("Certificate")
            : null;
    }

    private static string? TryGetCertificateSha256(IConfigurationSection certificate, string contentRootPath)
    {
        try
        {
            using var loaded = LoadConfiguredCertificate(certificate, contentRootPath);
            return loaded is null ? null : GetSha256(loaded);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or CryptographicException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private static X509Certificate2? LoadConfiguredCertificate(
        IConfigurationSection certificate,
        string contentRootPath)
    {
        var pathValue = certificate["Path"];
        if (!string.IsNullOrWhiteSpace(pathValue))
        {
            var path = Path.IsPathRooted(pathValue) ? pathValue : Path.Combine(contentRootPath, pathValue);
            var keyPathValue = certificate["KeyPath"];
            if (!string.IsNullOrWhiteSpace(keyPathValue)
                || Path.GetExtension(path).Equals(".pem", StringComparison.OrdinalIgnoreCase))
            {
                var keyPath = string.IsNullOrWhiteSpace(keyPathValue)
                    ? path
                    : Path.IsPathRooted(keyPathValue) ? keyPathValue : Path.Combine(contentRootPath, keyPathValue);
                return string.IsNullOrWhiteSpace(certificate["Password"])
                    ? X509Certificate2.CreateFromPemFile(path, keyPath)
                    : X509Certificate2.CreateFromEncryptedPemFile(path, certificate["Password"], keyPath);
            }

            return X509CertificateLoader.LoadPkcs12FromFile(
                path,
                certificate["Password"],
                GetPrivateKeyStorageFlags());
        }

        var subject = certificate["Subject"];
        if (string.IsNullOrWhiteSpace(subject))
        {
            return null;
        }

        var storeName = certificate["Store"] ?? "My";
        var storeLocation = Enum.TryParse<StoreLocation>(certificate["Location"], true, out var parsedLocation)
            ? parsedLocation
            : StoreLocation.CurrentUser;
        using var store = new X509Store(storeName, storeLocation);
        store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
        var match = store.Certificates.Find(X509FindType.FindBySubjectName, subject, validOnly: false)
            .OfType<X509Certificate2>()
            .FirstOrDefault(item => item.HasPrivateKey);
        return match is null ? null : X509CertificateLoader.LoadCertificate(match.RawData);
    }

    private static X509Certificate2 LoadPkcs12(string path) =>
        X509CertificateLoader.LoadPkcs12FromFile(
            path,
            password: null,
            keyStorageFlags: GetPrivateKeyStorageFlags());

    private static X509KeyStorageFlags GetPrivateKeyStorageFlags() =>
        OperatingSystem.IsWindows()
            ? X509KeyStorageFlags.UserKeySet
            : OperatingSystem.IsMacOS()
                ? X509KeyStorageFlags.DefaultKeySet
                : X509KeyStorageFlags.EphemeralKeySet;

    private static bool HasValues(IConfigurationSection section) =>
        section.Value is not null || section.GetChildren().Any();

    private static bool IsHttpsUrl(string? value) =>
        TryCreateListenerUri(value, out var uri) && uri.Scheme == Uri.UriSchemeHttps;

    private static void SetPrivateDirectoryPermissions(string path)
    {
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    private static void SetPrivateFilePermissions(string path)
    {
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }
}
