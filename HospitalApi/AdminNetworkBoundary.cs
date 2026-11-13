using System.Net;

namespace HospitalApi;

/// <summary>Checks the actual socket endpoints before forwarded headers are applied.</summary>
public static class AdminNetworkBoundary
{
    public static bool Allows(IPAddress? local, IPAddress? peer, string? configuredAddress)
    {
        if (!IPAddress.TryParse(configuredAddress, out var expected) || local is null || peer is null)
            return false;
        local = Normalize(local);
        peer = Normalize(peer);
        expected = Normalize(expected);
        return IsTailscaleV4(expected) && local.Equals(expected) && IsTailscaleV4(peer);
    }

    private static IPAddress Normalize(IPAddress address) =>
        address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    private static bool IsTailscaleV4(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes.Length == 4 && bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127;
    }
}
