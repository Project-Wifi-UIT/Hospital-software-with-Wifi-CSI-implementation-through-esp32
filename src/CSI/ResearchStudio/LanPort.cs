using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace Csi.Research.Studio;

internal static class LanPort
{
    internal enum State { Available, Unavailable, Reserved, Declined, RestartFailed }
    private static readonly object gate = new();

    internal static State Probe()
    {
        try
        {
            using var socket = new UdpClient { ExclusiveAddressUse = true };
            socket.Client.Bind(new IPEndPoint(IPAddress.Parse("192.168.1.100"), 55101));
            return State.Available;
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AccessDenied)
        {
            // WSAEACCES can also mean another listener holds an exclusive socket.
            return RunHelper(false);
        }
        catch (SocketException) { return State.Unavailable; }
    }

    // Only the fixed, embedded repair runs elevated. Never elevate Studio, a user
    // script, the configured interpreter, or any command supplied by LAN settings.
    internal static State RunHelper(bool repair)
    {
        try
        {
            using var script = typeof(LanPort).Assembly.GetManifestResourceStream("LanPort.ps1");
            if (script == null) return State.Unavailable;
            using var reader = new StreamReader(script);
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,
                @"WindowsPowerShell\v1.0\powershell.exe"))
            {
                WorkingDirectory = Environment.SystemDirectory,
                UseShellExecute = repair,
                Verb = repair ? "runas" : "",
                CreateNoWindow = !repair,
                WindowStyle = ProcessWindowStyle.Hidden,
                ArgumentList = { "-NoProfile", "-NonInteractive", "-Command",
                    "& {\n" + reader.ReadToEnd() + "\n}" + (repair ? " -Repair" : "") }
            };
            using var process = Process.Start(start);
            // Never kill an approved repair while WinNAT might be stopped.
            if (process == null) return State.Unavailable;
            if (repair) process.WaitForExit();
            else if (!process.WaitForExit(10000)) return State.Unavailable;
            return process.ExitCode switch
            {
                0 => State.Available,
                2 when !repair => State.Reserved,
                3 when repair => State.RestartFailed,
                _ => State.Unavailable
            };
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return State.Declined;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException
            or UnauthorizedAccessException or InvalidOperationException)
        {
            return State.Unavailable;
        }
    }

    internal static Task<bool> EnsureAsync(StudioWindow window, CancellationToken ct)
        => EnsureAsync(window, window.Settings.Language == StudioLanguage.Vietnamese, ct);

    internal static async Task<bool> EnsureAsync(Form window, bool vi, CancellationToken ct)
    {
        bool Confirm() => MessageBox.Show(window, vi
            ? "Windows đang dành riêng cổng UDP 55101. Cho phép sửa với quyền quản trị? WinNAT sẽ khởi động lại và có thể tạm ngắt mạng máy ảo và container."
            : "Windows reserved UDP 55101. Repair it with administrator access? Restarting WinNAT may briefly interrupt networking for virtual machines and containers.",
            window.Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        try
        {
            var state = await CheckAsync(Probe, Confirm, () => RunHelper(true), ct);
            if (ct.IsCancellationRequested || window.IsDisposed) return false;
            if (state == State.RestartFailed)
                MessageBox.Show(window, vi
                    ? "Không thể khởi động lại WinNAT. Hãy yêu cầu quản trị viên khởi động dịch vụ WinNAT và kiểm tra mạng máy ảo và container."
                    : "WinNAT did not restart. Ask an administrator to start the WinNAT service and verify networking for virtual machines and containers.",
                    window.Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            else if (state == State.Unavailable)
                MessageBox.Show(window, vi
                    ? "Không thể mở UDP 192.168.1.100:55101. Kiểm tra địa chỉ IP, trình thu khác và dịch vụ WinNAT rồi chọn lại Live."
                    : "Cannot open UDP 192.168.1.100:55101. Check the local IP address, other receivers and the WinNAT service, then select Live again.",
                    window.Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return state == State.Available;
        }
        catch (OperationCanceledException) { return false; }
    }

    internal static async Task<State> CheckAsync(Func<State> probe, Func<bool> confirm,
        Func<State> repair, CancellationToken ct)
    {
        // A closing window may release navigation while the elevated process is
        // restoring networking. Another window must still wait for the process.
        Task<State> Run(Func<State> action) => Task.Run(() =>
        {
            lock (gate)
            {
                ct.ThrowIfCancellationRequested();
                return action();
            }
        }, ct).WaitAsync(ct);

        var state = await Run(probe);
        ct.ThrowIfCancellationRequested();
        if (state != State.Reserved) return state;
        if (!confirm()) return State.Declined;
        var result = await Run(repair);
        if (result != State.Available) return result;
        // Verify as the original user. The elevated helper may have different permissions.
        return await Run(probe) == State.Available ? State.Available : State.Unavailable;
    }
}
