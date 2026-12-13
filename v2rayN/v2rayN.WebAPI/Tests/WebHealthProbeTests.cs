using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using v2rayN.WebAPI.Launcher;
using v2rayN.WebAPI.Security;

namespace v2rayN.WebAPI.Tests;

public class WebHealthProbeTests
{
    [Test]
    public async Task HttpsProbeUsesPinnedCertificateLoopbackSocketAndLocalHttpHost()
    {
        using var certificate = CreateCertificate("localhost");
        await using var server = new OneShotHttpsServer(certificate);
        var target = new WebHealthProbeTarget(
            new Uri($"https://tls-name.invalid:{server.Port}/api/health"),
            "127.0.0.1",
            "localhost",
            WebTlsCertificateProvider.GetSha256(certificate));

        var result = await new WebHealthProbe().ProbeAsync(target, CancellationToken.None);
        var observedHost = await server.Completion;

        await result.IsHealthy.Should().BeTrue();
        await result.InstanceProcessId.Should().BeEqualTo(Environment.ProcessId);
        await observedHost.Should().BeEqualTo("localhost");
    }

    [Test]
    public async Task HttpsProbeRejectsAValidButUnexpectedCertificate()
    {
        using var servedCertificate = CreateCertificate("localhost");
        using var unexpectedCertificate = CreateCertificate("localhost");
        await using var server = new OneShotHttpsServer(servedCertificate);
        var target = new WebHealthProbeTarget(
            new Uri($"https://localhost:{server.Port}/api/health"),
            "127.0.0.1",
            "localhost",
            WebTlsCertificateProvider.GetSha256(unexpectedCertificate));

        var result = await new WebHealthProbe().ProbeAsync(target, CancellationToken.None);
        _ = await server.Completion;

        await result.IsHealthy.Should().BeFalse();
        await (result.InstanceProcessId is null).Should().BeTrue();
    }

    [Test]
    public async Task HttpsProbeRefusesAnUnpinnedTargetBeforeConnecting()
    {
        var target = new WebHealthProbeTarget(
            new Uri("https://localhost:5443/api/health"),
            "127.0.0.1",
            "localhost");

        var result = await new WebHealthProbe().ProbeAsync(target, CancellationToken.None);

        await result.IsHealthy.Should().BeFalse();
        await (result.InstanceProcessId is null).Should().BeTrue();
    }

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

    private sealed class OneShotHttpsServer : IAsyncDisposable
    {
        private readonly TcpListener _listener;
        private readonly X509Certificate2 _certificate;

        public OneShotHttpsServer(X509Certificate2 certificate)
        {
            _certificate = certificate;
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            Completion = AcceptOneAsync();
        }

        public int Port { get; }
        public Task<string?> Completion { get; }

        public ValueTask DisposeAsync()
        {
            _listener.Stop();
            return ValueTask.CompletedTask;
        }

        private async Task<string?> AcceptOneAsync()
        {
            try
            {
                using var client = await _listener.AcceptTcpClientAsync();
                await using var tls = new SslStream(client.GetStream(), leaveInnerStreamOpen: false);
                await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = _certificate,
                    EnabledSslProtocols = System.Security.Authentication.SslProtocols.Tls12
                        | System.Security.Authentication.SslProtocols.Tls13,
                });

                using var reader = new StreamReader(tls, Encoding.ASCII, detectEncodingFromByteOrderMarks: false,
                    bufferSize: 1024, leaveOpen: true);
                _ = await reader.ReadLineAsync();
                string? host = null;
                while (await reader.ReadLineAsync() is { Length: > 0 } header)
                {
                    if (header.StartsWith("Host:", StringComparison.OrdinalIgnoreCase))
                    {
                        host = header[5..].Trim();
                    }
                }

                const string body = "{\"status\":\"ok\"}";
                var response = $"HTTP/1.1 200 OK\r\n"
                    + $"Content-Length: {Encoding.UTF8.GetByteCount(body)}\r\n"
                    + "Connection: close\r\n"
                    + $"X-v2rayn-WebAPI-instance-pid: {Environment.ProcessId}\r\n"
                    + "X-v2rayn-WebAPI-core-process-ids: \r\n"
                    + "\r\n"
                    + body;
                await tls.WriteAsync(Encoding.UTF8.GetBytes(response));
                await tls.FlushAsync();
                return host;
            }
            catch (Exception exception) when (exception is IOException or SocketException or
                System.Security.Authentication.AuthenticationException or ObjectDisposedException)
            {
                return null;
            }
        }
    }
}
