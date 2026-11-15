// Thu dang ky, dang nhap, duyet tai khoan va chup giao dien.
// Chu yeu dung kho gia; ket noi that chi xay ra o cac nhanh thu duoc ghi ro.
using HospitalUsers.Data;
using HospitalUsers.DTOs.FhirObservation;
using HospitalUsers.Forms;
using HospitalUsers.Models;
using HospitalUsers.Security;
using HospitalUsers.Services;
using HospitalUsers.Services.FhirObservation;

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
            string? jwtKey = Environment.GetEnvironmentVariable("HOSPITAL_JWT_KEY");
            string? deviceKey = Environment.GetEnvironmentVariable("HOSPITAL_DEVICE_API_KEY");
            Environment.SetEnvironmentVariable("HOSPITAL_JWT_KEY", Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)));
            Environment.SetEnvironmentVariable("HOSPITAL_DEVICE_API_KEY", Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)));
            try { await ExecuteAsync(output, results); }
            catch (Exception ex) { results.Add("FAIL: " + ex); Environment.ExitCode = 1; }
            finally
            {
                Environment.SetEnvironmentVariable("HOSPITAL_JWT_KEY", jwtKey);
                Environment.SetEnvironmentVariable("HOSPITAL_DEVICE_API_KEY", deviceKey);
                File.WriteAllLines(Path.Combine(output, "self-test.txt"), results);
                host.Close();
            }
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
        var admin = login.User! with { IsAdmin = true, UserId = 99, StaffId = "BV-A999" };
        var queue = await adminService.LoadPendingAsync(admin);
        Check(queue.Users?.Count == 1 && queue.Users[0].ApprovalStatus == "PENDING", "Admin sees pending registration");
        Check(!(await adminService.DecideAsync(admin, 1, "APPROVED", "Admin")).Success, "Admin cannot grant unrequested Admin role");
        Check(!(await adminService.DecideAsync(admin, 1, "APPROVED", "Doctor")).Success, "Admin cannot replace staff's requested role");
        Check((await adminService.DecideAsync(admin, 1, "APPROVED", "Nurse")).Success, "Admin can approve a permitted requested role");
        Check(repo.Stored!.ApprovalStatus == "APPROVED" && repo.Stored.ApprovedRole == "Nurse" && repo.ApprovalAudits == 1,
            "Approval updates account and records an audit entry");
        Check((await adminService.LoadPendingAsync(admin)).Users?.Count == 0, "Approved account leaves pending queue");

        // Kiem tra JWT, thu hoi phien, quan tri va cach ly phong bang du lieu gia.
        string jwt = (await auth.LoginAsync(r.StaffId, r.Password)).AccessToken!;
        Check(jwt == auth.CurrentToken && JwtTokenManager.TryValidateFormatAndSignature(jwt, out var payload, out _) &&
            payload!.StaffId == r.StaffId && payload.Role == "Nurse" && payload.TokenVersion == repo.Stored.TokenVersion,
            "Login issues an encrypted JWT with current identity, role and version");
        Check((await auth.ValidateSessionTokenAsync(jwt)) is { Success: true, User.Salt: "", User.PasswordHash: "" },
            "Session validation reloads a safe current profile");
        Check(!(await auth.ValidateSessionTokenAsync(login.AccessToken)).Success, "Approval invalidates the prior account version");
        foreach (string? malformed in new[] { null, "", "abc", "a.b.c", jwt + "=", new string('x', 4097) })
            Check(!JwtTokenManager.TryValidateFormatAndSignature(malformed, out _, out _), "Malformed or noncanonical JWT rejected");
        // parts chua cac phan JWE de SelfTest thay the the xac thuc va thu kiem tra gia mao.
        string[] parts = jwt.Split('.');
        parts[4] = (parts[4][0] == 'A' ? "B" : "A") + parts[4][1..];
        Check(!JwtTokenManager.TryValidateFormatAndSignature(string.Join('.', parts), out _, out _), "Tampered authentication tag rejected");
        Check(!JwtTokenManager.TryValidateFormatAndSignature(JwtTokenManager.IssueToken(repo.Stored, TimeSpan.FromMinutes(-2)), out _, out _), "Expired JWT rejected");
        Check(!JwtTokenManager.TryValidateFormatAndSignature(JwtTokenManager.IssueToken(repo.Stored, TimeSpan.FromHours(9)), out _, out _), "Oversized JWT lifetime rejected");
        Check(!JwtTokenManager.TryValidateFormatAndSignature(JwtTokenManager.IssueToken(repo.Stored with { ApprovedRole = "Edge_Engineer" }), out _, out _), "Unsupported JWT role rejected");
        string configuredJwt = Environment.GetEnvironmentVariable("HOSPITAL_JWT_KEY")!;
        Environment.SetEnvironmentVariable("HOSPITAL_JWT_KEY", new string('z', 32));
        Check(!JwtTokenManager.TryValidateFormatAndSignature(jwt, out _, out _), "JWT encrypted with another key rejected");
        Environment.SetEnvironmentVariable("HOSPITAL_JWT_KEY", null);
        Check(!JwtTokenManager.TryValidateFormatAndSignature(jwt, out _, out _) && !(await auth.LoginAsync(r.StaffId, r.Password)).Success, "Unset JWT key fails closed");
        Environment.SetEnvironmentVariable("HOSPITAL_JWT_KEY", "short");
        Check(!JwtTokenManager.TryValidateFormatAndSignature(jwt, out _, out _), "Invalid JWT configuration fails closed");
        Environment.SetEnvironmentVariable("HOSPITAL_JWT_KEY", configuredJwt);

        var original = repo.Stored;
        repo.Stored = original with { ApprovedRole = "Doctor" };
        Check(!(await auth.ValidateSessionTokenAsync(jwt)).Success, "Changed role invalidates JWT");
        repo.Stored = null;
        Check(!(await auth.ValidateSessionTokenAsync(jwt)).Success, "Deleted user invalidates JWT");
        repo.Stored = original;
        repo.ThrowReads = true;
        Check(!(await auth.ValidateSessionTokenAsync(jwt)).Success, "Storage outage denies session validation");
        repo.ThrowReads = false;

        string deviceKey = Environment.GetEnvironmentVariable("HOSPITAL_DEVICE_API_KEY")!;
        Check(DeviceApiKeyValidator.HeaderName == "X-Device-Api-Key" && DeviceApiKeyValidator.Verify(deviceKey), "Canonical device key accepted");
        foreach (string? badKey in new[] { null, "", "bad", deviceKey + " ", Convert.ToBase64String(new byte[31]), Convert.ToBase64String(new byte[32]) })
            Check(!DeviceApiKeyValidator.Verify(badKey), "Missing, malformed or wrong device key rejected");
        Environment.SetEnvironmentVariable("HOSPITAL_DEVICE_API_KEY", null);
        Check(!DeviceApiKeyValidator.Verify(deviceKey), "Unset device configuration fails closed");
        Environment.SetEnvironmentVariable("HOSPITAL_DEVICE_API_KEY", "bad");
        Check(!DeviceApiKeyValidator.Verify(deviceKey), "Invalid device configuration fails closed");
        Environment.SetEnvironmentVariable("HOSPITAL_DEVICE_API_KEY", deviceKey);

        int auditCount = repo.SecurityAudits.Count;
        Check(!(await adminService.RevokeSessionsAsync(original, r.StaffId)).Success &&
            !(await adminService.SuspendUserAsync(original, r.StaffId)).Success &&
            !(await adminService.UnsuspendUserAsync(original, r.StaffId)).Success &&
            !(await adminService.AssignNurseRoomAsync(original, r.StaffId, "R1")).Success &&
            repo.Stored == original && repo.SecurityAudits.Count == auditCount, "Non-admin account operations leave state and audit unchanged");
        var suspendedAdmin = admin with { ApprovalStatus = "SUSPENDED" };
        Check((await adminService.LoadPendingAsync(suspendedAdmin)).Users is null &&
            !(await adminService.DecideAsync(suspendedAdmin, 1, "APPROVED", "Nurse")).Success &&
            !(await adminService.SuspendUserAsync(suspendedAdmin, r.StaffId)).Success &&
            !(await adminService.AssignNurseRoomAsync(suspendedAdmin, r.StaffId, "R1")).Success &&
            repo.Stored == original && repo.SecurityAudits.Count == auditCount, "Suspended admin cannot perform account operations");
        Check(!(await adminService.SuspendUserAsync(admin, admin.StaffId)).Success, "Administrator cannot suspend self");
        Check(!(await adminService.RevokeSessionsAsync(admin, "invalid")).Success &&
            !(await adminService.AssignNurseRoomAsync(admin, r.StaffId, " ")).Success &&
            !(await adminService.AssignNurseRoomAsync(admin, r.StaffId, new string('R', 51))).Success,
            "Malformed staff identifier and invalid room sizes rejected");
        Check((await adminService.AssignNurseRoomAsync(admin, r.StaffId, " R1 ")).Success && repo.Stored!.ManagedRoom == "R1",
            "Administrator assigns a trimmed nurse room");
        Check(!(await auth.ValidateSessionTokenAsync(jwt)).Success, "Room reassignment revokes old JWT");
        jwt = (await auth.LoginAsync(r.StaffId, r.Password)).AccessToken!;
        var csi = new CsiService(repo, auth);
        var fhirConverted = csi.ConvertPatientCsiToFhir(new CsiObservationInputDto("BN-100", "synthetic-amplitude"));
        Check(fhirConverted.Outcome == FhirObservationOutcome.Success &&
            fhirConverted.FhirJson is not null &&
            csi.ConvertPatientCsiToFhir(new CsiObservationInputDto("", "x")).Outcome == FhirObservationOutcome.MissingPatientId &&
            csi.ConvertPatientCsiToFhir(new CsiObservationInputDto("BN-100", "")).Outcome == FhirObservationOutcome.MissingCsiData &&
            csi.ConvertPatientCsiToFhir(new CsiObservationInputDto("BN_100", "x")).Outcome == FhirObservationOutcome.InvalidPatientId &&
            csi.ConvertPatientCsiToFhir(new CsiObservationInputDto("BN-100", new string('a', CsiObservationInputDto.MaxCsiLength + 1))).Outcome == FhirObservationOutcome.InvalidCsiLength &&
            repo.CsiStore.Count == 0,
            "FHIR observation service validates patient CSI without writing to storage");
        Check((await csi.IngestEsp32CsiAsync(deviceKey, "R1", "synthetic CSI")).Success && repo.CsiStore.Count == 1,
            "Authenticated device stores a synthetic CSI observation");
        using (var observation = System.Text.Json.JsonDocument.Parse(repo.CsiStore[0].FhirObservationJson))
            Check(observation.RootElement.GetProperty("resourceType").GetString() == "Observation" &&
                observation.RootElement.GetProperty("valueString").GetString() == "synthetic CSI", "FHIR wrapper preserves the CSI value");
        Check((await csi.IngestEsp32CsiAsync(deviceKey, "R2", "other room")).Success, "Second room stores independent CSI");
        Check((await csi.GetRoomCsiAsync(jwt, "R1")).Records?.Count == 1 &&
            (await csi.GetRoomCsiAsync(jwt, "R2")).Records is null &&
            (await csi.GetRoomCsiAsync(jwt, "r1")).Records is null, "Nurse can read only the exact assigned room");
        Check((await csi.GetRoomCsiAsync(null, "R1")).Records is null, "Anonymous CSI read rejected");
        int storedCount = repo.CsiStore.Count;
        Check(!(await csi.IngestEsp32CsiAsync("bad", "R1", "data")).Success &&
            !(await csi.IngestEsp32CsiAsync(deviceKey, "", "data")).Success &&
            !(await csi.IngestEsp32CsiAsync(deviceKey, new string('R', 51), "data")).Success &&
            !(await csi.IngestEsp32CsiAsync(deviceKey, "R1", " ")).Success &&
            !(await csi.IngestEsp32CsiAsync(deviceKey, "R1", new string('x', 65537))).Success &&
            !(await csi.IngestEsp32CsiAsync(deviceKey, "R1", new string('\u00e9', 32769))).Success &&
            repo.CsiStore.Count == storedCount, "Unauthorized, malformed and oversized CSI does not persist");
        Check((await csi.IngestEsp32CsiAsync(deviceKey, "R1", new string('x', 65536))).Success,
            "CSI accepts the exact 64 KiB boundary");
        Check((await csi.GetRoomCsiAsync(jwt, "R1", 0)).Records?.Count == 1, "CSI read limit is bounded");
        repo.ThrowWrites = true;
        Check(!(await csi.IngestEsp32CsiAsync(deviceKey, "R1", "failure")).Success && repo.CsiStore.Count == storedCount + 1,
            "Storage failure reports failure without persisting CSI");
        repo.ThrowWrites = false;
        original = repo.Stored!;
        repo.Stored = original with { ManagedRoom = "" };
        Check((await csi.GetRoomCsiAsync(jwt, "R1")).Records is null, "Unassigned nurse cannot read CSI");
        repo.Stored = original with { ApprovedRole = "Doctor" };
        string doctorJwt = JwtTokenManager.IssueToken(repo.Stored);
        Check((await csi.GetRoomCsiAsync(doctorJwt, "R1")).Records?.Count == 2 &&
            (await csi.GetRoomCsiAsync(doctorJwt, "R2")).Records?.Count == 1, "Doctor can read both rooms");
        Check(!(await adminService.AssignNurseRoomAsync(admin, r.StaffId, "R2")).Success, "Doctor cannot receive nurse assignment");
        repo.Stored = original with { ApprovalStatus = "PENDING" };
        Check((await csi.GetRoomCsiAsync(JwtTokenManager.IssueToken(repo.Stored), "R1")).Records is null, "Pending account cannot read CSI");
        var storedAdmin = original with { IsAdmin = true, ApprovedRole = "Admin" };
        repo.Stored = storedAdmin;
        Check((await csi.GetRoomCsiAsync(JwtTokenManager.IssueToken(storedAdmin), "R1")).Records is null, "Admin cannot read raw CSI");
        Check(!(await csi.IngestEsp32CsiAsync(deviceKey, "Phong 1", "data")).Success &&
            !(await csi.IngestEsp32CsiAsync(deviceKey, "Phòng1", "data")).Success, "Non-ASCII or whitespace CSI room rejected");
        repo.Stored = original;
        Check((await adminService.SuspendUserAsync(admin, r.StaffId)).Success && repo.Stored!.ApprovalStatus == "SUSPENDED" &&
            !(await auth.ValidateSessionTokenAsync(jwt)).Success, "Suspension revokes the current session");
        Check((await auth.VerifyCredentialsAsync(r.StaffId, r.Password)).Success &&
            !(await auth.LoginAsync(r.StaffId, r.Password)).Success, "Password-only check remains separate from suspended login denial");
        Check(!(await adminService.SuspendUserAsync(admin, r.StaffId)).Success, "Repeated suspension rejected");
        Check((await adminService.UnsuspendUserAsync(admin, r.StaffId)).Success &&
            !(await auth.ValidateSessionTokenAsync(jwt)).Success, "Unsuspending does not revive an old token");
        jwt = (await auth.LoginAsync(r.StaffId, r.Password)).AccessToken!;
        Check((await adminService.RevokeSessionsAsync(admin, r.StaffId)).Success && !(await auth.ValidateSessionTokenAsync(jwt)).Success,
            "Administrator revokes all prior JWT versions");
        Check(repo.SecurityAudits.TakeLast(3).Select(x => x.Action).SequenceEqual(new[] { "SUSPEND_USER", "UNSUSPEND_USER", "REVOKE_SESSIONS" }),
            "Successful account changes record security audits");
        jwt = (await auth.LoginAsync(r.StaffId, r.Password)).AccessToken!;
        await auth.LogoutAsync();
        Check(auth.CurrentToken is null && !(await auth.ValidateSessionTokenAsync(jwt)).Success, "Logout clears local state and revokes session");
        jwt = (await auth.LoginAsync(r.StaffId, r.Password)).AccessToken!;
        Check(await repo.ResetPasswordAsync(repo.Stored!.UserId, repo.Stored.PasswordHash, repo.Stored.Salt, repo.Stored.PasswordHash) &&
            !(await auth.ValidateSessionTokenAsync(jwt)).Success, "Password reset increments the revocation version");
        original = repo.Stored;
        repo.Stored = original with { ApprovalStatus = "REJECTED" };
        Check((await auth.LoginAsync(r.StaffId, r.Password)).Message == AuthService.InvalidCredentials &&
            !(await auth.ValidateSessionTokenAsync(JwtTokenManager.IssueToken(repo.Stored))).Success, "Rejected account cannot log in or validate a session");
        repo.Stored = original with { TokenVersion = int.MaxValue };
        Check(!(await adminService.RevokeSessionsAsync(admin, r.StaffId)).Success &&
            !(await repo.ResetPasswordAsync(repo.Stored.UserId, repo.Stored.PasswordHash, repo.Stored.Salt, repo.Stored.PasswordHash)),
            "Token version overflow is rejected");
        repo.Stored = original;
        var compatible = new CsiRecord(7, "R1", "{}", DateTime.UtcNow);
        var roundTrip = System.Text.Json.JsonSerializer.Deserialize<CsiRecord>(System.Text.Json.JsonSerializer.Serialize(compatible));
        Check(roundTrip == compatible && compatible.DeviceId == "esp32" && compatible.SessionId == "fhir",
            "Both CSI constructors remain JSON compatible");

        // Kiem tra tai lai trang thai duyet va gui quan sat benh nhan cua Bac si trong AuthService
        repo.Stored = original with { ApprovalStatus = "PENDING", ApprovedRole = null, RequestedRole = "Doctor" };
        var pendingLogin = await auth.LoginAsync(r.StaffId, r.Password);
        Check(pendingLogin.Success && pendingLogin.User!.ApprovalStatus == "PENDING", "Pending Doctor login succeeds");
        var sampleObservation = new DoctorObservationInputDto(
            "BN-2026-001",
            "Bệnh nhân tỉnh táo, mạch 78 lần/phút, huyết áp 120/78 mmHg, SpO2 99% khí phòng.",
            "Nguyễn Văn An",
            "P-302",
            "Chỉ số sinh tồn (Vital Signs)");
        Check(!(await auth.SendPatientObservationAsync(pendingLogin.User!, sampleObservation)).Success,
            "Pending account cannot send patient observation");
        repo.Stored = repo.Stored with { ApprovalStatus = "APPROVED", ApprovedRole = "Doctor", TokenVersion = repo.Stored.TokenVersion + 1 };
        var refreshedProfile = await auth.RefreshProfileAsync(pendingLogin.User!);
        Check(refreshedProfile.Success && refreshedProfile.User!.ApprovalStatus == "APPROVED" &&
            refreshedProfile.User.ApprovedRole == "Doctor", "RefreshProfileAsync reflects newly approved Doctor role");
        var doctorObsResult = await auth.SendPatientObservationAsync(refreshedProfile.User!, sampleObservation);
        Check(doctorObsResult.Success && !string.IsNullOrWhiteSpace(doctorObsResult.FhirJson) &&
            doctorObsResult.FhirJson.Contains("\"Observation\"") &&
            doctorObsResult.FhirJson.Contains("Patient/BN-2026-001") &&
            doctorObsResult.FhirJson.Contains("Practitioner/" + r.StaffId),
            "Approved Doctor sends patient observation and receives FHIR R4 Observation JSON");

        // Chup anh man hinh chinh cua Bac si va cua so gui quan sat benh nhan FHIR R4
        var doctorUser = refreshedProfile.User!;
        using (var mainDoctor = new MainForm(doctorUser, null, auth)) Capture(mainDoctor, output, "main-doctor.png");
        using (var obsForm = new PatientObservationForm(doctorUser, auth))
        {
            obsForm.FillInput(sampleObservation);
            await obsForm.SubmitAsync();
            Capture(obsForm, output, "patient-observation.png");
        }

        repo.Stored = repo.Stored with { TokenVersion = repo.Stored.TokenVersion + 1 };
        Check(!(await auth.RefreshProfileAsync(refreshedProfile.User!)).Success,
            "RefreshProfileAsync rejects revoked session version");
        repo.Stored = original;
        await auth.LoginAsync(r.StaffId, r.Password);
        Check(!(await auth.SendPatientObservationAsync(original, sampleObservation)).Success,
            "Approved Nurse cannot send Doctor patient observation");

        // Chup anh cac man hinh WinForms de kiem tra bo cuc con lai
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
        using (var adminForm = new AdminForm(admin, adminService))
        {
            Check(adminForm.Controls.Find("btnDangXuat", true).FirstOrDefault()?.Text == "Quay lại",
                "Modal AdminForm shows leave button");
            Capture(adminForm, output, "admin-approvals.png");
        }
        using (var adminStandalone = new AdminForm(admin, adminService, standaloneSession: true))
        {
            Check(adminStandalone.Controls.Find("btnDangXuat", true).FirstOrDefault()?.Text == "Đăng xuất",
                "Standalone AdminForm shows logout button");
            Capture(adminStandalone, output, "admin-approvals-logout.png");
        }
        using (var main = new MainForm(login.User!)) Capture(main, output, "main-staff.png");

        // Kiem tra cong dang nhap benh nhan (du lieu minh hoa) va loc su kien WiFi CSI theo ABAC
        // patientPortal duoc LoginAsync va PatientLoginForm dung de thu luong benh nhan.
        var patientPortal = new PatientPortalService();
        Check(!(await patientPortal.LoginAsync("sai-dinh-dang", "123")).Success,
            "PatientPortalService rejects invalid identifier and short password");
        // patientLogin cung cap ho so cho kiem tra dang nhap va PatientPortalForm.
        var patientLogin = await patientPortal.LoginAsync("BN-202601", "BenhNhan@2026");
        Check(patientLogin.Success && patientLogin.Patient?.FullName == "Trần Thị Minh Châu",
            "PatientPortalService authenticates valid sample patient profile");
        using (var patientLoginForm = new PatientLoginForm(patientPortal)) Capture(patientLoginForm, output, "patient-login.png");
        using (var patientPortalForm = new PatientPortalForm(patientLogin.Patient!)) Capture(patientPortalForm, output, "patient-portal.png");

        // monitoring cung cap GetLatestEventsAsync va AcknowledgeEventAsync cho cac kiem tra phan quyen.
        var monitoring = new SimulatedMonitoringService();
        Check((await monitoring.GetLatestEventsAsync(login.User!)).Count == 0 &&
              !(await monitoring.AcknowledgeEventAsync("EVT-2026-091", login.User!)),
            "Pending staff cannot view or acknowledge simulated CSI alerts");
        // deptEvents va breakGlassEvents duoc so sanh de thu pham vi su kien theo quyen.
        var deptEvents = await monitoring.GetLatestEventsAsync(doctorUser, breakGlassActive: false);
        var breakGlassEvents = await monitoring.GetLatestEventsAsync(doctorUser, breakGlassActive: true);
        Check(deptEvents.All(e => e.Department == doctorUser.Department) && breakGlassEvents.Count > deptEvents.Count,
            "Monitoring service scopes events by department unless break-glass is enabled");

        using (var dummyApi = new HospitalApiClient("http://127.0.0.1:1"))
        using (var setupForm = new AuthenticatorForm(dummyApi, new OperationResult(
            false,
            "Cần mã thiết lập một lần do quản trị viên cấp để liên kết ứng dụng xác thực.",
            ChallengeId: new string('A', 64),
            OtpPurpose: "totp-setup-required")))
        {
            Capture(setupForm, output, "authenticator-setup-token.png");
        }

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
            if (Stored?.UserId != userId || Stored.PasswordHash != expectedHash || Stored.TokenVersion == int.MaxValue) return Task.FromResult(false);
            Stored = Stored with { Salt = salt, PasswordHash = hash, TokenVersion = Stored.TokenVersion + 1 };
            return Task.FromResult(true);
        }
        public int Calls;
        public User? Stored;
        public bool ForceInsertRace;
        public bool ThrowWrites;
        public bool ThrowReads;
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
            if (ThrowReads) throw new IOException("Sensitive storage failure");
            return Task.FromResult(Stored is not null && (Stored.StaffId == identifier || string.Equals(Stored.Email, identifier, StringComparison.OrdinalIgnoreCase)) ? Stored : null);
        }
        public Task<DateTime> UpdateLastLoginAsync(int userId) => Task.FromResult(DateTime.Now);
        public Task<IReadOnlyList<User>> GetPendingUsersAsync() => Task.FromResult<IReadOnlyList<User>>(
            Stored is { ApprovalStatus: "PENDING", IsAdmin: false } ? [Stored] : []);
        public Task<bool> DecideRequestAsync(int staffUserId, int adminUserId, string decision, string? approvedRole)
        {
            if (Stored?.UserId != staffUserId || Stored.IsAdmin || Stored.ApprovalStatus != "PENDING" ||
                (decision == "APPROVED" && Stored.RequestedRole != approvedRole)) return Task.FromResult(false);
            Stored = Stored with { ApprovalStatus = decision, ApprovedRole = approvedRole, TokenVersion = Stored.TokenVersion + 1 };
            SecurityAudits.Add(new(SecurityAudits.Count + 1, "BV-A999", Stored.StaffId, null, decision == "APPROVED" ? "APPROVE_USER" : "REJECT_USER", "SUCCESS", DateTime.UtcNow));
            ApprovalAudits++;
            return Task.FromResult(true);
        }
        public List<SecurityAuditLogEntry> SecurityAudits { get; } = new();
        public List<CsiRecord> CsiStore { get; } = new();

        public Task<bool> RevokeSessionsAsync(string targetStaffId, string actorStaffId)
        {
            if (Stored is null || Stored.TokenVersion == int.MaxValue || !string.Equals(Stored.StaffId, targetStaffId, StringComparison.OrdinalIgnoreCase))
                return Task.FromResult(false);
            Stored = Stored with { TokenVersion = Stored.TokenVersion + 1 };
            SecurityAudits.Add(new(SecurityAudits.Count + 1, actorStaffId, targetStaffId, null, "REVOKE_SESSIONS", "SUCCESS", DateTime.UtcNow));
            return Task.FromResult(true);
        }

        public Task<bool> SuspendUserAsync(string targetStaffId, string actorStaffId)
        {
            if (string.Equals(targetStaffId, actorStaffId, StringComparison.OrdinalIgnoreCase) ||
                Stored is null || Stored.TokenVersion == int.MaxValue || Stored.IsAdmin || Stored.ApprovalStatus != "APPROVED" ||
                !string.Equals(Stored.StaffId, targetStaffId, StringComparison.OrdinalIgnoreCase))
                return Task.FromResult(false);
            Stored = Stored with { ApprovalStatus = "SUSPENDED", TokenVersion = Stored.TokenVersion + 1 };
            SecurityAudits.Add(new(SecurityAudits.Count + 1, actorStaffId, targetStaffId, null, "SUSPEND_USER", "SUCCESS", DateTime.UtcNow));
            return Task.FromResult(true);
        }

        public Task<bool> UnsuspendUserAsync(string targetStaffId, string actorStaffId)
        {
            if (Stored is null || Stored.TokenVersion == int.MaxValue || Stored.IsAdmin || Stored.ApprovalStatus != "SUSPENDED" ||
                !string.Equals(Stored.StaffId, targetStaffId, StringComparison.OrdinalIgnoreCase))
                return Task.FromResult(false);
            Stored = Stored with { ApprovalStatus = "APPROVED", TokenVersion = Stored.TokenVersion + 1 };
            SecurityAudits.Add(new(SecurityAudits.Count + 1, actorStaffId, targetStaffId, null, "UNSUSPEND_USER", "SUCCESS", DateTime.UtcNow));
            return Task.FromResult(true);
        }

        public Task<bool> AssignNurseRoomAsync(string nurseStaffId, string roomNumber, string actorStaffId)
        {
            if (Stored is null || Stored.TokenVersion == int.MaxValue || Stored.IsAdmin || Stored.ApprovalStatus != "APPROVED" || Stored.ApprovedRole != "Nurse" ||
                !string.Equals(Stored.StaffId, nurseStaffId, StringComparison.OrdinalIgnoreCase))
                return Task.FromResult(false);
            Stored = Stored with { ManagedRoom = roomNumber.Trim(), TokenVersion = Stored.TokenVersion + 1 };
            SecurityAudits.Add(new(SecurityAudits.Count + 1, actorStaffId, nurseStaffId, null, "ASSIGN_ROOM", "SUCCESS", DateTime.UtcNow));
            return Task.FromResult(true);
        }

        public Task AddCsiRecordAsync(string roomNumber, string fhirJson)
        {
            if (ThrowWrites) throw new IOException("Sensitive storage failure");
            CsiStore.Add(new(CsiStore.Count + 1, roomNumber, fhirJson, DateTime.UtcNow));
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<CsiRecord>> GetCsiRecordsByRoomAsync(string roomNumber, int limit) =>
            Task.FromResult<IReadOnlyList<CsiRecord>>(
                CsiStore.Where(c => c.RoomNumber == roomNumber).OrderByDescending(c => c.RecordedAt).ThenByDescending(c => c.Id).Take(Math.Clamp(limit, 1, 100)).ToList());
    }
}
