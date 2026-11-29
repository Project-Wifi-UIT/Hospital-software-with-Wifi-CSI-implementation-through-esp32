using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using HospitalApi;
using HospitalImagingImporter;
using HospitalUsers.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using OtpNet;

/// <summary>Kiểm tra hợp đồng HTTP và điều kiện phân công qua máy chủ loopback.</summary>
internal static class ImagingChecks
{
    private const string Patients = "/api/imaging/patients";
    private const string Studies = Patients + "/DEMO-P001/studies";
    private const string Image = Studies + "/study-01/images/1";
    private const string Mapping = "/api/admin/imaging/patient-mappings/DEMO-P001";

    /// <summary>Khởi chạy API cách ly và kiểm tra phiên, phân công, phản hồi cùng nhật ký.</summary>
    public static async Task Run()
    {
        var clock = new MutableClock();
        var users = new MemoryRepository();
        users.Users[1] = users.Users[99] with { UserId = 1, StaffId = "BV-D101", IsAdmin = false, ApprovedRole = "Doctor" };
        users.Users[2] = users.Users[1] with { UserId = 2, StaffId = "BV-D102" };
        users.Users[3] = users.Users[1] with { UserId = 3, StaffId = "BV-N103", ApprovedRole = "Nurse" };
        users.Users[98] = users.Users[99] with { UserId = 98, StaffId = "BV-A998" };
        var credentials = new MemoryAuthenticators(users);
        foreach (int userId in users.Users.Keys) credentials.Records[userId] = new("unused", Guid.NewGuid(), 0, null);
        // Khóa TOTP tổng hợp chỉ dùng cho lần đăng nhập của công cụ thử.
        var protector = new MfaSecretProtector(RandomNumberGenerator.GetBytes(32));
        var secret = Base32Encoding.ToString(RandomNumberGenerator.GetBytes(20));
        credentials.Records[99] = new(protector.Protect(secret, users.Users[99].StaffId), Guid.NewGuid(), 0, null);
        var store = new ImagingTestAccess(clock.Now);
        var archive = new ImagingTestArchive();
        await using var app = ApiHost.Build(
            ["--HOSPITAL_JWT_KEY=" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
                "--Logging:LogLevel:Default=None", "--Logging:EventLog:LogLevel:Default=None",
                "--HOSPITAL_ADMIN_TAILSCALE_IP=100.84.120.104", "--Imaging:OperatorUserIds:0=99"],
            users, clock, credentials, protector, services =>
            {
                services.AddSingleton<IStartupFilter, PrivateSocketTestFilter>();
                services.AddSingleton<IImagingAccess>(store);
                services.AddSingleton<IImagingArchive>(archive);
            });
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
        {
            BaseAddress = new Uri(app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!.Addresses.Single())
        };

        // userId là mã tài khoản giả lập cần cấp phiên dùng cho yêu cầu thử.
        string Token(int userId)
        {
            var user = users.Users[userId];
            return app.Services.GetRequiredService<SessionStore>()
                .Create(user.StaffId, AuthenticatorService.SessionVersion(user, credentials.Records[userId]))!.Value.Token;
        }

        // path là tuyến thử, token là phiên tùy chọn và privatePath mô phỏng socket Tailscale.
        async Task<(HttpStatusCode Status, byte[] Body, string? Type, bool NoStore)> Get(
            string path, string? token = null, bool privatePath = false)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (privatePath) request.Headers.Add(PrivateSocketTestFilter.Header, "private");
            using var response = await http.SendAsync(request);
            return (response.StatusCode, await response.Content.ReadAsByteArrayAsync(),
                response.Content.Headers.ContentType?.MediaType, response.Headers.CacheControl?.NoStore ?? false);
        }

        int count = 0;
        // passed là kết quả so sánh và label mô tả điều kiện được kiểm tra.
        void Check(bool passed, string label)
        {
            if (!passed) throw new InvalidOperationException("Imaging FAIL: " + label);
            count++;
            Console.WriteLine("PASS: " + label);
        }

        string doctor = Token(1), unassigned = Token(2), nurse = Token(3), admin = Token(99);
        Check((await Get(Patients)).Status == HttpStatusCode.Unauthorized, "Imaging requires a hospital session");
        Check((await Get(Patients, nurse)).Status == HttpStatusCode.NotFound, "Imaging patient list requires approved Doctor");
        var empty = await Get(Patients, unassigned);
        using (var json = JsonDocument.Parse(empty.Body))
            Check(empty.Status == HttpStatusCode.OK && json.RootElement.GetProperty("patients").GetArrayLength() == 0,
                "Approved doctor without assignment sees an empty list");
        var patientList = await Get(Patients, doctor);
        using (var json = JsonDocument.Parse(patientList.Body))
        {
            var row = json.RootElement.GetProperty("patients")[0];
            Check(patientList.Status == HttpStatusCode.OK && patientList.NoStore &&
                row.GetProperty("patientId").GetString() == "DEMO-P001" && !row.TryGetProperty("fhirPatientId", out _),
                "Assignment is active at its start and the patient DTO omits the FHIR ID");
        }

        var denial = await Get(Studies, unassigned);
        var unknown = await Get(Patients + "/MISSING/studies", doctor);
        var crossPatient = await Get(Image.Replace("DEMO-P001", "DEMO-P002"), doctor);
        Check(denial.Status == HttpStatusCode.NotFound && denial.NoStore && unknown.Status == denial.Status &&
            denial.Body.SequenceEqual(unknown.Body) && crossPatient.Status == denial.Status && archive.Calls == 0,
            "Unassigned and unknown patient requests share a denial and skip upstream");

        var studies = await Get(Studies, doctor);
        using (var json = JsonDocument.Parse(studies.Body))
            Check(studies.Status == HttpStatusCode.OK && studies.NoStore &&
                json.RootElement.GetProperty("studies")[0].GetProperty("studyId").GetString() == "study-01" &&
                json.RootElement.GetProperty("studies")[0].GetProperty("imageId").GetString() == "1",
                "Study DTO exposes the single image reference");
        var image = await Get(Image, doctor);
        Check(image.Status == HttpStatusCode.OK && image.Type == "image/png" && image.NoStore &&
            image.Body.SequenceEqual(ImagingTestArchive.Png), "Authorized image returns PNG after audit");

        int rendered = archive.RenderCalls;
        archive.Subject = "Patient/other";
        Check((await Get(Image, doctor)).Status == HttpStatusCode.NotFound && archive.RenderCalls == rendered,
            "Study linked to another patient never reaches Orthanc");
        archive.Subject = "Patient/fhir-p1";
        archive.OnFind = () => store.Revoked = true;
        Check((await Get(Image, doctor)).Status == HttpStatusCode.NotFound && archive.RenderCalls == rendered,
            "Revocation between FHIR lookup and rendering prevents Orthanc access");
        store.Revoked = false;
        archive.OnFind = null;
        Check((await Get(Image.Replace("/images/1", "/images/2"), doctor)).Status == HttpStatusCode.NotFound,
            "Unrecognized image reference is denied");

        clock.Now = store.Expires;
        Check((await Get(Image, doctor)).Status == HttpStatusCode.NotFound, "Assignment expires at the exact boundary");
        clock.Now = store.Starts;
        archive.OnRender = () => store.Revoked = true;
        var revoked = await Get(Image, doctor);
        Check(revoked.Status == HttpStatusCode.NotFound && revoked.Body.Length == 0 && store.LastDenial == "assignment-or-mapping-changed",
            "In-flight revocation withholds the image and records a denial");
        store.Revoked = false;
        archive.OnRender = null;

        store.AuditUnavailable = true;
        Check((await Get(Image, doctor)).Status == HttpStatusCode.ServiceUnavailable &&
            (await Get(Studies, unassigned)).Status == HttpStatusCode.NotFound,
            "Audit outage withholds authorized data and preserves a known denial");
        store.AuditUnavailable = false;
        archive.Unavailable = true;
        Check((await Get(Image, doctor)).Status == HttpStatusCode.ServiceUnavailable && store.LastOutcome == "unavailable",
            "Temporary archive failure returns 503 and is audited");
        archive.Unavailable = false;
        archive.InvalidFrame = true;
        Check((await Get(Image, doctor)).Status == HttpStatusCode.ServiceUnavailable && store.LastOutcome == "unavailable",
            "Non-PNG upstream content is withheld and audited");
        archive.InvalidFrame = false;
        archive.StudyCount = 51;
        var boundedResult = await Get(Studies, doctor);
        using (var json = JsonDocument.Parse(boundedResult.Body))
            Check(boundedResult.Status == HttpStatusCode.OK &&
                json.RootElement.GetProperty("studies").GetArrayLength() == 50 &&
                json.RootElement.GetProperty("truncated").GetBoolean(), "Study list reports the approved truncation limit");
        archive.StudyCount = 1;

        Check((await Get(Mapping, admin)).Status == HttpStatusCode.NotFound, "Importer mapping is concealed on public path");
        Check((await Get(Mapping, doctor, privatePath: true)).Status == HttpStatusCode.Forbidden &&
            (await Get(Mapping, Token(98), privatePath: true)).Status == HttpStatusCode.Forbidden,
            "Importer lookup requires an allowlisted administrator");
        var mapping = await Get(Mapping, admin, privatePath: true);
        using (var json = JsonDocument.Parse(mapping.Body))
            Check(mapping.Status == HttpStatusCode.OK && mapping.NoStore && json.RootElement.EnumerateObject().Count() == 2 &&
                json.RootElement.GetProperty("fhirPatientId").GetString() == "fhir-p1",
                "Private operator lookup returns only the patient mapping");

        using var cancelLookup = new CancellationTokenSource();
        using var lookupObserver = new OperatorLookupObserver(cancelLookup);
        using var operatorHttp = new HttpClient(lookupObserver) { BaseAddress = http.BaseAddress };
        operatorHttp.DefaultRequestHeaders.Add(PrivateSocketTestFilter.Header, "private");
        string Code() => new Totp(Base32Encoding.ToBytes(secret)).ComputeTotp(clock.Now.UtcDateTime);
        string fhirId = await OperatorMapping.Read(operatorHttp, "DEMO-P001", users.Users[99].StaffId,
            MemoryRepository.AdminPassword, Code, default);
        Check(fhirId == "fhir-p1" && lookupObserver.Bearer is { } used &&
            (await Get(Mapping, used, privatePath: true)).Status == HttpStatusCode.Unauthorized,
            "Importer uses password, TOTP and the private mapping route, then revokes its session");

        // Hủy yêu cầu ngay khi Kestrel đã xử lý tra cứu, rồi thử lại mã phiên đã cấp.
        clock.Now = clock.Now.AddSeconds(31);
        lookupObserver.CancelAfterLookup = true;
        try
        {
            await OperatorMapping.Read(operatorHttp, "DEMO-P001", users.Users[99].StaffId,
                MemoryRepository.AdminPassword, Code, cancelLookup.Token);
        }
        catch (OperationCanceledException) when (cancelLookup.IsCancellationRequested) { }
        Check(cancelLookup.IsCancellationRequested && lookupObserver.Bearer is { } interrupted &&
            (await Get(Mapping, interrupted, privatePath: true)).Status == HttpStatusCode.Unauthorized,
            "Importer revokes its session even when the operator cancels the lookup");

        Console.WriteLine($"{count} imaging HTTP checks passed with synthetic upstreams.");
    }
}

/// <summary>Quan sát mã phiên tổng hợp đã dùng để kiểm tra thu hồi sau khi tra cứu.</summary>
/// <param name="cancel">Nguồn hủy yêu cầu dùng để kiểm tra dọn phiên.</param>
file sealed class OperatorLookupObserver(CancellationTokenSource cancel)
    : DelegatingHandler(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
{
    public string? Bearer { get; private set; }
    public bool CancelAfterLookup { get; set; }

    /// <summary>Chuyển tiếp yêu cầu qua loopback và hủy sau khi tuyến ánh xạ trả lời.</summary>
    /// <param name="request">Yêu cầu HTTP của công cụ nhập.</param>
    /// <param name="cancellationToken">Tín hiệu hủy thay mặt máy khách HTTP.</param>
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken);
        if (request.RequestUri!.AbsolutePath.StartsWith("/api/admin/imaging/patient-mappings/", StringComparison.Ordinal))
        {
            Bearer = request.Headers.Authorization?.Parameter;
            if (CancelAfterLookup) cancel.Cancel();
        }
        return response;
    }
}

/// <summary>Mô phỏng phân công và nhật ký dùng cho kiểm thử HTTP.</summary>
/// <param name="starts">Thời điểm bắt đầu phân công theo đồng hồ thử.</param>
file sealed class ImagingTestAccess(DateTimeOffset starts) : IImagingAccess
{
    private static readonly ImagingPatient Patient = new("DEMO-P001", "fhir-p1", "Synthetic Patient");
    public DateTimeOffset Starts { get; } = starts;
    public DateTimeOffset Expires { get; } = starts.AddMinutes(10);
    public bool Revoked { get; set; }
    public bool AuditUnavailable { get; set; }
    public string? LastOutcome { get; private set; }
    public string? LastDenial { get; private set; }

    /// <summary>Trả danh sách thử theo hiệu lực phân công.</summary>
    /// <param name="doctor">Bác sĩ từ phiên kiểm thử.</param>
    /// <param name="now">Mốc UTC của đồng hồ kiểm thử.</param>
    /// <param name="limit">Số kết quả tối đa.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    public Task<IReadOnlyList<ImagingPatient>?> ReadPatients(User doctor, DateTimeOffset now, int limit, CancellationToken ct)
    {
        WriteAudit("allowed");
        return Task.FromResult<IReadOnlyList<ImagingPatient>?>(IsAssigned(doctor, now) ? [Patient] : []);
    }

    /// <summary>Tìm ánh xạ thử có phân công hợp lệ.</summary>
    /// <param name="doctor">Bác sĩ từ phiên kiểm thử.</param>
    /// <param name="patientId">Mã bệnh nhân tổng hợp.</param>
    /// <param name="now">Mốc UTC của đồng hồ kiểm thử.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    public Task<ImagingPatient?> FindAssignedPatient(User doctor, string patientId, DateTimeOffset now, CancellationToken ct) =>
        Task.FromResult<ImagingPatient?>(IsAssigned(doctor, now) && patientId == Patient.PatientId ? Patient : null);

    /// <summary>Mô phỏng kiểm tra lại và ghi kết quả trước khi trả dữ liệu.</summary>
    /// <param name="doctor">Bác sĩ từ phiên kiểm thử.</param>
    /// <param name="expected">Ánh xạ đã đọc lần đầu.</param>
    /// <param name="now">Mốc UTC của đồng hồ kiểm thử.</param>
    /// <param name="audit">Thông tin thao tác ghi nhật ký.</param>
    /// <param name="outcome">Mã kết quả cần ghi.</param>
    /// <param name="reason">Lý do nội bộ của kết quả.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    public Task<bool> CompleteRead(User doctor, ImagingPatient expected, DateTimeOffset now, ImagingAudit audit,
        string outcome, string reason, CancellationToken ct)
    {
        if (!IsAssigned(doctor, now) || expected != Patient) return Task.FromResult(false);
        WriteAudit(outcome);
        return Task.FromResult(true);
    }

    /// <summary>Mô phỏng tra cứu ánh xạ qua quyền quản trị.</summary>
    /// <param name="admin">Tài khoản quản trị thử.</param>
    /// <param name="patientId">Mã bệnh nhân tổng hợp.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    public Task<ImagingPatient?> ReadMapping(User admin, string patientId, CancellationToken ct)
    {
        if (!admin.IsAdmin || patientId != Patient.PatientId) return Task.FromResult<ImagingPatient?>(null);
        WriteAudit("allowed");
        return Task.FromResult<ImagingPatient?>(Patient);
    }

    /// <summary>Mô phỏng ghi quyết định từ chối.</summary>
    /// <param name="actorId">Mã nội bộ của tài khoản thử.</param>
    /// <param name="audit">Thông tin thao tác ghi nhật ký.</param>
    /// <param name="reason">Lý do từ chối.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    public Task AuditDenied(int actorId, ImagingAudit audit, string reason, CancellationToken ct)
    {
        WriteAudit("denied");
        LastDenial = reason;
        return Task.CompletedTask;
    }

    /// <summary>Kiểm tra mốc thời gian và trạng thái thu hồi của phân công thử.</summary>
    /// <param name="doctor">Bác sĩ từ phiên kiểm thử.</param>
    /// <param name="now">Mốc UTC của đồng hồ kiểm thử.</param>
    private bool IsAssigned(User doctor, DateTimeOffset now) =>
        doctor.UserId == 1 && !Revoked && Starts <= now && now < Expires;
    /// <summary>Ghi kết quả trong bộ nhớ hoặc mô phỏng lỗi ghi.</summary>
    /// <param name="outcome">Mã kết quả cần ghi.</param>
    private void WriteAudit(string outcome)
    {
        if (AuditUnavailable) throw new IOException("Synthetic audit failure");
        LastOutcome = outcome;
    }
}

/// <summary>Mô phỏng FHIR và Orthanc để kiểm tra thứ tự truy cập.</summary>
file sealed class ImagingTestArchive : IImagingArchive
{
    public static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aC1sAAAAASUVORK5CYII=");
    public string Subject { get; set; } = "Patient/fhir-p1";
    public int Calls { get; private set; }
    public int RenderCalls { get; private set; }
    public bool Unavailable { get; set; }
    public bool InvalidFrame { get; set; }
    public int StudyCount { get; set; } = 1;
    public Action? OnFind { get; set; }
    public Action? OnRender { get; set; }

    /// <summary>Trả danh sách nghiên cứu thử với kích thước đã cấu hình.</summary>
    /// <param name="fhirPatientId">Mã logic Patient được API dùng để lọc.</param>
    /// <param name="limit">Số bản ghi tối đa.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    public Task<IReadOnlyList<ImagingStudy>> ListStudies(string fhirPatientId, int limit, CancellationToken ct)
    {
        Calls++;
        var studies = Enumerable.Range(1, Math.Min(StudyCount, limit))
            .Select(n => Study() with { Id = $"study-{n:D2}" }).ToArray();
        return Task.FromResult<IReadOnlyList<ImagingStudy>>(studies);
    }

    /// <summary>Trả nghiên cứu thử hoặc kích hoạt thay đổi quyền trong khi đọc.</summary>
    /// <param name="studyId">Mã nghiên cứu cần tìm.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    public Task<ImagingStudy?> FindStudy(string studyId, CancellationToken ct)
    {
        Calls++;
        OnFind?.Invoke();
        return Task.FromResult<ImagingStudy?>(studyId == "study-01" ? Study() : null);
    }

    /// <summary>Mô phỏng trả PNG, lỗi hoặc thu hồi trong khi đọc.</summary>
    /// <param name="instance">Bộ UID của ảnh được yêu cầu.</param>
    /// <param name="maxBytes">Giới hạn độ dài từ API.</param>
    /// <param name="ct">Tín hiệu hủy thao tác.</param>
    public Task<byte[]?> RenderFirstFrame(DicomInstance instance, int maxBytes, CancellationToken ct)
    {
        Calls++;
        RenderCalls++;
        if (Unavailable) throw new HttpRequestException("Synthetic Orthanc outage");
        OnRender?.Invoke();
        return Task.FromResult<byte[]?>(InvalidFrame ? [1, 2, 3] : Png);
    }

    /// <summary>Tạo nghiên cứu thử gắn với Patient đã cấu hình.</summary>
    private ImagingStudy Study() => new("study-01", Subject, null, ["CT"], new("1.2.3", "1.2.4", "1.2.5"));
}
