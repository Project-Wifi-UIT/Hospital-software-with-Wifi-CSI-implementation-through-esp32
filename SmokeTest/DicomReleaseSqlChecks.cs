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
            await ApplyMigration(testConnection, migrationDirectory, "009-authority-audit.sql", token);
            await ApplyMigration(testConnection, migrationDirectory, "009-authority-audit.sql", token);
            await VerifyAuthorityLock(testConnection, testConnection, token);
            await VerifyAuthorityAudit(testConnection, testConnection, false, token);
            await VerifyScopedAccountAudit(testConnection, migrationDirectory, token);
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
        await VerifyAuthorityLock(owner.ConnectionString, app.ConnectionString, timeout.Token);
        await VerifyAuthorityAudit(owner.ConnectionString, app.ConnectionString, true, timeout.Token);
        await VerifyDeploymentScopedAccountAudit(owner.ConnectionString, app.ConnectionString, timeout.Token);
        await VerifyEvents(owner.ConnectionString, app.ConnectionString, true, timeout.Token);
    }

    private sealed record GrantStatus(string Value);

    /// <summary>Kiểm tra bảng kiểm toán thẩm quyền chỉ cho phép thêm mới và đọc lại qua chỉ mục workflow.</summary>
    private static async Task VerifyAuthorityAudit(string ownerConnection, string appConnection, bool restricted, CancellationToken token)
    {
        IWorkflowStore store = new SqlWorkflowStore(() => appConnection);
        var appointment = Guid.NewGuid();
        var at = DateTimeOffset.UtcNow;
        var entry = new AuthorityAuditEvent("EmergencyAccess", "emergency-activate", 7, "BV-D007", appointment,
            "P1", "Imaging", "Allowed", """{"durationMinutes":15}""", at);
        await store.RecordAuthorityAuditAsync(entry, token);
        var indexed = await store.ReadAuthorityAuditAsync(token);
        Check(indexed.Any(item => item.AppointmentId == appointment && item.Action == "emergency-activate"),
            "SQL authority audit persists entry and records index");
        Check(Convert.ToInt32(await Execute(ownerConnection, $"""
            SELECT COUNT(*) FROM dbo.AuthorityAudit WHERE AppointmentId='{appointment:D}' AND Action='emergency-activate'
            """, token)) == 1, "SQL dbo.AuthorityAudit stores the immutable event");
        Check(Convert.ToInt32(await Execute(ownerConnection, """
            EXECUTE AS USER = 'hospital_app';
            SELECT CASE WHEN HAS_PERMS_BY_NAME('dbo.AuthorityAudit','OBJECT','INSERT')=1
              AND HAS_PERMS_BY_NAME('dbo.AuthorityAudit','OBJECT','SELECT')=0
              AND HAS_PERMS_BY_NAME('dbo.AuthorityAudit','OBJECT','UPDATE')=0
              AND HAS_PERMS_BY_NAME('dbo.AuthorityAudit','OBJECT','DELETE')=0 THEN 1 ELSE 0 END;
            REVERT;
            """, token)) == 1, "SQL application has append-only AuthorityAudit permissions");

        await Execute(ownerConnection, "DENY INSERT ON dbo.AuthorityAudit TO hospital_app", token);
        bool blocked = false;
        try
        {
            if (restricted)
                await store.RecordAuthorityAuditAsync(entry with { Action = "blocked-check" }, token);
            else
                await Execute(ownerConnection, """
                    EXECUTE AS USER = 'hospital_app';
                    INSERT dbo.AuthorityAudit(Category,Action,ActorAccountId,ActorStaffId,AppointmentId,TargetRef,Scope,Outcome,DetailsJson,AtUtc)
                    VALUES('EmergencyAccess','blocked-check',7,'BV-D007',NULL,'P1','Imaging','Denied','{}',SYSUTCDATETIME());
                    REVERT;
                    """, token);
        }
        catch (SqlException exception) when (exception.Number == 229) { blocked = true; }
        finally
        {
            await Execute(ownerConnection, """
                REVOKE INSERT ON dbo.AuthorityAudit TO hospital_app;
                GRANT INSERT ON dbo.AuthorityAudit TO hospital_app;
                """, CancellationToken.None);
        }
        Check(blocked, "SQL denies AuthorityAudit insert when INSERT permission is revoked");

        var key = "test/emergency/" + Guid.NewGuid().ToString("N");
        Task<bool> Change(string value, string action) =>
            store.ChangeAndAuditAsync<GrantStatus, bool>(key,
                previous => Task.FromResult<(GrantStatus?, bool, AuthorityAuditEvent?)>((new(value), true, entry with { Action = action })), token);
        await Change("active", "emergency-transaction-test");
        await Execute(ownerConnection, """
            ALTER TABLE dbo.AuthorityAudit ADD CONSTRAINT CK_Test_RejectAudit CHECK (Action <> 'reject-transaction-test')
            """, token);
        try
        {
            try
            {
                await Change("revoked", "reject-transaction-test");
                throw new Exception("Expected simulated SQL audit failure.");
            }
            catch (SqlException exception) when (exception.Number == 547) { }
        }
        finally
        {
            await Execute(ownerConnection, "ALTER TABLE dbo.AuthorityAudit DROP CONSTRAINT CK_Test_RejectAudit", CancellationToken.None);
        }
        var reopened = new SqlWorkflowStore(() => appConnection);
        var savedEvents = await reopened.ReadAuthorityAuditAsync(token);
        Check((await reopened.ReadAsync<GrantStatus>(key, token))?.Value == "active" &&
              savedEvents.Count(e => e.AppointmentId == appointment && e.Action == "emergency-transaction-test") == 1 &&
              savedEvents.All(e => e.Action != "reject-transaction-test"),
            "SQL commits the workflow change and audit together and rolls both back on audit failure");
    }

    /// <summary>Kiểm tra giao dịch tài khoản và nhật ký bổ nhiệm trên schema triển khai đầy đủ.</summary>
    private static async Task VerifyDeploymentScopedAccountAudit(string ownerConnection, string appConnection, CancellationToken token)
    {
        await Execute(ownerConnection, """
            INSERT dbo.Users(TenDangNhap,HoTen,MatKhauBam,Salt,IsAdmin,ApprovalStatus,ApprovedRole)
            VALUES('BV-S901',N'Scoped Deploy Admin','unused','unused',0,'APPROVED','Doctor'),
                  ('BV-S902',N'Scoped Deploy Target','unused','unused',0,'APPROVED','Doctor');
            """, token);
        int actorId = Convert.ToInt32(await Execute(ownerConnection, "SELECT UserId FROM dbo.Users WHERE TenDangNhap='BV-S901'", token));
        int targetId = Convert.ToInt32(await Execute(ownerConnection, "SELECT UserId FROM dbo.Users WHERE TenDangNhap='BV-S902'", token));
        var baseUser = new MemoryRepository().Users[99];
        var actor = baseUser with { UserId = actorId, StaffId = "BV-S901", IsAdmin = false };
        var target = baseUser with { UserId = targetId, StaffId = "BV-S902", IsAdmin = false };
        var appointment = Guid.NewGuid();
        IScopedAccountRepository repo = new SqlOperationsRepository(() => appConnection);
        Check(await repo.ChangeScopedAccount(actor, target, "suspend", appointment),
            "Deployment SQL scoped actor suspends target with audit appointment");
        Check(Convert.ToInt32(await Execute(ownerConnection, $"""
            SELECT COUNT(*) FROM dbo.SecurityAuditLogs WHERE Actor='BV-S901' AND Target='BV-S902'
                AND AppointmentId='{appointment:D}' AND Action='suspend'
            """, token)) == 1, "Deployment SQL records AppointmentId in SecurityAuditLogs");
        Check(await repo.ChangeScopedAccount(actor, target with { ApprovalStatus = "SUSPENDED", TokenVersion = 2 }, "unsuspend", appointment),
            "Deployment SQL restores target with new TokenVersion");
    }

    /// <summary>Kiểm tra hai kết nối độc lập nhận khóa theo thứ tự, kể cả khi callback lỗi.</summary>
    /// <param name="ownerConnection">Kết nối dùng để quan sát khóa qua APPLOCK_TEST.</param>
    /// <param name="appConnection">Kết nối mà hai kho workflow độc lập sử dụng.</param>
    /// <param name="token">Tín hiệu hủy của lượt kiểm thử.</param>
    private static async Task VerifyAuthorityLock(string ownerConnection, string appConnection, CancellationToken token)
    {
        IWorkflowStore first = new SqlWorkflowStore(() => appConnection);
        IWorkflowStore second = new SqlWorkflowStore(() => appConnection);
        foreach (bool fails in new[] { false, true })
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var failure = new InvalidOperationException("Simulated callback exception");
            var holder = first.SerializeAuthorityAsync(async () =>
            {
                entered.SetResult();
                await release.Task.WaitAsync(token);
                if (fails) throw failure;
                return 1;
            }, token);
            await entered.Task.WaitAsync(token);
            var contender = second.SerializeAuthorityAsync(() => Task.FromResult(2), token);
            try
            {
                const string lockTest = "SELECT APPLOCK_TEST('public','HospitalApi.ScopedAuthority.v1','Exclusive','Session')";
                Check(Convert.ToInt32(await Execute(ownerConnection, lockTest, token)) == 0,
                    "SQL authority lock is exclusive across connections");
                bool blocked = false;
                try { await contender.WaitAsync(TimeSpan.FromMilliseconds(250), token); }
                catch (TimeoutException) { blocked = true; }
                Check(blocked, "Second SqlWorkflowStore waits for the active authority decision");
            }
            finally { release.TrySetResult(); }
            bool failedAsExpected = false;
            int firstResult = 0;
            try { firstResult = await holder; }
            catch (InvalidOperationException ex) when (ReferenceEquals(ex, failure)) { failedAsExpected = true; }
            Check((fails ? failedAsExpected : firstResult == 1) && await contender == 2,
                fails ? "SQL releases the authority lock after a callback exception" : "Second SQL authority action runs after first completes");
        }
    }

    /// <summary>Kiểm tra migration và giao dịch tài khoản bằng bảng tổng hợp dùng một lần.</summary>
    /// <param name="connection">Kết nối LocalDB đến cơ sở dữ liệu vừa tạo.</param>
    /// <param name="migrationDirectory">Thư mục chứa migration 008 của bản đang kiểm thử.</param>
    /// <param name="token">Tín hiệu hủy của lượt kiểm thử.</param>
    private static async Task VerifyScopedAccountAudit(string connection, string migrationDirectory, CancellationToken token)
    {
        await Execute(connection, """
            CREATE TABLE dbo.Users (UserId int PRIMARY KEY, TenDangNhap nvarchar(20) NOT NULL,
                IsAdmin bit NOT NULL DEFAULT 0, ApprovalStatus varchar(16) NOT NULL, TokenVersion int NOT NULL);
            CREATE TABLE dbo.SecurityAuditLogs (Id bigint IDENTITY PRIMARY KEY,
                Actor nvarchar(60) NOT NULL, Target nvarchar(50) NOT NULL, Action varchar(40) NOT NULL,
                CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());
            GRANT INSERT ON dbo.SecurityAuditLogs TO hospital_app;
            INSERT dbo.Users VALUES(99,'BV-A999',1,'APPROVED',1),(2,'BV-D002',0,'APPROVED',1);
            """, token);
        await ApplyMigration(connection, migrationDirectory, "008-scoped-account-audit.sql", token);
        await ApplyMigration(connection, migrationDirectory, "008-scoped-account-audit.sql", token);
        var user = new MemoryRepository().Users[99];
        var actor = user with { IsAdmin = false };
        var target = user with { UserId = 2, StaffId = "BV-D002", IsAdmin = false };
        var appointment = Guid.NewGuid();
        IScopedAccountRepository repository = new SqlOperationsRepository(() => connection);
        Check(await repository.ChangeScopedAccount(actor, target, "suspend", appointment),
            "SQL appointment-authorized actor without IsAdmin suspends target");
        target = target with { ApprovalStatus = "SUSPENDED", TokenVersion = 2 };
        Check(await repository.ChangeScopedAccount(actor, target, "unsuspend", appointment),
            "SQL restores account with a new TokenVersion");
        target = target with { ApprovalStatus = "APPROVED", TokenVersion = 3 };
        Check(await repository.ChangeScopedAccount(actor, target, "revoke-sessions", appointment),
            "SQL revokes sessions with a new TokenVersion");
        var verifier = user with { UserId = 2, StaffId = "BV-D002", IsAdmin = false, TokenVersion = 4 };
        var outgoingOwner = user with { UserId = 99, StaffId = "BV-A999", IsAdmin = true, TokenVersion = 1 };
        Check(await repository.RevokePrivilegedSessions(verifier, outgoingOwner, "owner-transfer-revoke-sessions", appointment),
            "SQL revokes former Owner privileged sessions and audits transfer");
        Check(Convert.ToInt32(await Execute(connection, "SELECT TokenVersion FROM dbo.Users WHERE UserId=99", token)) == 2,
            "SQL increments former Owner TokenVersion");
        Check(Convert.ToInt32(await Execute(connection, $"""
            SELECT COUNT(*) FROM dbo.SecurityAuditLogs WHERE Actor='BV-A999' AND Target='BV-D002'
                AND AppointmentId='{appointment:D}' AND Action IN ('suspend','unsuspend','revoke-sessions');
            """, token)) == 3, "SQL audit binds all account decisions to the selected appointment");
        var accountActivity = await repository.ReadOwnAccountActivity(actor, appointment, null, token);
        Check(accountActivity.Select(log => log.Action).SequenceEqual(new[] { "revoke-sessions", "unsuspend", "suspend" }) &&
            (await repository.ReadOwnAccountActivity(actor, Guid.NewGuid(), null, token)).Count == 0 &&
            (await repository.ReadOwnAccountActivity(verifier, appointment, null, token)).Count == 0,
            "SQL account activity preserves order and filters by actor, appointment, and account action");
        var procedureId = await Execute(connection, $"""
            EXECUTE AS USER='hospital_app';
            EXEC dbo.ReadOwnAccountActivity @Actor='BV-A999', @AppointmentId='{appointment:D}', @Id={accountActivity[1].LogId};
            REVERT;
            """, token);
        Check(Convert.ToString(procedureId, System.Globalization.CultureInfo.InvariantCulture) == accountActivity[1].LogId &&
            Convert.ToInt32(await Execute(connection, """
            EXECUTE AS USER='hospital_app';
            SELECT HAS_PERMS_BY_NAME('dbo.SecurityAuditLogs','OBJECT','SELECT');
            REVERT;
            """, token)) == 0, "SQL account activity procedure works without broad audit table read permission");
        Check(Convert.ToInt32(await Execute(connection, "SELECT TokenVersion FROM dbo.Users WHERE UserId=2 AND ApprovalStatus='APPROVED'", token)) == 4,
            "SQL restores the account and invalidates each prior TokenVersion");
        Check(Convert.ToInt32(await Execute(connection, """
            EXECUTE AS USER='hospital_app';
            SELECT HAS_PERMS_BY_NAME('dbo.SecurityAuditLogs','OBJECT','INSERT');
            REVERT;
            """, token)) == 1, "SQL migration retains the application audit INSERT permission");
        Check(!await repository.ChangeScopedAccount(actor with { TokenVersion = 2 }, target, "suspend", appointment),
            "SQL rejects an outdated target TokenVersion");
        await Execute(connection, "ALTER TABLE dbo.SecurityAuditLogs DROP COLUMN AppointmentId", token);
        bool failed = false;
        try { await repository.ChangeScopedAccount(actor with { TokenVersion = 2 }, target with { TokenVersion = 4 }, "suspend", appointment); }
        catch (SqlException exception) when (exception.Number == 207) { failed = true; }
        Check(failed && Convert.ToInt32(await Execute(connection, "SELECT TokenVersion FROM dbo.Users WHERE UserId=2 AND ApprovalStatus='APPROVED'", token)) == 4,
            "SQL rolls back account suspension when appointment audit cannot be written");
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
