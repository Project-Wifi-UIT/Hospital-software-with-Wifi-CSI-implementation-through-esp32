using System.Net;
using System.Net.Http.Json;
using Hospital.Imaging;
using HospitalImagingImporter;

internal static class ImagingImportChecks
{
    public static async Task Run()
    {
        using var server = new FakeHospitalApi();
        using var http = new HttpClient(server, disposeHandler: false) { BaseAddress = new("https://hospital.invalid/") };
        byte[] dicom = await DicomFixture.Create("DEMO-DICOM1");
        Task<Guid?> RunImport(bool validateOnly) => OperatorMapping.ImportAsync(http, "DEMO-P1", "BV-D001",
            "Synthetic password", () => "123456", dicom, validateOnly, CancellationToken.None);

        if (await RunImport(true) is not null || server.Operation != "validate" || server.Logouts != 1)
            throw new InvalidOperationException("CLI validation did not use the authenticated HospitalApi.");
        if (await RunImport(false) != server.RecordId || server.Operation != "import" || server.Logouts != 2 ||
            server.Received is null || !server.Received.SequenceEqual(dicom))
            throw new InvalidOperationException("CLI import did not send the original DICOM through HospitalApi.");
        Console.WriteLine("PASS: CLI validates and sends the original DICOM only through an authenticated HospitalApi session");
    }

    private sealed class FakeHospitalApi : HttpMessageHandler
    {
        public Guid RecordId { get; } = Guid.NewGuid();
        public string? Operation { get; private set; }
        public byte[]? Received { get; private set; }
        public int Logouts { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string path = request.RequestUri!.PathAndQuery;
            if (path == "/api/auth/login") return Reply(new { otpPurpose = "totp-login", challengeId = "synthetic-challenge" });
            if (path == "/api/auth/otp/verify") return Reply(new { accessToken = "synthetic-token" });
            if (request.Headers.Authorization?.ToString() != "Bearer synthetic-token") return new(HttpStatusCode.Unauthorized);
            if (path == "/api/auth/logout")
            {
                Logouts++;
                return new(HttpStatusCode.OK);
            }

            const string mapping = "/api/clinical/imaging-import-patients/DEMO-P1";
            if (path == mapping && request.Method == HttpMethod.Get)
                return Reply(new { patientId = "DEMO-P1", fhirPatientId = "P1", dicomPatientId = "DEMO-DICOM1" });
            if (request.Method != HttpMethod.Post || request.Content?.Headers.ContentType?.MediaType != "application/dicom")
                return new(HttpStatusCode.BadRequest);

            Received = await request.Content.ReadAsByteArrayAsync(cancellationToken);
            if (path == mapping + "?validateOnly=true")
            {
                Operation = "validate";
                return new(HttpStatusCode.NoContent);
            }
            if (path != mapping) return new(HttpStatusCode.NotFound);
            Operation = "import";
            return new(HttpStatusCode.Created) { Content = JsonContent.Create(new { id = RecordId }) };
        }

        private static HttpResponseMessage Reply(object body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
    }
}
