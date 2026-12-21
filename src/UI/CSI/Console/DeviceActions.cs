using System.Text.Json;
using Hospital.Csi;
using HospitalUsers.Forms.CsiControls;
using HospitalUsers.Services;

namespace HospitalUsers.Forms;

internal sealed partial class CsiForm
{
    private Form? dialog;

    // Cancellation cannot retract a dispatched command. The outcome state lives
    // on the API client (one authenticated session) so this generic warning
    // survives console close/reopen and follow-up failures, while retaining no
    // raw identifiers, room names, proposal codes, receipts, or key material.
    private void ShowPendingNotice()
    {
        if (!CheckLogin()) return;
        var kind = api.CsiPending;
        if (kind is null) return;
        retryNotice.Visible = true;
        retryNotice.AccessibleName = retryNotice.Text = kind == CsiPendingKind.Confirmed
            ? "Máy chủ đã xác nhận thay đổi nhưng chưa làm mới được. Hãy kiểm tra trước khi thử lại."
            : "Chưa rõ kết quả. Hãy kiểm tra trước khi thử lại.";
    }

    private bool canConfirm;
    private bool confirming;
    private readonly Button confirmTransfer = ActionButton("Xác nhận chuyển phòng");
    private readonly Label receipt = new()
    {
        AutoSize = true, ForeColor = CsiDesign.Teal, Visible = false, UseMnemonic = false,
        LiveSetting = System.Windows.Forms.Automation.AutomationLiveSetting.Polite
    };

    private void SetConfirmation(bool allowed)
    {
        canConfirm = allowed;
        if (!allowed && dialog is DeviceDialog { IsConfirmation: true }) dialog.Close();
        if (!allowed && confirmTransfer.ContainsFocus) ActiveControl = appointments;
        confirmTransfer.Visible = allowed;
    }

    private void Execute(NodeHealth node, string operation) => Prompt(node, operation);
    private void ConfirmTransfer() => Prompt(null, "confirm");

    private async void Prompt(NodeHealth? node, string operation)
    {
        if (!CheckLogin() || active != null || dialog != null || ExpireIfDue() || displayed == null) return;
        var access = displayed.Access;
        if (node == null ? !canConfirm : !DeviceDialog.Eligible(displayed, access, node, operation)) return;

        DeviceRequest? change;
        using (var prompt = new DeviceDialog(access, node, operation, Font))
        {
            dialog = prompt;
            try
            {
                if (prompt.ShowDialog(this) != DialogResult.OK) return;
                change = prompt.Request();
            }
            finally { dialog = null; }
        }
        if (!CheckLogin() || ExpireIfDue() || displayed == null || change == null) return;
        if (active != null || !change.Allowed(displayed, canConfirm))
        {
            receiptStarted = clock.GetTimestamp();
            receipt.Text = "Dữ liệu đang thay đổi. Hãy kiểm tra lại trước khi thao tác.";
            receipt.Visible = true;
            return;
        }
        await RefreshAsync(change);
    }

    private async Task<string> SubmitAsync(DeviceRequest change, long started, CancellationToken ct)
    {
        if (ExpireIfDue() || displayed == null || !change.Allowed(displayed, canConfirm))
            throw new InvalidOperationException();

        var options = await api.ConsoleAccessAsync(change.Access.Fleet, ct);
        CheckRequest(ct);
        var access = options.SingleOrDefault(a => selected == (a.Appointment, a.Fleet));
        if (access == null || !ConsoleSnapshot.SameScope(access, change.Access)) throw new InvalidOperationException();
        var fresh = await ConsoleSnapshot.ReadAsync(api, access, clock, started, ct,
            lifetime => readingWindow = (started, lifetime));
        CheckRequest(ct);
        bool power = change is TransferConfirmation && await api.CanConfirmAsync(access, ct);
        CheckRequest(ct);
        if (ExpireIfDue() || displayed == null || !change.Allowed(displayed, canConfirm) ||
            !change.Allowed(fresh, power) || clock.GetElapsedTime(started) >= fresh.Lifetime)
            throw new InvalidOperationException();

        JsonElement reply;
        try
        {
            reply = await api.ConsoleRequestAsync<JsonElement>(access.Appointment, change.Path, ct,
                change.Body, () => api.CsiMarkDispatched(access, login), change.Expected, login);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is System.Net.HttpStatusCode.BadRequest or
            System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden or
            System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Conflict)
        {
            // The server explicitly rejected this command: definitive, not uncertain.
            if (CheckLogin()) api.CsiMarkRejected();
            throw;
        }
        CheckRequest(ct);
        if (ExpireIfDue()) throw new OperationCanceledException(ct);
        var message = change.Receipt(reply);
        // The server confirmed the change; the receipt itself is only ever shown
        // after a fresh same-scope refresh, never retained in the generic notice.
        api.CsiMarkConfirmed(access);
        Clear("Đang đồng bộ…", CsiTone.Neutral);
        return message;
    }
}
