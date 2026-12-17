using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using HospitalEvidence;
using Microsoft.AspNetCore.Server.Kestrel.Https;

if (args.FirstOrDefault() == "verify")
    return await AuditVerifier.Run(args.Skip(1).ToArray());

var builder = WebApplication.CreateBuilder(args);
var roles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
foreach (string role in new[] { "Submitter", "Auditor" })
{
    var pins = builder.Configuration.GetSection($"Evidence:{role}Pins").Get<string[]>() ?? [];
    if (pins.Length == 0) throw new InvalidOperationException($"Missing {role} certificate pins.");
    foreach (var pin in pins)
    {
        if (pin.Length != 64 || !pin.All(Uri.IsHexDigit) || !roles.TryAdd(pin, role))
            throw new InvalidOperationException("Invalid or overlapping evidence certificate pins.");
    }
}
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 256 * 1024;
    options.ConfigureHttpsDefaults(https =>
    {
        https.ClientCertificateMode = ClientCertificateMode.RequireCertificate;
        https.ClientCertificateValidation = (cert, _, _) => TrustedRole(cert) is not null;
    });
});
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ReceiptAuthority>();
builder.Services.AddSingleton<EvidenceStore>();
var app = builder.Build();
_ = app.Services.GetRequiredService<EvidenceStore>();
app.UseRouting();
app.Use(async (ctx, next) =>
{
    string? role = ctx.Request.IsHttps ? TrustedRole(ctx.Connection.ClientCertificate) : null;
    var required = ctx.GetEndpoint()?.Metadata.GetMetadata<EvidenceRole>();
    if (role is null || required is not null && role != required.Name)
    {
        ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }
    ctx.Response.Headers.CacheControl = "no-store";
    try { await next(); }
    catch (Exception ex) when (!ctx.RequestAborted.IsCancellationRequested && !ctx.Response.HasStarted)
    {
        app.Logger.LogError("Evidence request failed ({FailureType})", ex.GetType().Name);
        ctx.Response.StatusCode = ex is BadHttpRequestException bad ? bad.StatusCode : StatusCodes.Status503ServiceUnavailable;
    }
});
app.MapPost("/events", async (SubmittedEvent input, EvidenceStore store, CancellationToken token) =>
{
    if (!input.IsValid()) return Results.BadRequest();
    var (status, receipt) = await store.Append(input, token);
    return receipt is null ? Results.StatusCode(status) : Results.Ok(receipt);
}).WithMetadata(new EvidenceRole("Submitter"));
app.MapPost("/receipts/verify", async (VerifyRequest request, EvidenceStore store, ReceiptAuthority authority, CancellationToken token) =>
{
    if (request.Receipt is null || request.EventId != request.Receipt.EventId || request.EventHash != request.Receipt.EventHash)
        return Results.UnprocessableEntity();
    var stored = await store.Find(request.EventId, token);
    return stored is not null && stored.Receipt == request.Receipt && authority.Verify(stored)
        ? Results.NoContent() : Results.UnprocessableEntity();
});
app.MapGet("/audit/events", async (DateTimeOffset from, DateTimeOffset until, DateTimeOffset? cursorTime,
    Guid? cursorId, EvidenceStore store, CancellationToken token) =>
{
    if (from >= until || cursorTime.HasValue != cursorId.HasValue) return Results.BadRequest();
    return Results.Ok(await store.List(from, until, cursorTime, cursorId, token));
}).WithMetadata(new EvidenceRole("Auditor"));
app.MapGet("/audit/events/{id:guid}", async (Guid id, EvidenceStore store, ReceiptAuthority authority, CancellationToken token) =>
{
    var stored = await store.Find(id, token);
    return stored is null ? Results.NotFound() : Results.Ok(new AuditEvidence(stored.Event, stored.Receipt, authority.Verify(stored)));
}).WithMetadata(new EvidenceRole("Auditor"));
app.MapGet("/audit/requests/{id:guid}/outcomes", async (Guid id, EvidenceStore store, CancellationToken token) =>
    Results.Ok(await store.Outcomes(id, token))).WithMetadata(new EvidenceRole("Auditor"));
await app.RunAsync();
return 0;

string? TrustedRole(X509Certificate2? cert)
{
    var now = DateTime.UtcNow;
    if (cert is null || cert.NotBefore.ToUniversalTime() > now || now >= cert.NotAfter.ToUniversalTime() ||
        !cert.Extensions.OfType<X509EnhancedKeyUsageExtension>().Any(ext =>
            ext.EnhancedKeyUsages.Cast<Oid>().Any(oid => oid.Value == "1.3.6.1.5.5.7.3.2"))) return null;
    return roles.GetValueOrDefault(cert.GetCertHashString(HashAlgorithmName.SHA256));
}

internal sealed record EvidenceRole(string Name);
