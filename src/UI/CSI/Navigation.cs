using Hospital.Csi;
using HospitalUsers.Services;

namespace HospitalUsers.Forms;

public partial class MainForm
{
    private readonly Button console = new() { Text = "Bảng CSI", Visible = false };
}

internal static class CsiNavigation
{
    // Fleet-only staff can use the private login without opening the account dashboard.
    internal static async Task<bool> FleetOnly(Form owner, HospitalApiClient api)
    {
        try
        {
            var fleet = await api.ConsoleAccessAsync(true, default);
            if (fleet.Length == 0 || (await api.GetAccountAccessAsync()).Appointments.Length != 0 || owner.IsDisposed)
                return false;
            using var form = new CsiForm(api, fleet);
            form.ShowDialog(owner);
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or
            System.Text.Json.JsonException or InvalidOperationException) { return false; }
    }

    internal static void Attach(Form owner, Control container, Button button, HospitalApiClient api, Action layout)
    {
        container.Controls.Add(button);
        var timer = new System.Windows.Forms.Timer { Interval = 30000 };
        var lifetime = new CancellationTokenSource();
        var ct = lifetime.Token;
        ConsoleAccess[] options = [];
        owner.Disposed += (_, _) => { timer.Dispose(); lifetime.Cancel(); lifetime.Dispose(); };
        owner.Shown += async (_, _) => await Discover();
        timer.Tick += async (_, _) => await Discover();
        button.Click += (_, _) =>
        {
            if (options.Length == 0) return;
            using var form = new CsiForm(api, options);
            form.ShowDialog(owner);
        };

        async Task Discover()
        {
            timer.Stop();
            try
            {
                options = [.. await api.ConsoleAccessAsync(false, ct), .. await api.ConsoleAccessAsync(true, ct)];
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
            {
                options = [];
            }
            if (ct.IsCancellationRequested) return;
            button.Visible = options.Length > 0;
            layout();
            timer.Start();
        }
    }
}
