// Thu giao dich SQL cho tai khoan, CSI va nhat ky.
// Co tinh lam hong buoc ghi nhat ky de kiem tra du lieu khong bi luu mot nua.
using HospitalApi;
using HospitalUsers.Models;
using Microsoft.Data.SqlClient;

// Chi chay tren database thu co ten HospitalMfaTest_. Khong dung database benh vien.
internal static class OperationsSqlChecks
{
    // Tao du lieu thu va kiem tra phan quyen room, idempotency CSI, rollback khi DENY INSERT audit log
    public static async Task Run()
    {
        string appConnection = Environment.GetEnvironmentVariable("HOSPITAL_TEST_DB_CONNECTION") ?? throw new InvalidOperationException("Missing test connection");
        string adminConnection = Environment.GetEnvironmentVariable("HOSPITAL_TEST_ADMIN_CONNECTION") ?? throw new InvalidOperationException("Missing test admin connection");
        var appConfig = new SqlConnectionStringBuilder(appConnection);
        var adminConfig = new SqlConnectionStringBuilder(adminConnection);
        if (!appConfig.InitialCatalog.StartsWith("HospitalMfaTest_", StringComparison.Ordinal) || appConfig.InitialCatalog != adminConfig.InitialCatalog || appConfig.DataSource != adminConfig.DataSource)
            throw new InvalidOperationException("Matching disposable SQL databases required");
        async Task<object?> Sql(string text)
        {
            await using var connection = new SqlConnection(adminConnection); await connection.OpenAsync();
            using var command = new SqlCommand(text, connection); return await command.ExecuteScalarAsync();
        }
        int count = 0;
        void Check(bool ok, string label) { if (!ok) throw new Exception("SQL FAIL: " + label); count++; Console.WriteLine("PASS: " + label); }
        await Sql("""
            INSERT dbo.Users(TenDangNhap,HoTen,MatKhauBam,Salt,IsAdmin,ApprovalStatus,ApprovedRole)
            VALUES('BV-O999',N'Test admin','unused','unused',1,'APPROVED','Doctor'),
                  ('BV-O001',N'Test nurse','unused','unused',0,'APPROVED','Nurse');
            """);
        var repo = new SqlOperationsRepository(() => appConnection);
        Check(!await repo.ChangeAccount("BV-O001", "BV-O999", "suspend", null), "SQL rejects non-admin actor");
        Check(await repo.ChangeAccount("BV-O999", "BV-O001", "assign-room", "R1"), "SQL room assignment succeeds");
        var upload = new CsiUpload(1, "test-device", "test-session", 1, "R1", DateTimeOffset.UtcNow, "1,2,3");
        var parallel = await Task.WhenAll(repo.Ingest(upload), repo.Ingest(upload));
        Check(parallel.Count(x => x == IngestResult.Created) == 1 && parallel.Count(x => x == IngestResult.Duplicate) == 1, "SQL concurrent retries insert once");
        Check(await repo.Ingest(upload with { Data = "different" }) == IngestResult.Conflict, "SQL conflicting retry rejected");
        Check((await repo.ReadRoom("BV-O001", "R1", 20))?.Count == 1 && await repo.ReadRoom("BV-O001", "R2", 20) is null, "SQL independently enforces nurse room");
        int version = Convert.ToInt32(await Sql("SELECT TokenVersion FROM dbo.Users WHERE TenDangNhap='BV-O001'"));
        // Co tinh chan ghi nhat ky: du lieu va quyen phai giu nguyen khi giao dich that bai.
        await Sql("DENY INSERT ON dbo.SecurityAuditLogs TO hospital_app;");
        try
        {
            bool failedIngest = false, failedChange = false;
            try { await repo.Ingest(upload with { Sequence = 2 }); } catch (SqlException) { failedIngest = true; }
            try { await repo.ChangeAccount("BV-O999", "BV-O001", "suspend", null); } catch (SqlException) { failedChange = true; }
            Check(failedIngest && Convert.ToInt32(await Sql("SELECT COUNT(*) FROM dbo.CsiRecords WHERE DeviceId='test-device' AND Sequence=2")) == 0, "SQL audit failure rolls back CSI insert");
            Check(failedChange && Convert.ToInt32(await Sql("SELECT TokenVersion FROM dbo.Users WHERE TenDangNhap='BV-O001' AND ApprovalStatus='APPROVED'")) == version, "SQL audit failure rolls back account change");
        }
        finally { await Sql("REVOKE INSERT ON dbo.SecurityAuditLogs TO hospital_app; GRANT INSERT ON dbo.SecurityAuditLogs TO hospital_app;"); }
        Check(await repo.ChangeAccount("BV-O999", "BV-O001", "suspend", null), "SQL suspension succeeds with audit");
        Check(await repo.ReadRoom("BV-O001", "R1", 20) is null, "SQL denies suspended reader");
        Check(await repo.ChangeAccount("BV-O999", "BV-O001", "unsuspend", null), "SQL restore succeeds");
        var accounts = new HospitalUsers.Data.UserRepository(() => appConnection);
        var actor = (await accounts.FindAsync("BV-O999"))!;
        var target = (await accounts.FindAsync("BV-O001"))!;
        var scopedRepo = (IScopedAccountRepository)repo;
        var appointment = Guid.NewGuid();
        Check(await scopedRepo.ChangeScopedAccount(actor, target, "delete", appointment), "Scoped SQL deletion succeeds");
        Check(await accounts.ExistsAsync(target.StaffId, target.Email), "Deleted identity remains reserved");
        Check(await accounts.FindAsync("BV-O001") is null && (await accounts.GetAccountsAsync()).All(u => u.StaffId != "BV-O001"),
            "Fresh repository excludes deleted accounts from login and management");
        Check(!await scopedRepo.ChangeScopedAccount(actor, target, "delete", appointment), "SQL rejects repeated deletion");
        Console.WriteLine($"{count} SQL account/CSI checks passed.");
    }
}
