// Mo ban xem thu giao dien hoac xuat anh bang --capture-ui.
// Day la chuong trinh rieng, khong dang nhap vao API that.
namespace HospitalManagement;

internal static class Program
{
    [STAThread]
    // Khoi chay giao dien xem truoc hoac xuat anh PNG khi truyen tham so --capture-ui
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        using var form = new MainForm();
        if (args.Length == 2 && args[0] == "--capture-ui") form.CapturePreviews(args[1]);
        else Application.Run(form);
    }
}
