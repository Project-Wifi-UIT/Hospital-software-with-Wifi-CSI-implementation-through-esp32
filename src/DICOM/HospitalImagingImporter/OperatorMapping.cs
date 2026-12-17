using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Hospital.Imaging;

namespace HospitalImagingImporter;

internal sealed record ImagingImportPatient(string PatientId, string FhirPatientId, string DicomPatientId);

internal static class OperatorMapping
{
    internal static async Task<Guid?> ImportAsync(HttpClient http, string patientId, string identifier, string password,
        Func<string> readTotp, byte[] dicom, bool validateOnly, CancellationToken ct)
    {
        var login = await Post("api/auth/login", new { identifier, password });
        if (login.Text("otpPurpose") != "totp-login" || login.Text("challengeId") is not { Length: > 0 } challengeId)
            throw new InvalidDataException("Sign in with an enrolled hospital authenticator.");
        var verified = await Post("api/auth/otp/verify", new { challengeId, code = readTotp(), purpose = "totp-login" });
        if (verified.Text("accessToken") is not { Length: > 0 } token)
            throw new InvalidDataException("Hospital session was not issued.");

        var authorization = new AuthenticationHeaderValue("Bearer", token);
        string path = "api/clinical/imaging-import-patients/" + Uri.EscapeDataString(patientId);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Authorization = authorization;
            using var response = await http.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
            var mapping = await response.Content.ReadFromJsonAsync<ImagingImportPatient>(cancellationToken: ct);
            if (mapping?.PatientId != patientId || !ImagingTransport.IsId(mapping.FhirPatientId) ||
                !DicomFixture.IsDemoPatient(mapping.DicomPatientId))
                throw new InvalidDataException("HospitalApi did not return the expected demo patient mapping.");
            DicomFixture.Parse(dicom, mapping.DicomPatientId);

            using var publication = new HttpRequestMessage(HttpMethod.Post, validateOnly ? path + "?validateOnly=true" : path)
            {
                Content = new ByteArrayContent(dicom)
            };
            publication.Content.Headers.ContentType = new("application/dicom");
            publication.Headers.Authorization = authorization;
            using var published = await http.SendAsync(publication, ct);
            published.EnsureSuccessStatusCode();
            if (validateOnly && published.StatusCode == HttpStatusCode.NoContent) return null;
            if (!validateOnly && published.StatusCode == HttpStatusCode.Created)
            {
                var json = await published.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
                if (Guid.TryParse(json.Text("id"), out var id) && id != Guid.Empty) return id;
            }
            throw new InvalidDataException("HospitalApi did not confirm the requested DICOM operation.");
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var logout = new HttpRequestMessage(HttpMethod.Post, "api/auth/logout");
            logout.Headers.Authorization = authorization;
            try { using var response = await http.SendAsync(logout, cleanup.Token); }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { }
        }

        async Task<JsonElement> Post(string path, object body)
        {
            using var response = await http.PostAsJsonAsync(path, body, ct);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
        }
    }
}
