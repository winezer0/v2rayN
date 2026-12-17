using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace v2rayN.WebAPI.Services;

public sealed class PublicIpLookup : IDisposable
{
    // Query every provider directly and return the first valid public IPv4 address.
    private readonly HttpClient _client;
    private readonly ILogger<PublicIpLookup> _logger;
    private static readonly Provider[] Providers =
    [
        new("https://api.ipify.org?format=json", ResponseFormat.IpJson),
        new("https://ipv4.seeip.org/jsonip", ResponseFormat.IpJson),
        new("https://ipconfig.io/json", ResponseFormat.IpJson),
        new("http://ip-api.com/json?fields=query", ResponseFormat.IpApiJson),
        new("https://whois.pconline.com.cn/ipJson.jsp", ResponseFormat.Jsonp),
        new("https://api.ip2location.io/", ResponseFormat.IpJson),
        new("https://4.ident.me", ResponseFormat.PlainText),
        new("https://ipv4.icanhazip.com", ResponseFormat.PlainText),
        new("https://ifconfig.me/ip", ResponseFormat.PlainText),
        new("https://v4.api.ipinfo.io/ip", ResponseFormat.PlainText),
    ];

    public PublicIpLookup() : this(CreateDirectHandler(), NullLogger<PublicIpLookup>.Instance) { }

    public PublicIpLookup(ILogger<PublicIpLookup> logger) : this(CreateDirectHandler(), logger) { }

    internal PublicIpLookup(HttpMessageHandler handler) : this(handler, NullLogger<PublicIpLookup>.Instance) { }

    internal PublicIpLookup(HttpMessageHandler handler, ILogger<PublicIpLookup> logger)
    {
        _client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 16 * 1024 };
        _logger = logger;
        _client.DefaultRequestHeaders.UserAgent.ParseAdd("v2rayN-WebAPI");
        _client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        _client.DefaultRequestHeaders.Accept.ParseAdd("text/plain");
    }

    internal static HttpClientHandler CreateDirectHandler() =>
        new() { UseProxy = false, AllowAutoRedirect = false };

    public async Task<string?> GetAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var lookupCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var pending = Providers
            .Select(provider => GetProviderAddressAsync(provider, lookupCancellation.Token))
            .ToList();

        try
        {
            while (pending.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var completed = await Task.WhenAny(pending);
                pending.Remove(completed);
                cancellationToken.ThrowIfCancellationRequested();

                var address = await completed;
                if (address is not null)
                    return address.ToString();
            }

            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }
        finally
        {
            lookupCancellation.Cancel();
            ObservePendingTasks(pending);
        }
    }

    private async Task<IPAddress?> GetProviderAddressAsync(Provider provider, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _client.GetAsync(provider.Url, cancellationToken);
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            return TryParseAddress(body, provider.ResponseFormat, out var ip) && IsPublicIPv4(ip) ? ip : null;
        }
        catch (OperationCanceledException) { return null; }
        catch (HttpRequestException) { return null; }
        catch (JsonException) { return null; }
        catch (IOException) { return null; }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // A provider is an external dependency. An unexpected failure from one must not abort the other lookups.
            _logger.LogWarning(exception, "Public IP provider {Provider} failed unexpectedly.", provider.Url);
            return null;
        }
    }

    private static void ObservePendingTasks(IEnumerable<Task<IPAddress?>> tasks)
    {
        foreach (var task in tasks)
        {
            _ = task.ContinueWith(
                static completed => _ = completed.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }

    private static bool TryParseAddress(string body, ResponseFormat responseFormat, out IPAddress address)
    {
        address = IPAddress.None;
        if (responseFormat == ResponseFormat.PlainText)
        {
            if (!IPAddress.TryParse(body.Trim(), out var textAddress) || textAddress is null)
                return false;
            address = textAddress;
            return true;
        }

        if (responseFormat == ResponseFormat.Jsonp)
        {
            const string callback = "IPCallBack(";
            var callbackStart = body.IndexOf(callback, StringComparison.Ordinal);
            if (callbackStart < 0) return false;
            var jsonStart = callbackStart + callback.Length;
            var callbackEnd = body.IndexOf(')', jsonStart);
            if (callbackEnd <= jsonStart) return false;
            body = body[jsonStart..callbackEnd].Trim();
        }

        using var json = JsonDocument.Parse(body);
        if (json.RootElement.ValueKind != JsonValueKind.Object) return false;
        var propertyName = responseFormat == ResponseFormat.IpApiJson ? "query" : "ip";
        if (!json.RootElement.TryGetProperty(propertyName, out var value)
            || value.ValueKind != JsonValueKind.String
            || !IPAddress.TryParse(value.GetString(), out var parsedAddress))
            return false;

        address = parsedAddress;
        return true;
    }

    private sealed record Provider(string Url, ResponseFormat ResponseFormat);

    private enum ResponseFormat
    {
        IpJson,
        IpApiJson,
        Jsonp,
        PlainText,
    }

    private static bool IsPublicIPv4(IPAddress ip)
    {
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = ip.GetAddressBytes();
        return b[0] is not (0 or 10 or 127) && b[0] < 224
            && !(b[0] == 100 && b[1] is >= 64 and <= 127)
            && !(b[0] == 169 && b[1] == 254)
            && !(b[0] == 172 && b[1] is >= 16 and <= 31)
            && !(b[0] == 192 && (b[1] == 168
                || b[1] == 0 && (b[2] == 0 || b[2] == 2)
                || b[1] == 88 && b[2] == 99))
            && !(b[0] == 198 && (b[1] is 18 or 19 || b[1] == 51 && b[2] == 100))
            && !(b[0] == 203 && b[1] == 0 && b[2] == 113);
    }

    public void Dispose() => _client.Dispose();
}
