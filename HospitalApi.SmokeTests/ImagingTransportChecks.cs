using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Hospital.Imaging;

/// <summary>Kiểm tra yêu cầu tới FHIR và Orthanc bằng phản hồi giả lập.</summary>
internal static class ImagingTransportChecks
{
    /// <summary>Xác minh bộ lọc, mã Bearer, các UID và tuyến trả khung PNG.</summary>
    public static async Task Run()
    {
        var transport = new StubTransport(request =>
        {
            if (request.Headers.Authorization?.Parameter != "test-token") throw new Exception("Missing FHIR bearer");
            if (request.RequestUri!.AbsolutePath != "/ImagingStudy") throw new Exception("Wrong FHIR endpoint");
            if (!Uri.UnescapeDataString(request.RequestUri.Query).Contains("patient=Patient/fhir-p1"))
                throw new Exception("Missing patient filter");
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"resourceType":"Bundle","type":"searchset","entry":[{"resource":{
                    "resourceType":"ImagingStudy","id":"study-1","status":"available","subject":{"reference":"Patient/fhir-p1"},
                    "identifier":[{"system":"urn:dicom:uid","value":"urn:oid:1.2.3"}],
                    "series":[{"uid":"1.2.4","modality":{"code":"OT"},"instance":[{"uid":"1.2.5"}]}]}}]}
                    """, Encoding.UTF8, "application/fhir+json")
            };
        });
        using var client = new HttpClient(transport);
        var fhir = new FhirClient(client, new Uri("https://fhir.example/"), _ => Task.FromResult("test-token"));
        var page = await fhir.Search("ImagingStudy", "patient", "Patient/fhir-p1", 51, "-started", default);
        var study = FhirStudy.Parse(page.Resources.Single());
        if (study.PatientReference != "Patient/fhir-p1" || study.Image?.SopInstanceUid != "1.2.5")
            throw new Exception("FHIR study link could not be parsed");
        var dicomTransport = new StubTransport(request =>
        {
            if (request.Headers.Authorization is not null ||
                request.RequestUri!.AbsolutePath != "/dicom-web/studies/1.2.3/series/1.2.4/instances/1.2.5/frames/1/rendered" ||
                request.Headers.Accept.Single().MediaType != "image/png")
                throw new Exception("Wrong Orthanc request");
            return new(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent([137, 80, 78, 71, 13, 10, 26, 10])
                {
                    Headers = { ContentType = new("image/png") }
                }
            };
        });
        using var dicomClient = new HttpClient(dicomTransport);
        var dicom = new DicomWebClient(dicomClient, new Uri("https://orthanc.example/dicom-web/"));
        if ((await dicom.RenderFirstFrame(study.Image, 64, default))?.Length != 8)
            throw new Exception("Expected a PNG response");
        Console.WriteLine("PASS: FHIR patient filter, parsed study linkage, and Orthanc WADO-RS request");
        await CertificateHandshake();
    }

    /// <summary>Kiểm tra khóa riêng từ PFX thực sự dùng được trong bắt tay mTLS trên hệ điều hành hiện tại.</summary>
    private static async Task CertificateHandshake()
    {
        using var serverKey = RSA.Create(2048);
        using var clientKey = RSA.Create(2048);
        using var serverGenerated = CreateTestCertificate("localhost", serverKey, server: true);
        using var clientGenerated = CreateTestCertificate("imaging-test-client", clientKey, server: false);
        using var serverCertificate = X509CertificateLoader.LoadPkcs12(serverGenerated.Export(X509ContentType.Pfx, ""), "");
        const string testPassword = "synthetic-test-pfx";
        string file = Path.GetTempFileName();
        try
        {
            await File.WriteAllBytesAsync(file, clientGenerated.Export(X509ContentType.Pfx, testPassword));
            using var clientCertificate = ImagingTransport.LoadCertificate(file, testPassword, forTls: true);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            await Task.WhenAll(VerifyServer(), ConnectClient());
            Console.WriteLine("PASS: PFX client key completes a real mTLS handshake on the current operating system");

            // Bắt buộc máy khách gửi đúng chứng thư tổng hợp trong lần bắt tay TCP loopback.
            async Task VerifyServer()
            {
                using var socket = await listener.AcceptTcpClientAsync(deadline.Token);
                using var tls = new SslStream(socket.GetStream());
                await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCertificate,
                    ClientCertificateRequired = true,
                    EnabledSslProtocols = SslProtocols.Tls12,
                    RemoteCertificateValidationCallback = (_, cert, _, _) =>
                        cert?.GetCertHashString() == clientGenerated.Thumbprint
                }, deadline.Token);
                if (tls.RemoteCertificate?.GetCertHashString() != clientGenerated.Thumbprint)
                    throw new InvalidOperationException("The requested client certificate was not presented.");
            }

            // Chỉ tin máy chủ demo trong phép thử này mà không sửa kho chứng thư của người dùng.
            async Task ConnectClient()
            {
                using var socket = new TcpClient();
                await socket.ConnectAsync(IPAddress.Loopback, port, deadline.Token);
                using var tls = new SslStream(socket.GetStream());
                var chain = new X509ChainPolicy { TrustMode = X509ChainTrustMode.CustomRootTrust };
                chain.CustomTrustStore.Add(serverGenerated);
                await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = "localhost",
                    ClientCertificates = [clientCertificate],
                    EnabledSslProtocols = SslProtocols.Tls12,
                    CertificateChainPolicy = chain
                }, deadline.Token);
            }
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>Tạo chứng thư một ngày cho phép thử mTLS trên loopback.</summary>
    /// <param name="name">Tên chủ thể của chứng thư thử.</param>
    /// <param name="key">Khóa RSA dùng đúng một lần kiểm thử.</param>
    /// <param name="server">Chọn mục đích xác thực máy chủ hoặc máy khách.</param>
    private static X509Certificate2 CreateTestCertificate(string name, RSA key, bool server)
    {
        var request = new CertificateRequest("CN=" + name, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, critical: true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            [new Oid(server ? "1.3.6.1.5.5.7.3.1" : "1.3.6.1.5.5.7.3.2")], critical: true));
        if (server)
        {
            var san = new SubjectAlternativeNameBuilder();
            san.AddDnsName(name);
            request.CertificateExtensions.Add(san.Build());
        }
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
    }
}

/// <summary>Chặn HTTP tại chỗ để mô phỏng phản hồi máy chủ.</summary>
/// <param name="send">Hàm nhận yêu cầu và tạo phản hồi test.</param>
internal sealed class StubTransport(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
{
    /// <summary>Chuyển yêu cầu cho hàm phản hồi đã đăng ký.</summary>
    /// <param name="request">Yêu cầu HTTP đang kiểm tra.</param>
    /// <param name="cancellationToken">Tín hiệu hủy do máy khách truyền vào.</param>
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => Task.FromResult(send(request));
}
