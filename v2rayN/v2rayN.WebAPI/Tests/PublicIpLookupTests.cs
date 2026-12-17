using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using v2rayN.WebAPI.Api;
using v2rayN.WebAPI.Services;

namespace v2rayN.WebAPI.Tests;

public class PublicIpLookupTests
{
    private static readonly string[] ProviderUris =
    [
        "https://api.ipify.org/?format=json",
        "https://ipv4.seeip.org/jsonip",
        "https://ipconfig.io/json",
        "http://ip-api.com/json?fields=query",
        "https://whois.pconline.com.cn/ipJson.jsp",
        "https://api.ip2location.io/",
        "https://4.ident.me/",
        "https://ipv4.icanhazip.com/",
        "https://ifconfig.me/ip",
        "https://v4.api.ipinfo.io/ip",
    ];

    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(2)]
    [Arguments(3)]
    [Arguments(4)]
    [Arguments(5)]
    [Arguments(6)]
    [Arguments(7)]
    [Arguments(8)]
    [Arguments(9)]
    public async Task ParsesEachProviderResponseFormat(int providerIndex)
    {
        var expectedUri = new Uri(ProviderUris[providerIndex]);
        var handler = new StubHandler((request, _, _) => Task.FromResult(
            request.RequestUri!.Host == expectedUri.Host
                ? ProviderResponse(request)
                : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        using var lookup = new PublicIpLookup(handler);

        var result = await lookup.GetAsync(default);

        await result.Should().BeEqualTo("8.8.8.8");
        await handler.RequestUris.Count.Should().BeEqualTo(ProviderUris.Length);
        await string.Join("|", handler.RequestUris.Select(uri => uri.AbsoluteUri).OrderBy(uri => uri))
            .Should().BeEqualTo(string.Join("|", ProviderUris.OrderBy(uri => uri)));
        await handler.RequestHeadersValid.Should().BeTrue();
    }

    [Test]
    public async Task ReturnsAValidAddressAndCancelsOtherInFlightProviders()
    {
        var started = new SignalCounter(ProviderUris.Length);
        var cancelled = new SignalCounter(ProviderUris.Length - 1);
        var handler = new StubHandler((request, call, token) =>
        {
            started.Signal();
            return call == 1
                ? Task.FromResult(ProviderResponse(request))
                : WaitForCancellationAsync(token, cancelled);
        });
        using var lookup = new PublicIpLookup(handler);

        var result = await lookup.GetAsync(default);

        await result.Should().BeEqualTo("8.8.8.8");
        await started.Completion.WaitAsync(TimeSpan.FromSeconds(2));
        await cancelled.Completion.WaitAsync(TimeSpan.FromSeconds(2));
        await handler.RequestUris.Count.Should().BeEqualTo(ProviderUris.Length);
    }

    [Test]
    public async Task IgnoresInvalidResponsesAndWaitsForAValidAddress()
    {
        var started = new SignalCounter(ProviderUris.Length);
        var validResponse = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new StubHandler((request, call, token) =>
        {
            started.Signal();
            return call switch
            {
                1 => Task.FromResult(JsonResponse("10.0.0.1")),
                2 => validResponse.Task.WaitAsync(token),
                _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)),
            };
        });
        using var lookup = new PublicIpLookup(handler);
        var lookupTask = lookup.GetAsync(default);

        await started.Completion.WaitAsync(TimeSpan.FromSeconds(2));
        await Task.Delay(50);
        var completedBeforeValidResponse = lookupTask.IsCompleted;
        using var validRequest = new HttpRequestMessage(HttpMethod.Get, ProviderUris[1]);
        validResponse.SetResult(ProviderResponse(validRequest));

        var result = await lookupTask;

        await completedBeforeValidResponse.Should().BeFalse();
        await result.Should().BeEqualTo("8.8.8.8");
    }

    [Test]
    public async Task ProviderErrorsDoNotPreventOtherProvidersFromReturningAnAddress()
    {
        var handler = new StubHandler((request, call, _) => call switch
        {
            1 => Task.FromException<HttpResponseMessage>(new InvalidOperationException("Unexpected provider failure.")),
            2 => Task.FromException<HttpResponseMessage>(new TaskCanceledException()),
            _ => Task.FromResult(ProviderResponse(request, "9.9.9.9")),
        });
        using var lookup = new PublicIpLookup(handler);

        var result = await lookup.GetAsync(default);

        await result.Should().BeEqualTo("9.9.9.9");
        await handler.RequestUris.Count.Should().BeEqualTo(ProviderUris.Length);
    }

    [Test]
    public async Task AllProvidersAreStartedOnceWhenEveryResponseFails()
    {
        var handler = new StubHandler((_, _, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)));
        using var lookup = new PublicIpLookup(handler);

        var result = await lookup.GetAsync(default);

        await (result is null).Should().BeTrue();
        await handler.RequestUris.Count.Should().BeEqualTo(ProviderUris.Length);
        await string.Join("|", handler.RequestUris.Select(uri => uri.AbsoluteUri).OrderBy(uri => uri))
            .Should().BeEqualTo(string.Join("|", ProviderUris.OrderBy(uri => uri)));
    }

    [Test]
    public async Task CallerCancellationCancelsAllProviderRequests()
    {
        using var cancellation = new CancellationTokenSource();
        var started = new SignalCounter(ProviderUris.Length);
        var cancelledProviders = new SignalCounter(ProviderUris.Length);
        var handler = new StubHandler((_, _, token) =>
        {
            started.Signal();
            return WaitForCancellationAsync(token, cancelledProviders);
        });
        using var lookup = new PublicIpLookup(handler);
        var lookupTask = lookup.GetAsync(cancellation.Token);
        var cancelled = false;

        await started.Completion.WaitAsync(TimeSpan.FromSeconds(2));
        cancellation.Cancel();
        try { await lookupTask; }
        catch (OperationCanceledException) { cancelled = true; }

        await cancelled.Should().BeTrue();
        await cancelledProviders.Completion.WaitAsync(TimeSpan.FromSeconds(2));
        await handler.RequestUris.Count.Should().BeEqualTo(ProviderUris.Length);
    }

    [Test]
    public async Task ProductionHandlerUsesDirectRequestsWithoutRedirects()
    {
        using var handler = PublicIpLookup.CreateDirectHandler();

        await handler.UseProxy.Should().BeFalse();
        await handler.AllowAutoRedirect.Should().BeFalse();
    }

    [Test]
    public async Task PublicIpEndpointReturnsNoStoreAddressOnSuccess()
    {
        var handler = new StubHandler((request, _, _) => Task.FromResult(ProviderResponse(request)));
        using var lookup = new PublicIpLookup(handler);
        using var services = CreateResultServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Response.Body = new MemoryStream();

        var result = await WebApiEndpoints.GetPublicIpAsync(lookup, context, default);
        await result.ExecuteAsync(context);

        await context.Response.StatusCode.Should().BeEqualTo(StatusCodes.Status200OK);
        await context.Response.Headers.CacheControl.ToString().Should().BeEqualTo("no-store");
        context.Response.Body.Position = 0;
        using var json = await JsonDocument.ParseAsync(context.Response.Body);
        await json.RootElement.GetProperty("data").GetProperty("address").GetString().Should().BeEqualTo("8.8.8.8");
    }

    [Test]
    public async Task PublicIpEndpointReturns502WhenAllProvidersFail()
    {
        var handler = new StubHandler((_, _, _) => Task.FromException<HttpResponseMessage>(new InvalidOperationException("Unexpected provider failure.")));
        using var lookup = new PublicIpLookup(handler);
        using var services = CreateResultServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Response.Body = new MemoryStream();

        var result = await WebApiEndpoints.GetPublicIpAsync(lookup, context, default);
        await result.ExecuteAsync(context);

        await context.Response.StatusCode.Should().BeEqualTo(StatusCodes.Status502BadGateway);
        await context.Response.Headers.CacheControl.ToString().Should().BeEqualTo("no-store");
        context.Response.Body.Position = 0;
        using var json = await JsonDocument.ParseAsync(context.Response.Body);
        await json.RootElement.GetProperty("code").GetString().Should().BeEqualTo("public_ip_unavailable");
        await json.RootElement.GetProperty("messageKey").GetString().Should().BeEqualTo("settings.publicIpFailed");
    }

    [Test]
    [Arguments("0.0.0.1")]
    [Arguments("10.0.0.1")]
    [Arguments("100.64.0.1")]
    [Arguments("127.0.0.1")]
    [Arguments("169.254.1.1")]
    [Arguments("172.16.0.1")]
    [Arguments("192.0.0.1")]
    [Arguments("192.0.2.1")]
    [Arguments("192.88.99.1")]
    [Arguments("192.168.1.1")]
    [Arguments("198.18.0.1")]
    [Arguments("198.51.100.1")]
    [Arguments("203.0.113.1")]
    [Arguments("224.0.0.1")]
    [Arguments("240.0.0.1")]
    [Arguments("::1")]
    public async Task RejectsPrivateReservedAndNonIpv4Responses(string ip)
    {
        var handler = new StubHandler((_, _, _) => Task.FromResult(JsonResponse(ip)));
        using var lookup = new PublicIpLookup(handler);

        var result = await lookup.GetAsync(default);

        await (result is null).Should().BeTrue();
        await handler.RequestUris.Count.Should().BeEqualTo(ProviderUris.Length);
    }

    [Test]
    [Arguments("8.8.8.8")]
    [Arguments("1.1.1.1")]
    [Arguments("192.2.0.1")]
    public async Task AcceptsPublicIpv4Responses(string ip)
    {
        var handler = new StubHandler((request, _, _) => Task.FromResult(ProviderResponse(request, ip)));
        using var lookup = new PublicIpLookup(handler);

        var result = await lookup.GetAsync(default);

        await result.Should().BeEqualTo(ip);
        await handler.RequestUris.Count.Should().BeEqualTo(ProviderUris.Length);
    }

    private static HttpResponseMessage JsonResponse(string ip) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(new { ip })),
    };

    private static HttpResponseMessage ProviderResponse(HttpRequestMessage request, string ip = "8.8.8.8") => request.RequestUri!.Host switch
    {
        "ip-api.com" => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(new { query = ip })),
        },
        "whois.pconline.com.cn" => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent($"if(window.IPCallBack) {{IPCallBack({{\"ip\":\"{ip}\"}});}}"),
        },
        "4.ident.me" or "ipv4.icanhazip.com" or "ifconfig.me" or "v4.api.ipinfo.io" =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(ip + "\n") },
        _ => JsonResponse(ip),
    };

    private static ServiceProvider CreateResultServiceProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.ConfigureHttpJsonOptions(_ => { });
        return services.BuildServiceProvider();
    }

    private sealed class StubHandler(Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        private int _calls;
        private int _requestHeadersValid = 1;
        private readonly ConcurrentQueue<Uri> _requestUris = new();
        public IReadOnlyCollection<Uri> RequestUris => _requestUris.ToArray();
        public bool RequestHeadersValid => Volatile.Read(ref _requestHeadersValid) == 1;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            _requestUris.Enqueue(request.RequestUri!);
            if (!request.Headers.Accept.Any(value => value.MediaType == "application/json")
                || !request.Headers.Accept.Any(value => value.MediaType == "text/plain")
                || !request.Headers.UserAgent.Any(value => value.Product?.Name == "v2rayN-WebAPI"))
                Interlocked.Exchange(ref _requestHeadersValid, 0);
            return send(request, Interlocked.Increment(ref _calls), cancellationToken);
        }
    }

    private static async Task<HttpResponseMessage> WaitForCancellationAsync(CancellationToken cancellationToken, SignalCounter cancelled)
    {
        using var registration = cancellationToken.Register(cancelled.Signal);
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
    }

    private sealed class SignalCounter(int target)
    {
        private int _count;
        private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Completion => _completion.Task;

        public void Signal()
        {
            if (Interlocked.Increment(ref _count) >= target)
                _completion.TrySetResult();
        }
    }
}
