// Thu chan truy cap quan tri tu mang cong khai va header gia.
// Dia chi mang rieng duoc mo phong chi trong kiem thu, khong dung tren may chu that.
using System.Net;
using HospitalApi;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

// Bo loc gia lap ket noi socket rieng chi dung trong kiem thu SmokeTests
// Registered only by this executable, never by the production entry point.
// Simulates transport metadata, not the boundary's allow/deny decision.
internal sealed class PrivateSocketTestFilter : IStartupFilter
{
    public const string Header = "X-Smoke-Private-Socket";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(async (context, continuation) =>
        {
            if (context.Request.Headers[Header] == "private")
            {
                context.Connection.LocalIpAddress = IPAddress.Parse("100.84.120.104");
                context.Connection.RemoteIpAddress = IPAddress.Parse("100.105.117.10");
            }
            await continuation();
        });
        next(app);
    };
}

// Kiem tra ranh gioi mang Tailscale va chan header gia mao khi chay pipeline that
internal static class AdminBoundaryChecks
{
    // Xac minh pipeline mac dinh (khong filter thu) luon tra 404 du co header gia mao
    public static async Task CheckProductionComposition(MemoryRepository users, TimeProvider clock,
        MemoryAuthenticators credentials, MfaSecretProtector protector)
    {
        // No configureTestServices callback: prove the test header has no meaning
        // in the normal application pipeline, even when admin binding is configured.
        // Disable only Event Log through host configuration; no test middleware
        // or service-composition callback is needed for this host.
        await using var app = ApiHost.Build(["--HOSPITAL_JWT_KEY=" + Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)), "--Logging:LogLevel:Default=Warning",
            "--Logging:EventLog:LogLevel:Default=None",
            "--HOSPITAL_ADMIN_TAILSCALE_IP=100.84.120.104"], users, clock, credentials, protector);
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features
            .Get<IServerAddressesFeature>()!.Addresses.Single();
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
            { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(15) };
        foreach (string path in new[] { "/api/admin/pending", "/admin" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Add(PrivateSocketTestFilter.Header, "private");
            request.Headers.Add("X-Forwarded-For", "100.105.117.10");
            using var response = await http.SendAsync(request);
            if (response.StatusCode != HttpStatusCode.NotFound)
                throw new Exception($"FAIL normal pipeline: {path} expected 404, received {(int)response.StatusCode}.");
        }
        Console.WriteLine("2 normal-pipeline header spoofing checks passed.");
        await app.StopAsync();
    }

    // Kiem tra 17 tinh huong IP local/peer/cau hinh cho AdminNetworkBoundary.Allows
    public static void Run()
    {
        const string server = "100.84.120.104";
        (string Name, string? Local, string? Peer, string? Config, bool Expected)[] cases =
        [
            ("private socket", server, "100.105.117.10", server, true),
            ("missing configuration", server, "100.105.117.10", null, false),
            ("invalid configuration", server, "100.105.117.10", "invalid", false),
            ("loopback configuration", "127.0.0.1", "100.105.117.10", "127.0.0.1", false),
            ("missing local socket", null, "100.105.117.10", server, false),
            ("missing peer socket", server, null, server, false),
            ("Cloudflare loopback", "127.0.0.1", "127.0.0.1", server, false),
            ("wrong local address", "100.84.120.105", "100.105.117.10", server, false),
            ("public peer", server, "203.0.113.10", server, false),
            ("LAN peer", server, "192.168.1.10", server, false),
            ("lower range edge", server, "100.64.0.0", server, true),
            ("upper range edge", server, "100.127.255.255", server, true),
            ("below range", server, "100.63.255.255", server, false),
            ("above range", server, "100.128.0.0", server, false),
            ("mapped IPv4", "::ffff:100.84.120.104", "::ffff:100.105.117.10", server, true),
            ("IPv6 peer", server, "fd7a:115c:a1e0::1", server, false),
            ("IPv6 local", "fd7a:115c:a1e0::1", "100.105.117.10", server, false)
        ];
        foreach (var item in cases)
        {
            bool actual = AdminNetworkBoundary.Allows(Parse(item.Local), Parse(item.Peer), item.Config);
            if (actual != item.Expected)
                throw new Exception($"FAIL boundary: {item.Name}; expected {item.Expected}, actual {actual}");
        }
        Console.WriteLine($"{cases.Length} admin socket boundary checks passed.");
    }

    // Chuyen chuoi IP thanh IPAddress (hoac null)
    private static IPAddress? Parse(string? value) => value is null ? null : IPAddress.Parse(value);
}
