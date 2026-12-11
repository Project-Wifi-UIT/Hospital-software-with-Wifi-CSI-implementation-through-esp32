// Kiem thu goi seed 22 vai tro (--verify-role-seed): chay migrations 002-009 va seed-role-accounts.sql 2 lan (idempotent)
// tren LocalDB, xac minh 23 tai khoan, PasswordHasher (PBKDF2-SHA256 600k), Validation, 6 root ScopedAuthority va docs/ROLE-ACCOUNTS.md.
using System.Text.RegularExpressions;
using HospitalApi;
using HospitalUsers.Data;
using HospitalUsers.Security;
using HospitalUsers.Services;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

internal static class RoleSeedChecks
{
    public static async Task Run(string repoRoot)
    {
        repoRoot = Path.GetFullPath(repoRoot);
        string dbDir = Path.Combine(repoRoot, "Database");
        string sqlSeedPath = Path.Combine(dbDir, "seed-role-accounts.sql");
        string configPath = Path.Combine(repoRoot, "Server", "scoped-authority.roles.example.json");
        string docPath = Path.Combine(repoRoot, "docs", "ROLE-ACCOUNTS.md");

        string docText = await File.ReadAllTextAsync(docPath);
        foreach (string roleName in Enum.GetNames<AuthorityRole>())
        {
            if (!docText.Contains(roleName, StringComparison.Ordinal))
                throw new InvalidOperationException($"ROLE-ACCOUNTS.md is missing role '{roleName}'.");
        }

        var docAccounts = Regex.Matches(docText, @"\|\s*\d+\s*\|\s*`(BV-[A-Z0-9]+)`\s*\|\s*`([^`]+)`\s*\|")
            .Select(m => (StaffId: m.Groups[1].Value, Password: m.Groups[2].Value))
            .ToArray();
        if (docAccounts.Length != 23)
            throw new InvalidOperationException($"Expected 23 documented accounts in ROLE-ACCOUNTS.md, found {docAccounts.Length}.");

        const string localMaster = @"Data Source=(localdb)\MSSQLLocalDB;Initial Catalog=master;Integrated Security=true;Trust Server Certificate=true;Pooling=false";
        string database = "HospitalRoleSeedTest_" + Guid.NewGuid().ToString("N");
        string testConnection = new SqlConnectionStringBuilder(localMaster) { InitialCatalog = database }.ConnectionString;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var token = timeout.Token;

        await Execute(localMaster, $"CREATE DATABASE [{database}]", token);
        try
        {
            await Execute(testConnection, """
                CREATE USER hospital_app WITHOUT LOGIN;
                CREATE TABLE dbo.Users (
                    UserId INT IDENTITY PRIMARY KEY,
                    TenDangNhap NVARCHAR(20) NOT NULL UNIQUE,
                    MatKhauBam NVARCHAR(64) NOT NULL,
                    Salt NVARCHAR(32) NOT NULL,
                    HoTen NVARCHAR(50) NOT NULL,
                    Email NVARCHAR(100),
                    NgayTao DATETIME2 NOT NULL DEFAULT SYSDATETIME(),
                    LanDangNhapCuoi DATETIME2
                );
                GRANT SELECT, INSERT ON dbo.Users TO hospital_app;
                GRANT UPDATE ON dbo.Users (LanDangNhapCuoi) TO hospital_app;
                """, token);

            foreach (string migration in new[]
            {
                "002-profile.sql", "003-password-reset.sql", "004-authenticator.sql",
                "005-account-csi.sql", "006-hospital-workflow.sql", "007-dicom-release-audit.sql",
                "008-scoped-account-audit.sql", "009-authority-audit.sql"
            })
            {
                await RunSqlFile(testConnection, Path.Combine(dbDir, migration), token, migration: true);
            }

            async Task ExpectSeedRefused()
            {
                try
                {
                    await RunSqlFile(testConnection, sqlSeedPath, token);
                    throw new InvalidOperationException("Seed accepted a database without a development or staging marker.");
                }
                catch (SqlException ex) when (ex.Number == 51001) { }
                if (Convert.ToInt32(await Execute(testConnection, "SELECT COUNT(*) FROM dbo.Users", token)) != 0)
                    throw new InvalidOperationException("Seed wrote accounts before verifying the database environment.");
            }

            await ExpectSeedRefused();
            await Execute(testConnection, "EXEC sys.sp_addextendedproperty N'HospitalEnvironment', N'Production'", token);
            await ExpectSeedRefused();
            await Execute(testConnection, "EXEC sys.sp_updateextendedproperty N'HospitalEnvironment', N'Development'", token);
            await RunSqlFile(testConnection, sqlSeedPath, token);
            await Execute(testConnection, "EXEC sys.sp_updateextendedproperty N'HospitalEnvironment', N'Staging'", token);
            await RunSqlFile(testConnection, sqlSeedPath, token);

            int totalRows = Convert.ToInt32(await Execute(testConnection, "SELECT COUNT(*) FROM dbo.Users WHERE TenDangNhap LIKE N'BV-%'", token));
            if (totalRows != 23)
                throw new InvalidOperationException($"Expected 23 idempotent seeded accounts in dbo.Users, found {totalRows}.");

            IUserRepository repo = new UserRepository(() => testConnection);
            foreach (var (staffId, password) in docAccounts)
            {
                var user = await repo.FindAsync(staffId)
                    ?? throw new InvalidOperationException($"Missing seeded user {staffId} in dbo.Users.");
                if (!Validation.IsStaffId(user.StaffId))
                    throw new InvalidOperationException($"Invalid StaffId format for {staffId}.");
                if (!Validation.IsEmail(user.Email))
                    throw new InvalidOperationException($"Invalid Email format for {staffId}: {user.Email}.");
                if (Validation.PasswordError(password, user.FullName, user.Email) is { } pwdErr)
                    throw new InvalidOperationException($"Password policy rejected {staffId}: {pwdErr}");
                if (!PasswordHasher.Verify(password, user.Salt, user.PasswordHash))
                    throw new InvalidOperationException($"PasswordHasher.Verify failed for {staffId}.");
                if (user.ApprovalStatus != "APPROVED" || user.IsAdmin || user.ManagedRoom != "" || user.TokenVersion != 1)
                    throw new InvalidOperationException($"Unexpected account state flags for {staffId}.");
            }

            var config = new ConfigurationBuilder()
                .AddJsonFile(configPath, optional: false)
                .Build();
            var clock = new MutableClock { Now = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero) };
            var workflow = new SqlWorkflowStore(() => testConnection);
            using var authority = new ScopedAuthority(config, repo, workflow, clock, enabled: true);

            foreach (var (staffId, _) in docAccounts)
            {
                var user = (await repo.FindAsync(staffId))!;
                if (authority.Scopes(user).Length == 0)
                    throw new InvalidOperationException($"ScopedAuthority:People did not match AccountId/Scopes for {staffId} (UserId={user.UserId}).");
            }

            foreach (var rootHex in new[]
            {
                "11111111111111111111111111111101",
                "11111111111111111111111111111102",
                "11111111111111111111111111111103",
                "11111111111111111111111111111104",
                "11111111111111111111111111111107",
                "11111111111111111111111111111111"
            })
            {
                var rootGuid = Guid.ParseExact(rootHex, "N");
                if (await authority.ResolveAsync(rootGuid, null) is null)
                    throw new InvalidOperationException($"Root appointment {rootHex} did not resolve in ScopedAuthority.");
            }

            Console.WriteLine("PASS: 23 dev/staging role accounts, PBKDF2 hashes, LocalDB migrations 002-009, 6 roots, and 22 roles verified.");
        }
        finally
        {
            await Execute(localMaster, $"DROP DATABASE [{database}]", CancellationToken.None);
        }
    }

    private static async Task RunSqlFile(string connection, string path, CancellationToken token, bool migration = false)
    {
        string sql = (await File.ReadAllTextAsync(path, token)).Replace("\r\n", "\n").Replace("\r", "\n");
        if (migration)
            sql = Regex.Replace(sql, @"(?im)^\s*USE\s+\[QuanLyNguoiDung\];\s*$", "");
        else if (Regex.IsMatch(sql, @"(?im)^\s*USE\s"))
            throw new InvalidOperationException("Role seed must operate only on the explicitly selected database.");
        await using var db = new SqlConnection(connection);
        await db.OpenAsync(token);
        foreach (string batch in Regex.Split(sql, @"(?im)^\s*GO\s*$"))
        {
            if (string.IsNullOrWhiteSpace(batch)) continue;
            using var command = new SqlCommand(batch, db) { CommandTimeout = 30 };
            await command.ExecuteNonQueryAsync(token);
        }
    }

    private static async Task<object?> Execute(string connection, string sql, CancellationToken token)
    {
        await using var db = new SqlConnection(connection);
        await db.OpenAsync(token);
        using var command = new SqlCommand(sql, db) { CommandTimeout = 30 };
        return await command.ExecuteScalarAsync(token);
    }
}
