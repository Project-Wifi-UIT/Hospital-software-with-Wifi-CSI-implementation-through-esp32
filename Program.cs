namespace HospitalManagement;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        using var form = new MainForm();
        if (args.Length == 2 && args[0] == "--capture-ui") form.CapturePreviews(args[1]);
        else Application.Run(form);
    }
}
