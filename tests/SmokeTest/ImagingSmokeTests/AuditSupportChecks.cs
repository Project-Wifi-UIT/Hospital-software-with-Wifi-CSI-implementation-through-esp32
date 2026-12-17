using System.Net;
using HospitalUsers.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

internal static class AuditSupportChecks
{
    public static async Task<int> Run()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel(server => server.Listen(IPAddress.Loopback, 0));
        await using var server = builder.Build();
        var id = Guid.NewGuid();
        var requestId = Guid.NewGuid();
        var recordedAtUtc = new DateTimeOffset(2026, 12, 2, 9, 42, 0, TimeSpan.Zero);
        string code = "ACCESS_UNVERIFIED";
        int status = 404;
        string reason = "version_not_found";
        server.Run(ctx => Results.Json(new { code, requestId, recordedAtUtc, message = "private test marker", reason },
            statusCode: status).ExecuteAsync(ctx));
        await server.StartAsync();
        using var api = new HospitalApiClient(server.Urls.Single());

        ClinicalSupportDetails? details = null;
        var read = await api.GetClinicalRecordAsync(id, failure => details = failure);
        if (read.Value is not null || details?.ClipboardText != $"ACCESS_UNVERIFIED | {requestId:D} | 2026-12-02 09:42:00 UTC"
            || read.Error != $"{details.Message} ({details.Code})")
            throw new InvalidOperationException("The read screen must display and copy the same public support code.");
        code = "TEMPORARY_SERVICE_ERROR";
        status = 503;
        reason = "record_or_policy_changed";
        details = null;
        var head = await api.GetClinicalHeadAsync(id, failure => details = failure);
        if (head.Value is not null || details?.Code != code || head.Error != $"{details.Message} ({code})")
            throw new InvalidOperationException("Head reads must surface a temporary error and the public support details.");
        code = "READ_GRANT_EXPIRED";
        status = 404;
        reason = "grant_expired";
        details = null;
        read = await api.GetClinicalRecordAsync(id, failure => details = failure);
        if (details is not null || read.Error is null || read.Error.Contains(code) || read.Error.Contains("private test marker"))
            throw new InvalidOperationException("Private reasons must stay out of the screen and clipboard.");
        Console.WriteLine("PASS current read, head, and private reason filtering for clipboard support details.");

        // Numbered-version reads must surface the same opaque public support details for every approved failure code.
        var approvedMessages = new Dictionary<string, string>
        {
            ["ACCESS_UNVERIFIED"] = "Hệ thống chưa xác minh được quyền truy cập của bạn. Vui lòng liên hệ quản trị viên.",
            ["TEMPORARY_SERVICE_ERROR"] = "Hệ thống tạm thời chưa thể xử lý yêu cầu. Vui lòng thử lại.",
            ["AUTHENTICATION_REQUIRED"] = "Vui lòng đăng nhập lại.",
            ["RATE_LIMITED"] = "Có quá nhiều yêu cầu. Vui lòng thử lại.",
        };
        var internalReasons = new[] { "version_not_found", "grant_expired", "permission_missing", "record_or_policy_changed", "custom internal marker" };
        int reasonIndex = 0;
        foreach (var (failureStatus, supportCode) in new[]
        {
            (404, "ACCESS_UNVERIFIED"), (503, "TEMPORARY_SERVICE_ERROR"),
            (401, "AUTHENTICATION_REQUIRED"), (429, "RATE_LIMITED")
        })
        {
            code = supportCode;
            status = failureStatus;
            reason = internalReasons[reasonIndex++ % internalReasons.Length];
            details = null;
            var version = await api.GetClinicalVersionAsync(id, 3, failure => details = failure);
            var expectedClipboard = FormattableString.Invariant(
                $"{supportCode} | {requestId:D} | {recordedAtUtc.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC");
            if (version.Value is not null || details is null || details.Code != supportCode ||
                details.Message != approvedMessages[supportCode] || details.ClipboardText != expectedClipboard ||
                version.Error != $"{details.Message} ({supportCode})" ||
                version.Error.Contains(reason, StringComparison.Ordinal) ||
                details.Message.Contains(reason, StringComparison.Ordinal) ||
                details.ClipboardText.Contains(reason, StringComparison.Ordinal))
                throw new InvalidOperationException(
                    $"Numbered-version reads must surface {supportCode} support details without internal reasons ({failureStatus}).");
            Console.WriteLine($"PASS numbered version read surfaces {supportCode} with clipboard text and approved message ({failureStatus}).");
        }
        return 0;
    }
}
