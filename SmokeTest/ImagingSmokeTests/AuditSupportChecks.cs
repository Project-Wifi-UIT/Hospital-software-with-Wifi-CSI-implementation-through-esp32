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
        server.Run(ctx => Results.Json(new { code, requestId, recordedAtUtc, message = "private test marker" },
            statusCode: code == "TEMPORARY_SERVICE_ERROR" ? 503 : 404).ExecuteAsync(ctx));
        await server.StartAsync();
        using var api = new HospitalApiClient(server.Urls.Single());

        ClinicalSupportDetails? details = null;
        var read = await api.GetClinicalRecordAsync(id, failure => details = failure);
        if (read.Value is not null || details?.ClipboardText != $"ACCESS_UNVERIFIED | {requestId:D} | 2026-12-02 09:42:00 UTC"
            || read.Error != $"{details.Message} ({details.Code})")
            throw new InvalidOperationException("The read screen must display and copy the same public support code.");
        code = "TEMPORARY_SERVICE_ERROR";
        details = null;
        var head = await api.GetClinicalHeadAsync(id, failure => details = failure);
        if (head.Value is not null || details?.Code != code || head.Error != $"{details.Message} ({code})")
            throw new InvalidOperationException("Head reads must surface a temporary error and the public support details.");
        code = "READ_GRANT_EXPIRED";
        details = null;
        read = await api.GetClinicalRecordAsync(id, failure => details = failure);
        if (details is not null || read.Error is null || read.Error.Contains(code) || read.Error.Contains("private test marker"))
            throw new InvalidOperationException("Private reasons must stay out of the screen and clipboard.");
        Console.WriteLine("PASS current read, head, and private reason filtering for clipboard support details.");
        return 0;
    }
}
