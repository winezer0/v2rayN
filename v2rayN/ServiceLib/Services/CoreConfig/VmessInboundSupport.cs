namespace ServiceLib.Services.CoreConfig;

public static class VmessInboundSupport
{
    public static readonly ECoreType[] CoreTypes = [ECoreType.Xray, ECoreType.sing_box, ECoreType.mihomo];

    public static bool Supports(ECoreType coreType) => CoreTypes.Contains(coreType);

    public static bool IsValidClientId(string? clientId) =>
        Guid.TryParseExact(clientId, "D", out _);
}
