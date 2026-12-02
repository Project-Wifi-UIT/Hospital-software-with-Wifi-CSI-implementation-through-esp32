using System.Text.Json;
using HospitalUsers.Models;
using Microsoft.AspNetCore.DataProtection;

namespace HospitalApi;

internal static class HandoffEndpoints
{
    private sealed record RoomNotes(List<Note> Notes);
    private sealed record Note(Guid Id, string Author, DateTimeOffset CreatedAt, string ProtectedContent,
        Dictionary<string, DateTimeOffset> Readers);

    public static void Map(RouteGroupBuilder authenticated)
    {
        var room = authenticated.MapGroup("/handoff/rooms/{room}");
        room.AddEndpointFilter(async (context, next) =>
        {
            var request = context.HttpContext;
            var name = request.Request.RouteValues["room"] as string;
            var user = Current(request);
            if (!CsiRules.IsName(name) || user is not { IsAdmin: false, ApprovalStatus: "APPROVED", ApprovedRole: "Nurse" })
                return Results.NotFound();
            var scoped = request.RequestServices.GetRequiredService<ScopedAuthority>();
            if (scoped.Enabled)
            {
                var windows = await NursingShiftEndpoints.ActiveRoomCsiWindowsAsync(
                    scoped,
                    request.RequestServices.GetRequiredService<IWorkflowStore>(),
                    request.RequestServices.GetRequiredService<IConfiguration>(),
                    user,
                    name!,
                    request.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow(),
                    request.RequestAborted);
                return windows.Count > 0 ? await next(context) : Results.NotFound();
            }
            return StringComparer.Ordinal.Equals(user.ManagedRoom, name)
                ? await next(context) : Results.NotFound();
        });
        room.MapGet("", ReadAsync);
        room.MapPost("", WriteAsync);
        room.MapPut("/{id:guid}/read", AcknowledgeAsync);
    }

    private static async Task<IResult> ReadAsync(string room, HttpContext context, IWorkflowStore store,
        IDataProtectionProvider protection, CancellationToken cancellationToken)
    {
        var notes = await store.ReadAsync<RoomNotes>("handoff/" + room, cancellationToken);
        var actor = Current(context).StaffId;
        var protector = protection.CreateProtector("room-handoff-v1", room);
        return Results.Ok((notes?.Notes ?? []).OrderBy(note => note.Readers.ContainsKey(actor))
            .ThenByDescending(note => note.CreatedAt).Take(100).Select(note => ToResponse(note, actor, protector)).ToArray());
    }

    private static async Task<IResult> WriteAsync(string room, HandoffInput input, HttpContext context, IWorkflowStore store,
        IDataProtectionProvider protection, TimeProvider clock, CancellationToken cancellationToken)
    {
        string? patient = string.IsNullOrWhiteSpace(input.PatientId) ? null : input.PatientId.Trim();
        string? message = input.Text?.Trim();
        if (message is not { Length: > 0 and <= 2000 } || (patient is not null && !ClinicalAccess.IsFhirId(patient)))
            return Results.BadRequest(new ApiResult(false, "Nhập ghi chú tối đa 2.000 ký tự và mã bệnh nhân hợp lệ nếu có."));
        string actor = Current(context).StaffId;
        var now = clock.GetUtcNow();
        var protector = protection.CreateProtector("room-handoff-v1", room);
        var content = protector.Protect(JsonSerializer.Serialize(new HandoffInput(patient, message), JsonSerializerOptions.Web));
        var note = new Note(Guid.NewGuid(), actor, now, content, new() { [actor] = now });
        await store.ChangeAsync<RoomNotes, bool>("handoff/" + room, existing =>
        {
            var state = existing ?? new([]);
            state.Notes.Add(note);
            return (state, true);
        }, cancellationToken);
        return Results.Created($"/api/handoff/rooms/{room}", ToResponse(note, actor, protector));
    }

    private static async Task<IResult> AcknowledgeAsync(string room, Guid id, HttpContext context, IWorkflowStore store,
        TimeProvider clock, CancellationToken cancellationToken)
    {
        var actor = Current(context).StaffId;
        var found = await store.ChangeAsync<RoomNotes, bool>("handoff/" + room, state =>
        {
            var note = state?.Notes.Find(note => note.Id == id);
            if (note is null) return (null, false);
            if (!note.Readers.TryAdd(actor, clock.GetUtcNow())) return (null, true);
            return (state, true);
        }, cancellationToken);
        return found ? Results.Ok(new ApiResult(true, "Đã đánh dấu đã đọc.")) : Results.NotFound();
    }

    private static HandoffNote ToResponse(Note note, string actor, IDataProtector protector)
    {
        var content = JsonSerializer.Deserialize<HandoffInput>(protector.Unprotect(note.ProtectedContent), JsonSerializerOptions.Web)!;
        return new(note.Id, note.Author, note.CreatedAt, content.PatientId, content.Text!,
            note.Readers.TryGetValue(actor, out var readAt) ? readAt : null);
    }

    private static User Current(HttpContext context) => (User)context.Items["AuthenticatedUser"]!;
}
