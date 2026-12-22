using System.Net;
using System.Text.Json;
using Hospital.Csi;
using Csi.Research.Studio;
using HospitalUsers.Forms.CsiControls;
using HospitalUsers.Services;

namespace HospitalUsers.Forms;

internal sealed partial class CsiForm : Form
{
    private readonly HospitalApiClient api;
    private readonly TimeProvider clock;
    // Direct private entry may include independently verified nursing appointments.
    private readonly HashSet<Guid>? privateNursing;
    private readonly Font body = CsiDesign.Body();
    private readonly ComboBox appointments = new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill,
        AccessibleName = "Chọn nhiệm vụ", TabIndex = 0
    };
    private readonly Button refresh = ActionButton("Làm mới");
    private readonly Button research = ActionButton("Research Studio");
    private StudioWindow? studio;
    private bool openingStudio;
    private bool studioHasPair;
    private readonly Label retryNotice = new()
    {
        AutoSize = true, Dock = DockStyle.Fill, Visible = false, ForeColor = CsiDesign.Amber,
        AccessibleRole = AccessibleRole.Alert, LiveSetting = System.Windows.Forms.Automation.AutomationLiveSetting.Assertive
    };
    private readonly ClinicalDashboard clinical = new() { Dock = DockStyle.Fill, Visible = false, TabIndex = 1 };
    private readonly FleetDashboard fleet = new() { Dock = DockStyle.Fill, Visible = false, TabIndex = 1 };
    private readonly StatePanel status = new() { Dock = DockStyle.Fill, TabIndex = 1 };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 250 };

    private (Guid Id, bool Fleet)? selected;
    private ConsoleSnapshot? displayed;
    private TimeSpan transport;
    private long lastRefresh;
    private long lastDiscovery;
    private long receiptStarted;
    private readonly byte[]? login;
    private CancellationTokenSource? active;
    private (long Started, TimeSpan Lifetime)? readingWindow;
    private bool pending;
    private bool stopped;
    private bool updatingChoices;

    internal CsiForm(HospitalApiClient client, ConsoleAccess[] choices)
        : this(client, choices, TimeProvider.System, false) { }

    internal CsiForm(HospitalApiClient client, ConsoleAccess[] choices, TimeProvider clock, bool fleetOnly)
    {
        api = client;
        login = api.CsiTokenFingerprint();
        Activated += (_, _) => CheckLogin();
        this.clock = clock;
        if (fleetOnly)
            privateNursing = choices.Where(a => !a.Fleet).Select(a => a.Appointment).ToHashSet();
        // Navigation is a hint only. Never render cached appointment labels on open.
        if (choices.FirstOrDefault() is { } first) selected = (first.Appointment, first.Fleet);
        Text = "Bảng CSI  |  Bệnh viện";
        StartPosition = FormStartPosition.CenterParent;
        Font = body;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = CsiDesign.Stage;
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(16),
            ColumnCount = 2, RowCount = 5, BackColor = Color.White, TabIndex = 0
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        refresh.TabIndex = 1;
        appointments.ForeColor = CsiDesign.Navy;
        appointments.BackColor = Color.White;
        appointments.FlatStyle = FlatStyle.Standard;
        appointments.Margin = new Padding(4, 7, 6, 4);
        header.Controls.Add(appointments, 0, 0);
        header.Controls.Add(refresh, 1, 0);
        header.Controls.Add(retryNotice, 0, 1);
        header.SetColumnSpan(retryNotice, 2);
        header.Controls.Add(confirmTransfer, 0, 2);
        header.SetColumnSpan(confirmTransfer, 2);
        header.Controls.Add(receipt, 0, 3);
        header.SetColumnSpan(receipt, 2);
        research.Visible = false;
        research.TabIndex = 3;
        research.AccessibleName = "Research Studio";
        research.Click += async (_, _) =>
        {
            var window = await PrepareStudioAsync(StudioSettingsStore.ForCurrentUser());
            if (window == null) return;
            if (!window.Visible) window.Show(this);
            if (window.WindowState == FormWindowState.Minimized) window.WindowState = FormWindowState.Normal;
            window.Activate();
        };
        header.Controls.Add(research, 0, 4);
        radio.Visible = false;
        radio.TabIndex = 4;
        radio.Click += async (_, _) => await ToggleRadioAsync();
        header.Controls.Add(radio, 1, 4);
        header.SizeChanged += (_, _) => receipt.MaximumSize = new Size(
            Math.Max(1, header.ClientSize.Width - header.Padding.Horizontal - receipt.Margin.Horizontal), 0);
        confirmTransfer.TabIndex = 2;
        confirmTransfer.Visible = false;
        confirmTransfer.Click += (_, _) => ConfirmTransfer();
        Controls.AddRange([clinical, fleet, status, header]);
        AppForm.FitToWorkingArea(this, 1020, 690, 540, 440, enlargeOnHiRes: true);
        Load += (_, _) => AppForm.FitToWorkingArea(this, 1020, 690, 540, 440, enlargeOnHiRes: true);
        appointments.DropDown += (_, _) => SizeDropDown();
        appointments.SelectedIndexChanged += async (_, _) =>
        {
            if (updatingChoices || stopped) return;
            selected = appointments.SelectedItem is ConsoleAccess a ? (a.Appointment, a.Fleet) : null;
            CancelActive();
            Clear("Đang đồng bộ…", CsiTone.Neutral);
            if (active != null) pending = true;
            else await RefreshAsync();
        };
        Shown += async (_, _) => { timer.Start(); await RefreshAsync(); };
        timer.Tick += async (_, _) => await TickAsync();
        refresh.Click += async (_, _) => await RefreshAsync();
        fleet.ActionRequested += Execute;
        FormClosed += (_, _) => Stop();
        // Reopen within the same authenticated session: surface any pending
        // mutation outcome recorded before the previous console closed.
        ShowPendingNotice();
    }

    private static Button ActionButton(string text) => CsiDesign.PrimaryAction(text);

    private void SizeDropDown()
    {
        var width = appointments.Items.Cast<ConsoleAccess>()
            .Select(a => TextRenderer.MeasureText(a.ToString(), appointments.Font).Width)
            .DefaultIfEmpty().Max() + SystemInformation.VerticalScrollBarWidth + LogicalToDeviceUnits(16);
        appointments.DropDownWidth = Math.Min(Screen.FromControl(this).WorkingArea.Width,
            Math.Max(appointments.Width, width));
    }

    private void SetChoices(ConsoleAccess[] choices)
    {
        if (appointments.Items.Count == choices.Length && appointments.Items.Cast<ConsoleAccess>()
            .Zip(choices, ConsoleSnapshot.SameScope).All(same => same)) return;
        updatingChoices = true;
        appointments.BeginUpdate();
        try
        {
            appointments.DroppedDown = false;
            appointments.Items.Clear();
            appointments.Items.AddRange(choices);
            appointments.SelectedIndex = Array.FindIndex(choices, a => selected == (a.Appointment, a.Fleet));
        }
        finally
        {
            appointments.EndUpdate();
            updatingChoices = false;
        }
    }

    private bool HasStudioAccess() =>
        login is { Length: > 0 } && displayed is { Fleet: not null, Access.Fleet: true } snapshot &&
        HospitalApiClient.IsDashboardChoice(snapshot.Access);

    // Match the two provisioned receivers to the server's WardA-101 deployment.
    private static bool HasRadioPair(ConsoleSnapshot snapshot) =>
        snapshot.Access is { Fleet: true, Manage: true, Role: "DeviceTechnician" } &&
        snapshot.Access.Rooms.Contains("WardA-101") && snapshot.Fleet is { } fleet &&
        new[] { "esp32s3-01", "esp32s3-02" }.All(id => fleet.Nodes.Any(node =>
            node.Device == id && node.Room == "WardA-101" && !node.Retired && !node.Pending));

    // Never launch from a cached navigation choice. Reuse the console's serialized
    // discovery and fleet read, including the login, room scope and expiry checks.
    private async Task<StudioWindow?> PrepareStudioAsync(StudioSettingsStore store)
    {
        if (openingStudio || active != null || dialog != null || !CheckLogin() || ExpireIfDue() ||
            !HasStudioAccess()) return null;
        var scope = displayed!.Access;
        openingStudio = true;
        try
        {
            StopRadio();
            UpdateRadioButton();
            if (!await released || stopped || !CheckLogin() || ExpireIfDue()) return null;
            await RefreshAsync();
            if (!CheckLogin() || ExpireIfDue() || !HasStudioAccess() ||
                !ConsoleSnapshot.SameScope(scope, displayed!.Access)) return null;
            if (studio is not { IsDisposed: false })
            {
                studioHasPair = HasRadioPair(displayed);
                studio = studioHasPair ? StudioLauncher.CreateLanView(store) : StudioLauncher.CreateSynthetic(store);
                ObserveStudio(studio);
            }
            return studio;
        }
        finally { openingStudio = false; if (!stopped) UpdateRadioButton(); }
    }

    private void RevokeStudio()
    {
        StopRadio();
        radio.Visible = false;
        research.Visible = false;
        var window = studio;
        studio = null;
        // Revocation must remove the owned window immediately, even during
        // navigation. Studio disposal cancels navigation and stops its session.
        window?.Dispose();
    }

    private void Clear(string text, CsiTone tone)
    {
        RevokeStudio();
        SetConfirmation(false);
        receipt.Visible = false;
        receipt.Text = "";
        dialog?.Close();
        if (clinical.ContainsFocus || fleet.ContainsFocus)
            ActiveControl = appointments.Items.Count > 0 ? appointments : refresh;
        if (displayed != null)
        {
            if (displayed.Access.Fleet) fleet.ClearView();
            else clinical.ClearView();
            displayed = null;
        }
        clinical.Visible = fleet.Visible = false;
        status.SetStatus(text, tone);
        status.Visible = true;
    }

    private void Bind(ConsoleSnapshot snapshot)
    {
        transport = clock.GetElapsedTime(snapshot.Started);
        if (transport >= snapshot.Lifetime) throw new DisplayExpiredException();
        if (snapshot.Access.Rooms.Length == 0)
        {
            Clear("Không có phòng trong phạm vi được cấp.", CsiTone.Neutral);
            return;
        }
        if (dialog is DeviceDialog prompt && !prompt.StillEligible(snapshot)) prompt.Close();
        if (displayed != null && (!ConsoleSnapshot.SameScope(displayed.Access, snapshot.Access) ||
            studio != null && studioHasPair != HasRadioPair(snapshot) ||
            !HasRadioPair(snapshot) && (receiver != null || preparing != null)))
            RevokeStudio();
        displayed = snapshot;
        if (snapshot.Fleet is { } nodes) fleet.Bind(snapshot.Access, nodes, transport);
        else clinical.Bind(snapshot.Access, snapshot.Rooms, transport);
        research.Visible = HasStudioAccess();
        UpdateRadioButton();
        status.Visible = false;
        if (snapshot.Access.Fleet) fleet.Visible = true;
        else clinical.Visible = true;
    }

    private void CancelActive()
    {
        readingWindow = null;
        ShowPendingNotice();
        active?.Cancel();
    }

    private bool ExpireIfDue()
    {
        if (receipt.Text.Length > 0 && clock.GetElapsedTime(receiptStarted) >= ConsoleSnapshot.FleetLimit)
        {
            receipt.Visible = false;
            receipt.Text = "";
        }
        bool displayExpired = displayed is { } data && clock.GetElapsedTime(data.Started) >= data.Lifetime;
        bool readExpired = readingWindow is { } window && clock.GetElapsedTime(window.Started) >= window.Lifetime;
        if (!displayExpired && !readExpired)
        {
            if (canConfirm && displayed is { } clinicalData &&
                clock.GetElapsedTime(clinicalData.Started) >= ConsoleSnapshot.FleetLimit)
            {
                SetConfirmation(false);
                if (confirming)
                {
                    CancelActive();
                    return true;
                }
            }
            return false;
        }
        CancelActive();
        SetChoices([]);
        Clear("Đã hết thời hạn hiển thị.", CsiTone.Warning);
        return true;
    }

    // A form, its prompts and in-flight work belong to the login that opened it.
    // Matching appointment IDs on a later login do not transfer that authority.
    private bool CheckLogin()
    {
        if (stopped) return false;
        if (login.AsSpan().SequenceEqual(api.CsiTokenFingerprint())) return true;
        pending = false;
        readingWindow = null;
        active?.Cancel();
        SetChoices([]);
        Clear("Phiên đăng nhập đã thay đổi. Hãy mở lại bảng CSI.", CsiTone.Warning);
        retryNotice.Visible = false;
        retryNotice.AccessibleName = retryNotice.Text = "";
        // Check the pending outcome while the new login is observable, even
        // between refreshes, so returning to the old login cannot revive it.
        _ = api.CsiPending;
        return false;
    }

    private void CheckRequest(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!CheckLogin()) throw new OperationCanceledException(ct);
    }

    private async Task TickAsync()
    {
        if (!CheckLogin() || ExpireIfDue()) return;
        UpdateRadioButton();
        if (displayed is { } data)
        {
            var age = clock.GetElapsedTime(data.Started);
            if (data.Access.Fleet) fleet.UpdateFreshness(age);
            else clinical.UpdateFreshness(age - transport);
        }
        if (clock.GetElapsedTime(lastDiscovery) >= ConsoleSnapshot.FleetLimit &&
            appointments.Items.Cast<ConsoleAccess>().Any(a => a.Fleet))
            SetChoices(appointments.Items.Cast<ConsoleAccess>().Where(a => !a.Fleet).ToArray());
        if (active == null && clock.GetElapsedTime(lastRefresh) >= TimeSpan.FromSeconds(10))
            await RefreshAsync();
    }

    private async Task<ConsoleAccess[]> ReadChoicesAsync(bool technical, CancellationToken ct)
    {
        if (!technical && privateNursing is { Count: 0 }) return [];
        var options = await api.ConsoleAccessAsync(technical, ct);
        if (technical || privateNursing == null) return options;
        return options.Where(a => privateNursing.Contains(a.Appointment) &&
            a.Role is "DirectorOfNursing" or "WardNurseManager" && !a.Manage).ToArray();
    }

    private async Task<ConsoleAccess?> DiscoverAsync(long started, CancellationToken ct)
    {
        // Resolve the selected boundary first so a revoked view cannot survive
        // a slow lookup of unrelated appointments.
        bool firstFleet = privateNursing is { Count: 0 } || selected?.Fleet == true;
        var first = await ReadChoicesAsync(firstFleet, ct);
        CheckRequest(ct);
        var match = first.SingleOrDefault(a => selected == (a.Appointment, a.Fleet) && HospitalApiClient.IsDashboardChoice(a));
        if ((match is null && appointments.SelectedIndex >= 0) ||
            (displayed != null && (match is null || !ConsoleSnapshot.SameScope(displayed.Access, match))))
        {
            SetChoices([]);
            Clear(match is null ? "Không có quyền truy cập." : "Đang đồng bộ…", CsiTone.Warning);
        }
        ConsoleAccess[] other;
        try { other = await ReadChoicesAsync(!firstFleet, ct); }
        catch (Exception ex) when (privateNursing != null && match is { Fleet: true } &&
            IsRequestFailure(ex) && ex is not OperationCanceledException &&
            ex is not HttpRequestException { StatusCode: HttpStatusCode.Unauthorized })
        {
            // As at private entry, nursing is optional only for a verified fleet selection.
            other = [];
        }
        CheckRequest(ct);
        if (first.Any(a => other.Any(b => a.Appointment == b.Appointment))) throw new JsonException();
        ConsoleAccess[] all = firstFleet ? [.. other, .. first] : [.. first, .. other];
        all = all.Where(HospitalApiClient.IsDashboardChoice).ToArray();
        if (clock.GetElapsedTime(started) >= ConsoleSnapshot.FleetLimit)
            all = all.Where(a => !a.Fleet).ToArray();
        lastDiscovery = started;
        SetChoices(all);
        if (match == null)
            Clear(all.Length == 0 ? "Không có quyền truy cập." : "Hãy chọn nhiệm vụ còn hiệu lực.", CsiTone.Warning);
        return match;
    }

    // Only a switch queues work. Even a transport ignoring cancellation must
    // settle before the latest selection starts. Never enqueue a write.
    private async Task RefreshAsync(DeviceRequest? change = null)
    {
        if (!CheckLogin() || active != null) return;
        // Keep the focused control enabled. The active request gates repeat clicks.
        refresh.UseWaitCursor = true;
        research.Enabled = false;
        do
        {
            pending = false;
            using var request = new CancellationTokenSource();
            active = request;
            var ct = request.Token;
            long started = clock.GetTimestamp();
            ConsoleAccess? access = null;
            ConsoleAccess? submitted = change?.Access;
            string? message = null;
            try
            {
                if (change != null)
                {
                    confirming = change is TransferConfirmation;
                    message = await SubmitAsync(change, started, ct);
                    confirming = false;
                    CheckRequest(ct);
                    change = null;
                    started = clock.GetTimestamp();
                }
                access = await DiscoverAsync(started, ct);
                CheckRequest(ct);
                if (access != null)
                {
                    var result = await ConsoleSnapshot.ReadAsync(api, access, clock, started, ct,
                        lifetime => readingWindow = (started, lifetime));
                    CheckRequest(ct);
                    bool allowed = await api.CanConfirmAsync(access, ct);
                    CheckRequest(ct);
                    if (!ExpireIfDue())
                    {
                        Bind(result);
                        SetConfirmation(allowed && clock.GetElapsedTime(started) < ConsoleSnapshot.FleetLimit);
                        bool sameScope = submitted != null && displayed != null &&
                            ConsoleSnapshot.SameScope(submitted, access);
                        bool deliverReceipt = message != null && sameScope && (access.Fleet || canConfirm);
                        // Matching fleet scope includes technician manage power; clinical
                        // pending actions are confirmations and require freshly verified
                        // effective power even on later GETs with no parsed receipt.
                        bool actionPowerFresh = access.Fleet || canConfirm;
                        // Receipt display also requires the same login and scope; otherwise
                        // the generic confirmed notice remains.
                        bool resolved = displayed != null && actionPowerFresh &&
                            (message == null || deliverReceipt) && api.CsiResolvePending(access);
                        if (deliverReceipt && resolved)
                        {
                            receiptStarted = clock.GetTimestamp();
                            receipt.Text = message;
                            receipt.Visible = true;
                        }
                    }
                }
                // Denied, empty, and changed-scope discovery can return without
                // an exception. Never silently drop an unresolved outcome here.
                ShowPendingNotice();
            }
            catch (Exception ex) when (IsRequestFailure(ex))
            {
                if (CheckLogin() && !ct.IsCancellationRequested)
                {
                    ShowPendingNotice();
                    // A failed data request must not trap the user in a broken
                    // appointment. Retain only other freshly verified clinical
                    // choices, never private labels or cached discovery results.
                    SetChoices(access == null || ex is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized }
                        ? [] : appointments.Items.Cast<ConsoleAccess>()
                        .Where(a => !a.Fleet && a.Appointment != access.Appointment).ToArray());
                    if (change != null) Clear("Không thể xác nhận trạng thái thiết bị. Hãy kiểm tra lại.", CsiTone.Warning);
                    else if (ex is DisplayExpiredException) Clear("Đã hết thời hạn hiển thị.", CsiTone.Warning);
                    else if (ex is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or
                        HttpStatusCode.Forbidden or HttpStatusCode.NotFound })
                        Clear("Không có quyền truy cập.", CsiTone.Warning);
                    else if (ex is JsonException or NotSupportedException)
                        Clear("Dữ liệu không hợp lệ.", CsiTone.Error);
                    else Clear("Mất kết nối. Hãy thử làm mới.", CsiTone.Error);
                }
            }
            finally
            {
                readingWindow = null;
                confirming = false;
                active = null;
                change = null;
                lastRefresh = clock.GetTimestamp();
            }
        } while (pending && !stopped);
        if (!stopped)
        {
            refresh.UseWaitCursor = false;
            research.Enabled = true;
        }
    }

    internal static bool IsRequestFailure(Exception ex) => ex is HttpRequestException or IOException or
        OperationCanceledException or JsonException or InvalidOperationException or NotSupportedException or
        FormatException or DisplayExpiredException;

    private void Stop()
    {
        if (stopped) return;
        stopped = true;
        RevokeStudio();
        timer.Dispose();
        // A dispatched command is already recorded on the session (CsiMarkDispatched),
        // so cancelling here cannot erase the uncertain-outcome warning: the next
        // console in this session renders it from api.CsiPending.
        active?.Cancel();
        dialog?.Close();
        displayed = null;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) Stop();
        base.Dispose(disposing);
        if (disposing) body.Dispose();
    }
}
