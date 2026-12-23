using System;
using System.Net;

internal static class LauncherPolicy
{
    internal static bool IsUpgrade(Version candidate, Version? installed, Version? bundled) =>
        (installed is null || candidate > installed) && (bundled is null || candidate > bundled);

    // Forward only the private sign-in command. The client and server still enforce access.
    internal static bool ValidArguments(string[] args)
    {
        if (args.Length == 0) return true;
        if (args is not ["--admin", var address] ||
            !Uri.TryCreate(address, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") || uri.Port != 18082 ||
            !IPAddress.TryParse(uri.Host, out var ip) ||
            ip.GetAddressBytes() is not [100, >= 64 and <= 127, _, _]) return false;

        string origin = $"{uri.Scheme}://{ip}:18082";
        return address == origin || address == origin + "/";
    }
}
