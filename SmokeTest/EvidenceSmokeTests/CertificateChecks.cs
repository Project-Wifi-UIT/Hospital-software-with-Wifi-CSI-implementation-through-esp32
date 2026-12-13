using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using HospitalEvidence;

internal static class CertificateChecks
{
    public static async Task Run(bool useSql)
    {
        var folder = Directory.CreateTempSubdirectory("hospital-evidence-https-");
        string serverPath = Path.Combine(folder.FullName, "server.pfx");
        string apiPath = Path.Combine(folder.FullName, "api.pfx");
        string auditorPath = Path.Combine(folder.FullName, "auditor.pfx");
        string password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        try
        {
            using var rootKey = RSA.Create(2048);
            var rootRequest = new CertificateRequest("CN=Evidence smoke root", rootKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            rootRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            rootRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
            using var issuer = rootRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(2));
            string serverPin = MakeLeaf("localhost", serverPath, true);
            string apiPin = MakeLeaf("API", apiPath, false);
            string auditorPin = MakeLeaf("Auditor", auditorPath, false);

            var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
            start.ArgumentList.Add(typeof(ReceiptAuthority).Assembly.Location);
            start.Environment.Clear();
            foreach (var name in new[] { "PATH", "SystemRoot", "WINDIR", "TEMP", "TMP", "HOME", "USERPROFILE", "APPDATA", "LOCALAPPDATA", "DOTNET_ROOT", "DOTNET_ROLL_FORWARD" })
                if (Environment.GetEnvironmentVariable(name) is { } value) start.Environment[name] = value;
            start.Environment["ASPNETCORE_URLS"] = "https://127.0.0.1:0";
            start.Environment["Kestrel__Certificates__Default__Path"] = serverPath;
            start.Environment["Kestrel__Certificates__Default__Password"] = password;
            start.Environment["Evidence__SubmitterPins__0"] = apiPin;
            start.Environment["Evidence__AuditorPins__0"] = auditorPin;
            // Negative authorization/validation cases return before the store is touched.
            start.Environment["Evidence__Sql"] = useSql
                ? SqlVerificationChecks.TestConnection("AUDIT_TEST_EVIDENCE_SQL", "HospitalEvidenceDev", 22434)
                : "Server=127.0.0.1,1;Database=NoDatabase;Integrated Security=True;Connect Timeout=1";
            string keyId = useSql ? "local1" : "smokeTest";
            start.Environment["Evidence__ActiveKey"] = keyId;
            start.Environment[$"Evidence__Keys__{keyId}__FromUtc"] = "2020-01-01T00:00:00Z";
            start.Environment[$"Evidence__Keys__{keyId}__UntilUtc"] = "2100-01-01T00:00:00Z";
            start.Environment["EVIDENCE_HMAC_" + keyId] = useSql
                ? Environment.GetEnvironmentVariable("AUDIT_TEST_HMAC") ?? throw new InvalidOperationException("Missing local receipt key.")
                : Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

            using var process = Process.Start(start) ?? throw new InvalidOperationException("Cannot start isolated evidence service.");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(useSql ? 90 : 30));
            var listening = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
            process.OutputDataReceived += (_, line) =>
            {
                const string marker = "Now listening on: ";
                if (line.Data is not string message) return;
                int startIndex = message.IndexOf(marker, StringComparison.Ordinal);
                if (startIndex < 0) return;
                string address = message[(startIndex + marker.Length)..].Trim();
                if (Uri.TryCreate(address, UriKind.Absolute, out var endpoint) &&
                    endpoint.Scheme == Uri.UriSchemeHttps && endpoint.Host == "127.0.0.1")
                    listening.TrySetResult(endpoint);
            };
            process.BeginOutputReadLine();
            try
            {
                var uri = await listening.Task.WaitAsync(timeout.Token);
                using var submitter = AuditVerifier.LoadClientCertificate(apiPath, password);
                using var auditor = AuditVerifier.LoadClientCertificate(auditorPath, password);
                using var apiHttp = Client(uri, serverPin, submitter);
                using var auditorHttp = Client(uri, serverPin, auditor);
                using var submit = await apiHttp.PostAsJsonAsync("/events", new SubmittedEvent(Guid.Empty, Guid.Empty, default, "{}"), timeout.Token);
                Expect(submit, HttpStatusCode.BadRequest, "authenticated API reached event validation");
                using var read = await apiHttp.GetAsync("/audit/events/" + Guid.NewGuid(), timeout.Token);
                Expect(read, HttpStatusCode.Forbidden, "API cannot read auditor history");
                using var denied = await auditorHttp.PostAsJsonAsync("/events/", new SubmittedEvent(Guid.Empty, Guid.Empty, default, "{}"), timeout.Token);
                Expect(denied, HttpStatusCode.Forbidden, "auditor cannot submit events, including with trailing slash");
                using var check = await auditorHttp.PostAsJsonAsync("/receipts/verify", new { eventId = Guid.NewGuid(), eventHash = "INVALID", receipt = (object?)null }, timeout.Token);
                Expect(check, HttpStatusCode.UnprocessableEntity, "read-only auditor reached receipt verification");
                using var anonymous = Client(uri, serverPin, null);
                try
                {
                    using var rejected = await anonymous.GetAsync("/audit/events/" + Guid.NewGuid(), timeout.Token);
                    Expect(rejected, HttpStatusCode.Forbidden, "certificate-free request denied");
                }
                catch (HttpRequestException)
                {
                    Console.WriteLine("PASS certificate-free TLS handshake rejected");
                }
                if (useSql)
                    await SqlVerificationChecks.Run(apiHttp, auditorHttp, timeout.Token);
            }
            finally
            {
                if (!process.HasExited) process.Kill(true);
                await process.WaitForExitAsync();
            }

            string MakeLeaf(string name, string path, bool server)
            {
                using var key = RSA.Create(2048);
                var req = new CertificateRequest("CN=" + name, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new(server ? "1.3.6.1.5.5.7.3.1" : "1.3.6.1.5.5.7.3.2") }, true));
                req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
                if (server)
                {
                    var san = new SubjectAlternativeNameBuilder();
                    san.AddIpAddress(IPAddress.Loopback);
                    req.CertificateExtensions.Add(san.Build());
                }
                using var publicCert = req.Create(issuer, DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddHours(1), RandomNumberGenerator.GetBytes(16));
                using var leaf = publicCert.CopyWithPrivateKey(key);
                File.WriteAllBytes(path, leaf.Export(X509ContentType.Pfx, password));
                return leaf.GetCertHashString(HashAlgorithmName.SHA256);
            }
        }
        finally
        {
            foreach (string name in new[] { serverPath, apiPath, auditorPath }) File.Delete(name);
            folder.Delete();
        }
    }

    private static HttpClient Client(Uri url, string pin, X509Certificate2? certificate)
    {
        var handler = new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false };
        handler.ServerCertificateCustomValidationCallback = (_, server, _, _) =>
            server?.GetCertHashString(HashAlgorithmName.SHA256) == pin;
        if (certificate is not null) handler.ClientCertificates.Add(certificate);
        return new HttpClient(handler) { BaseAddress = url };
    }

    private static void Expect(HttpResponseMessage result, HttpStatusCode status, string check)
    {
        if (result.StatusCode != status) throw new InvalidOperationException($"{check}: expected {(int)status}, got {(int)result.StatusCode}");
        Console.WriteLine("PASS " + check);
    }
}
