using System.Net;
using System.Text.Json;
using Hospital.Csi;

namespace HospitalUsers.Forms;

internal sealed partial class CsiForm
{
    private abstract record DeviceRequest(ConsoleAccess Access)
    {
        internal abstract bool Allowed(ConsoleSnapshot snapshot, bool canConfirm);
        internal abstract string Path { get; }
        internal abstract object Body { get; }
        internal abstract HttpStatusCode Expected { get; }
        internal abstract string Receipt(JsonElement reply);

        protected static bool HasEffectiveTime(JsonElement reply) =>
            reply.TryGetProperty("effectiveAt", out var time) && time.TryGetDateTimeOffset(out var utc) &&
            utc.Offset == TimeSpan.Zero && utc != default;
    }

    private sealed record DeviceChange(ConsoleAccess Access, NodeHealth Node, string Operation,
        string? Room, string? Sha256) : DeviceRequest(Access)
    {
        internal override bool Allowed(ConsoleSnapshot snapshot, bool canConfirm)
        {
            if (!DeviceDialog.Eligible(snapshot, Access, Node, Operation)) return false;
            bool destination = Room != null && Room != Node.Room && Access.Rooms.Contains(Room);
            return Operation switch
            {
                "assign" => destination && DeviceDialog.Fingerprint(Sha256),
                "rotate" => Room == null && DeviceDialog.Fingerprint(Sha256),
                "remap" => destination && Sha256 == null,
                _ => false
            };
        }

        internal override string Path =>
            $"api/admin/devices/{Uri.EscapeDataString(Node.Device)}/console/{Operation}";
        internal override object Body => new { room = Room, sha256 = Sha256 };
        internal override HttpStatusCode Expected =>
            Operation == "remap" ? HttpStatusCode.OK : HttpStatusCode.NoContent;

        internal override string Receipt(JsonElement reply)
        {
            if (Operation != "remap") return "Đã cập nhật thiết bị.";
            if (reply.ValueKind != JsonValueKind.Object || !reply.TryGetProperty("id", out var id) ||
                !id.TryGetGuid(out var proposal) || proposal == Guid.Empty || !HasEffectiveTime(reply))
                throw new JsonException();
            return $"Đã đề xuất chuyển {Node.Device} đến {Room}. Cần xác nhận độc lập. Mã đề xuất: {proposal:D}";
        }
    }

    // No destination-side proposal read exists. Staff must independently check
    // the handoff. Only ConfirmRemapAsync can compare proposer identity and
    // destination scope. Never request technician diagnostics or infer approval.
    private sealed record TransferConfirmation(ConsoleAccess Access, string Device, Guid Proposal)
        : DeviceRequest(Access)
    {
        internal override bool Allowed(ConsoleSnapshot snapshot, bool canConfirm) =>
            canConfirm && ConsoleSnapshot.SameScope(snapshot.Access, Access) &&
            Access is { Fleet: false, Manage: false, Role: "DirectorOfNursing" or "WardNurseManager" } &&
            snapshot.Rooms.Length > 0 && DeviceDialog.ValidDevice(Device) && Proposal != Guid.Empty;

        internal override string Path => $"api/admin/devices/{Device}/remaps/{Proposal:D}/confirm";
        internal override object Body => new { };
        internal override HttpStatusCode Expected => HttpStatusCode.OK;

        internal override string Receipt(JsonElement reply)
        {
            if (reply.ValueKind != JsonValueKind.Object ||
                !reply.TryGetProperty("deviceId", out var device) || device.GetString() != Device ||
                !reply.TryGetProperty("remapId", out var id) || !id.TryGetGuid(out var actual) || actual != Proposal ||
                !reply.TryGetProperty("destinationRoom", out var room) || !Access.Rooms.Contains(room.GetString()) ||
                !HasEffectiveTime(reply)) throw new JsonException();
            return "Đã xác nhận đề xuất chuyển phòng.";
        }
    }
}
