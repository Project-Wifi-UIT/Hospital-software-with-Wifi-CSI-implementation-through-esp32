// Thu dang ky, dang nhap, duyet tai khoan va chup giao dien.
// Chu yeu dung kho gia; ket noi that chi xay ra o cac nhanh thu duoc ghi ro.
using HospitalUsers.Data;
using HospitalUsers.Forms;
using HospitalUsers.Models;
using HospitalUsers.Security;
using HospitalUsers.Services;

namespace HospitalUsers.Diagnostics;

// Bo kiem thu noi bo WinForms dung kho gia (tru nhanh thu tu choi ket noi)
internal static class SelfTest
{
    // Chay luong kiem thu trong Form an va ghi ket qua ra self-test.txt
    internal static void Run(string output)
    {
        Directory.CreateDirectory(output);
        using var host = new Form { ShowInTaskbar = false, Opacity = 0 };
        host.Shown += async (_, _) =>
        {
            var results = new List<string>();
            try { await ExecuteAsync(output, results); }
            catch (Exception ex) { results.Add("FAIL: " + ex); Environment.ExitCode = 1; }
            finally { File.WriteAllLines(Path.Combine(output, "self-test.txt"), results); host.Close(); }
        };
        Application.Run(host);
    }

    // Kiem tra validation, bam mat khau, duyet quyen admin va chup anh giao dien
    private static async Task ExecuteAsync(string output, List<string> results)
    {
        void Check(bool success, string name)
        {
            if (!success) throw new InvalidOperationException(name);
            results.Add("PASS: " + name);
        }
        var repo = new MemoryRepository();
        var auth = new AuthService(repo);
        var r = new Registration("BV-T123", "Nguyễn Minh", "tester@hospitalX.vn", "Cấp cứu", "Nurse", "0912345678", "Secure!987654", "Secure!987654", true);
        Check(Validation.Register(r).Count == 0, "Vietnamese name and all required profile fields are accepted");
        Check(Validation.Register(r with { Phone = "0|12345678" }).ContainsKey("Phone"), "Malformed phone prefix is rejected");
        Check(Validation.Register(r with { Email = "a@hospitalX.vn.evil" }).ContainsKey("Email"), "Email domain suffix bypass is rejected");
        Check(Validation.Register(r with { Password = "Short!123", Confirmation = "Short!123" }).ContainsKey("Password"), "Registration enforces 12-character minimum");
        Check(Validation.Register(r with { Password = "Nguyen!987654", Confirmation = "Nguyen!987654" }).ContainsKey("Password"), "Password containing unaccented name is rejected");
        int calls = repo.Calls;
        var mismatch = await auth.RegisterAsync(r with { Confirmation = "different" });
        Check(!mismatch.Success && mismatch.Errors!.ContainsKey("Confirmation") && repo.Calls == calls, "Mismatched passwords do not query the database");
        var blank = await auth.RegisterAsync(r with { FullName = "" });
        Check(!blank.Success && blank.Errors!.ContainsKey("FullName") && repo.Calls == calls, "Missing required field does not query the database");
        Check((await auth.RegisterAsync(r)).Success, "Valid registration succeeds (in-memory repository)");
        Check(repo.Stored!.PasswordHash != r.Password && repo.Stored.Salt.Length > 0, "Registration passes only salted hash to stored user");
        Check(!(await auth.RegisterAsync(r)).Success, "Duplicate account is rejected");
        repo.ForceInsertRace = true;
        Check(!(await auth.RegisterAsync(r with { StaffId = "BV-T124", Email = "other@hospitalX.vn" })).Success, "Database duplicate race is translated to a friendly message");
        repo.ForceInsertRace = false;
        var login = await auth.LoginAsync(r.StaffId, r.Password);
        Check(login.Success && login.User!.FullName == r.FullName && login.User.LastLogin.HasValue, "Login returns profile and updates last-login time");
        Check(login.User!.Salt == "" && login.User.PasswordHash == "", "Profile does not expose password material");
        Check((await auth.LoginAsync(r.Email, r.Password)).Success, "Login accepts hospital email");
        var wrong = await auth.LoginAsync(r.StaffId, "WrongSecret!99");
        var missing = await auth.LoginAsync("BV-Z999", "WrongSecret!99");
        Check(!wrong.Success && !missing.Success && wrong.Message == missing.Message, "Unknown username and wrong password return identical messages");
        var h1 = PasswordHasher.Create(r.Password);
        var h2 = PasswordHasher.Create(r.Password);
        Check(h1.Salt != h2.Salt && h1.Hash != h2.Hash, "Same password produces different salts and hashes");
        Check(PasswordHasher.Verify(r.Password, h1.Salt, h1.Hash) && !PasswordHasher.Verify("wrong", h1.Salt, h1.Hash), "PBKDF2 verification accepts correct password only");
        Check(!PasswordHasher.Verify(r.Password, "bad", "bad"), "Malformed stored hash is handled without crashing");

        // Kiem tra phan quyen va quy trinh duyet tai khoan admin tren du lieu gia
        var adminService = new AdminService(repo);
        var nonAdminLoad = await adminService.LoadPendingAsync(login.User!);
        Check(nonAdminLoad.Users is null && nonAdminLoad.Error is not null, "Non-admin cannot load approval queue");
        var nonAdminDecision = await adminService.DecideAsync(login.User!, 2, "APPROVED", "Doctor");
        Check(!nonAdminDecision.Success, "Non-admin cannot approve accounts");
        var admin = login.User! with { IsAdmin = true, UserId = 99 };
        var queue = await adminService.LoadPendingAsync(admin);
        Check(queue.Users?.Count == 1 && queue.Users[0].ApprovalStatus == "PENDING", "Admin sees pending registration");
        Check(!(await adminService.DecideAsync(admin, 1, "APPROVED", "Admin")).Success, "Admin cannot grant unrequested Admin role");
        Check(!(await adminService.DecideAsync(admin, 1, "APPROVED", "Doctor")).Success, "Admin cannot replace staff's requested role");
        Check((await adminService.DecideAsync(admin, 1, "APPROVED", "Nurse")).Success, "Admin can approve a permitted requested role");
        Check(repo.Stored!.ApprovalStatus == "APPROVED" && repo.Stored.ApprovedRole == "Nurse" && repo.ApprovalAudits == 1,
            "Approval updates account and records an audit entry");
        Check((await adminService.LoadPendingAsync(admin)).Users?.Count == 0, "Approved account leaves pending queue");

        // Chup anh cac man hinh WinForms de kiem tra bo cuc
        using (var loginForm = new LoginForm(auth)) Capture(loginForm, output, "login.png");
        using (var delivery = new OtpDeliveryForm()) Capture(delivery, output, "otp-delivery.png");
        using (var otp = new OtpForm()) Capture(otp, output, "otp-code.png");
        using (var recovery = new ForgotPasswordForm()) Capture(recovery, output, "forgot-password.png");
        using (var register = new RegisterForm(auth)) Capture(register, output, "register.png");
        using (var register = new RegisterForm(auth))
        {
            register.ShowValidationForTest();
            Capture(register, output, "register-errors.png");
        }
        using (var main = new MainForm(admin)) Capture(main, output, "main-admin.png");
        using (var adminForm = new AdminForm(admin, adminService)) Capture(adminForm, output, "admin-approvals.png");
        using (var main = new MainForm(login.User!)) Capture(main, output, "main-staff.png");

        // Exercise a real SQL connection refusal through the actual form handler.
        var offline = new AuthService(new UserRepository(() => "Server=tcp:127.0.0.1,1;Database=QuanLyNguoiDung;User ID=offline_test;Password=Unused!12345;Encrypt=True;TrustServerCertificate=True;Connect Timeout=1;ConnectRetryCount=0;"));
        using var failedForm = new LoginForm(offline);
        failedForm.Show();
        await failedForm.TestSubmitAsync("BV-T123", r.Password);
        Check(failedForm.ReadyAfterFailure && failedForm.StatusText == AuthService.ConnectionError,
            "Real connection failure: login button re-enabled, password cleared, friendly error shown");
        Capture(failedForm, output, "connection-error.png");
        failedForm.Close();
        using var offlineApi = new HospitalApiClient("http://127.0.0.1:1");
        using var apiFailedForm = new LoginForm(offlineApi);
        apiFailedForm.Show();
        await apiFailedForm.TestSubmitAsync("BV-T123", r.Password);
        Check(apiFailedForm.ReadyAfterFailure && apiFailedForm.StatusText == HospitalApiClient.Unavailable,
            "API connection failure restores the login button and clears the password");
        Capture(apiFailedForm, output, "api-connection-error.png");
        apiFailedForm.Close();
        var publicTestUrl = Environment.GetEnvironmentVariable("HOSPITAL_TEST_API_URL");
        if (!string.IsNullOrWhiteSpace(publicTestUrl))
        {
            using var api = new HospitalApiClient(publicTestUrl);
            using var publicForm = new LoginForm(api);
            publicForm.Show();
            await publicForm.TestSubmitAsync("BV-Z999999", "Wrong!987654");
            Check(publicForm.ReadyAfterFailure && publicForm.StatusText == AuthService.InvalidCredentials,
                "WinForms handler receives the public HTTPS API login error and remains usable");
            Capture(publicForm, output, "api-public-login.png");
            publicForm.Close();
        }
        results.Add("Live database migration, live registration, and SQL service-stop test are pending; these checks do not claim those results.");
    }

    // Hien thi form tam thoi va luu anh chup ra file PNG
    private static void Capture(Form form, string output, string name)
    {
        form.Show();
        form.Refresh();
        Application.DoEvents();
        using var bitmap = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bitmap, form.ClientRectangle with { Width = form.Width, Height = form.Height });
        bitmap.Save(Path.Combine(output, name));
        form.Hide();
    }

    // Kho du lieu gia trong bo nho thay the SQL Server khi chay SelfTest
    private sealed class MemoryRepository : IUserRepository
    {
        public Task<bool> ResetPasswordAsync(int userId, string expectedHash, string salt, string hash)
        {
            if (Stored?.UserId != userId || Stored.PasswordHash != expectedHash) return Task.FromResult(false);
            Stored = Stored with { Salt = salt, PasswordHash = hash };
            return Task.FromResult(true);
        }
        public int Calls;
        public User? Stored;
        public bool ForceInsertRace;
        public int ApprovalAudits;
        public Task<bool> ExistsAsync(string staffId, string email)
        {
            Calls++;
            return Task.FromResult(Stored is not null && (Stored.StaffId == staffId || string.Equals(Stored.Email, email, StringComparison.OrdinalIgnoreCase)));
        }
        public Task AddAsync(Registration r, string salt, string hash)
        {
            Calls++;
            if (ForceInsertRace) throw new DuplicateUserException();
            Stored = new(1, r.StaffId, r.FullName, r.Email, r.Department, r.RequestedRole, r.Phone, r.Consent, DateTime.Now, null, salt, hash,
                ApprovalStatus: "PENDING");
            return Task.CompletedTask;
        }
        public Task<User?> FindAsync(string identifier)
        {
            Calls++;
            return Task.FromResult(Stored is not null && (Stored.StaffId == identifier || string.Equals(Stored.Email, identifier, StringComparison.OrdinalIgnoreCase)) ? Stored : null);
        }
        public Task<DateTime> UpdateLastLoginAsync(int userId) => Task.FromResult(DateTime.Now);
        public Task<IReadOnlyList<User>> GetPendingUsersAsync() => Task.FromResult<IReadOnlyList<User>>(
            Stored is { ApprovalStatus: "PENDING", IsAdmin: false } ? [Stored] : []);
        public Task<bool> DecideRequestAsync(int staffUserId, int adminUserId, string decision, string? approvedRole)
        {
            if (Stored?.UserId != staffUserId || Stored.IsAdmin || Stored.ApprovalStatus != "PENDING" ||
                (decision == "APPROVED" && Stored.RequestedRole != approvedRole)) return Task.FromResult(false);
            Stored = Stored with { ApprovalStatus = decision, ApprovedRole = approvedRole };
            ApprovalAudits++;
            return Task.FromResult(true);
        }
    }
}
