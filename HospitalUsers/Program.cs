using HospitalUsers.Data;
using HospitalUsers.Forms;
using HospitalUsers.Services;

namespace HospitalUsers;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.ThreadException += (_, _) => MessageBox.Show("Không thể hoàn tất thao tác. Vui lòng thử lại.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        if (args.Length == 2 && args[0] == "--self-test")
        {
            Diagnostics.SelfTest.Run(args[1]);
            return;
        }
        var repository = new UserRepository(() => Environment.GetEnvironmentVariable("HOSPITAL_DB_CONNECTION") ?? "");
        Application.Run(new LoginForm(new AuthService(repository)));
    }
}
