using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace v2rayN.WebAPI.Services;

public sealed record WebBuildIdentity(string Version, string Commit, string BuildDate, string Rid, string Repository)
{
    public static WebBuildIdentity Current { get; } = Load();

    private static WebBuildIdentity Load()
    {
        var metadata = Assembly.GetEntryAssembly()?.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Where(item => item.Key is "WebVersion" or "WebCommit" or "WebBuildDate" or "WebRepository")
            .ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal)
            ?? new Dictionary<string, string?>(StringComparer.Ordinal);
        var repository = metadata.GetValueOrDefault("WebRepository");
        if (!WebReleaseChannel.IsValidRepository(repository))
        {
            repository = WebReleaseChannel.DefaultRepository;
        }

        return new WebBuildIdentity(
            metadata.GetValueOrDefault("WebVersion") ?? "0.0.0-dev",
            metadata.GetValueOrDefault("WebCommit") ?? "unknown",
            metadata.GetValueOrDefault("WebBuildDate") ?? "unknown",
            RuntimeInformation.RuntimeIdentifier,
            repository!);
    }
}

public static class WebUiBuildIdentity
{
    public const string FileName = "v2rayN-WebUI.build.json";

    public static string? ReadSha256(string webRootPath)
    {
        try
        {
            var path = Path.Combine(webRootPath, FileName);
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("product", out var product)
                || product.ValueKind != JsonValueKind.String
                || product.GetString() != "v2rayN-WebUI"
                || !root.TryGetProperty("sha256", out var sha256)
                || sha256.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            var value = sha256.GetString();
            return value is { Length: 64 } && value.All(Uri.IsHexDigit)
                ? value.ToLowerInvariant()
                : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}
