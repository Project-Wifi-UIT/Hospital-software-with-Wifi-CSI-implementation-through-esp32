// Mo ung dung Windows va chon cach ket noi may chu.
// Che do thu va che do quan tri duoc chon bang tham so khi chay.

using HospitalUsers.Forms;
using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalUsers;

internal static class Program
{
    internal const string StableApiUrl = "https://api.uitenglishclub.link";

    // Only approved clinical workers can enter the public staff client.
    internal static bool CanOpenWorker(User? user) =>
        user is { IsAdmin: false, ApprovalStatus: "APPROVED", ApprovedRole: "Doctor" or "Nurse" };

    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
#if Patient_CLIENT || Worker_CLIENT
        // The public clients have fixed entry points, including when run without their launcher.
        if (args.Length != 0) return;
        Application.ThreadException += (_, _) => MessageBox.Show("Không thể hoàn tất thao tác. Vui lòng thử lại.", "Hospital App");
#if Patient_CLIENT
        using var patientApi = new PatientPortalApiService(StableApiUrl);
        using var login = new PatientLoginForm(patientApi);
        login.OnLoginSucceededAsync = (patient, service) =>
        {
            using var portal = new PatientPortalForm(patient, service as IPatientPortalService ?? PatientPortalAuthService.Shared,
                ReferenceEquals(service, patientApi) ? patientApi : null);
            portal.ShowDialog(login);
            return Task.CompletedTask;
        };
        Application.Run(login);
#else
        using var workerApi = new HospitalApiClient(StableApiUrl);
        Application.Run(new LoginForm(workerApi));
#endif
#else
        // Che do --admin ket noi thang toi IP Tailscale cong 18082 va mo thang luong quan tri.
        if (args.Length > 0 && args[0] == "--admin")
        {
            try
            {
                if (args.Length != 2) throw new ArgumentException("Usage: HospitalUsers --admin http://SERVER_TAILSCALE_IP:18082");
                using var privateApi = new HospitalApiClient(args[1], privateAdmin: true);
                Application.Run(new LoginForm(privateApi, adminOnly: true));
            }
            catch (ArgumentException ex)
            {
                MessageBox.Show(ex.Message, "Admin connection");
            }
            return;
        }
        // Cac co kiem thu tu dong: chup giao dien MFA, kiem thu UI, kiem thu SQL va tu kiem tra.
        if (args.Length == 2 && args[0] == "--authenticator-ui-test")
        {
            Diagnostics.AuthenticatorUiTest.Run(args[1]);
            return;
        }
        if (args is ["--admin-dashboard-test"])
        {
            Diagnostics.UiWorkflowTest.CheckDashboardLogs();
            return;
        }
        if (args.Length == 2 && args[0] == "--ui-test")
        {
            Diagnostics.UiWorkflowTest.Run(args[1]);
            return;
        }
        // v0.9.0 - Da xoa nhanh --self-test vi server smoke suite nam quyen kiem thu session
        if (args.Length == 2 && args[0] == "--sql-test")
        {
            Diagnostics.SqlIntegrationTest.Run(args[1]);
            return;
        }
#if !CLIENT_DISTRIBUTION
        // Che do xem thu giao dien Admin cuc bo (khong can may chu hay tai khoan Admin that; bi loai bo trong ban phat hanh).
        if (args.Length == 1 && args[0] == "--admin-ui-preview")
        {
            var demoAdmin = new User(
                UserId: 1,
                StaffId: "BV-AD01",
                FullName: "Nguyễn Minh Quản (Xem thử)",
                Email: "admin.demo@hospitalX.vn",
                Department: "Ban quản trị",
                RequestedRole: "Doctor",
                Phone: "0909123456",
                Consent: true,
                CreatedAt: DateTime.Now.AddMonths(-6),
                LastLogin: DateTime.Now,
                Salt: "",
                PasswordHash: "",
                IsAdmin: true,
                ApprovalStatus: "APPROVED",
                ApprovedRole: "Doctor");
            var logService = new SimulatedAdminLogService();
            var userService = new SimulatedUserManagementService(logService);
            var pendingAdminService = new SimulatedPendingAdminService(userService);
            Application.Run(new AdminDashboardForm(demoAdmin, pendingAdminService, logService, userService, standaloneSession: true));
            return;
        }
#endif
        Application.ThreadException += (_, _) => MessageBox.Show("Không thể hoàn tất thao tác. Vui lòng thử lại.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        // Doc dia chi API tu bien moi truong hoac hospital-client.json; ban phat hanh luon uu tien API cong khai.
        var apiUrl = Environment.GetEnvironmentVariable("HOSPITAL_API_URL");
        var configPath = Path.Combine(AppContext.BaseDirectory, "hospital-client.json");
#if CLIENT_DISTRIBUTION
        // A downloaded standalone client always defaults to the public API.
        // Ban dong goi phat hanh cho nguoi dung luon tro ve API HTTPS cong khai mac dinh.
        apiUrl = StableApiUrl;
#endif
        if (File.Exists(configPath))
        {
            try
            {
                using var config = System.Text.Json.JsonDocument.Parse(File.ReadAllText(configPath));
                if (string.IsNullOrWhiteSpace(apiUrl)) apiUrl = config.RootElement.GetProperty("ApiUrl").GetString();
                if (!Uri.TryCreate(apiUrl, UriKind.Absolute, out var endpoint) || endpoint.Scheme != "https" ||
                    endpoint.UserInfo.Length > 0 || endpoint.Query.Length > 0 || endpoint.Fragment.Length > 0)
                    throw new FormatException();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
            {
                // v0.9.0 - Cap nhat thong bao cau hinh de chi ra hospital-client.json, HOSPITAL_API_URL va Start-InternetApp.ps1
                MessageBox.Show("Hay dat ApiUrl thanh dia chi HTTPS cua may chu trong hospital-client.json hoac bien moi truong HOSPITAL_API_URL. Su dung Start-InternetApp.ps1 de chay ung dung.", "Cau hinh may chu");
                return;
            }
        }
        try
        {
            using var api = new HospitalApiClient(string.IsNullOrWhiteSpace(apiUrl) ? StableApiUrl : apiUrl);
            Application.Run(new LoginForm(api));
        }
        catch (Exception ex) when (ex is ArgumentException or UriFormatException)
        {
            // v0.9.0 - Cap nhat thong bao dia chi may chu khong hop le
            MessageBox.Show("Dia chi may chu khong hop le. Hay kiem tra hospital-client.json (ApiUrl) hoac HOSPITAL_API_URL (yeu cau HTTPS). Su dung Start-InternetApp.ps1 de chay ung dung.", "Cau hinh may chu");
        }
#endif
    }
}
