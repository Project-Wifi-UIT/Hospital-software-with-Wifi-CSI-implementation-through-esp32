using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Azure.Core;
using Hospital.Imaging;
using HospitalApi;
using HospitalUsers.Models;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

internal static class ImagingFhirChecks
{
    public static async Task Run(string tool, string directory, Uri orthanc, string publicKey, Guid scope, DicomFixture fixture,
        MemoryRepository users, MemoryAuthenticators credentials, MutableClock clock)
    {
        var (studyUid, _, sop) = fixture.Uids;
        using var provider = new FhirService(fixture.Uids);
        using var upstream = new HttpClient(provider, disposeHandler: false) { BaseAddress = new("https://synthetic.fhir.invalid/") };
        await using var app = ApiHost.Build([
            "--Logging:LogLevel:Default=None", "--Logging:EventLog:LogLevel:Default=None",
            "--HOSPITAL_JWT_KEY=" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            "--Clinical:Enabled=true", "--Clinical:LocalStore=" + directory, "--Clinical:AbeTool=" + tool,
            "--Clinical:AbePublicKey=" + publicKey, "--Clinical:OrthancUrl=" + orthanc,
            "--Workflow:LocalPath=" + Path.Combine(directory, "azure-workflow.json"),
            "--Workflow:ProtectionKeys=" + directory,
            "--Clinical:Patients:0:PatientId=P1", "--Clinical:Patients:0:DicomPatientId=" + fixture.PatientId,
            "--Clinical:Patients:0:HospitalPatientId=DEMO-P1", "--Clinical:Patients:0:Scope=" + scope.ToString("N"),
            "--Clinical:Patients:0:TreatmentConsent=true", "--Clinical:Patients:0:Grants:0:StaffId=BV-D001",
            "--Clinical:Patients:0:Grants:0:LinkImaging=true", "--Clinical:Patients:0:Grants:0:ReadImaging=true",
            "--Clinical:Patients:0:Grants:0:ExpiresAt=" + clock.Now.AddHours(1).ToString("O")
        ], users, clock, credentials, new MfaSecretProtector(RandomNumberGenerator.GetBytes(32)), services =>
            services.AddSingleton<IClinicalStore>(new AzureFhirClinicalStore(upstream, new FakeCredential())));
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new(address) };
        var user = users.Users[1];
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            app.Services.GetRequiredService<SessionStore>().Create(user.StaffId,
                AuthenticatorService.SessionVersion(user, credentials.Records[1]))!.Value.Token);

        var input = new ClinicalImagingRequest("P1", studyUid, sop);
        using var linked = await http.PostAsJsonAsync("api/clinical/imaging-studies", input);
        Check(linked.StatusCode == HttpStatusCode.Created, "Existing Azure ImagingStudy can be registered through Clinical");
        var first = (await linked.Content.ReadFromJsonAsync<ClinicalSaved>())!;
        using var repeated = await http.PostAsJsonAsync("api/clinical/imaging-studies", input);
        Check((await repeated.Content.ReadFromJsonAsync<ClinicalSaved>())?.Id == first.Id &&
            provider.Studies.Count == 1 && provider.Binaries.Count == 1 &&
            Text(provider.Binaries[first.Id.ToString("N")]["securityContext"]?["reference"]) == "ImagingStudy/pr14-study",
            "Retry preserves one existing FHIR ID and a separate protected Binary ID");
        var study = provider.Studies["pr14-study"];
        Check(Text(study["series"]?[0]?["instance"]?[0]?["uid"]) == sop &&
            Text(study["description"]) == "Existing description" &&
            Text(study["started"]) == "2026-01-02T09:01:00+07:00" &&
            Text(study["series"]?[0]?["description"]) == "Existing series" &&
            Text(study["series"]?[0]?["instance"]?[0]?["title"]) == "Existing title",
            "Verified Orthanc instance metadata preserves existing FHIR study, series and instance fields");
        using var list = await http.GetAsync("api/imaging/patients/DEMO-P1/studies");
        var payload = await list.Content.ReadFromJsonAsync<JsonObject>();
        Check(Text(payload?["studies"]?[0]?["studyId"]) == "pr14-study",
            "Viewer lists the reused native FHIR study ID");

        var duplicate = study.DeepClone().AsObject();
        duplicate["id"] = "second-study-with-same-uid";
        provider.Studies.Add("second-study-with-same-uid", duplicate);
        int commits = provider.Transactions;
        using var ambiguous = await http.PostAsJsonAsync("api/clinical/imaging-studies", input);
        Check(ambiguous.StatusCode == HttpStatusCode.Conflict && provider.Transactions == commits,
            "Duplicate ImagingStudy UIDs stop publication before any FHIR write");
        provider.Studies.Remove("second-study-with-same-uid");
        study["subject"] = new JsonObject { ["reference"] = "Patient/other" };
        using var wrongPatient = await http.PostAsJsonAsync("api/clinical/imaging-studies", input);
        Check(wrongPatient.StatusCode == HttpStatusCode.Conflict && provider.Transactions == commits,
            "A native ImagingStudy belonging to a different patient is never overwritten");
    }

    private static string? Text(JsonNode? node) => node?.GetValue<string>();

    private static void Check(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
        Console.WriteLine("PASS: " + message);
    }

    private sealed class FakeCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            new("synthetic-fhir-token", DateTimeOffset.UtcNow.AddMinutes(5));
        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            ValueTask.FromResult(GetToken(requestContext, cancellationToken));
    }

    private sealed class FhirService(DicomUids uids) : HttpMessageHandler
    {
        public Dictionary<string, JsonObject> Studies { get; } = new()
        {
            ["pr14-study"] = new()
            {
                ["resourceType"] = "ImagingStudy", ["id"] = "pr14-study", ["description"] = "Existing description",
                ["meta"] = new JsonObject { ["versionId"] = "7" }, ["status"] = "available",
                ["started"] = "2026-01-02T09:01:00+07:00",
                ["subject"] = new JsonObject { ["reference"] = "Patient/P1" },
                ["identifier"] = new JsonArray(new JsonObject
                    { ["system"] = "urn:dicom:uid", ["value"] = "urn:oid:" + uids.StudyUid }),
                ["series"] = new JsonArray(new JsonObject { ["uid"] = uids.SeriesUid, ["description"] = "Existing series",
                    ["instance"] = new JsonArray(new JsonObject { ["uid"] = uids.SopInstanceUid, ["title"] = "Existing title" }) })
            }
        };
        public Dictionary<string, JsonObject> Binaries { get; } = [];
        public int Transactions { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Get && path == "/ImagingStudy" &&
                Uri.UnescapeDataString(request.RequestUri.Query) == $"?identifier=urn:dicom:uid|urn:oid:{uids.StudyUid}&_count=2")
                return Reply(new { resourceType = "Bundle", type = "searchset", total = Studies.Count,
                    entry = Studies.Values.Select(resource => new { resource }).ToArray() });
            if (request.Method == HttpMethod.Get)
            {
                var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
                var items = parts[0] == "Binary" ? Binaries : Studies;
                return items.TryGetValue(parts[1], out var resource) ? Reply(resource) : new(HttpStatusCode.NotFound);
            }
            if (request.Method != HttpMethod.Post || path != "/") return new(HttpStatusCode.MethodNotAllowed);
            var transaction = await request.Content!.ReadFromJsonAsync<JsonObject>(cancellationToken);
            var entries = transaction!["entry"]!.AsArray();
            foreach (var entry in entries)
            {
                var operation = entry!["request"]!;
                var resource = entry["resource"]!.DeepClone().AsObject();
                string id = Text(resource["id"])!;
                if (Text(resource["resourceType"]) == "ImagingStudy")
                {
                    if (Text(operation["url"]) != $"ImagingStudy/{id}" ||
                        !Studies.TryGetValue(id, out var previous) ||
                        Text(operation["ifMatch"]) != $"W/\"{Text(previous["meta"]?["versionId"])}\"")
                        return new(HttpStatusCode.PreconditionFailed);
                    resource["meta"] = new JsonObject { ["versionId"] = (8 + Transactions).ToString() };
                    Studies[id] = resource;
                }
                else Binaries[id] = resource;
            }
            Transactions++;
            return Reply(new { entry = entries.Select(_ => new { response = new { status = "200 OK" } }).ToArray() });
        }

        private static HttpResponseMessage Reply(object value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
