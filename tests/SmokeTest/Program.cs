// Chon bo kiem thu, tao kho tai khoan gia va xuat anh bao cao ket qua SmokeTests.
// Mac dinh khong ket noi database that; --sql-integration la che do rieng.
using HospitalUsers.Data;
using HospitalUsers.Models;
using HospitalUsers.Security;

if (args is ["--recovery"]) { await RecoveryChecks.Run(); return; }

if (args is ["--patient-assistant"])
{
    await PatientAssistantChecks.Run();
    return;
}

if (args.Contains("--audit-only") || args.Contains("--audit-live"))
{
    int toolArg = Array.IndexOf(args, "--clinical-tool");
    await ObservationAuditChecks.Run(args.Contains("--audit-live"),
        toolArg >= 0 ? Path.GetFullPath(args[toolArg + 1]) : null);
    if (args.Contains("--audit-only")) await OperationsAlertChecks.Run();
    return;
}

if (args is ["--scoped-appointments"])
{
    await ScopedAppointmentChecks.Run();
    return;
}

if (args is ["--owner-continuity"])
{
    await OwnerContinuityChecks.Run();
    return;
}

if (args is ["--care-handover-observation"])
{
    await CareHandoverObservationChecks.Run();
    return;
}

if (args is ["--nursing-shift-csi"])
{
    await NursingShiftCsiChecks.Run();
    return;
}

if (args is ["--emergency-read"])
{
    await EmergencyReadChecks.Run();
    return;
}

if (args is ["--oversight-reports"])
{
    await OversightReportChecks.Run();
    return;
}

if (args is ["--maintenance-devices"])
{
    await MaintenanceDeviceChecks.Run();
    return;
}

if (args is ["--transition-drill"])
{
    await TransitionDrillChecks.Run();
    return;
}

if (args is ["--all-hierarchy"])
{
    await ScopedAppointmentChecks.Run();
    await OwnerContinuityChecks.Run();
    await CareHandoverObservationChecks.Run();
    await NursingShiftCsiChecks.Run();
    await EmergencyReadChecks.Run();
    await OversightReportChecks.Run();
    await MaintenanceDeviceChecks.Run();
    await TransitionDrillChecks.Run();
    Console.WriteLine("All 8 authority hierarchy smoke suites passed.");
    return;
}

// Chạy riêng mô hình phân công đọc ảnh với các bổ nhiệm tổng hợp.
if (args is ["--clinical-assignment"])
{
    ClinicalAssignmentChecks.Run();
    return;
}

// Chạy riêng kiểm thử phát hành DICOM trên LocalDB với migration được chỉ định.
if (args is ["--dicom-release-sql", var migrationDirectory])
{
    await DicomReleaseSqlChecks.Run(Path.GetFullPath(migrationDirectory));
    return;
}

if (args is ["--rate-limit-sql", var rateLimitMigrationDirectory])
{
    await RateLimitSummaryChecks.RunSql(Path.GetFullPath(rateLimitMigrationDirectory));
    return;
}

if (args is ["--verify-role-seed", var repoRoot])
{
    await RoleSeedChecks.Run(repoRoot);
    return;
}

var originalOut = Console.Out;
using var recorder = new SmokeTestLogRecorder(originalOut);
Console.SetOut(recorder);
try
{
    if (args.Contains("--sql-integration"))
    {
        await AuthenticatorSqlChecks.Run();
        await OperationsSqlChecks.Run();
        await DicomReleaseSqlChecks.RunWithDeploymentFixture();
    }
    else
    {
        await OperationsChecks.Run();
        await CsiConsoleChecks.Run();
        await AuthenticatorChecks.Run();
        await RecoveryChecks.Run();
        await ImagingImportChecks.Run();
        await PatientAssistantChecks.Run();
        int clinical = Array.IndexOf(args, "--clinical-tool");
        if (clinical >= 0)
        {
            if (clinical + 1 >= args.Length) throw new ArgumentException("--clinical-tool requires the executable path.");
            await ClinicalChecks.Run(Path.GetFullPath(args[clinical + 1]));
        }
    }
}
finally
{
    Console.SetOut(originalOut);
}
if (!args.Contains("--sql-integration"))
{
    int outIdx = Array.IndexOf(args, "--output");
    string outputDir = outIdx >= 0 && outIdx + 1 < args.Length
        ? args[outIdx + 1]
        : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "test-output", "smoke-tests"));
    string pngPath = SmokeTestImageWriter.WriteReport(recorder.Lines, outputDir);
    Console.WriteLine($"Saved smoke test picture: {pngPath}");
}
// Dong ho gia lap cho phep tua thoi gian de kiem thu het han OTP va khoa tai khoan
sealed class MutableClock : TimeProvider
{
    public DateTimeOffset Now = DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow() => Now;
}
// Kho tai khoan gia trong bo nho dung cho SmokeTests
sealed class MemoryRepository:IUserRepository
{
    public const string AdminPassword="Network!123456";
    public readonly Dictionary<int,User> Users=new();public int Audits;public bool ThrowReads;
    public MemoryRepository(){var h=PasswordHasher.Create(AdminPassword);Users[99]=new(99,"BV-A999","Test Administrator","admin@hospitalX.vn","CNTT","Doctor","0912345678",true,DateTime.Now,null,h.Salt,h.Hash,true,"APPROVED","Doctor");}
    public Task<bool> ExistsAsync(string id,string email)=>Task.FromResult(Users.Values.Any(x=>x.StaffId==id||x.Email==email));
    public Task AddAsync(Registration r,string salt,string hash){if(Users.Values.Any(x=>x.StaffId==r.StaffId||x.Email==r.Email))throw new DuplicateUserException();Users[1]=new(1,r.StaffId,r.FullName,r.Email,r.Department,r.RequestedRole,r.Phone,r.Consent,DateTime.Now,null,salt,hash);return Task.CompletedTask;}
    public Task<User?> FindAsync(string id){if(ThrowReads)throw new IOException("Sensitive details");return Task.FromResult(Users.Values.FirstOrDefault(x=>x.ApprovalStatus!="DELETED" && (x.StaffId==id||x.Email==id)));}
    public Task<DateTime> UpdateLastLoginAsync(int id){Users[id]=Users[id] with {LastLogin=DateTime.Now};return Task.FromResult(Users[id].LastLogin!.Value);}
    public Task<IReadOnlyList<User>> GetAccountsAsync() => Task.FromResult<IReadOnlyList<User>>(Users.Values.Where(u => u.ApprovalStatus != "DELETED").ToArray());
    public Task<IReadOnlyList<User>> GetPendingUsersAsync()=>Task.FromResult<IReadOnlyList<User>>(Users.Values.Where(x=>!x.IsAdmin&&x.ApprovalStatus=="PENDING").ToArray());
    public Task<bool> DecideRequestAsync(int id,int admin,string decision,string? role){if(!Users[admin].IsAdmin||!Users.TryGetValue(id,out var u)||u.IsAdmin||u.ApprovalStatus!="PENDING"||u.TokenVersion==int.MaxValue||decision=="APPROVED"&&u.RequestedRole!=role)return Task.FromResult(false);Users[id]=u with {ApprovalStatus=decision,ApprovedRole=decision=="APPROVED"?role:null,TokenVersion=u.TokenVersion+1};Audits++;return Task.FromResult(true);}
    public Task<bool> ResetPasswordAsync(int id,string expected,string salt,string hash){if(!Users.TryGetValue(id,out var u)||u.PasswordHash!=expected)return Task.FromResult(false);Users[id]=u with {Salt=salt,PasswordHash=hash,TokenVersion=u.TokenVersion+1};return Task.FromResult(true);}
    public List<SecurityAuditLogEntry> SecurityAudits { get; } = [];
    public List<CsiRecord> CsiStore { get; } = [];

    private Task<bool> ChangeUser(string target, string actor, string action, string? room = null)
    {
        var user = Users.Values.FirstOrDefault(u => string.Equals(u.StaffId, target, StringComparison.OrdinalIgnoreCase));
        if (user is null || user.TokenVersion == int.MaxValue) return Task.FromResult(false);
        if (action == "SUSPEND_USER" && (user.IsAdmin || user.ApprovalStatus != "APPROVED" ||
                string.Equals(target, actor, StringComparison.OrdinalIgnoreCase)) ||
            action == "UNSUSPEND_USER" && (user.IsAdmin || user.ApprovalStatus != "SUSPENDED") ||
            action == "ASSIGN_ROOM" && (user.IsAdmin || user.ApprovalStatus != "APPROVED" || user.ApprovedRole != "Nurse"))
            return Task.FromResult(false);
        Users[user.UserId] = user with
        {
            TokenVersion = user.TokenVersion + 1,
            ApprovalStatus = action == "SUSPEND_USER" ? "SUSPENDED" : action == "UNSUSPEND_USER" ? "APPROVED" : user.ApprovalStatus,
            ManagedRoom = action == "ASSIGN_ROOM" ? room!.Trim() : user.ManagedRoom
        };
        SecurityAudits.Add(new(SecurityAudits.Count + 1, actor, target, null, action, "SUCCESS", DateTime.UtcNow));
        return Task.FromResult(true);
    }
    public Task<bool> RevokeSessionsAsync(string targetStaffId, string actorStaffId) =>
        ChangeUser(targetStaffId, actorStaffId, "REVOKE_SESSIONS");
    public Task<bool> SuspendUserAsync(string targetStaffId, string actorStaffId) =>
        ChangeUser(targetStaffId, actorStaffId, "SUSPEND_USER");
    public Task<bool> UnsuspendUserAsync(string targetStaffId, string actorStaffId) =>
        ChangeUser(targetStaffId, actorStaffId, "UNSUSPEND_USER");
    public Task<bool> AssignNurseRoomAsync(string nurseStaffId, string roomNumber, string actorStaffId) =>
        ChangeUser(nurseStaffId, actorStaffId, "ASSIGN_ROOM", roomNumber);
    public Task AddCsiRecordAsync(string roomNumber, string fhirJson)
    {
        CsiStore.Add(new(CsiStore.Count + 1, roomNumber, fhirJson, DateTime.UtcNow));
        return Task.CompletedTask;
    }
    public Task<IReadOnlyList<CsiRecord>> GetCsiRecordsByRoomAsync(string roomNumber, int limit) =>
        Task.FromResult<IReadOnlyList<CsiRecord>>(CsiStore.Where(c => c.RoomNumber == roomNumber)
            .OrderByDescending(c => c.RecordedAt).ThenByDescending(c => c.Id).Take(Math.Clamp(limit, 1, 100)).ToArray());
}
