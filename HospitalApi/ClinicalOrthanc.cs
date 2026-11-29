using System.Net.Http.Json;
using System.Net;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Hospital.Imaging;
using HospitalUsers.Models;

namespace HospitalApi;

internal sealed class ClinicalOrthanc(HttpClient http)
{
    private static readonly Regex OrthancId = new(@"\A[0-9a-f]{8}(?:-[0-9a-f]{8}){4}\z", RegexOptions.CultureInvariant);

    public static bool IsUid(string? value) => ImagingTransport.IsUid(value);

    public async Task<bool> CanImportStudyAsync(ClinicalPatient patient, string study, CancellationToken cancellationToken)
    {
        if (!CanLookUp(patient)) return false;
        var matches = await FindAsync("Study", new { StudyInstanceUID = study }, cancellationToken);
        return matches.Length == 0 || matches.Length == 1 &&
            await ScopedStudyAsync(matches[0], patient, study, cancellationToken) is not null;
    }

    public async Task<JsonObject?> DescribeStudyAsync(ClinicalPatient patient, string study, CancellationToken cancellationToken)
    {
        if (await FindScopedStudyAsync(patient, study, cancellationToken) is not { } item)
            return null;
        var studyTags = item.GetProperty("MainDicomTags");

        var result = new JsonObject { ["resourceType"] = "ImagingStudy", ["status"] = "available",
            ["subject"] = new JsonObject { ["reference"] = $"Patient/{patient.PatientId}" },
            ["identifier"] = new JsonArray(new JsonObject { ["system"] = "urn:dicom:uid", ["value"] = $"urn:oid:{study}" }) };
        if (DateOnly.TryParseExact(Tag(studyTags, "StudyDate"), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            result["started"] = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        var series = new JsonArray();
        var modalities = new HashSet<string>(StringComparer.Ordinal);
        var seriesUids = new HashSet<string>(StringComparer.Ordinal);
        var sopUids = new HashSet<string>(StringComparer.Ordinal);
        foreach (string seriesId in Children(item, "Series", 256))
        {
            var source = await http.GetFromJsonAsync<JsonElement>($"series/{seriesId}", cancellationToken);
            var tags = source.GetProperty("MainDicomTags");
            string? seriesUid = Tag(tags, "SeriesInstanceUID"), modality = Tag(tags, "Modality");
            if (!IsUid(seriesUid) || !seriesUids.Add(seriesUid!) || string.IsNullOrWhiteSpace(modality))
                throw new InvalidDataException("Orthanc series identifiers or modality are invalid.");
            modalities.Add(modality);
            var instances = new JsonArray();
            foreach (string instanceId in Children(source, "Instances", 2048 - sopUids.Count))
            {
                var instance = await http.GetFromJsonAsync<JsonElement>($"instances/{instanceId}/simplified-tags", cancellationToken);
                string? sop = Tag(instance, "SOPInstanceUID"), sopClass = Tag(instance, "SOPClassUID");
                if (Tag(instance, "PatientID") != patient.DicomPatientId || Tag(instance, "StudyInstanceUID") != study ||
                    Tag(instance, "SeriesInstanceUID") != seriesUid || !IsUid(sop) || !IsUid(sopClass) || !sopUids.Add(sop!))
                    throw new InvalidDataException("Orthanc instance does not belong to the expected study and series.");
                instances.Add(new JsonObject { ["uid"] = sop, ["sopClass"] = new JsonObject
                    { ["system"] = "urn:ietf:rfc:3986", ["code"] = $"urn:oid:{sopClass}" } });
            }
            var entry = new JsonObject { ["uid"] = seriesUid, ["modality"] = Modality(modality),
                ["numberOfInstances"] = instances.Count };
            if (instances.Count > 0) entry["instance"] = instances;
            series.Add(entry);
        }
        if (series.Count > 0)
        {
            result["series"] = series;
            result["modality"] = new JsonArray(modalities.Select(code => (JsonNode)Modality(code)).ToArray());
            result["numberOfSeries"] = series.Count;
            result["numberOfInstances"] = sopUids.Count;
        }
        return result;
    }

    private async Task<JsonElement?> FindScopedStudyAsync(ClinicalPatient patient, string study, CancellationToken cancellationToken)
    {
        if (!CanLookUp(patient)) return null;
        var matches = await FindAsync("Study", new { StudyInstanceUID = study }, cancellationToken);
        return matches.Length == 1 ? await ScopedStudyAsync(matches[0], patient, study, cancellationToken) : null;
    }

    private async Task<JsonElement?> ScopedStudyAsync(string orthancId, ClinicalPatient patient, string study,
        CancellationToken cancellationToken)
    {
        if (!OrthancId.IsMatch(orthancId)) return null;
        var item = await http.GetFromJsonAsync<JsonElement>($"studies/{orthancId}", cancellationToken);
        return Tag(item.GetProperty("MainDicomTags"), "StudyInstanceUID") == study &&
            Tag(item.GetProperty("PatientMainDicomTags"), "PatientID") == patient.DicomPatientId ? item : null;
    }

    private static string? Tag(JsonElement tags, string name) =>
        tags.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static JsonObject Modality(string code) => new()
        { ["system"] = "http://dicom.nema.org/resources/ontology/DCM", ["code"] = code };

    private static string[] Children(JsonElement resource, string property, int limit)
    {
        if (!resource.TryGetProperty(property, out var children)) return [];
        if (children.GetArrayLength() > limit) throw new InvalidDataException("The study exceeds the supported metadata limit.");
        return children.EnumerateArray().Select(child => child.GetString() is { } id && OrthancId.IsMatch(id)
            ? id : throw new InvalidDataException("Orthanc returned an invalid child identifier.")).ToArray();
    }

    public async Task<ClinicalEnvelope?> ReadInstanceAsync(ClinicalPatient patient, string study, string instance,
        CancellationToken cancellationToken)
    {
        if (await FindInstanceAsync(patient, study, instance, cancellationToken) is not { } id) return null;
        var result = await http.GetFromJsonAsync<ClinicalEnvelope>($"hospital-envelopes/instances/{id}", cancellationToken);
        if (result is null || result.Kind != "Dicom" || result.Scope != patient.Scope || result.Id == Guid.Empty)
            throw new IOException("Orthanc attachment scope did not match the protected study.");
        return result;
    }

    private async Task<string?> FindInstanceAsync(ClinicalPatient patient, string study, string instance,
        CancellationToken cancellationToken)
    {
        if (!CanLookUp(patient)) return null;
        var matches = await FindAsync("Instance", new { PatientID = patient.DicomPatientId, StudyInstanceUID = study, SOPInstanceUID = instance }, cancellationToken);
        if (matches.Length != 1 || !OrthancId.IsMatch(matches[0])) return null;
        var id = matches[0];
        var tags = await http.GetFromJsonAsync<JsonElement>($"instances/{id}/simplified-tags", cancellationToken);
        if (tags.GetProperty("PatientID").GetString() != patient.DicomPatientId ||
            tags.GetProperty("StudyInstanceUID").GetString() != study ||
            tags.GetProperty("SOPInstanceUID").GetString() != instance) return null;
        return id;
    }

    public async Task<HttpStatusCode> VerifyOriginalAsync(ClinicalPatient patient, DicomUids uids, string sha256,
        CancellationToken cancellationToken)
    {
        if (await FindInstanceAsync(patient, uids.StudyUid, uids.SopInstanceUid, cancellationToken) is not { } id)
            return HttpStatusCode.NotFound;
        using var response = await http.PostAsJsonAsync($"hospital-envelopes/instances/{id}/verify",
            new { scope = patient.Scope, sha256 }, cancellationToken);
        if (response.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.NoContent) return response.StatusCode;
        throw new IOException("Orthanc could not verify the protected original.");
    }

    public async Task StoreAsync(byte[] dicom, CancellationToken cancellationToken)
    {
        using var content = new ByteArrayContent(dicom);
        content.Headers.ContentType = new("application/dicom");
        using var response = await http.PostAsync("instances", content, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    private static bool CanLookUp(ClinicalPatient patient) => patient.DicomPatientId is { Length: > 0 and <= 64 } id &&
        id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');

    private async Task<string[]> FindAsync(string level, object query, CancellationToken cancellationToken)
    {
        using var response = await http.PostAsJsonAsync("tools/find", new { Level = level, Query = query, Limit = 2 },
            new JsonSerializerOptions(), cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<string[]>(cancellationToken) ?? [];
    }

    public async Task RotateAsync(Guid scope, int version, string password, CancellationToken cancellationToken)
    {
        bool complete;
        do
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "hospital-envelopes/rotation");
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes("hospital-rotation:" + password)));
            request.Content = JsonContent.Create(new { scope = scope.ToString("N"), policyVersion = version });
            using var response = await http.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
            complete = (await response.Content.ReadFromJsonAsync<RotationReply>(cancellationToken))?.Complete
                ?? throw new IOException("Orthanc rotation response was invalid.");
        } while (!complete);
    }

    private sealed record RotationReply(bool Complete);
}
