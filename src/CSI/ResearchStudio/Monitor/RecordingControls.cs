namespace Csi.Research.Studio;

// One capture per Live session. The host drains the entire owner on stop so
// no queued frame or delayed acknowledgement can cross study boundaries.
internal sealed class RecordingControls : FlowLayoutPanel
{
    internal readonly TextBox Study = new() { Width = 144 };
    internal readonly ComboBox Model = new StudioComboBox() { Width = 105, DropDownStyle = ComboBoxStyle.DropDownList };
    internal readonly CheckBox Consent = new() { AutoSize = true, MaximumSize = new(142, 0) };
    internal readonly Button Start = new() { AutoSize = true, Tag = StudioRoles.Button };
    internal readonly Button Stop = new() { AutoSize = true, Tag = StudioRoles.Button };
    private readonly Label notice = new() { AutoSize = true, MaximumSize = new(146, 0) };
    private readonly StudioWindow host;
    private StudioSession? owner;
    private Task<bool>? stopping;
    private string state = "idle";
    private bool vi;

    internal RecordingControls(StudioWindow window)
    {
        host = window;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        WrapContents = true;
        MaximumSize = new(500, 0);
        Tag = StudioRoles.Surface;
        Model.Items.AddRange(["—", "V1", "V2"]);
        Model.SelectedIndex = 0;
        Controls.AddRange([Study, Model, Consent, Start, Stop, notice]);
        Study.TextChanged += (_, _) => ResetConsent();
        Model.SelectedIndexChanged += (_, _) => ResetConsent();
        Consent.CheckedChanged += (_, _) => RefreshState();
        Start.Click += async (_, _) => await BeginAsync();
        Stop.Click += async (_, _) => await StopAsync();
        foreach (Control child in Controls)
            child.Enter += (_, _) => (host.ContentPanel.Controls.OfType<MonitorPage>().FirstOrDefault())?.ScrollControlIntoView(child);
        UpdateState();
    }

    private void ResetConsent()
    {
        Consent.Checked = false;
        RefreshState();
    }

    internal void UpdateState()
    {
        if (IsDisposed || Disposing) return;
        vi = host.Settings.Language == StudioLanguage.Vietnamese;
        Study.PlaceholderText = Study.AccessibleName = vi ? "Thư mục nghiên cứu" : "Study folder";
        Model.AccessibleName = vi ? "Mô hình (— là không)" : "Model (— means none)";
        Consent.Text = vi ? "Cho phép thu và ghi tín hiệu CSI một lần" : "Allow CSI capture and recording once";
        Start.Text = vi ? "Bắt đầu ghi" : "Start recording";
        Stop.Text = vi ? "Dừng (Esc)" : "Stop (Esc)";
        Visible = !host.LanView && host.Session?.Mode == ResearchMode.Live;
        if (owner != null && owner != host.Session)
        {
            owner = null;
            stopping = null;
            state = "idle";
            Study.Clear();
            Model.SelectedIndex = 0;
        }
        if (host.Session?.RunningBackend == null)
        {
            Study.Clear();
            if (state is "starting" or "recording") state = "ended";
        }
        ResetConsent();
    }

    private void RefreshState()
    {
        if (IsDisposed || Disposing) return;
        bool ready = !host.LanView && host.Session is { Mode: ResearchMode.Live, RunningBackend: not null,
            Cancellation.IsCancellationRequested: false } && owner == null;
        Model.Enabled = Study.Enabled = ready;
        Consent.Enabled = ready && Model.SelectedIndex >= 0 && Path.IsPathFullyQualified(Study.Text);
        Start.Enabled = Consent.Enabled && Consent.Checked;
        Stop.Enabled = owner != null && stopping == null && state is "starting" or "recording";
        notice.Text = state switch
        {
            "starting" => vi ? "Đang bắt đầu…" : "Starting…",
            "recording" => vi ? "Đang ghi. Rời trang sẽ dừng." : "Recording. Leaving stops capture.",
            "stopping" => vi ? "Đang dừng…" : "Stopping…",
            "failed" => vi ? "Chưa xác nhận dừng" : "Stop unconfirmed",
            "ended" => vi ? "Đã ngắt. Kết nối lại trong Chẩn đoán." : "Disconnected. Restart in Diagnostics.",
            "rejected" => vi ? "Không thể ghi. Kết nối lại trong Chẩn đoán." : "Recording failed. Restart in Diagnostics.",
            _ => vi ? "Nhập đường dẫn đầy đủ. Rời trang sẽ dừng." : "Enter a full path. Leaving ends recording."
        };
    }

    internal async Task BeginAsync()
    {
        if (host.LanView || !Start.Enabled || !Consent.Checked || owner != null || host.CurrentPageId != MonitorPage.PageId ||
            host.Session is not { Mode: ResearchMode.Live, RunningBackend: { } backend } session ||
            session.Cancellation.IsCancellationRequested) return;
        var study = Study.Text;
        string model = Model.SelectedIndex switch { 1 => "v1", 2 => "v2", _ => "none" };
        owner = session;
        state = "starting";
        ResetConsent();
        bool accepted;
        try { accepted = (await backend.StartRecordingAsync(study, model, true, true, session.Cancellation)).Ok; }
        catch (Exception) { accepted = false; }
        if (owner != session || stopping != null || IsDisposed || Disposing) return;
        if (!accepted || session.Cancellation.IsCancellationRequested)
        {
            if (await StopAsync() && !IsDisposed && owner == session) { state = "rejected"; RefreshState(); }
            return;
        }
        state = "recording";
        RefreshState();
    }

    internal Task<bool> StopAsync()
    {
        if (stopping != null) return stopping;
        if (owner == null)
        {
            if (!IsDisposed) { Study.Clear(); ResetConsent(); }
            return Task.FromResult(true);
        }
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        stopping = completion.Task;
        _ = DrainAsync(owner, completion);
        return completion.Task;
    }

    private async Task DrainAsync(StudioSession session, TaskCompletionSource<bool> completion)
    {
        bool clean = false;
        try
        {
            state = "stopping";
            RefreshState();
            clean = await host.EndRecordingAsync(session);
        }
        catch (Exception) { clean = false; }
        finally
        {
            completion.TrySetResult(clean);
            if (!IsDisposed && owner == session)
            {
                state = clean ? "ended" : "failed";
                RefreshState();
            }
        }
    }
}
