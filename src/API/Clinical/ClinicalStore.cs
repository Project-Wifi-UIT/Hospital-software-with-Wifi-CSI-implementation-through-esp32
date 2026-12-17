using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Runtime.CompilerServices;
using Azure.Core;
using HospitalUsers.Models;

namespace HospitalApi;

internal sealed record StoredClinicalRecord(ClinicalEnvelope Envelope, string? StudyInstanceUid,
    Guid? RootId = null, string? Author = null, DateTimeOffset? CreatedAt = null, string? ImagingStudyResourceId = null)
{
    [JsonIgnore] public string StudyResourceId => ImagingStudyResourceId ?? Envelope.Id.ToString("N");
}

internal interface IClinicalStore
{
    Task SaveAsync(StoredClinicalRecord record, JsonObject? imagingStudy, CancellationToken cancellationToken);
    Task<StoredClinicalRecord?> FindAsync(Guid id, CancellationToken cancellationToken);
    Task<JsonObject?> FindImagingStudyAsync(Guid recordId, string studyUid, CancellationToken cancellationToken);
    Task<JsonObject?> ReadImagingStudyAsync(StoredClinicalRecord record, CancellationToken cancellationToken);
    Task RotateAsync(Guid id, ClinicalEnvelope replacement, CancellationToken cancellationToken);
}

internal sealed class FileClinicalStore(string directory) : IClinicalStore
{
    private readonly SemaphoreSlim updates = new(1);

    public async Task SaveAsync(StoredClinicalRecord record, JsonObject? imagingStudy, CancellationToken cancellationToken)
    {
        await updates.WaitAsync(cancellationToken);
        try { await WriteAsync(new(record, imagingStudy), imagingStudy is not null, cancellationToken); }
        finally { updates.Release(); }
    }

    private async Task WriteAsync(LocalEntry entry, bool overwrite, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, true))
                await JsonSerializer.SerializeAsync(file, entry, JsonSerializerOptions.Web, cancellationToken);
            File.Move(temporary, PathFor(entry.Record.Envelope.Id), overwrite);
        }
        finally { File.Delete(temporary); }
    }

    public async Task<StoredClinicalRecord?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        (await ReadEntryAsync(id, cancellationToken))?.Record;

    public async Task<JsonObject?> FindImagingStudyAsync(Guid recordId, string studyUid, CancellationToken cancellationToken) =>
        (await ReadEntryAsync(recordId, cancellationToken))?.ImagingStudy;

    public async Task<JsonObject?> ReadImagingStudyAsync(StoredClinicalRecord record, CancellationToken cancellationToken) =>
        (await ReadEntryAsync(record.Envelope.Id, cancellationToken))?.ImagingStudy;

    public async IAsyncEnumerable<StoredClinicalRecord> EnumerateAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (!Directory.Exists(directory)) yield break;
        foreach (var path in Directory.EnumerateFiles(directory, "*.json"))
            if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out var id) &&
                await FindAsync(id, cancellationToken) is { } record) yield return record;
    }

    public async Task RotateAsync(Guid id, ClinicalEnvelope replacement, CancellationToken cancellationToken)
    {
        await updates.WaitAsync(cancellationToken);
        try
        {
            if (await ReadEntryAsync(id, cancellationToken) is not { } entry) return;
            var existing = entry.Record.Envelope;
            if (existing.Id != replacement.Id || existing.Scope != replacement.Scope || existing.Kind != replacement.Kind)
                throw new IOException("Clinical rotation record does not match stored metadata.");
            if (existing.PolicyVersion >= replacement.PolicyVersion) return;
            await WriteAsync(entry with { Record = entry.Record with { Envelope = replacement } }, true, cancellationToken);
        }
        finally { updates.Release(); }
    }

    private async Task<LocalEntry?> ReadEntryAsync(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            await using var file = File.OpenRead(PathFor(id));
            return await JsonSerializer.DeserializeAsync<LocalEntry>(file, JsonSerializerOptions.Web, cancellationToken);
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private string PathFor(Guid id) => Path.Combine(directory, $"{id:N}.json");
    private sealed record LocalEntry(StoredClinicalRecord Record, JsonObject? ImagingStudy);
}

internal sealed class AzureFhirClinicalStore(HttpClient http, TokenCredential credential) : IClinicalStore
{
    private const string FhirJson = "application/fhir+json";
    private const string EnvelopeType = "application/vnd.hospital.clinical-envelope+json";

    public async Task SaveAsync(StoredClinicalRecord record, JsonObject? imagingStudy, CancellationToken cancellationToken)
    {
        var id = record.Envelope.Id.ToString("N");
        var binary = Encode(record);
        if (imagingStudy is null)
        {
            using var response = await SendAsync(HttpMethod.Put, $"Binary/{id}", binary, cancellationToken);
            response.EnsureSuccessStatusCode();
            return;
        }

        var bundle = new
        {
            resourceType = "Bundle", type = "transaction",
            entry = new[]
            {
                Put($"Binary/{id}", JsonSerializer.SerializeToNode(binary, JsonSerializerOptions.Web)!),
                Put($"ImagingStudy/{record.StudyResourceId}", imagingStudy, StudyEtag(imagingStudy))
            }
        };
        using var transaction = await SendAsync(HttpMethod.Post, "", bundle, cancellationToken);
        transaction.EnsureSuccessStatusCode();
        var reply = await transaction.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        if (!reply.TryGetProperty("entry", out var entries) || entries.GetArrayLength() != 2 ||
            entries.EnumerateArray().Any(e => !e.GetProperty("response").GetProperty("status").GetString()!.StartsWith('2')))
            throw new IOException("FHIR transaction did not confirm both resources.");
    }

    public async Task<StoredClinicalRecord?> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Get, $"Binary/{id:N}", null, cancellationToken);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) return null;
        response.EnsureSuccessStatusCode();
        var binary = await response.Content.ReadFromJsonAsync<FhirBinary>(cancellationToken);
        if (binary is not { ResourceType: "Binary", ContentType: EnvelopeType, Data: not null } || binary.Id != id.ToString("N"))
            throw new IOException("Invalid FHIR Binary resource.");
        return JsonSerializer.Deserialize<StoredClinicalRecord>(binary.Data, JsonSerializerOptions.Web);
    }

    public async Task<JsonObject?> FindImagingStudyAsync(Guid recordId, string studyUid, CancellationToken cancellationToken)
    {
        string identifier = Uri.EscapeDataString($"urn:dicom:uid|urn:oid:{studyUid}");
        using var response = await SendAsync(HttpMethod.Get, $"ImagingStudy?identifier={identifier}&_count=2", null, cancellationToken);
        response.EnsureSuccessStatusCode();
        var bundle = await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken);
        if (bundle?["resourceType"]?.GetValue<string>() != "Bundle" ||
            bundle["type"]?.GetValue<string>() != "searchset")
            throw new IOException("Invalid FHIR ImagingStudy search response.");
        var entries = bundle["entry"]?.AsArray();
        if (entries is { Count: > 1 } || bundle["total"]?.GetValue<int>() > 1 ||
            bundle["link"]?.AsArray().Any(link => link?["relation"]?.GetValue<string>() == "next") == true)
            throw new InvalidDataException("Multiple FHIR ImagingStudy resources share the DICOM study UID.");
        return entries is { Count: 1 }
            ? entries[0]?["resource"] as JsonObject ?? throw new IOException("FHIR search entry is missing its resource.")
            : null;
    }

    public async Task<JsonObject?> ReadImagingStudyAsync(StoredClinicalRecord record, CancellationToken cancellationToken)
    {
        if (!ClinicalAccess.IsFhirId(record.StudyResourceId)) throw new IOException("Invalid FHIR ImagingStudy ID.");
        using var response = await SendAsync(HttpMethod.Get, $"ImagingStudy/{record.StudyResourceId}", null, cancellationToken);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken);
    }

    public async Task RotateAsync(Guid id, ClinicalEnvelope replacement, CancellationToken cancellationToken)
    {
        string path = $"Binary/{id:N}";
        using var response = await SendAsync(HttpMethod.Get, path, null, cancellationToken);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) return;
        response.EnsureSuccessStatusCode();
        var binary = await response.Content.ReadFromJsonAsync<FhirBinary>(cancellationToken);
        var current = binary?.Data is { } data ? JsonSerializer.Deserialize<StoredClinicalRecord>(data, JsonSerializerOptions.Web) : null;
        if (current is null || current.Envelope.Id != replacement.Id || current.Envelope.Scope != replacement.Scope ||
            current.Envelope.Kind != replacement.Kind) throw new IOException("Clinical rotation record does not match stored metadata.");
        if (current.Envelope.PolicyVersion >= replacement.PolicyVersion) return;
        var etag = response.Headers.ETag ?? throw new IOException("FHIR rotation requires an ETag.");
        using var update = await SendAsync(HttpMethod.Put, path, Encode(current with { Envelope = replacement }), cancellationToken, etag);
        update.EnsureSuccessStatusCode();
    }

    private static FhirBinary Encode(StoredClinicalRecord record)
    {
        var id = record.Envelope.Id.ToString("N");
        return new("Binary", id, EnvelopeType, JsonSerializer.SerializeToUtf8Bytes(record, JsonSerializerOptions.Web),
            record.Envelope.Kind == "ImagingStudy" ? new($"ImagingStudy/{record.StudyResourceId}") : null);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body, CancellationToken cancellationToken,
        EntityTagHeaderValue? etag = null)
    {
        using var request = new HttpRequestMessage(method, path);
        var scope = http.BaseAddress!.GetLeftPart(UriPartial.Authority) + "/.default";
        var token = await credential.GetTokenAsync(new TokenRequestContext([scope]), cancellationToken);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(FhirJson));
        if (etag is not null) request.Headers.IfMatch.Add(etag);
        if (body is not null) request.Content = JsonContent.Create(body, mediaType: new MediaTypeHeaderValue(FhirJson));
        return await http.SendAsync(request, cancellationToken);
    }

    private static string? StudyEtag(JsonObject study)
    {
        string? version = study["meta"]?["versionId"]?.GetValue<string>();
        return ClinicalAccess.IsFhirId(version) ? $"W/\"{version}\"" : null;
    }

    private static object Put(string url, JsonNode resource, string? ifMatch = null)
    {
        var request = new JsonObject { ["method"] = "PUT", ["url"] = url };
        if (ifMatch is not null) request["ifMatch"] = ifMatch;
        return new { resource, request };
    }
    private sealed record FhirBinary(string ResourceType, string Id, string ContentType, byte[] Data,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FhirReference? SecurityContext);
    private sealed record FhirReference(string Reference);
}
