// Chi cho phep vao quan tri qua ket noi mang rieng da cau hinh.
// Doc dia chi ket noi that; khong tin dia chi do nguoi gui tu khai trong header.
using System.Net;

namespace HospitalApi;

/// <summary>Checks the actual socket endpoints before forwarded headers are applied.</summary>
// Chi cho phep ket noi truc tiep tu IP Tailscale da cau hinh; bo qua dia chi gia trong header.
public static class AdminNetworkBoundary
{
    // Kiem tra ca IP cuc bo cua may chu va IP nguon cua client deu thuoc dai Tailscale IPv4.
    public static bool Allows(IPAddress? local, IPAddress? peer, string? configuredAddress)
    {
        if (!IPAddress.TryParse(configuredAddress, out var expected) || local is null || peer is null)
            return false;
        local = Normalize(local);
        peer = Normalize(peer);
        expected = Normalize(expected);
        return IsTailscaleV4(expected) && local.Equals(expected) && IsTailscaleV4(peer);
    }

    // Chuyen dia chi IPv4 anh xa qua IPv6 ve dang IPv4 chuan de so sanh chinh xac.
    private static IPAddress Normalize(IPAddress address) =>
        address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    // Kiem tra dia chi co nam trong dai CGNAT 100.64.0.0/10 cua Tailscale hay khong.
    private static bool IsTailscaleV4(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes.Length == 4 && bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127;
    }
}
