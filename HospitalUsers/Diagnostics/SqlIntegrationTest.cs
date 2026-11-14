// Thu dang ky va dang nhap voi database duoc cau hinh.
// Co tao tai khoan thu trong database; doc huong dan truoc khi chay.
using HospitalUsers.Data;
using HospitalUsers.Forms;
using HospitalUsers.Models;
using HospitalUsers.Security;
using HospitalUsers.Services;

namespace HospitalUsers.Diagnostics;

// Kiem thu tich hop dang ky/dang nhap truc tiep voi SQL Server qua HOSPITAL_DB_CONNECTION
internal static class SqlIntegrationTest
{
    // Khoi chay form an thuc thi kiem thu SQL va ghi log ra sql-test.txt
    internal static void Run(string output)
    {
        Directory.CreateDirectory(output);
        using var host = new Form { ShowInTaskbar = false, Opacity = 0 };
        host.Shown += async (_, _) =>
        {
            var log = new List<string> { "UTC: " + DateTimeOffset.UtcNow.ToString("O") };
            string? previousJwtKey = Environment.GetEnvironmentVariable("HOSPITAL_JWT_KEY");
            if (string.IsNullOrWhiteSpace(previousJwtKey))
                Environment.SetEnvironmentVariable("HOSPITAL_JWT_KEY", Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)));
            try { await Execute(output, log); }
            catch (Exception ex) { log.Add("FAIL: " + ex.GetType().Name); Environment.ExitCode = 1; }
            finally
            {
                Environment.SetEnvironmentVariable("HOSPITAL_JWT_KEY", previousJwtKey);
                File.WriteAllLines(Path.Combine(output, "sql-test.txt"), log);
                host.Close();
            }
        };
        Application.Run(host);
    }

    // Tao tai khoan thu ngau nhien va kiem tra rang buoc UNIQUE, PBKDF2, LastLogin
    private static async Task Execute(string output, List<string> log)
    {
        void Check(bool ok, string text) { if (!ok) throw new InvalidOperationException(text); log.Add("PASS: " + text); }
        var repo = new UserRepository(() => Environment.GetEnvironmentVariable("HOSPITAL_DB_CONNECTION") ?? "");
        var auth = new AuthService(repo);
        string suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        string id = "BV-Q" + suffix;
        string password = "Test!" + Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(12)) + "z";
        var r = new Registration(id, "Kiểm Thử Báo Cáo", "qa" + suffix.ToLowerInvariant() + "@hospitalX.vn", "CNTT", "Nurse", "0912345678", password, password, true);
        log.Add("Synthetic SQL test account: " + id);
        Check((await auth.RegisterAsync(r)).Success, "BT01 registration inserts into real Ubuntu SQL Server");
        var stored = await repo.FindAsync(id);
        Check(stored is not null && stored.FullName == r.FullName && stored.PasswordHash != password && PasswordHasher.Verify(password, stored.Salt, stored.PasswordHash), "SQL SELECT confirms Unicode profile and salted PBKDF2 hash");
        Check(!(await auth.RegisterAsync(r)).Success, "BT02 duplicate registration rejected by service");
        bool unique = false;
        try { await repo.AddAsync(r, stored!.Salt, stored.PasswordHash); } catch (DuplicateUserException) { unique = true; }
        Check(unique, "Real SQL UNIQUE constraint rejects duplicate even when service precheck is bypassed");
        string rejectedId = "BV-X" + suffix;
        var mismatch = await auth.RegisterAsync(r with { StaffId = rejectedId, Email = "other" + suffix + "@hospitalX.vn", Confirmation = "different" });
        Check(!mismatch.Success && mismatch.Errors!.ContainsKey("Confirmation") && await repo.FindAsync(rejectedId) is null, "BT03 mismatch rejected and no SQL row created");
        var blank = await auth.RegisterAsync(r with { StaffId = rejectedId, FullName = "" });
        Check(!blank.Success && blank.Errors!.ContainsKey("FullName") && await repo.FindAsync(rejectedId) is null, "BT04 missing name rejected and no SQL row created");
        var login = await auth.LoginAsync(id, password);
        Check(login.Success && login.User!.FullName == r.FullName && (await repo.FindAsync(id))!.LastLogin.HasValue, "BT05 SQL login returns correct profile and persists LastLogin");
        using (var main = new MainForm(login.User!)) Capture(main, output, "sql-main.png");
        using (var wrong = new LoginForm(auth))
        {
            wrong.Show(); await wrong.TestSubmitAsync(id, "WrongPassword!123");
            Check(wrong.ReadyAfterFailure && wrong.StatusText == AuthService.InvalidCredentials, "BT06 actual LoginForm rejects wrong password, clears field and re-enables button");
            Capture(wrong, output, "sql-wrong-password.png");
        }
        using (var unknown = new LoginForm(auth))
        {
            unknown.Show(); await unknown.TestSubmitAsync(rejectedId, "WrongPassword!123");
            Check(unknown.ReadyAfterFailure && unknown.StatusText == AuthService.InvalidCredentials, "BT07 unknown SQL account produces identical LoginForm error");
            Capture(unknown, output, "sql-unknown-account.png");
        }
        var h = PasswordHasher.Create(password);
        var second = r with { StaffId = "BV-S" + suffix, Email = "second" + suffix.ToLowerInvariant() + "@hospitalX.vn" };
        await repo.AddAsync(second, h.Salt, h.Hash);
        var stored2 = await repo.FindAsync(second.StaffId);
        Check(stored2!.Salt != stored!.Salt && stored2.PasswordHash != stored.PasswordHash, "Two SQL accounts with same password have different salts and hashes");
        log.Add("Synthetic second account: " + second.StaffId);
        log.Add("BT08 service-stop test NOT RUN: Ubuntu sudo requires interactive authentication. Separate connection-refusal UI test remains available.");
        log.Add("Test accounts remain PENDING with no admin permission; generated password was not logged or retained.");
    }

    // Chup anh trang thai LoginForm/MainForm khi kiem thu SQL
    private static void Capture(Form form, string output, string name)
    {
        form.Show(); form.Refresh(); Application.DoEvents();
        using var bitmap = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bitmap, new Rectangle(0, 0, form.Width, form.Height));
        bitmap.Save(Path.Combine(output, name)); form.Hide();
    }
}
