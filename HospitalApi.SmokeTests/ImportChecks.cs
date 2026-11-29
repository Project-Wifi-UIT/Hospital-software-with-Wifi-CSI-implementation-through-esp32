using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Hospital.Imaging;
using HospitalImagingImporter;

internal static class ImportChecks
{
    // Dùng cùng mã bệnh nhân và hệ định danh cho dữ liệu giả lập ở cả hai máy chủ.
    private const string PatientId = "DEMO-P001";
    private const string PatientSystem = "urn:hospital:synthetic";

    /// <summary>Kiểm tra tạo DICOM, chạy lại sau lỗi ghi FHIR và phát hiện xung đột.</summary>
    public static async Task Run()
    {
        var bytes = await DicomFixture.Create(PatientId);
        var fixture = DicomFixture.Parse(bytes, PatientId);
        if (fixture.PatientId != PatientId || !fixture.Uids.IsValid || fixture.Sha256.Length != 64)
            throw new Exception("Synthetic DICOM fixture round trip failed.");
        Console.WriteLine("PASS: Generated synthetic DICOM round trips with its patient, UIDs and hash");
        await CheckRetryAndConflicts(fixture);
        await CheckMultipartReadback(fixture);
    }

    /// <summary>Xác minh đọc lại WADO-RS dạng multipart và từ chối nhiều phần DICOM.</summary>
    /// <param name="fixture">Ảnh tổng hợp dùng để đối chiếu byte nguyên bản.</param>
    private static async Task CheckMultipartReadback(DicomFixture fixture)
    {
        bool duplicate = false;
        using var http = new HttpClient(new StubTransport(_ =>
        {
            var content = new MultipartContent("related", "imaging-test-boundary");
            content.Add(Part());
            if (duplicate) content.Add(Part());
            return new(HttpStatusCode.OK) { Content = content };
        }));
        var archive = new DicomWebClient(http, new("https://orthanc.example/dicom-web/"));
        byte[] original = await archive.RetrieveOriginal(fixture.Uids, DicomFixture.MaxBytes, default);
        if (!fixture.Bytes.AsSpan().SequenceEqual(original))
            throw new InvalidDataException("Multipart readback did not preserve the original DICOM bytes.");
        duplicate = true;
        await ExpectThrows<InvalidDataException>(
            () => archive.RetrieveOriginal(fixture.Uids, DicomFixture.MaxBytes, default),
            "exactly one native DICOM part");
        Console.WriteLine("PASS: WADO multipart preserves DICOM bytes and rejects additional parts");

        // Tạo một phần DICOM nguyên bản trong phản hồi giả lập.
        ByteArrayContent Part() => new(fixture.Bytes) { Headers = { ContentType = new("application/dicom") } };
    }

    /// <summary>Điều khiển phản hồi QIDO-RS, STOW-RS, WADO-RS và FHIR trong bộ nhớ.</summary>
    /// <param name="fixture">Ảnh DICOM tổng hợp được dùng xuyên suốt các lần nhập.</param>
    private static async Task CheckRetryAndConflicts(DicomFixture fixture)
    {
        const string mapping = "fhir-p1";
        var uids = fixture.Uids;
        byte[]? archived = null;
        JsonNode? published = null;
        string archivedPatient = PatientId;
        int archivePosts = 0, fhirPosts = 0;
        bool ambiguousPatient = false;
        bool loseWriteResponse = false, rejectConditionalCreate = false;
        var patient = new
        {
            resourceType = "Patient",
            id = mapping,
            identifier = new[] { new { system = PatientSystem, value = PatientId } }
        };

        // Lần POST đầu vào FHIR trả 503 sau khi Orthanc đã ghi ảnh thành công.
        using var fhirHttp = new HttpClient(new StubTransport(request =>
        {
            if (request.RequestUri!.AbsolutePath == "/Patient")
                return SearchResult(ambiguousPatient ? [patient, patient] : [patient]);
            if (request.RequestUri.AbsolutePath != "/ImagingStudy")
                throw new Exception("Unexpected FHIR route");
            if (request.Method == HttpMethod.Get)
                return SearchResult(published is null ? [] : [published]);
            string expectedHeader = "identifier=" + Uri.EscapeDataString("urn:dicom:uid|urn:oid:" + uids.StudyUid);
            if (request.Method != HttpMethod.Post || !request.Headers.TryGetValues("If-None-Exist", out var values) ||
                values.Single() != expectedHeader)
                throw new Exception("Expected conditional study creation");
            if (++fhirPosts == 1) return new(HttpStatusCode.ServiceUnavailable);
            published = JsonNode.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult())!;
            published["id"] = "study-1";
            if (rejectConditionalCreate) return new(HttpStatusCode.PreconditionFailed);
            if (loseWriteResponse) return new(HttpStatusCode.ServiceUnavailable);
            return new(HttpStatusCode.Created);
        }));
        using var dicomHttp = new HttpClient(new StubTransport(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Post && path == "/dicom-web/studies" &&
                request.Content is MultipartContent multipart)
            {
                archivePosts++;
                archived = multipart.Single().ReadAsByteArrayAsync().GetAwaiter().GetResult();
                return new(HttpStatusCode.OK);
            }
            if (path == "/dicom-web/studies")
            {
                if (archived is null) return JsonResponse(Array.Empty<object>());
                return JsonResponse(new[] { new Dictionary<string, object>
                {
                    ["0020000D"] = Tag(uids.StudyUid), ["00100020"] = Tag(archivedPatient)
                } });
            }
            if (path == $"/dicom-web/studies/{uids.StudyUid}/instances")
                return JsonResponse(new[] { new Dictionary<string, object>
                {
                    ["0020000D"] = Tag(uids.StudyUid), ["0020000E"] = Tag(uids.SeriesUid),
                    ["00080018"] = Tag(uids.SopInstanceUid)
                } });
            if (path == "/dicom-web/" + uids.InstancePath && archived is not null)
                return new(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(archived) { Headers = { ContentType = new MediaTypeHeaderValue("application/dicom") } }
                };
            throw new Exception("Unexpected Orthanc route");
        }));
        var importer = new StudyImporter(
            new(fhirHttp, new("https://fhir.example/"), _ => Task.FromResult("test-token")),
            new(dicomHttp, new("https://orthanc.example/dicom-web/")), PatientSystem);

        // Kiểm tra chỉ đọc, rồi xác nhận lần chạy lại dùng đúng ảnh đã lưu.
        await importer.Execute(fixture, mapping, true, default);
        if (archivePosts != 0 || fhirPosts != 0) throw new Exception("Validate wrote to an upstream");
        await ExpectThrows<IOException>(() => importer.Execute(fixture, mapping, false, default), "FHIR publication is unconfirmed");
        if (archivePosts != 1 || fhirPosts != 1 || published is not null)
            throw new Exception("Expected only the original instance to survive the failure");
        if (await importer.Execute(fixture, mapping, false, default) != "study-1" ||
            await importer.Execute(fixture, mapping, false, default) != "study-1" || archivePosts != 1 || fhirPosts != 2)
            throw new Exception("Retry or replay created a duplicate or lost the study");

        // Dừng trước khi ghi nếu bản ghi FHIR, ánh xạ, bệnh nhân hoặc dữ liệu gốc mâu thuẫn.
        await ExpectThrows<InvalidDataException>(() => importer.Execute(fixture, "fhir-other", false, default), "Hospital mapping");
        ambiguousPatient = true;
        await ExpectThrows<InvalidDataException>(() => importer.Execute(fixture, mapping, false, default), "ambiguous");
        ambiguousPatient = false;
        archivedPatient = "DEMO-P002";
        await ExpectThrows<InvalidDataException>(() => importer.Execute(fixture, mapping, false, default), "Conflicting");
        archivedPatient = PatientId;
        archived = [.. fixture.Bytes, 0, 0];
        await ExpectThrows<InvalidDataException>(() => importer.Execute(fixture, mapping, false, default), "original DICOM bytes");
        archived = fixture.Bytes;
        published!["subject"]!["reference"] = "Patient/fhir-other";
        await ExpectThrows<InvalidDataException>(() => importer.Execute(fixture, mapping, false, default), "conflicting patient");
        if (archivePosts != 1 || fhirPosts != 2) throw new Exception("A conflicting import wrote to an upstream");

        // Sau lỗi truyền, chỉ công nhận ghi thành công nếu tìm lại đúng tài nguyên.
        published = null;
        loseWriteResponse = true;
        if (await importer.Execute(fixture, mapping, false, default) != "study-1" || archivePosts != 1 || fhirPosts != 3)
            throw new Exception("Import failed to reconcile a committed write after a lost response");

        // 412 là dấu hiệu xung đột cần người vận hành kiểm tra, kể cả khi tìm thấy một kết quả sau đó.
        published = null;
        rejectConditionalCreate = true;
        await ExpectThrows<InvalidDataException>(() => importer.Execute(fixture, mapping, false, default), "operator review");
        if (archivePosts != 1 || fhirPosts != 4) throw new Exception("Import retried the conflicting write");
        Console.WriteLine("PASS: Import validates read-only, retries after FHIR failure, avoids duplicates, and blocks conflicts");
    }

    /// <summary>Tạo thẻ đơn trị trong phản hồi DICOM JSON giả lập.</summary>
    /// <param name="value">Giá trị được trả về trong mảng Value của thẻ.</param>
    private static object Tag(string value) => new Dictionary<string, string[]> { ["Value"] = [value] };

    /// <summary>Đóng gói tài nguyên trong Bundle tìm kiếm FHIR.</summary>
    /// <param name="resources">Các tài nguyên trả về cho yêu cầu tìm kiếm.</param>
    private static HttpResponseMessage SearchResult(object[] resources) => JsonResponse(new
    {
        resourceType = "Bundle", type = "searchset", entry = resources.Select(resource => new { resource }).ToArray()
    });

    /// <summary>Tạo phản hồi HTTP thành công chứa JSON.</summary>
    /// <param name="body">Đối tượng dùng làm nội dung phản hồi.</param>
    private static HttpResponseMessage JsonResponse(object body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };

    /// <summary>Kiểm tra loại ngoại lệ và nguyên nhân của lỗi dự kiến.</summary>
    /// <typeparam name="T">Loại ngoại lệ được phép.</typeparam>
    /// <param name="action">Thao tác phải thất bại.</param>
    /// <param name="reason">Đoạn văn bắt buộc trong thông báo để phân biệt đúng sự cố.</param>
    private static async Task ExpectThrows<T>(Func<Task> action, string reason) where T : Exception
    {
        try { await action(); }
        catch (T ex) when (ex.Message.Contains(reason, StringComparison.OrdinalIgnoreCase)) { return; }
        throw new Exception($"Expected {typeof(T).Name} for {reason}");
    }
}
