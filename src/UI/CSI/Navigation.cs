using System.Net;
using Hospital.Csi;
using HospitalUsers.Services;

namespace HospitalUsers.Forms;

public partial class MainForm
{
    private readonly Button console = new() { Text = "Bảng CSI", Visible = false };
}

internal static class CsiNavigation
{
    // Direct private entry is for users without account administration appointments.
    // A fleet appointment neither grants nor suppresses independent nursing access.
    private static async Task<CsiForm?> PrivateConsoleAsync(HospitalApiClient api, CancellationToken ct)
    {
        var login = api.CsiTokenFingerprint();
        bool SameLogin()
        {
            ct.ThrowIfCancellationRequested();
            return login.AsSpan().SequenceEqual(api.CsiTokenFingerprint());
        }

        var fleet = await api.ConsoleAccessAsync(true, ct);
        if (!SameLogin() || (await api.GetAccountAccessAsync()).Appointments is not { Length: 0 }) return null;
        if (!SameLogin()) return null;

        var choices = fleet.Where(HospitalApiClient.IsDashboardChoice).ToList();
        var clinical = await OptionalNursingAsync(api.ConsoleAccessAsync(false, ct), []);
        if (!SameLogin()) return null;
        foreach (var nurse in clinical)
        {
            bool allowed = await OptionalNursingAsync(api.CanConfirmAsync(nurse, ct), false);
            if (!SameLogin()) return null;
            if (allowed) choices.Add(nurse);
        }
        return choices.Count == 0 ? null : new CsiForm(api, choices.ToArray(), TimeProvider.System, fleetOnly: true);
    }

    // A failed nursing lookup excludes only the choices it would have authorized.
    // Authentication failure or cancellation invalidates the entire entry attempt.
    private static async Task<T> OptionalNursingAsync<T>(Task<T> lookup, T unavailable)
    {
        try { return await lookup; }
        catch (Exception ex) when (CsiForm.IsRequestFailure(ex) && ex is not OperationCanceledException &&
            ex is not HttpRequestException { StatusCode: HttpStatusCode.Unauthorized })
        {
            return unavailable;
        }
    }

    internal static async Task<bool> FleetOnly(Form owner, HospitalApiClient api)
    {
        using var lifetime = new CancellationTokenSource();
        void Stop(object? sender, EventArgs e) => lifetime.Cancel();
        owner.Disposed += Stop;
        try
        {
            using var form = await PrivateConsoleAsync(api, lifetime.Token);
            if (form == null || owner.IsDisposed) return false;
            form.ShowDialog(owner);
            return true;
        }
        catch (Exception ex) when (CsiForm.IsRequestFailure(ex)) { return false; }
        finally { owner.Disposed -= Stop; }
    }

    internal static void Attach(Form owner, Control container, Button button, HospitalApiClient api, Action layout)
    {
        string defaultLabel = button.Text;
        container.Controls.Add(button);
        var timer = new System.Windows.Forms.Timer { Interval = 30000 };
        var lifetime = new CancellationTokenSource();
        var ct = lifetime.Token;
        ConsoleAccess[] options = [];
        byte[]? optionsLogin = null;
        bool busy = false;

        bool SameLogin(byte[]? login) => login.AsSpan().SequenceEqual(api.CsiTokenFingerprint());

        void ClearOptions()
        {
            options = [];
            optionsLogin = null;
            button.Visible = false;
        }

        void Detach(object? sender, EventArgs e)
        {
            owner.Disposed -= Detach;
            timer.Dispose();
            try { lifetime.Cancel(); }
            finally { lifetime.Dispose(); }
        }
        owner.Disposed += Detach;
        owner.Shown += async (_, _) => await Discover();
        timer.Tick += async (_, _) => await Discover();
        button.Click += async (_, _) =>
        {
            if (busy || ct.IsCancellationRequested || options.Length == 0) return;
            if (!SameLogin(optionsLogin))
            {
                ClearOptions();
                layout();
                return;
            }
            timer.Stop();
            busy = true;
            try
            {
                using var form = new CsiForm(api, options);
                form.ShowDialog(owner);
            }
            finally { busy = false; }
            await Discover();
        };

        async Task Discover()
        {
            if (busy || ct.IsCancellationRequested) return;
            busy = true;
            timer.Stop();
            var login = api.CsiTokenFingerprint();
            if (!login.AsSpan().SequenceEqual(optionsLogin)) ClearOptions();
            try
            {
                var clinical = await api.ConsoleAccessAsync(false, ct);
                ct.ThrowIfCancellationRequested();
                if (!SameLogin(login)) throw new OperationCanceledException();
                var fleet = await api.ConsoleAccessAsync(true, ct);
                ct.ThrowIfCancellationRequested();
                if (!SameLogin(login)) throw new OperationCanceledException();
                options = [.. clinical, .. fleet.Where(HospitalApiClient.IsDashboardChoice)];
                optionsLogin = login;
            }
            catch (Exception ex) when (CsiForm.IsRequestFailure(ex))
            {
                if (!ct.IsCancellationRequested) ClearOptions();
            }
            finally { busy = false; }
            if (ct.IsCancellationRequested) return;
            button.Text = options.Length > 0 && options.All(a => a.Fleet) ? "Thiết bị ESP32" : defaultLabel;
            button.Visible = options.Length > 0;
            layout();
            if (!ct.IsCancellationRequested) timer.Start();
        }
    }
}
