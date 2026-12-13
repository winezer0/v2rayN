using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using v2rayN.WebAPI.Launcher;
using v2rayN.WebAPI.Security;

namespace v2rayN.WebAPI.Tests;

public class WebTlsCertificateProviderTests
{
    [Test]
    public async Task HttpOnlyConfigurationDoesNotCreateTlsState()
    {
        using var directory = new TemporaryDirectory();
        var builder = CreateBuilder("http://127.0.0.1:5080");

        using var certificate = WebTlsCertificateProvider.ConfigureAutomaticCertificate(builder, directory.Path);

        await (certificate is null).Should().BeTrue();
        await File.Exists(AutomaticCertificatePath(directory.Path)).Should().BeFalse();
    }

    [Test]
    public async Task MissingHttpsCertificateIsGeneratedOnceAndPersistsAcrossStarts()
    {
        using var directory = new TemporaryDirectory();
        using var firstCertificate = WebTlsCertificateProvider.ConfigureAutomaticCertificate(
            CreateBuilder("https://127.0.0.1:5443"),
            directory.Path);

        await (firstCertificate is not null && firstCertificate.HasPrivateKey).Should().BeTrue();
        var path = AutomaticCertificatePath(directory.Path);
        await File.Exists(path).Should().BeTrue();
        var firstSha256 = WebTlsCertificateProvider.GetSha256(firstCertificate!);

        using var secondCertificate = WebTlsCertificateProvider.ConfigureAutomaticCertificate(
            CreateBuilder("https://127.0.0.1:5443"),
            directory.Path);

        await WebTlsCertificateProvider.GetSha256(secondCertificate!).Should().BeEqualTo(firstSha256);
        await (WebTlsCertificateProvider.IsSha256Fingerprint(firstSha256)).Should().BeTrue();
        if (OperatingSystem.IsLinux())
        {
            await File.GetUnixFileMode(path)
                .Should().BeEqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    [Test]
    public async Task ExplicitCertificateIsPreservedAndItsPublicIdentityIsUsedForProbes()
    {
        using var directory = new TemporaryDirectory();
        using var expectedCertificate = CreateCertificate("custom.example");
        var certificatePath = Path.Combine(directory.Path, "custom.pfx");
        await File.WriteAllBytesAsync(certificatePath, expectedCertificate.Export(X509ContentType.Pkcs12, "test-pass"));
        var builder = CreateBuilder("https://custom.example:5443");
        builder.Configuration["Kestrel:Endpoints:Https:Url"] = "https://custom.example:5443";
        builder.Configuration["Kestrel:Endpoints:Https:Certificate:Path"] = "custom.pfx";
        builder.Configuration["Kestrel:Endpoints:Https:Certificate:Password"] = "test-pass";

        using var automatic = WebTlsCertificateProvider.ConfigureAutomaticCertificate(builder, directory.Path);

        await (automatic is null).Should().BeTrue();
        await File.Exists(AutomaticCertificatePath(directory.Path)).Should().BeFalse();
        await WebProbeUriResolver.TryResolve(
            builder.Configuration,
            out var endpoints,
            directory.Path,
            directory.Path).Should().BeTrue();
        await endpoints.HealthProbeTarget.HealthUri.ToString()
            .Should().BeEqualTo("https://custom.example:5443/api/health");
        await endpoints.HealthProbeTarget.CertificateSha256
            .Should().BeEqualTo(WebTlsCertificateProvider.GetSha256(expectedCertificate));
    }

    [Test]
    public async Task ExplicitCertificateOnWildcardHttpsEndpointIsUsedForLocalProbe()
    {
        using var directory = new TemporaryDirectory();
        using var expectedCertificate = CreateCertificate("localhost");
        var certificatePath = Path.Combine(directory.Path, "wildcard.pfx");
        await File.WriteAllBytesAsync(certificatePath, expectedCertificate.Export(X509ContentType.Pkcs12, "test-pass"));
        var builder = CreateBuilder("https://*:5443");
        builder.Configuration["Kestrel:Endpoints:Https:Url"] = "https://*:5443";
        builder.Configuration["Kestrel:Endpoints:Https:Certificate:Path"] = "wildcard.pfx";
        builder.Configuration["Kestrel:Endpoints:Https:Certificate:Password"] = "test-pass";

        using var automatic = WebTlsCertificateProvider.ConfigureAutomaticCertificate(builder, directory.Path);

        await (automatic is null).Should().BeTrue();
        await File.Exists(AutomaticCertificatePath(directory.Path)).Should().BeFalse();
        await WebProbeUriResolver.TryResolve(
            builder.Configuration,
            out var endpoints,
            directory.Path,
            directory.Path).Should().BeTrue();
        await endpoints.HealthProbeTarget.HealthUri.ToString()
            .Should().BeEqualTo("https://localhost:5443/api/health");
        await endpoints.HealthProbeTarget.CertificateSha256
            .Should().BeEqualTo(WebTlsCertificateProvider.GetSha256(expectedCertificate));
    }

    [Test]
    public async Task NonMatchingHttpsListenerDoesNotSilentlyReceiveTheGeneratedCertificatePin()
    {
        using var directory = new TemporaryDirectory();
        var builder = CreateBuilder("https://127.0.0.1:5443");
        var certificatePath = AutomaticCertificatePath(directory.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(certificatePath)!);
        await File.WriteAllTextAsync(certificatePath, "not-a-certificate");

        var failed = false;
        try
        {
            using var _ = WebTlsCertificateProvider.ConfigureAutomaticCertificate(builder, directory.Path);
        }
        catch (CryptographicException)
        {
            failed = true;
        }

        await failed.Should().BeTrue();
        await (WebProbeUriResolver.TryResolve(
            builder.Configuration,
            out _,
            directory.Path,
            directory.Path)).Should().BeFalse();
    }

    private static WebApplicationBuilder CreateBuilder(string url)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = [],
            ContentRootPath = AppContext.BaseDirectory,
            EnvironmentName = "Production",
        });
        builder.Configuration["urls"] = url;
        return builder;
    }

    private static string AutomaticCertificatePath(string startupPath) =>
        Path.Combine(startupPath, "WebAPIData", WebTlsCertificateProvider.AutomaticCertificateFileName);

    private static X509Certificate2 CreateCertificate(string dnsName)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            $"CN={dnsName}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var subjectAlternativeNames = new SubjectAlternativeNameBuilder();
        subjectAlternativeNames.AddDnsName(dnsName);
        request.CertificateExtensions.Add(subjectAlternativeNames.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new("1.3.6.1.5.5.7.3.1") }, true));
        var now = DateTimeOffset.UtcNow;
        using var generated = request.CreateSelfSigned(now.AddMinutes(-5), now.AddDays(7));
        return X509CertificateLoader.LoadPkcs12(
            generated.Export(X509ContentType.Pkcs12),
            password: null,
            keyStorageFlags: OperatingSystem.IsWindows()
                ? X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable
                : OperatingSystem.IsMacOS()
                    ? X509KeyStorageFlags.DefaultKeySet | X509KeyStorageFlags.Exportable
                    : X509KeyStorageFlags.EphemeralKeySet | X509KeyStorageFlags.Exportable);
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"v2rayn-WebAPI-cert-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
