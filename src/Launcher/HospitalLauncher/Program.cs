using System.Diagnostics;
using System.Net.Http.Json;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

const string ClientName = "HospitalUsers.exe";
// Kiem tra goi phat hanh ma khong cai dat, tao shortcut hay mo ung dung.
if (args is ["--verify-bundle"])
{
    using var client = typeof(Release).Assembly.GetManifestResourceStream(ClientName);
    if (client is null) { Console.Error.WriteLine("Khong tim thay client di kem."); return 1; }
    string hash = Convert.ToHexString(await SHA256.HashDataAsync(client));
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
    {
        Version = typeof(Release).Assembly.GetName().Version?.ToString(3),
        Sha256 = hash
    }));
    return 0;
}
Console.OutputEncoding = Encoding.UTF8;
var launcherVersion = typeof(Release).Assembly.GetName().Version!.ToString(3);
if (!LauncherPolicy.ValidArguments(args))
{
    Console.Error.WriteLine("HospitalLauncher.exe [--admin http://SERVER_TAILSCALE_IPV4:18082] | --verify-bundle");
    return 2;
}
Console.Title = $"Hospital App {launcherVersion}";
Console.WriteLine($"Hospital Launcher {launcherVersion}");

string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HospitalApp");
string versions = Path.Combine(root, "versions");
try
{
    Directory.CreateDirectory(versions);
    using var installLock = new FileStream(Path.Combine(root, "install.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    string launcher = Path.Combine(root, "HospitalLauncher.exe");
    string source = Environment.ProcessPath ?? throw new InvalidOperationException("Không tìm thấy file launcher.");
    if (!string.Equals(launcher, source, StringComparison.OrdinalIgnoreCase))
        await SaveAsync(launcher, File.OpenRead(source));

    var installed = Directory.EnumerateDirectories(versions)
        .Select(folder => (Version: ParseVersion(Path.GetFileName(folder)), File: Path.Combine(folder, ClientName)))
        .Where(entry => entry.Version is not null && File.Exists(entry.File))
        .OrderByDescending(entry => entry.Version).FirstOrDefault();
    Console.WriteLine($"Phiên bản đã cài: {installed.Version?.ToString() ?? "chưa cài"}");

    using var bundled = typeof(Release).Assembly.GetManifestResourceStream(ClientName);
    Version? bundledVersion = bundled == null ? null : Version.Parse(launcherVersion);

    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
    http.DefaultRequestHeaders.UserAgent.ParseAdd($"HospitalLauncher/{launcherVersion}");
    string releaseRepository = typeof(Release).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "ReleaseRepository").Value!;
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
            if (version is not null && LauncherPolicy.IsUpgrade(version, installed.Version, bundledVersion))
            {
                var asset = release?.Assets?.SingleOrDefault(item => item.Name == ClientName);
                if (asset?.Digest is not { Length: 71 } digest || !digest.StartsWith("sha256:", StringComparison.Ordinal) ||
                    !Uri.TryCreate(asset.Url, UriKind.Absolute, out var url) || url.Scheme != "https" ||
                    url.Host != "github.com" || !url.AbsolutePath.StartsWith($"/{releaseRepository}/releases/download/", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Release thiếu HospitalUsers.exe hoặc SHA-256 hợp lệ.");

                string target = Path.Combine(versions, version.ToString(), ClientName);
                Console.WriteLine($"Đang tải Hospital App {version}…");
                using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
                using var download = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                download.EnsureSuccessStatusCode();
                await SaveAsync(target, await download.Content.ReadAsStreamAsync(timeout.Token), digest[7..], timeout.Token);
                installed = (version, target);
            }
        }
    }
    catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or OperationCanceledException or System.Text.Json.JsonException)
    {
        Console.WriteLine($"Chưa cập nhật được từ GitHub. {ex.Message}");
    }

    if (bundled is not null && bundledVersion is not null &&
        (installed.Version is null || bundledVersion > installed.Version))
    {
        string target = Path.Combine(versions, bundledVersion.ToString(), ClientName);
        Console.WriteLine($"Đang cài bản đi kèm {bundledVersion}…");
        await SaveAsync(target, bundled);
        installed = (bundledVersion, target);
    }

    if (installed.File is null) throw new InvalidOperationException("Chưa có bản Hospital App để mở.");
    try { CreateShortcut(launcher); }
    catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException)
    {
        Console.WriteLine($"Chưa tạo được shortcut Desktop. {ex.Message}");
        await Task.Delay(1500);
    }
    Console.WriteLine($"Đang mở Hospital App {installed.Version}…");
    var start = new ProcessStartInfo(installed.File)
    {
        UseShellExecute = true,
        WorkingDirectory = Path.GetDirectoryName(installed.File)!
    };
    foreach (string argument in args) start.ArgumentList.Add(argument);
    Process.Start(start);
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

static void CreateShortcut(string launcher)
{
    string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    if (string.IsNullOrWhiteSpace(desktop)) return;
    Type type = Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!;
    dynamic shell = Activator.CreateInstance(type)!;
    dynamic shortcut = shell.CreateShortcut(Path.Combine(desktop, "Hospital App.lnk"));
    shortcut.TargetPath = launcher;
    shortcut.WorkingDirectory = Path.GetDirectoryName(launcher);
    shortcut.Description = "Mở và cập nhật Hospital App";
    shortcut.Save();
}

internal sealed record Release(
    [property: JsonPropertyName("tag_name")] string Tag,
    [property: JsonPropertyName("assets")] Asset[]? Assets);

internal sealed record Asset(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("browser_download_url")] string Url,
    [property: JsonPropertyName("digest")] string? Digest);
