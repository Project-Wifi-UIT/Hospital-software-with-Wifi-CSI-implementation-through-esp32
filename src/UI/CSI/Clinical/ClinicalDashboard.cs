using Hospital.Csi;
using HospitalUsers.Forms.CsiControls;

namespace HospitalUsers.Forms;

// Bảng điều khiển lâm sàng CSI (ticket 05). Điều khiển trình bày thuần túy: không mạng,
// không bộ đếm thời gian. Máy chủ (ticket 07) truyền tuổi đã gồm thời gian yêu cầu khi Bind
// và tuổi hiển thị khi UpdateFreshness, đồng thời sở hữu hết hạn; độ tươi luôn tính bằng
// tuổi vận chuyển + tuổi hiển thị. Mọi quyết định cấp quyền nằm phía máy chủ.
//
// R1 (reviews/05-r1.md): bảng chỉ nhận phạm vi clinical — fleet bị từ chối trước khi gắn dữ
// liệu dù tên phòng trùng (API cấp phòng fleet không kèm khung giờ ca). Khung giờ ca phải
// thỏa FromUtc <= ServerUtc < UntilUtc và mọi mẫu lịch sử phải nằm trong ca, không vượt
// ServerUtc, không null (không tiền ca/tương lai/ngoài phạm vi). Tuổi âm bị từ chối; tuổi
// cực trị được cộng bão hòa để không tràn số. ShowStatus/ClearView xóa ngay dữ liệu giữ lại
// (thẻ, lựa chọn, chỉ số) nhưng giữ vị trí cuộn khi trạng thái giống hệt. Header cố định
// được nén và chặn chiều cao để vùng trạng thái/vùng phòng luôn có chiều cao thực và lời
// nhắc phạm vi luôn nằm trong biên ở kích thước hẹp; vùng cuộn chỉ nhận focus bàn phím khi
// thật sự cần cuộn.
//
// R2 (reviews/05-r2.md): chuyển vùng dữ liệu/trạng thái gán thuộc tính Visible TRỰC TIẾP
// trên từng control con, không rẽ nhánh theo getter — getter phản ánh cả tổ tiên nên khi
// dashboard đang ẩn điều kiện rẽ sai, từng để cả hai vùng Fill cùng hiện khi reveal (vùng
// cuộn rỗng đè lên thông báo và thắng hit-test). Tên truy cập của nút chọn được đồng bộ
// với trạng thái chọn/bỏ chọn vì trình đọc màn hình đọc AccessibleName chứ không đọc Text.
internal sealed class ClinicalDashboard : UserControl, ICsiWrap
{
    private const int PadLogical = 12;
    private const int HeaderPadLogical = 8;
    private const int MetricTargetLogical = 210;
    private const int MetricMinLogical = 140;
    private const int MetricCompactMinLogical = 96;
    private const int MetricCompactBelowLogical = 480;
    private const int CardMinLogical = 260;
    private const int MinContentLogical = 96;
    private const int MinMetricsViewportLogical = 24;
    private const int MaxBadgeChars = 64;

    private static readonly TimeSpan LiveWindow = TimeSpan.FromSeconds(30);
    private static readonly Color SelectedTint = CsiDesign.Tint(CsiDesign.Blue, 0.90f);

    private readonly Font headingFont = CsiDesign.Heading();
    private readonly Font bodyFont = CsiDesign.Body();

    private readonly FlowLayoutPanel header;
    private readonly TransparentFlowPanel titleRow;
    private readonly Label title;
    private readonly ConnectionBadge badge;
    private readonly KeyScrollFlowPanel metricsScroll;
    private readonly TransparentFlowPanel metricsFlow;
    private readonly MetricCard metricRooms;
    private readonly MetricCard metricLive;
    private readonly MetricCard metricLatest;
    private readonly Label disclaimer;
    private readonly StatePanel statePanel;
    private readonly KeyScrollFlowPanel scrollHost;

    private readonly Dictionary<string, RoomCardEntry> cards = new(StringComparer.Ordinal);
    private readonly HashSet<Control> hooked = new();
    private ConsoleAccess? currentAccess;
    private List<RoomSummary> boundRooms = [];
    private int lastRejected;
    private TimeSpan transportAge;
    private TimeSpan displayAge;
    private bool dataMode;
    private int hostWrapWidth;
    private int lastHeaderWidth = -1;
    private int lastHeaderHeight = -1;
    private int lastContentWidth = -1;
    private int lastBadgeWidth = -1;
    private int lastMetricWidth = -1;
    private int lastStateWidth = -1;
    // Bằng chứng kiểm thử offline: chỉ tăng khi chiều rộng khả dụng thực sự đổi.
    private int headerWrapApplications;
    private int contentWrapApplications;
    private bool applyingWrap;

    public ClinicalDashboard()
    {
        AccessibleName = "Bảng điều khiển lâm sàng CSI";
        BackColor = CsiDesign.Stage;
        TabStop = false;
        // Đích focus an toàn khi thẻ đang giữ focus bị gỡ; không tạo điểm dừng Tab thừa.
        SetStyle(ControlStyles.Selectable, true);

        title = new Label
        {
            AutoSize = true,
            TabStop = false,
            Text = "Tổng quan phòng",
            Font = headingFont,
            ForeColor = CsiDesign.Navy,
            Margin = new Padding(0, 0, LogicalToDeviceUnits(12), LogicalToDeviceUnits(4))
        };
        badge = new ConnectionBadge();
        titleRow = new TransparentFlowPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink
        };
        titleRow.Controls.Add(title);
        titleRow.Controls.Add(badge);

        metricRooms = new MetricCard();
        metricLive = new MetricCard();
        metricLatest = new MetricCard();
        metricsFlow = new TransparentFlowPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink
        };
        metricsFlow.Controls.Add(metricRooms);
        metricsFlow.Controls.Add(metricLive);
        metricsFlow.Controls.Add(metricLatest);

        // R1: vùng chỉ số có thể cuộn khi chiều cao bị chặn; tiêu đề và lời nhắc nằm ngoài
        // vùng cuộn nên luôn hiển thị trọn. Thanh cuộn chỉ hiện khi nội dung thật sự tràn.
        metricsScroll = new KeyScrollFlowPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = false,
            BackColor = Color.White,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        metricsScroll.Controls.Add(metricsFlow);
        metricsScroll.Layout += (_, _) => UpdateMetricsKeyboard();
        // Vùng có thể nhận focus bàn phím khi tràn nên phải có tên truy cập.
        metricsScroll.AccessibleName = "Vùng cuộn chỉ số tóm tắt";

        // Lời nhắc phạm vi phòng luôn hiển thị ở đầu khung, nằm ngoài vùng cuộn.
        disclaimer = new Label
        {
            AutoSize = true,
            TabStop = false,
            Text = CsiDesign.RoomDisclaimer,
            Font = bodyFont,
            ForeColor = CsiDesign.Muted
        };

        // Header cố định: tự co theo nội dung nhưng bị chặn chiều cao bởi ApplyHeaderHeight để
        // vùng nội dung luôn còn chỗ; chỉ vùng chỉ số co lại và cuộn khi thiếu chiều cao.
        header = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Color.White,
            Margin = Padding.Empty
        };
        header.Controls.Add(titleRow);
        header.Controls.Add(metricsScroll);
        header.Controls.Add(disclaimer);

        statePanel = new StatePanel { Dock = DockStyle.Fill };

        scrollHost = new KeyScrollFlowPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            BackColor = CsiDesign.Stage
        };
        scrollHost.Resize += (_, _) => { ApplyContentWrap(); UpdateScrollKeyboard(); };
        scrollHost.ClientSizeChanged += (_, _) => { ApplyContentWrap(); UpdateScrollKeyboard(); };
        scrollHost.Layout += (_, _) => { ApplyContentWrap(); UpdateScrollKeyboard(); };
        scrollHost.VisibleChanged += (_, _) => UpdateScrollKeyboard();
        scrollHost.AccessibleName = "Vùng cuộn thẻ phòng";

        // Thứ tự dock: header (chỉ số cuối) dock trước ở trên, hai vùng Fill chia phần còn lại.
        Controls.Add(scrollHost);
        Controls.Add(statePanel);
        Controls.Add(header);

        ApplyMetrics();
        CsiDesign.OnDpiSettled(this, () =>
        {
            ApplyMetrics();
            ResetWrapGuards();
            ApplyHeaderWrap();
            ApplyContentWrap();
            UpdateScrollKeyboard();
            UpdateMetricsKeyboard();
        });

        ResetMetrics();
        EnterStatus("Chưa có dữ liệu", CsiTone.Neutral);
    }

    // Phòng đang được chọn; null khi không có. Chỉ phòng trong phạm vi đã lọc mới chọn được.
    public string? SelectedRoom { get; private set; }

    // Bắn khi lựa chọn đổi: chọn, bỏ chọn, hoặc bị triệt tiêu do mất phạm vi/đổi ca.
    public event EventHandler? SelectionChanged;

    // Gắn dữ liệu phòng đã lọc của máy chủ. age đã bao gồm thời gian yêu cầu (vận chuyển).
    public void Bind(ConsoleAccess access, IReadOnlyList<RoomSummary> rooms, TimeSpan age)
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(rooms);
        if (age < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(age), age, "Tuổi không được âm.");

        // R1: bảng lâm sàng chỉ nhận phạm vi clinical; fleet bị từ chối trước khi gắn dữ
        // liệu dù tên phòng trùng khớp (API cấp phòng fleet không kèm khung giờ ca lâm sàng).
        if (access.Fleet)
        {
            ResetData();
            EnterStatus("Phạm vi fleet không thuộc bảng điều khiển lâm sàng.",
                CsiTone.Warning, "Phạm vi không hợp lệ");
            return;
        }

        transportAge = age;
        displayAge = TimeSpan.Zero;
        bool scopeChanged = currentAccess is null || currentAccess.Appointment != access.Appointment;
        currentAccess = access;

        var authorized = new HashSet<string>(access.Rooms ?? [], StringComparer.Ordinal);
        var accepted = new List<RoomSummary>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int rejected = 0;
        foreach (var room in rooms)
        {
            // Từ chối phòng ngoài phạm vi, trùng lặp, thiếu tên/lịch sử, khung giờ ca không
            // hợp lệ hoặc có mẫu tiền ca/tương lai/null (xem TryAcceptRoom).
            if (!TryAcceptRoom(room, authorized, seen))
            {
                rejected++;
                continue;
            }
            accepted.Add(room);
        }
        boundRooms = accepted;
        lastRejected = rejected;

        if (scopeChanged) RebuildCards(); else SyncCards();

        // Triệt tiêu lựa chọn cũ khi đổi phạm vi hoặc phòng không còn trong danh sách được phép.
        if (scopeChanged || (SelectedRoom is not null && !accepted.Any(r => r.Room == SelectedRoom)))
            SetSelection(null);

        if (accepted.Count == 0)
        {
            ResetMetrics();
            if (authorized.Count == 0)
                EnterStatus("Không có phòng trong phạm vi được cấp.", CsiTone.Neutral, "Không có dữ liệu");
            else if (rooms.Count == 0)
                EnterStatus("Không có dữ liệu phòng.", CsiTone.Neutral, "Không có dữ liệu");
            else
                EnterStatus("Không có dữ liệu phòng hợp lệ trong phạm vi.", CsiTone.Warning, "Dữ liệu không hợp lệ");
            return;
        }

        dataMode = true;
        // R2: gán Visible trực tiếp, không rẽ nhánh theo getter — getter phản ánh cả tổ tiên
        // nên khi dashboard đang ẩn điều kiện rẽ sai, để cả hai vùng Fill cùng bật khi hiện
        // lại (vùng cuộn rỗng đè lên thông báo và thắng hit-test dù không còn thẻ nào).
        statePanel.Visible = false;
        scrollHost.Visible = true;
        UpdateRoomMetric();
        ApplyFreshness();
        ApplyContentWrap();
    }

    // R1: phòng chỉ được nhận khi trong phạm vi, không trùng, khung giờ ca thỏa
    // FromUtc <= ServerUtc < UntilUtc và MỌI mẫu lịch sử nằm trong [FromUtc, ServerUtc]
    // (API CsiConsole.Summary dòng 108 lọc đúng như vậy; sai lệch nghĩa là vi phạm hợp đồng).
    private static bool TryAcceptRoom(RoomSummary? room, HashSet<string> authorized, HashSet<string> seen)
    {
        if (room is null || string.IsNullOrWhiteSpace(room.Room) || room.History is null) return false;
        if (room.FromUtc > room.ServerUtc || room.ServerUtc >= room.UntilUtc) return false;
        if (!authorized.Contains(room.Room) || seen.Contains(room.Room)) return false;
        foreach (var sample in room.History)
        {
            if (sample is null || sample.EffectiveUtc < room.FromUtc || sample.EffectiveUtc > room.ServerUtc)
                return false;
        }
        seen.Add(room.Room);
        return true;
    }

    // age là tuổi hiển thị (từ lúc nhận dữ liệu); độ tươi luôn cộng thêm tuổi vận chuyển từ Bind.
    public void UpdateFreshness(TimeSpan age)
    {
        if (age < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(age), age, "Tuổi không được âm.");
        // Trạng thái/trống giữ nguyên thông báo; chỉ dữ liệu đã bind mới được làm tươi.
        if (!dataMode) return;
        displayAge = age;
        ApplyFreshness();
    }

    // Xóa dữ liệu cũ ngay lập tức (đổi phạm vi, từ chối, lỗi, hết hạn do máy chủ quyết định).
    public void ClearView()
    {
        ResetData();
        EnterStatus("Chưa có dữ liệu", CsiTone.Neutral);
    }

    // Hiển thị thông báo trạng thái (tải, trống, lỗi, từ chối, mất kết nối) vào vùng nội dung.
    public void ShowStatus(string text, CsiTone tone)
    {
        ArgumentNullException.ThrowIfNull(text);
        // R1: mọi chuyển trạng thái/lỗi xóa ngay dữ liệu giữ lại (thẻ, lựa chọn, chỉ số);
        // vị trí cuộn của StatePanel được giữ khi văn bản và tông giống hệt (R3).
        ResetData();
        EnterStatus(text, tone);
    }

    // Xóa toàn bộ dữ liệu đã gắn nhưng không chạm StatePanel (giữ cuộn trạng thái giống hệt).
    private void ResetData()
    {
        if (scrollHost.ContainsFocus && CanFocus) Focus();
        foreach (var entry in cards.Values) DisposeCard(entry);
        cards.Clear();
        boundRooms = [];
        currentAccess = null;
        lastRejected = 0;
        transportAge = TimeSpan.Zero;
        displayAge = TimeSpan.Zero;
        dataMode = false;
        SetSelection(null);
        ResetMetrics();
    }

    // Máy chủ có thể ép chiều rộng gói; chỉ áp dụng khi chiều rộng khả dụng thực sự đổi.
    public void SetWrapWidth(int deviceWidth)
    {
        hostWrapWidth = Math.Max(0, deviceWidth);
        ApplyHeaderWrap();
        ApplyContentWrap();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        ApplyHeaderWrap();
        ApplyContentWrap();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        ApplyHeaderWrap();
        ApplyContentWrap();
    }

    private void EnterStatus(string text, CsiTone tone, string? badgeText = null)
    {
        dataMode = false;
        string badgeFull = badgeText ?? text;
        // R1: huy hiệu tóm tắt bị chặn độ dài để header không phình ở kích thước hẹp; toàn
        // văn vẫn hiển thị trong StatePanel và trong AccessibleDescription của huy hiệu.
        badge.SetStatus(CompactBadgeText(badgeFull), tone);
        badge.AccessibleDescription = badgeFull;
        // Cùng một StatePanel suốt vòng đời: refresh giống hệt giữ nguyên vị trí cuộn (R3).
        statePanel.SetStatus(text, tone);
        // R2: gán trực tiếp vì getter Visible phản ánh tổ tiên (cùng lý do như trong Bind).
        statePanel.Visible = true;
        scrollHost.Visible = false;
        AccessibleDescription = text;
        InvalidateHeaderHeight();
    }

    private static string CompactBadgeText(string text) =>
        text.Length <= MaxBadgeChars ? text : text[..(MaxBadgeChars - 1)] + "…";

    private void SyncCards()
    {
        // Gỡ ngay thẻ của phòng không còn trong phạm vi.
        foreach (var name in cards.Keys.ToList())
            if (!boundRooms.Any(r => r.Room == name))
                RemoveCard(name);

        for (int i = 0; i < boundRooms.Count; i++)
        {
            var room = boundRooms[i];
            if (cards.TryGetValue(room.Room, out var entry))
            {
                // Cập nhật tại chỗ trên cùng instance thẻ nên focus và vị trí cuộn được bảo toàn.
                entry.Card.Bind(room);
                HookCardTree(entry.Card, room.Room);
                scrollHost.Controls.SetChildIndex(entry.Card, i);
            }
            else
            {
                entry = CreateCard(room);
                cards.Add(room.Room, entry);
                scrollHost.Controls.Add(entry.Card);
                scrollHost.Controls.SetChildIndex(entry.Card, i);
            }
        }
        ApplySelectionVisual();
    }

    private void RebuildCards()
    {
        if (scrollHost.ContainsFocus && CanFocus) Focus();
        foreach (var entry in cards.Values) DisposeCard(entry);
        cards.Clear();
        foreach (var room in boundRooms)
        {
            var entry = CreateCard(room);
            cards.Add(room.Room, entry);
            scrollHost.Controls.Add(entry.Card);
        }
        ApplySelectionVisual();
    }

    private RoomCardEntry CreateCard(RoomSummary room)
    {
        var card = new RoomStatusCard();
        card.Bind(room);
        // Nút chọn nằm trong vùng Actions do RoomStatusCard lộ ra: Bind không xây lại vùng này
        // nên nút (và focus bàn phím trên nút) được bảo toàn qua các lần làm mới.
        var selectButton = new Button
        {
            AutoSize = true,
            Text = "Chọn phòng",
            Font = bodyFont,
            BackColor = CsiDesign.Blue,
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Margin = new Padding(LogicalToDeviceUnits(4)),
            AccessibleName = $"Chọn phòng {room.Room}"
        };
        selectButton.FlatAppearance.BorderSize = 0;
        selectButton.Click += (_, _) => ToggleSelection(room.Room);
        card.Actions.Controls.Add(selectButton);
        var entry = new RoomCardEntry(card, room.Room, selectButton);
        HookCardTree(card, room.Room);
        int available = CurrentContentWidth();
        if (available > 0) ApplyCardWrap(entry, ComputeCardWidth(available));
        return entry;
    }

    private void HookCardTree(RoomStatusCard card, string roomName)
    {
        // Dòng thời gian được tạo lại mỗi lần Bind: dọn control đã hủy để tập móc không phình ra.
        hooked.RemoveWhere(c => c.IsDisposed);
        var skip = card.Actions;
        var stack = new Stack<Control>();
        stack.Push(card);
        while (stack.Count > 0)
        {
            var control = stack.Pop();
            if (ReferenceEquals(control, skip)) continue;
            if (hooked.Add(control))
                control.Click += (_, _) => ToggleSelection(roomName);
            foreach (Control child in control.Controls)
                stack.Push(child);
        }
    }

    private void UnhookTree(Control root)
    {
        var stack = new Stack<Control>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var control = stack.Pop();
            hooked.Remove(control);
            foreach (Control child in control.Controls)
                stack.Push(child);
        }
    }

    private void ToggleSelection(string room)
    {
        // Chỉ phòng đang hiển thị (đã lọc theo phạm vi) mới chọn được.
        if (!dataMode || !cards.ContainsKey(room)) return;
        SetSelection(SelectedRoom == room ? null : room);
    }

    private void SetSelection(string? room)
    {
        if (SelectedRoom == room) return;
        SelectedRoom = room;
        ApplySelectionVisual();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ApplySelectionVisual()
    {
        foreach (var entry in cards.Values)
        {
            bool selected = entry.Room == SelectedRoom;
            entry.Card.BackColor = selected ? SelectedTint : Color.White;
            entry.SelectButton.Text = selected ? "Bỏ chọn" : "Chọn phòng";
            // R2: trình đọc màn hình đọc AccessibleName chứ không đọc Text nên tên truy cập
            // phải đồng bộ với hành động hiện tại; nút "Bỏ chọn" từng vẫn thông báo
            // "Chọn phòng …".
            entry.SelectButton.AccessibleName = selected
                ? $"Bỏ chọn phòng {entry.Room}"
                : $"Chọn phòng {entry.Room}";
        }
    }

    private void RemoveCard(string name)
    {
        if (!cards.TryGetValue(name, out var entry)) return;
        cards.Remove(name);
        if (entry.Card.ContainsFocus) FocusSafeTarget();
        DisposeCard(entry);
    }

    private void DisposeCard(RoomCardEntry entry)
    {
        UnhookTree(entry.Card);
        scrollHost.Controls.Remove(entry.Card);
        entry.Card.Dispose();
    }

    private void FocusSafeTarget()
    {
        foreach (var entry in cards.Values)
            if (entry.SelectButton.CanFocus) { entry.SelectButton.Focus(); return; }
        if (CanFocus) Focus();
    }

    private void ApplyFreshness()
    {
        // Độ tươi luôn tính bằng tuổi vận chuyển (Bind) + tuổi hiển thị (UpdateFreshness),
        // cộng bão hòa để tuổi cực trị không tràn số.
        TimeSpan total = SafeAdd(transportAge, displayAge);
        int live = 0;
        DateTimeOffset? latestSample = null;
        foreach (var room in boundRooms)
        {
            if (!cards.TryGetValue(room.Room, out var entry)) continue;
            // R1: chỉ mẫu hợp lệ (không null, không vượt ServerUtc) mới tính độ tươi và chỉ
            // số mẫu gần nhất; mẫu tương lai không bao giờ được đưa vào chỉ số.
            Assessment? latest = null;
            foreach (var sample in room.History)
            {
                if (sample is null || sample.EffectiveUtc > room.ServerUtc) continue;
                if (latest is null || sample.EffectiveUtc > latest.EffectiveUtc) latest = sample;
            }
            var (text, tone) = FreshnessFor(latest, room.ServerUtc, total);
            // Cập nhật tại chỗ trên cùng indicator: không xây lại thẻ nên giữ focus và cuộn.
            entry.Card.Freshness.SetStatus(text, tone);
            if (tone == CsiTone.Live) live++;
            if (latest is not null && (latestSample is null || latest.EffectiveUtc > latestSample.Value))
                latestSample = latest.EffectiveUtc;
        }
        string summary = $"{live}/{boundRooms.Count} phòng cập nhật trong 30 giây";
        badge.SetStatus(CompactBadgeText(summary), live == boundRooms.Count ? CsiTone.Live : CsiTone.Warning);
        badge.AccessibleDescription = summary;
        metricLive.SetValue("Đang đồng bộ", live.ToString(), $"trong 30 giây trên {boundRooms.Count} phòng");
        metricLatest.SetValue("Mẫu gần nhất",
            latestSample.HasValue ? latestSample.Value.ToLocalTime().ToString("HH:mm:ss") : "—",
            latestSample.HasValue ? latestSample.Value.ToLocalTime().ToString("dd/MM/yyyy") : "Chưa có mẫu");
        AccessibleDescription = summary;
        InvalidateHeaderHeight();
    }

    private static (string Text, CsiTone Tone) FreshnessFor(Assessment? latest, DateTimeOffset server, TimeSpan total)
    {
        if (latest is null) return ("Chưa có dữ liệu", CsiTone.Neutral);
        string stamp = latest.EffectiveUtc.ToLocalTime().ToString("dd/MM HH:mm:ss");
        if (latest.EffectiveUtc > server) return ($"Mẫu không hợp lệ · {stamp}", CsiTone.Warning);
        // Quá cửa sổ 30 giây chắc chắn cũ: trả về trước khi gọi SyncStatus.Live để phép cộng
        // server - sample + elapsed không bao giờ tràn số với tuổi cực trị.
        if (total >= LiveWindow) return ($"Dữ liệu cũ · {stamp}", CsiTone.Warning);
        return SyncStatus.Live(latest.EffectiveUtc, server, total)
            ? ($"Đang đồng bộ · {stamp}", CsiTone.Live)
            : ($"Dữ liệu cũ · {stamp}", CsiTone.Warning);
    }

    // Cộng bão hòa: hai tuổi đầu vào không âm (âm bị từ chối ở Bind/UpdateFreshness).
    private static TimeSpan SafeAdd(TimeSpan a, TimeSpan b)
    {
        if (a < TimeSpan.Zero) a = TimeSpan.Zero;
        if (b < TimeSpan.Zero) b = TimeSpan.Zero;
        return a > TimeSpan.MaxValue - b ? TimeSpan.MaxValue : a + b;
    }

    private void UpdateRoomMetric()
    {
        metricRooms.SetValue("Phòng trong phạm vi", boundRooms.Count.ToString(),
            lastRejected > 0
                ? $"Từ chối {lastRejected} phòng ngoài phạm vi hoặc không hợp lệ"
                : "Tất cả phòng đều trong phạm vi");
        InvalidateHeaderHeight();
    }

    private void ResetMetrics()
    {
        metricRooms.SetValue("Phòng trong phạm vi", "0", "Chưa có dữ liệu");
        metricLive.SetValue("Đang đồng bộ", "0", "Chưa có dữ liệu");
        metricLatest.SetValue("Mẫu gần nhất", "—", "Chưa có mẫu");
        InvalidateHeaderHeight();
    }

    private void ApplyMetrics()
    {
        int pad = LogicalToDeviceUnits(PadLogical);
        header.Padding = new Padding(LogicalToDeviceUnits(HeaderPadLogical));
        scrollHost.Padding = new Padding(pad);
        MinimumSize = new Size(LogicalToDeviceUnits(320), LogicalToDeviceUnits(200));
    }

    private void ResetWrapGuards()
    {
        lastHeaderWidth = lastHeaderHeight = lastContentWidth = lastBadgeWidth = lastMetricWidth = lastStateWidth = -1;
        foreach (var entry in cards.Values) entry.WrapWidth = -1;
    }

    private int EffectiveWidth(int clientWidth) =>
        hostWrapWidth > 0 ? Math.Min(hostWrapWidth, clientWidth) : clientWidth;

    private int CurrentContentWidth()
    {
        int clientWidth = scrollHost.ClientSize.Width - scrollHost.Padding.Horizontal;
        return clientWidth <= 0 ? 0 : EffectiveWidth(clientWidth);
    }

    private void ApplyHeaderWrap()
    {
        if (applyingWrap) return;
        int clientWidth = header.ClientSize.Width - header.Padding.Horizontal;
        if (clientWidth <= 0) return;
        int available = EffectiveWidth(clientWidth);
        int clientHeight = ClientSize.Height;
        if (available == lastHeaderWidth && clientHeight == lastHeaderHeight) return;
        applyingWrap = true;
        try
        {
            bool widthChanged = available != lastHeaderWidth;
            lastHeaderWidth = available;
            lastHeaderHeight = clientHeight;
            if (widthChanged)
            {
                // Chỉ gọi SetWrapWidth khi chiều rộng khả dụng thực sự đổi.
                headerWrapApplications++;
                titleRow.MaximumSize = new Size(available, 0);
                disclaimer.MaximumSize = new Size(available, 0);
                if (available != lastBadgeWidth)
                {
                    lastBadgeWidth = available;
                    badge.SetWrapWidth(available);
                }
                ApplyMetricWrap(available);
            }
            ApplyHeaderHeight();
        }
        finally { applyingWrap = false; }
    }

    private void ApplyMetricWrap(int available)
    {
        // Vùng chỉ số luôn chừa rộng thanh cuộn dọc để khi cuộn xuất hiện không tràn ngang.
        int metricsWidth = Math.Max(1, available - SystemInformation.VerticalScrollBarWidth);
        metricsScroll.Width = available;
        metricsFlow.MaximumSize = new Size(metricsWidth, 0);
        int gap = metricRooms.Margin.Horizontal;
        // R1 nén header: ở chiều rộng hẹp hạ sàn chiều rộng thẻ để các chỉ số ít hàng hơn.
        int minWidth = LogicalToDeviceUnits(available < LogicalToDeviceUnits(MetricCompactBelowLogical)
            ? MetricCompactMinLogical
            : MetricMinLogical);
        int target = LogicalToDeviceUnits(MetricTargetLogical) + gap;
        int columns = Math.Clamp(metricsWidth / Math.Max(1, target), 1, 3);
        if (columns < 3)
        {
            int compactColumns = Math.Clamp(metricsWidth / Math.Max(1, minWidth + gap), 1, 3);
            if (compactColumns > columns) columns = compactColumns;
        }
        int width = Math.Clamp((metricsWidth - gap * columns) / columns, minWidth, Math.Max(minWidth, metricsWidth - gap));
        if (width != lastMetricWidth)
        {
            lastMetricWidth = width;
            metricRooms.SetWrapWidth(width);
            metricLive.SetWrapWidth(width);
            metricLatest.SetWrapWidth(width);
        }
    }

    private void ApplyHeaderHeight()
    {
        // Ép layout rồi đo chiều cao THỰC TẾ của từng vùng: GetPreferredSize không đáng tin
        // với AutoSize lồng nhau + MaximumSize (đo sai từng làm lời nhắc bị cắt ở kích thước hẹp).
        header.PerformLayout();
        titleRow.PerformLayout();
        metricsScroll.PerformLayout();
        metricsFlow.PerformLayout();

        int pad = header.Padding.Vertical;
        int titleH = titleRow.Height;
        int discH = disclaimer.Height;
        // metricsFlow luôn AutoSize nên Height chính là chiều cao tự nhiên đã gói.
        int metricsNaturalH = metricsFlow.Height;
        int fixedH = pad + titleH + discH;
        int minContent = LogicalToDeviceUnits(MinContentLogical);
        int minMetrics = LogicalToDeviceUnits(MinMetricsViewportLogical);
        // R1: header cố định bị chặn để vùng nội dung (trạng thái/phòng) luôn giữ tối thiểu
        // MinContentLogical; khi thiếu chiều cao chỉ vùng chỉ số co lại và cuộn, còn tiêu đề,
        // huy hiệu và lời nhắc phạm vi luôn hiển thị trọn trong biên header.
        int maxHeader = Math.Max(fixedH + minMetrics, ClientSize.Height - minContent);
        header.MaximumSize = new Size(int.MaxValue, maxHeader);
        int viewport = Math.Clamp(metricsNaturalH, minMetrics, Math.Max(minMetrics, maxHeader - fixedH));
        metricsScroll.Height = viewport;
    }

    // Văn bản huy hiệu/chỉ số đổi làm chiều cao tự nhiên của header đổi: tính lại ngay.
    private void InvalidateHeaderHeight()
    {
        if (applyingWrap) return;
        lastHeaderHeight = -1;
        ApplyHeaderWrap();
    }

    private void ApplyContentWrap()
    {
        if (applyingWrap) return;
        int available = CurrentContentWidth();
        if (available <= 0 || available == lastContentWidth)
        {
            UpdateScrollKeyboard();
            return;
        }
        applyingWrap = true;
        try
        {
            lastContentWidth = available;
            contentWrapApplications++;
            if (available != lastStateWidth)
            {
                lastStateWidth = available;
                statePanel.SetWrapWidth(available);
            }
            int width = ComputeCardWidth(available);
            foreach (var entry in cards.Values)
                ApplyCardWrap(entry, width);
        }
        finally
        {
            applyingWrap = false;
            UpdateScrollKeyboard();
        }
    }

    private int ComputeCardWidth(int available)
    {
        int gap = LogicalToDeviceUnits(20); // lề ngang của CsiCard: 10 logical mỗi bên
        int target = LogicalToDeviceUnits(CsiCard.DefaultWidthLogical) + gap;
        int columns = Math.Max(1, available / Math.Max(1, target));
        int minWidth = LogicalToDeviceUnits(CardMinLogical);
        return Math.Clamp((available - gap * columns) / columns, minWidth, Math.Max(minWidth, available - gap));
    }

    private static void ApplyCardWrap(RoomCardEntry entry, int width)
    {
        if (entry.WrapWidth == width) return;
        entry.WrapWidth = width;
        entry.Card.SetWrapWidth(width);
    }

    private void UpdateScrollKeyboard() => scrollHost.UpdateKeyboardFocusable();

    private void UpdateMetricsKeyboard() => metricsScroll.UpdateKeyboardFocusable();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            headingFont.Dispose();
            bodyFont.Dispose();
        }
        base.Dispose(disposing);
    }

    // Vùng cuộn có bàn phím (R3): chỉ nhận focus Tab khi nội dung thật sự tràn theo chiều dọc;
    // khi đó nhận mũi tên/PageUp/PageDown/Home/End để cuộn và vẽ khung focus nhìn thấy được.
    private sealed class KeyScrollFlowPanel : FlowLayoutPanel
    {
        private const int WM_KEYDOWN = 0x0100;
        private bool focusCueVisible;

        public KeyScrollFlowPanel()
        {
            AutoScroll = true;
            TabStop = false;
            SetStyle(ControlStyles.Selectable, false);
        }

        internal bool CanScroll => DisplayRectangle.Height > ClientSize.Height;

        internal void SetKeyboardFocusable(bool value)
        {
            TabStop = value;
            SetStyle(ControlStyles.Selectable, value);
        }

        internal void UpdateKeyboardFocusable() => SetKeyboardFocusable(CanScroll && Visible);

        private int LineStep => Math.Max(1, LogicalToDeviceUnits(16));
        private int PageStep => Math.Max(1, ClientSize.Height);
        private int CurrentScrollY => -AutoScrollPosition.Y;

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (msg.Msg == WM_KEYDOWN && CanScroll)
            {
                switch (keyData & Keys.KeyCode)
                {
                    case Keys.Up: ScrollBy(-LineStep); return true;
                    case Keys.Down: ScrollBy(LineStep); return true;
                    case Keys.PageUp: ScrollBy(-PageStep); return true;
                    case Keys.PageDown: ScrollBy(PageStep); return true;
                    case Keys.Home: ScrollTo(0); return true;
                    case Keys.End: ScrollTo(DisplayRectangle.Height); return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void ScrollBy(int delta) => ScrollTo(CurrentScrollY + delta);

        private void ScrollTo(int y) => AutoScrollPosition = new Point(0, Math.Max(0, y));

        protected override void OnGotFocus(EventArgs e)
        {
            focusCueVisible = true;
            Invalidate();
            base.OnGotFocus(e);
        }

        protected override void OnLostFocus(EventArgs e)
        {
            focusCueVisible = false;
            Invalidate();
            base.OnLostFocus(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (!focusCueVisible) return;
            int thickness = Math.Max(2, LogicalToDeviceUnits(2));
            int width = ClientSize.Width;
            int height = ClientSize.Height;
            if (width <= 0 || height <= 0) return;
            using var brush = new SolidBrush(CsiDesign.Blue);
            e.Graphics.FillRectangle(brush, 0, 0, width, thickness);
            e.Graphics.FillRectangle(brush, 0, height - thickness, width, thickness);
            e.Graphics.FillRectangle(brush, 0, 0, thickness, height);
            e.Graphics.FillRectangle(brush, width - thickness, 0, thickness, height);
        }
    }

    private sealed class RoomCardEntry
    {
        public RoomCardEntry(RoomStatusCard card, string room, Button selectButton)
        {
            Card = card;
            Room = room;
            SelectButton = selectButton;
        }

        public RoomStatusCard Card { get; }
        public string Room { get; }
        public Button SelectButton { get; }
        public int WrapWidth = -1;
    }
}
