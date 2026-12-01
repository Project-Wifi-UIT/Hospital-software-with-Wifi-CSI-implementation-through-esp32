using System.Text.RegularExpressions;
using HospitalApi;
using Microsoft.Data.SqlClient;

internal static class DicomReleaseSqlChecks
{
    /// <summary>Tạo cơ sở dữ liệu LocalDB dùng một lần để kiểm tra giao dịch phát hành DICOM.</summary>
    /// <param name="migrationDirectory">Thư mục chứa migration 006 và 007 của mã đang kiểm thử.</param>
    public static async Task Run(string migrationDirectory)
    {
        const string localMaster = @"Data Source=(localdb)\MSSQLLocalDB;Initial Catalog=master;Integrated Security=true;Trust Server Certificate=true;Pooling=false";
        var database = "HospitalDicomTest_" + Guid.NewGuid().ToString("N");
        var testConnection = new SqlConnectionStringBuilder(localMaster) { InitialCatalog = database }.ConnectionString;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var token = timeout.Token;

        await Execute(localMaster, $"CREATE DATABASE [{database}]", token);
        try
        {
            await Execute(testConnection, "CREATE USER hospital_app WITHOUT LOGIN", token);
            await ApplyMigration(testConnection, migrationDirectory, "006-hospital-workflow.sql", token);
            await ApplyMigration(testConnection, migrationDirectory, "007-dicom-release-audit.sql", token);
            await ApplyMigration(testConnection, migrationDirectory, "007-dicom-release-audit.sql", token);
            await VerifyEvents(testConnection, testConnection, false, token);
        }
        finally
        {
            await Execute(localMaster, $"DROP DATABASE [{database}]", CancellationToken.None);
        }
    }

    /// <summary>Kiểm tra bằng đúng hai tài khoản của cơ sở dữ liệu tạm trong gói triển khai.</summary>
    public static async Task RunWithDeploymentFixture()
    {
        var app = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("HOSPITAL_TEST_DB_CONNECTION")
            ?? throw new InvalidOperationException("Missing disposable app connection"));
        var owner = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("HOSPITAL_TEST_ADMIN_CONNECTION")
            ?? throw new InvalidOperationException("Missing disposable owner connection"));
        if (!app.InitialCatalog.StartsWith("HospitalMfaTest_", StringComparison.Ordinal) ||
            app.InitialCatalog != owner.InitialCatalog || app.DataSource != owner.DataSource ||
            app.UserID != "hospital_app" || app.IntegratedSecurity || app.UserID == owner.UserID)
            throw new InvalidOperationException("Matching disposable SQL databases and separate app/owner accounts required");

        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await VerifyEvents(owner.ConnectionString, app.ConnectionString, true, timeout.Token);
    }

    /// <summary>Kiểm tra thứ tự giao dịch, dữ liệu audit và quyền của tài khoản ứng dụng.</summary>
    /// <param name="connection">Kết nối chủ cơ sở dữ liệu, chỉ dùng để kiểm tra và gây lỗi thử.</param>
    /// <param name="appConnection">Kết nối mà kho workflow sử dụng.</param>
    /// <param name="restricted">Kết nối workflow dùng tài khoản hospital_app của gói triển khai.</param>
    /// <param name="token">Tín hiệu hủy của đợt kiểm thử.</param>
    private static async Task VerifyEvents(string connection, string appConnection, bool restricted, CancellationToken token)
    {
        IWorkflowStore store = new SqlWorkflowStore(() => appConnection);
        var scope = Guid.NewGuid();
        var record = Guid.NewGuid();
        const string uid = "1.2.826.0.1.3680043.10.911.1";
        const string staff = "BV-D900";
        string key = ClinicalAccess.StateKey(scope);

        // Biểu diễn quyền bằng cùng hàng trạng thái mà các thao tác cấp và thu hồi sử dụng.
        Task SetGrant(bool allowed) => store.ChangeAsync<ClinicalPatientState, bool>(key, existing =>
        {
            var state = existing ?? ClinicalPatientState.Empty();
            if (allowed)
                state.Grants[staff] = new(DateTimeOffset.UtcNow.AddHours(1), false, false, false, true, false, false);
            else
                state.Grants.Remove(staff);
            return (state, true);
        }, token);

        Task<DicomReleaseDecision> Decide(ClinicalPatientState? state) =>
            Task.FromResult(state?.Grants.ContainsKey(staff) == true ? DicomReleaseDecision.Released : DicomReleaseDecision.Denied);

        await SetGrant(true);
        var lockEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseLock = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = store.DecideDicomReleaseAsync(23, scope, record, uid, async state =>
        {
            lockEntered.SetResult();
            await releaseLock.Task.WaitAsync(token);
            return await Decide(state);
        }, token);
        try
        {
            await lockEntered.Task.WaitAsync(token);
            bool readerHoldsPatientLock = false;
            try
            {
                await Execute(connection, $"""
                    SET LOCK_TIMEOUT 250;
                    UPDATE dbo.HospitalWorkflowState
                    SET StateJson=StateJson WHERE StateKey=N'{key}';
                    """, token);
            }
            catch (SqlException exception) when (exception.Number == 1222) { readerHoldsPatientLock = true; }
            Check(readerHoldsPatientLock, "SQL revocation cannot update the patient row during the release decision");
            releaseLock.SetResult();
            Check(await release == DicomReleaseDecision.Released, "SQL release decided first commits authorization");
        }
        finally
        {
            // Giải phóng callback kể cả khi một kiểm tra thất bại.
            releaseLock.TrySetResult();
            await release;
        }
        await SetGrant(false);
        Check(await store.DecideDicomReleaseAsync(23, scope, record, uid, Decide, token) == DicomReleaseDecision.Denied,
            "SQL revocation decided first denies the next release");
        Check(await store.DecideDicomReleaseAsync(23, scope, record, uid,
            _ => Task.FromResult(DicomReleaseDecision.InvalidSession), token) == DicomReleaseDecision.InvalidSession,
            "SQL invalid session has its own decision");
        Check(Convert.ToInt32(await Execute(connection, $"""
            SELECT COUNT(*) FROM dbo.DicomReleaseAudit
            WHERE AccountId=23 AND PatientScope='{scope:D}' AND StudyRecordId='{record:D}'
                AND InstanceUid=N'{uid}' AND Operation=N'DicomRelease' AND Outcome IN (N'Released', N'Denied')
            """, token)) == 2, "SQL retains distinct attributable release and denial events");
        Check(Convert.ToInt32(await Execute(connection, "SELECT COUNT(*) FROM dbo.DicomReleaseAudit", token)) == 2,
            "SQL writes no event for an invalid session");
        Check(Convert.ToInt32(await Execute(connection, """
            EXECUTE AS USER = 'hospital_app';
            SELECT CASE WHEN HAS_PERMS_BY_NAME('dbo.DicomReleaseAudit','OBJECT','INSERT')=1
              AND HAS_PERMS_BY_NAME('dbo.DicomReleaseAudit','OBJECT','SELECT')=0
              AND HAS_PERMS_BY_NAME('dbo.DicomReleaseAudit','OBJECT','UPDATE')=0
              AND HAS_PERMS_BY_NAME('dbo.DicomReleaseAudit','OBJECT','DELETE')=0 THEN 1 ELSE 0 END;
            REVERT;
            """, token)) == 1, "SQL application has append-only audit permissions");

        await SetGrant(true);
        bool writeFailed = false;
        if (restricted)
        {
            await Execute(connection, "DENY INSERT ON dbo.DicomReleaseAudit TO hospital_app", token);
            try { await store.DecideDicomReleaseAsync(23, scope, record, uid, Decide, token); }
            catch (SqlException exception) when (exception.Number == 229) { writeFailed = true; }
            finally
            {
                await Execute(connection, """
                    REVOKE INSERT ON dbo.DicomReleaseAudit TO hospital_app;
                    GRANT INSERT ON dbo.DicomReleaseAudit TO hospital_app;
                    """, CancellationToken.None);
            }
            Check(writeFailed && Convert.ToInt32(await Execute(connection, "SELECT COUNT(*) FROM dbo.DicomReleaseAudit", token)) == 2,
                "SQL denied INSERT rolls back and withholds the release decision");
        }
        else
        {
            // LocalDB dùng Windows login. Chạy DML thử trong vai trò database hospital_app.
            string writeAsApp = $"""
                EXECUTE AS USER = 'hospital_app';
                BEGIN TRANSACTION;
                INSERT dbo.DicomReleaseAudit(AccountId,PatientScope,StudyRecordId,InstanceUid,Operation,Outcome,AtUtc)
                VALUES(23,'{scope:D}','{record:D}','{uid}','DicomRelease','Released',SYSUTCDATETIME());
                ROLLBACK;
                REVERT;
                SELECT 1;
                """;
            Check(Convert.ToInt32(await Execute(connection, writeAsApp, token)) == 1,
                "LocalDB hospital_app can append an audit row");
            await Execute(connection, "DENY INSERT ON dbo.DicomReleaseAudit TO hospital_app", token);
            bool permissionDenied = false;
            try { await Execute(connection, writeAsApp, token); }
            catch (SqlException exception) when (exception.Number == 229) { permissionDenied = true; }
            Check(permissionDenied, "LocalDB hospital_app cannot append after DENY INSERT");

            // Mô phỏng thiếu migration cho SqlWorkflowStore trên kết nối của chủ cơ sở dữ liệu.
            await Execute(connection, "DROP TABLE dbo.DicomReleaseAudit", token);
            try { await store.DecideDicomReleaseAsync(23, scope, record, uid, Decide, token); }
            catch (SqlException exception) when (exception.Number == 208) { writeFailed = true; }
            Check(writeFailed, "SQL cannot authorize delivery when audit storage is missing");
        }
        await SetGrant(false);
        Check(await store.ReadAsync<ClinicalPatientState>(key, token) is { } state && !state.Grants.ContainsKey(staff),
            "SQL releases the patient lock after audit write failure");
    }

    /// <summary>Chạy migration trong cơ sở dữ liệu thử đã được chỉ định bằng kết nối.</summary>
    /// <param name="connection">Kết nối đến cơ sở dữ liệu dùng một lần.</param>
    /// <param name="directory">Đường dẫn chứa các migration gốc.</param>
    /// <param name="file">Tên migration cần chạy.</param>
    /// <param name="token">Tín hiệu hủy cho thao tác SQL.</param>
    private static async Task ApplyMigration(string connection, string directory, string file, CancellationToken token)
    {
        string sql = await File.ReadAllTextAsync(Path.Combine(directory, file), token);
        sql = Regex.Replace(sql, @"(?im)^USE\s+\[QuanLyNguoiDung\];\s*$", "");
        foreach (string batch in Regex.Split(sql, @"(?im)^\s*GO\s*$"))
            if (!string.IsNullOrWhiteSpace(batch))
                await Execute(connection, batch, token);
    }

    /// <summary>Thực thi một batch trên kết nối mới, giới hạn trong cơ sở dữ liệu thử.</summary>
    /// <param name="connection">Chuỗi kết nối LocalDB do đợt kiểm thử tạo.</param>
    /// <param name="sql">Câu lệnh hoặc batch cần chạy.</param>
    /// <param name="token">Tín hiệu hủy cho thao tác SQL.</param>
    private static async Task<object?> Execute(string connection, string sql, CancellationToken token)
    {
        await using var db = new SqlConnection(connection);
        await db.OpenAsync(token);
        using var command = new SqlCommand(sql, db);
        return await command.ExecuteScalarAsync(token);
    }

    /// <summary>Dừng đợt kiểm thử tại điều kiện đầu tiên sai.</summary>
    /// <param name="passed">Kết quả điều kiện cần xác nhận.</param>
    /// <param name="label">Tên điều kiện dùng trong log.</param>
    private static void Check(bool passed, string label)
    {
        if (!passed) throw new InvalidOperationException("SQL FAIL: " + label);
        Console.WriteLine("PASS: " + label);
    }
}
