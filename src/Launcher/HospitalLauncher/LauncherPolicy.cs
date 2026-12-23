using System;
using System.Diagnostics;

internal static class LauncherPolicy
{
    internal static bool IsUpgrade(Version candidate, Version? installed, Version? bundled) =>
        (installed is null || candidate > installed) && (bundled is null || candidate > bundled);

    internal static bool Matches(string file, string product, Version version)
    {
        if (!File.Exists(file)) return false;
        var info = FileVersionInfo.GetVersionInfo(file);
        return info.ProductName == product && info.FileMajorPart == version.Major &&
            info.FileMinorPart == version.Minor && info.FileBuildPart == version.Build;
    }

    internal static Asset? SelectAsset(Release release, string repository, string name, Version version)
    {
        if (release.Tag != $"v{version}" || release.Assets is null) return null;
        var matches = release.Assets.Where(item => item?.Name == name).ToArray();
        if (matches.Length != 1) return null;
        var asset = matches[0];
        return asset.Url == $"https://github.com/{repository}/releases/download/{release.Tag}/{name}" &&
            asset.Digest is { Length: 71 } digest && digest.StartsWith("sha256:", StringComparison.Ordinal) &&
            digest[7..].All(Uri.IsHexDigit) ? asset : null;
    }
}
