using HospitalUsers.Data;
using HospitalUsers.Forms;
using HospitalUsers.Services;

namespace HospitalUsers;

internal static class Program
{
    private const string StableApiUrl = "https://api.uitenglishclub.link";

    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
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
        if (args.Length == 2 && args[0] == "--authenticator-ui-test")
        {
            Diagnostics.AuthenticatorUiTest.Run(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--ui-test")
        {
            Diagnostics.UiWorkflowTest.Run(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--sql-test")
        {
            Diagnostics.SqlIntegrationTest.Run(args[1]);
            return;
        }
        Application.ThreadException += (_, _) => MessageBox.Show("Không thể hoàn tất thao tác. Vui lòng thử lại.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        if (args.Length == 2 && args[0] == "--self-test")
        {
            Diagnostics.SelfTest.Run(args[1]);
            return;
        }
        var apiUrl = Environment.GetEnvironmentVariable("HOSPITAL_API_URL");
        var configPath = Path.Combine(AppContext.BaseDirectory, "hospital-client.json");
#if CLIENT_DISTRIBUTION
        // A downloaded standalone client always defaults to the public API.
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
                MessageBox.Show("Hãy đặt ApiUrl thành địa chỉ HTTPS của máy chủ trong hospital-client.json cạnh ứng dụng.", "Cấu hình máy chủ");
                return;
            }
        }
        var databaseConnection = Environment.GetEnvironmentVariable("HOSPITAL_DB_CONNECTION");
#if CLIENT_DISTRIBUTION
        databaseConnection = null;
#endif
        if (string.IsNullOrWhiteSpace(apiUrl) && string.IsNullOrWhiteSpace(databaseConnection))
            apiUrl = StableApiUrl;
        if (!string.IsNullOrWhiteSpace(apiUrl))
        {
            try
            {
                using var api = new HospitalApiClient(apiUrl);
                Application.Run(new LoginForm(api));
            }
            catch (Exception ex) when (ex is ArgumentException or UriFormatException)
            {
                MessageBox.Show("Địa chỉ máy chủ không hợp lệ. Hãy kiểm tra HOSPITAL_API_URL (yêu cầu HTTPS).", "Cấu hình máy chủ");
            }
            return;
        }
        var repository = new UserRepository(() => databaseConnection ?? "");
        Application.Run(new LoginForm(new AuthService(repository)));
    }
}
