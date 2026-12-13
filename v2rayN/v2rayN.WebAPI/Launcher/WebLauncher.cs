using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using v2rayN.WebAPI.Security;

namespace v2rayN.WebAPI.Launcher;

public interface IWebHealthProbe
{
    Task<WebHealthProbeResult> ProbeAsync(WebHealthProbeTarget target, CancellationToken cancellationToken);
}

public sealed record WebHealthProbeResult(
    bool IsHealthy,
    int? InstanceProcessId,
    string? ShutdownStage = null,
    IReadOnlyList<int>? CoreProcessIds = null,
    string? CoreState = null,
    string? WebVersion = null,
    string? CoreProfileId = null);

/// <summary>
/// Locates executables on PATH for the detached child, native update and restore paths.
/// </summary>
internal static class ExecutableLocator
{
    public static string? Find(string name)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(directory, name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}

public sealed class WebHealthProbe : IWebHealthProbe
{
    private readonly ConcurrentDictionary<WebHealthProbeTarget, HttpClient> _clients = new();

    public async Task<WebHealthProbeResult> ProbeAsync(
        WebHealthProbeTarget target,
        CancellationToken cancellationToken)
    {
        if (!WebProbeUriResolver.IsProbeableTarget(target))
        {
            return new WebHealthProbeResult(false, null);
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, target.HealthUri)
            {
                Version = HttpVersion.Version11,
                VersionPolicy = HttpVersionPolicy.RequestVersionExact,
            };
            request.Headers.Host = target.RequestHost;
            using var response = await _clients.GetOrAdd(target, CreateClient)
                .SendAsync(request, cancellationToken);
            var instanceProcessId = response.Headers.TryGetValues("X-v2rayn-WebAPI-instance-pid", out var values)
                && int.TryParse(values.FirstOrDefault(), out var parsedProcessId)
                    ? parsedProcessId
                    : (int?)null;
            var shutdownStage = response.Headers.TryGetValues("X-v2rayn-WebAPI-shutdown-stage", out var stageValues)
                ? stageValues.FirstOrDefault()
                : null;
            var coreProcessIds = response.Headers.TryGetValues("X-v2rayn-WebAPI-core-process-ids", out var processValues)
                ? processValues.FirstOrDefault()?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(value => int.TryParse(value, out var processId) ? processId : 0)
                    .Where(processId => processId > 0)
                    .Distinct()
                    .ToArray()
                : [];
            var coreState = response.Headers.TryGetValues("X-v2rayn-WebAPI-core-state", out var stateValues)
                ? stateValues.FirstOrDefault()
                : null;
            var webVersion = response.Headers.TryGetValues("X-v2rayn-WebAPI-version", out var versionValues)
                ? versionValues.FirstOrDefault()
                : null;
            var coreProfileId = response.Headers.TryGetValues("X-v2rayn-WebAPI-core-profile-id", out var profileValues)
                ? profileValues.FirstOrDefault()
                : null;
            return new WebHealthProbeResult(response.IsSuccessStatusCode, instanceProcessId, shutdownStage,
                coreProcessIds, coreState, webVersion, coreProfileId);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            return new WebHealthProbeResult(false, null);
        }
    }

    private static HttpClient CreateClient(WebHealthProbeTarget target)
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromMilliseconds(500),
            UseProxy = false,
            ConnectCallback = (context, cancellationToken) => ConnectToLoopbackAsync(
                target.ConnectAddress,
                context.DnsEndPoint.Port,
                cancellationToken),
        };
        if (target.HealthUri.Scheme == Uri.UriSchemeHttps)
        {
            handler.SslOptions.RemoteCertificateValidationCallback = (_, certificate, _, errors) =>
                WebTlsCertificateProvider.IsValidPinnedCertificate(
                    certificate,
                    target.CertificateSha256,
                    errors);
        }

        return new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(1),
        };
    }

    private static async ValueTask<Stream> ConnectToLoopbackAsync(
        string address,
        int port,
        CancellationToken cancellationToken)
    {
        var ipAddress = IPAddress.Parse(address);
        var socket = new Socket(ipAddress.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
        {
            NoDelay = true,
        };
        try
        {
            await socket.ConnectAsync(new IPEndPoint(ipAddress, port), cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}

public static class ExistingInstanceHandler
{
    public static async Task<ExistingInstanceResult> TryReuseAsync(
        string lockPath,
        WebHealthProbeTarget healthTarget,
        IWebHealthProbe healthProbe,
        TimeSpan waitTimeout,
        CancellationToken cancellationToken = default)
    {
        if (WebInstanceLock.TryAcquire(lockPath, writeOwner: false, out var probe))
        {
            probe!.Dispose();
            return new ExistingInstanceResult(false);
        }

        var timeout = Stopwatch.StartNew();
        do
        {
            var ownerProcessId = WebInstanceLock.ReadOwnerProcessId(lockPath);
            var health = await healthProbe.ProbeAsync(healthTarget, cancellationToken);
            if (health.IsHealthy && ownerProcessId.HasValue && health.InstanceProcessId == ownerProcessId)
            {
                return new ExistingInstanceResult(true);
            }

            if (WebInstanceLock.TryAcquire(lockPath, writeOwner: false, out probe))
            {
                probe!.Dispose();
                return new ExistingInstanceResult(false);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken);
        }
        while (timeout.Elapsed < waitTimeout);

        throw new TimeoutException("The existing v2rayN.WebAPI instance holds its lock but did not become healthy.");
    }
}

public sealed record ExistingInstanceResult(bool Existing);

public sealed class WebLauncher
{
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan HealthPollInterval = TimeSpan.FromMilliseconds(200);

    private readonly IWebHealthProbe _healthProbe;
    private readonly LauncherLocale _locale;

    public WebLauncher(IWebHealthProbe healthProbe, LauncherLocale locale)
    {
        _healthProbe = healthProbe;
        _locale = locale;
    }

    public async Task<int> RunAsync(
        string executablePath,
        string[] hostArguments,
        string instanceLockPath,
        WebHealthProbeTarget healthTarget,
        CancellationToken cancellationToken = default)
    {
        var commandLine = Environment.GetCommandLineArgs();
        var launcherCommand = LauncherMessages.ExecutableCommand(executablePath, commandLine.FirstOrDefault());
        try
        {
            var existing = await ExistingInstanceHandler.TryReuseAsync(
                    instanceLockPath,
                    healthTarget,
                    _healthProbe,
                    StartupTimeout,
                    cancellationToken);
            if (existing.Existing)
            {
                Print(LauncherMessages.AlreadyRunning(
                    healthTarget.HealthUri.ToString(),
                    launcherCommand,
                    _locale));
                return 0;
            }
        }
        catch (TimeoutException)
        {
            Print(LauncherMessages.ExistingUnhealthy(_locale));
            return 1;
        }

        using var child = StartDetachedChild(executablePath, hostArguments);
        if (child is null)
        {
            Print(LauncherMessages.StartFailed(_locale));
            return 1;
        }

        var timeout = Stopwatch.StartNew();
        while (timeout.Elapsed < StartupTimeout && !cancellationToken.IsCancellationRequested)
        {
            var ownerProcessId = WebInstanceLock.ReadOwnerProcessId(instanceLockPath);
            var lockHeld = WebInstanceLock.IsHeld(instanceLockPath);
            var health = lockHeld
                ? await _healthProbe.ProbeAsync(healthTarget, cancellationToken)
                : new WebHealthProbeResult(false, null);
            if (lockHeld && ownerProcessId.HasValue
                && health.IsHealthy && health.InstanceProcessId == ownerProcessId)
            {
                if (ownerProcessId.Value == child.Id)
                {
                    Print(LauncherMessages.Started(
                        healthTarget.HealthUri.ToString(),
                        launcherCommand,
                        _locale));
                    return 0;
                }

                Print(LauncherMessages.AlreadyRunning(
                    healthTarget.HealthUri.ToString(),
                    launcherCommand,
                    _locale));
                return 0;
            }

            if (child.HasExited)
            {
                // A competing launcher for the same data scope may have won the startup race.
                if (lockHeld && ownerProcessId.HasValue && ownerProcessId != child.Id
                    && health.IsHealthy && health.InstanceProcessId == ownerProcessId)
                {
                    Print(LauncherMessages.AlreadyRunning(
                        healthTarget.HealthUri.ToString(),
                        launcherCommand,
                        _locale));
                    return 0;
                }

                Print(LauncherMessages.StartFailed(_locale));
                return 1;
            }

            await Task.Delay(HealthPollInterval, cancellationToken);
        }

        try
        {
            if (!child.HasExited)
            {
                child.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // The child can exit between the check and Kill.
        }

        Print(LauncherMessages.StartFailed(_locale));
        return 1;
    }

    private static Process? StartDetachedChild(string executablePath, string[] hostArguments)
    {
        var setsid = ExecutableLocator.Find("setsid");
        var processPath = Environment.ProcessPath ?? executablePath;
        var commandLine = Environment.GetCommandLineArgs();
        var command = WebReplacementCommand.Create(
            setsid,
            processPath,
            WebReplacementCommand.GetManagedEntryPoint(processPath, commandLine),
            hostArguments);
        if (command is null)
        {
            return null;
        }

        try
        {
            return Process.Start(command.ToProcessStartInfo());
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private static void Print(string message) => Console.Out.WriteLine(message);
}

public static class BackgroundChildProcess
{
    public static void DetachStandardHandles()
    {
        if (OperatingSystem.IsWindows())
        {
            _ = FreeConsole();
            Console.SetIn(TextReader.Null);
            Console.SetOut(TextWriter.Null);
            Console.SetError(TextWriter.Null);
            return;
        }

        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        var nullDescriptor = Open("/dev/null", OpenReadWrite);
        if (nullDescriptor < 0)
        {
            return;
        }

        _ = Dup2(nullDescriptor, 0);
        _ = Dup2(nullDescriptor, 1);
        _ = Dup2(nullDescriptor, 2);
        if (nullDescriptor > 2)
        {
            _ = Close(nullDescriptor);
        }

        Console.SetIn(TextReader.Null);
        Console.SetOut(TextWriter.Null);
        Console.SetError(TextWriter.Null);
    }

    private const int OpenReadWrite = 2;

    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    private static extern int Open(string path, int flags);

    [DllImport("libc", EntryPoint = "dup2", SetLastError = true)]
    private static extern int Dup2(int oldDescriptor, int newDescriptor);

    [DllImport("libc", EntryPoint = "close", SetLastError = true)]
    private static extern int Close(int descriptor);

    [DllImport("kernel32.dll", EntryPoint = "FreeConsole", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FreeConsole();
}
