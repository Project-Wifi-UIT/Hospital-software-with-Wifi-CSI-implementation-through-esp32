namespace Hospital.Csi;

internal sealed record ConsoleAccess(Guid Appointment, string Role, string Scope, string[] Rooms, bool Fleet, bool Manage)
{
    public override string ToString()
    {
        var title = Role switch
        {
            "DirectorOfNursing" => "Giám đốc điều dưỡng",
            "WardNurseManager" => "Điều dưỡng trưởng khoa",
            "ChargeNurse" => "Điều dưỡng trưởng ca",
            "StaffNurse" => "Điều dưỡng",
            "AttendingDoctor" => "Bác sĩ điều trị",
            "DeviceTechnician" => "Kỹ thuật viên thiết bị",
            "ItManager" => "Quản lý CNTT",
            "ServerAdministrator" => "Quản trị máy chủ",
            "DatabaseAdministrator" => "Quản trị cơ sở dữ liệu",
            _ => Role
        };
        return $"{title} · {Scope} · {Appointment.ToString("N")[..8]}";
    }
}

internal sealed record Assessment(DateTimeOffset EffectiveUtc, string State);
internal sealed record RoomSummary(string Room, DateTimeOffset FromUtc, DateTimeOffset UntilUtc,
    DateTimeOffset ServerUtc, Assessment[] History);

internal sealed record NodeHealth(string Device, string Model, string? Room, bool Retired, long Uploads,
    long Errors, DateTimeOffset? SeenUtc, double? RateHz, bool Pending);
internal sealed record FleetSummary(DateTimeOffset ServerUtc, NodeHealth[] Nodes);

internal static class SyncStatus
{
    public static bool Live(DateTimeOffset? sample, DateTimeOffset server, TimeSpan elapsed) =>
        sample.HasValue && sample <= server && elapsed >= TimeSpan.Zero &&
        server - sample.Value + elapsed < TimeSpan.FromSeconds(30);
}
