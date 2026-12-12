using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;

namespace v2rayN.WebAPI.Security;

/// <summary>
/// Optional HTTP Basic gate for requests that are not proven to originate from
/// the local machine. The session token is carried separately by WebUI clients.
/// </summary>
public sealed class WebUiBasicAuthPolicy
{
    public const string EnableEnvironmentVariable = "BASIC_AUTH_ENABLE";
    public const string UsernameEnvironmentVariable = "BASIC_AUTH_USERNAME";
    public const string PasswordEnvironmentVariable = "BASIC_AUTH_PASSWORD";
    public const string Challenge = "Basic realm=\"v2rayN Web\", charset=\"UTF-8\"";

    private const int MaximumAuthorizationHeaderLength = 8192;
    private const int MaximumCredentialBytes = 6144;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly byte[]? _credentialDigest;

    public WebUiBasicAuthPolicy(string? enabledValue, string? username, string? password)
    {
        if (string.IsNullOrWhiteSpace(enabledValue))
        {
            enabledValue = "false";
        }

        if (!bool.TryParse(enabledValue, out var enabled))
        {
            throw new ArgumentException("BASIC_AUTH_ENABLE must be either true or false.");
        }

        if (!enabled)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(username)
            || string.IsNullOrWhiteSpace(password)
            || username!.Contains(':')
            || username.Any(char.IsControl)
            || password!.Any(char.IsControl)
            || username.Length > 256
            || password.Length > 1024)
        {
            throw new ArgumentException("BASIC_AUTH_USERNAME and BASIC_AUTH_PASSWORD must be non-empty valid credentials within the supported HTTP header size.");
        }

        byte[]? usernameBytes = null;
        byte[]? passwordBytes = null;
        byte[]? credentials = null;
        try
        {
            usernameBytes = StrictUtf8.GetBytes(username);
            passwordBytes = StrictUtf8.GetBytes(password);
            if (usernameBytes.Length > 1024 || passwordBytes.Length > 4096)
            {
                throw new ArgumentException("WebUI Basic authentication credentials are too long.");
            }

            credentials = new byte[usernameBytes.Length + 1 + passwordBytes.Length];
            usernameBytes.CopyTo(credentials, 0);
            credentials[usernameBytes.Length] = (byte)':';
            passwordBytes.CopyTo(credentials, usernameBytes.Length + 1);
            _credentialDigest = SHA256.HashData(credentials);
        }
        catch (EncoderFallbackException)
        {
            throw new ArgumentException("WebUI Basic authentication credentials must be valid UTF-8 text.");
        }
        finally
        {
            if (usernameBytes is not null) CryptographicOperations.ZeroMemory(usernameBytes);
            if (passwordBytes is not null) CryptographicOperations.ZeroMemory(passwordBytes);
            if (credentials is not null) CryptographicOperations.ZeroMemory(credentials);
        }
    }

    public bool Enabled => _credentialDigest is not null;

    public bool IsAuthorized(string? authorizationHeader)
    {
        if (!Enabled
            || string.IsNullOrWhiteSpace(authorizationHeader)
            || authorizationHeader.Length > MaximumAuthorizationHeaderLength
            || !AuthenticationHeaderValue.TryParse(authorizationHeader, out var parsed)
            || !parsed.Scheme.Equals("Basic", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(parsed.Parameter))
        {
            return false;
        }

        byte[] credentials;
        try
        {
            credentials = Convert.FromBase64String(parsed.Parameter);
        }
        catch (FormatException)
        {
            return false;
        }

        try
        {
            if (credentials.Length > MaximumCredentialBytes || !credentials.AsSpan().Contains((byte)':'))
            {
                return false;
            }

            var digest = SHA256.HashData(credentials);
            try
            {
                return CryptographicOperations.FixedTimeEquals(digest, _credentialDigest!);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(digest);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(credentials);
        }
    }
}
