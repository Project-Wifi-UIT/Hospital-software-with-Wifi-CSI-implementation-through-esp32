using System.Diagnostics;
using System.Net.Http.Json;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

string audience = typeof(Release).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
    .Single(attribute => attribute.Key == "Audience").Value!;
if (audience is not ("Patient" or "Worker")) return 2;
string launcherName = $"Hospital{audience}Launcher.exe";
string clientName = $"Hospital{audience}.exe";
// Kiem tra goi phat hanh ma khong cai dat, tao shortcut hay mo ung dung.
if (args is ["--verify-bundle"])
{
    using var client = typeof(Release).Assembly.GetManifestResourceStream("HospitalUsers.exe");
    if (client is null) { Console.Error.WriteLine("Khong tim thay client di kem."); return 1; }
    string hash = Convert.ToHexString(await SHA256.HashDataAsync(client));
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
    {
        Version = typeof(Release).Assembly.GetName().Version?.ToString(3),
        Audience = audience, Sha256 = hash
    }));
    return 0;
}
Console.OutputEncoding = Encoding.UTF8;
var launcherVersion = typeof(Release).Assembly.GetName().Version!.ToString(3);
if (args.Length != 0) return 2;
Console.Title = $"Hospital {audience} {launcherVersion}";
Console.WriteLine($"Hospital {audience} {launcherVersion}");

string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HospitalApp", audience);
string versions = Path.Combine(root, "versions");
try
{
    Directory.CreateDirectory(versions);
    using var installLock = new FileStream(Path.Combine(root, "install.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    var current = Version.Parse(launcherVersion);
    string launcher = Path.Combine(versions, launcherVersion, launcherName);
    string source = Environment.ProcessPath ?? throw new InvalidOperationException("Không tìm thấy file launcher.");
    bool MatchesLauncher(string path, Version v) => LauncherPolicy.Matches(path, $"Hospital {audience} Launcher", v);
    if (!string.Equals(launcher, source, StringComparison.OrdinalIgnoreCase) && !MatchesLauncher(launcher, current))
        await SaveAsync(launcher, File.OpenRead(source));

    // Even a previously downloaded launcher should open the latest installed version.
    var installed = Directory.EnumerateDirectories(versions)
        .Select(folder => (Version: ParseVersion(Path.GetFileName(folder)), File: Path.Combine(folder, launcherName)))
        .Where(entry => entry.Version > current && MatchesLauncher(entry.File, entry.Version!))
        .OrderByDescending(entry => entry.Version).FirstOrDefault();
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
    http.DefaultRequestHeaders.UserAgent.ParseAdd($"HospitalLauncher/{launcherVersion}");
    string releaseRepository = typeof(Release).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "ReleaseRepository").Value!;
    if (installed.Version is null)
    {
        try
        {
            using var response = await http.GetAsync($"https://api.github.com/repos/{releaseRepository}/releases/latest");
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                Console.WriteLine("Không tìm thấy bản phát hành công khai trên GitHub.");
            else
            {
                response.EnsureSuccessStatusCode();
                var release = await response.Content.ReadFromJsonAsync<Release>();
                var version = ParseVersion(release?.Tag);
                Console.WriteLine($"Phiên bản trên GitHub: {release?.Tag ?? "không rõ"}");
                if (version is not null && LauncherPolicy.IsUpgrade(version, installed.Version, current))
                {
                    var asset = LauncherPolicy.SelectAsset(release!, releaseRepository, launcherName, version)
                        ?? throw new InvalidDataException("Không có bản cập nhật phù hợp.");
                    string target = Path.Combine(versions, version.ToString(), launcherName);
                    Console.WriteLine($"Đang tải Hospital App {version}…");
                    using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
                    using var download = await http.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                    download.EnsureSuccessStatusCode();
                    string staged = target + ".pending";
                    await SaveAsync(staged, await download.Content.ReadAsStreamAsync(timeout.Token), asset.Digest![7..], timeout.Token);
                    try
                    {
                        if (!MatchesLauncher(staged, version)) throw new InvalidDataException("Sai phiên bản hoặc loại ứng dụng.");
                        File.Move(staged, target, overwrite: true);
                    }
                    finally { File.Delete(staged); }
                    installed = (version, target);
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or OperationCanceledException or System.Text.Json.JsonException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Console.WriteLine($"Chưa cập nhật được từ GitHub. {ex.Message}");
        }
    }
    using var bundled = typeof(Release).Assembly.GetManifestResourceStream("HospitalUsers.exe")
        ?? throw new InvalidOperationException("Missing client bundle.");
    string start = installed.File;
    if (installed.Version is null)
    {
        start = Path.Combine(versions, launcherVersion, clientName);
        if (!LauncherPolicy.Matches(start, $"Hospital {audience}", current))
        {
            Console.WriteLine($"Đang cài Hospital {audience} {current}…");
            await SaveAsync(start, bundled);
        }
        try { CreateShortcut(launcher, audience); }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"Chưa tạo được shortcut Desktop. {ex.Message}");
        }
    }
    // A newer launcher installs its own embedded client, using this same lock.
    installLock.Dispose();
    Console.WriteLine($"Đang mở Hospital {audience}…");
    Process.Start(new ProcessStartInfo(start)
    {
        UseShellExecute = false,
        WorkingDirectory = Path.GetDirectoryName(start)!
    });
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    if (!Console.IsInputRedirected)
    {
        Console.WriteLine("Nhấn Enter để đóng.");
        Console.ReadLine();
    }
    return 1;
}

static Version? ParseVersion(string? tag)
{
    return Version.TryParse(tag?.TrimStart('v', 'V'), out var version) && version.Build >= 0 && version.Revision < 0
        ? version : null;
}

static async Task SaveAsync(string path, Stream source, string? sha256 = null, CancellationToken cancellationToken = default)
{
    // Tep tam giu cho ban dang cai con dung duoc neu tai bi gian doan.
    string temporary = path + ".download";
    await using (source)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            await using (var copy = File.Create(temporary))
                await source.CopyToAsync(copy, cancellationToken);
            if (sha256 is not null)
            {
                await using var copy = File.OpenRead(temporary);
                string actual = Convert.ToHexString(await SHA256.HashDataAsync(copy, cancellationToken));
                if (!actual.Equals(sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("SHA-256 của file tải về không khớp.");
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}

static void CreateShortcut(string launcher, string audience)
{
    string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    if (string.IsNullOrWhiteSpace(desktop)) return;
    Type type = Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!;
    dynamic shell = Activator.CreateInstance(type)!;
    dynamic shortcut = shell.CreateShortcut(Path.Combine(desktop, $"Hospital {audience}.lnk"));
    shortcut.TargetPath = launcher;
    shortcut.WorkingDirectory = Path.GetDirectoryName(launcher);
    shortcut.Description = $"Mở và cập nhật Hospital {audience}";
    shortcut.Save();
}

internal sealed record Release(
    [property: JsonPropertyName("tag_name")] string Tag,
    [property: JsonPropertyName("assets")] Asset[]? Assets);

internal sealed record Asset(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("browser_download_url")] string Url,
    [property: JsonPropertyName("digest")] string? Digest);
