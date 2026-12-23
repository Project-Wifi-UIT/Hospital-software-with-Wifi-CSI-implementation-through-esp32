using Csi.Research.Studio;

namespace HospitalUsers.Forms;

internal sealed partial class CsiForm
{
    private const string Listen = "Xem CSI trực tiếp";
    private readonly Button radio = ActionButton(Listen);
    private StudioSession? receiver;
    private CancellationTokenSource? preparing;
    private Task<bool> released = Task.FromResult(true);

    private bool PairAllowed => !stopped && HasStudioAccess() && HasRadioPair(displayed!);

    private void UpdateRadioButton()
    {
        radio.Visible = PairAllowed && studio == null;
        radio.Enabled = !openingStudio && preparing == null && released.IsCompletedSuccessfully && released.Result;
    }

    private void StopRadio()
    {
        preparing?.Cancel();
        if (receiver is { } previous)
        {
            receiver = null;
            released = previous.StopAsync();
        }
        fleet.Radio = null;
        radio.Text = Listen;
    }

    private async Task ToggleRadioAsync()
    {
        if (receiver != null)
        {
            StopRadio();
            UpdateRadioButton();
            return;
        }
        if (active != null || openingStudio || preparing != null || studio != null ||
            !PairAllowed || !CheckLogin() || ExpireIfDue()) return;
        using var attempt = new CancellationTokenSource();
        preparing = attempt;
        UpdateRadioButton();
        try
        {
            var scope = displayed!.Access;
            if (!await released || attempt.IsCancellationRequested) return;
            await RefreshAsync();
            if (attempt.IsCancellationRequested || !PairAllowed ||
                !ConsoleSnapshot.SameScope(scope, displayed!.Access)) return;
            var next = await StudioLauncher.PrepareFleetReceiverAsync(this, attempt.Token);
            if (next == null)
            {
                if (!attempt.IsCancellationRequested) radio.Text = "Kiểm tra kết nối LAN · Thử lại";
                return;
            }
            if (attempt.IsCancellationRequested || !CheckLogin() || ExpireIfDue() || !PairAllowed)
            {
                await next.StopAsync();
                return;
            }
            receiver = next;
            radio.Text = "Đang kết nối · Dừng";
            next.Updated += snapshot =>
            {
                if (receiver != next || !CheckLogin() || ExpireIfDue()) return;
                if (snapshot.State == StudioState.Starting) return;
                if (snapshot.State != StudioState.Running)
                {
                    StopRadio();
                    radio.Text = "Mất kết nối CSI · Thử lại";
                    return;
                }
                radio.Text = "Dừng CSI trực tiếp";
                ReceiveRadio(snapshot);
            };
            next.Start();
        }
        finally
        {
            preparing = null;
            if (!stopped) UpdateRadioButton();
        }
    }

    private void ReceiveRadio(StudioSnapshot snapshot)
    {
        if (!PairAllowed) return;
        fleet.Radio ??= new FleetRadio(clock);
        foreach (var signal in snapshot.Signals) fleet.Radio.Add(signal);
    }

    private void ObserveStudio(StudioWindow window)
    {
        window.SnapshotReceived += snapshot =>
        {
            if (studio != window) return;
            if (window.IsLanLive && snapshot.State == StudioState.Running)
                ReceiveRadio(snapshot);
            else fleet.Radio = null;
        };
        window.Disposed += (_, _) =>
        {
            if (studio != window) return;
            studio = null;
            fleet.Radio = null;
            if (!stopped) UpdateRadioButton();
        };
    }
}
