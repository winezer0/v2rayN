namespace ServiceLib.Services.CoreConfig;

public static class ShadowsocksInboundSupport
{
    public static readonly ECoreType[] CoreTypes = [ECoreType.Xray, ECoreType.sing_box, ECoreType.mihomo];

    public static bool Supports(ECoreType coreType, string? method) =>
        CoreTypes.Contains(coreType) && Global.SsInboundMethods.Contains(method ?? string.Empty);

    public static bool IsPasswordValid(string? method, string? password)
    {
        if (string.IsNullOrWhiteSpace(password))
        {
            return false;
        }
        var keyLength = method?.ToLowerInvariant() switch
        {
            "2022-blake3-aes-128-gcm" => 16,
            "2022-blake3-aes-256-gcm" or "2022-blake3-chacha20-poly1305" => 32,
            _ => 0,
        };
        if (keyLength == 0)
        {
            return true;
        }
        Span<byte> key = stackalloc byte[32];
        return Convert.TryFromBase64String(password, key, out var written)
            && written == keyLength && Convert.ToBase64String(key[..written]) == password;
    }
}
