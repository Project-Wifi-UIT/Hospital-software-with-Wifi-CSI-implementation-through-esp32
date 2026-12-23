using Hospital.Csi;
using HospitalUsers.Forms.CsiControls;

namespace HospitalUsers.Forms;

// Dashboard fleet kỹ thuật (ticket 06): tồn kho thiết bị, tóm tắt fleet, thanh tra từng thiết bị,
// chỉ báo sức khỏe, trạng thái vòng đời, chẩn đoán kỹ thuật và các nút thao tác được ủy quyền.
//
// Ranh giới cứng: không mạng, không timer, không thu thập khóa. Host 07 sở hữu đồng hồ monotonic
// và cung cấp tuổi đã trôi qua; host 08 sở hữu mọi hộp thoại đột biến và request ghi.
// Dashboard chỉ hiển thị snapshot được giao và chỉ nâng ActionRequested (assign/rotate/remap)
// sau khi kiểm tra lại quyền truy cập HIỆN TẠI và node HIỆN TẠI.
//
// Fail-closed phạm vi (soi theo endpoint fleet của server, src/API/CSI/Fleet.cs): chỉ hiển thị,
// đếm và nâng sự kiện cho node thuộc phạm vi HIỆN TẠI — Fleet bật, có ít nhất một phòng được
// cấp, và node có phòng thì phòng phải nằm trong danh sách phòng được cấp. Assign chỉ khi có
// đích đến hợp lệ (ít nhất một phòng được cấp). Không suy diễn quyền, không sao chép registry
// ủy quyền của server; chỉ đọc các trường ConsoleAccess và snapshot node.
//
// Hết hạn: quá 30 giây kể từ lúc bắt đầu request, dashboard xóa ngay thẻ + tổng hợp + thao tác
// trên cả Bind lẫn UpdateFreshness (contracts.md: clear prior data immediately on expiry) và
// hiện thông báo hết hạn.
//
// Thao tác ẩn: khi vùng nội dung ẩn (ShowStatus, chờ Bind), mọi nút thao tác được ẩn TƯỜNG MINH
// (trạng thái riêng = false, không chỉ kế thừa cha ẩn); RaiseAction từ chối mọi nút không hiển
// thị hiệu lực kể cả khi được kích hoạt lập trình.
//
// Bàn phím: walk Tab của cha coi UserControl là MỘT điểm dừng và không đi sâu vào trong (mẫu R3
// đã duyệt của 01), nên dashboard bật TabStop để cha Tab tới được và ContainerControl chuyển
// focus xuống các nút thao tác; vùng cuộn fleet nhận focus bàn phím khi nội dung tràn khung nhìn
// để chế độ chỉ-đọc vẫn cuộn được; header nằm trong khung cuộn riêng có trần chiều cao để chừa
// vùng body ở viewport nhỏ (R2).
//
// R2 (review 06-r2): (1) header không còn bị CẮT bằng trần MaximumSize — nội dung tràn thì khung
// cuộn header (có bàn phím) làm mọi thẻ chỉ số + độ tươi vẫn tới được; (2) mục phòng null/rỗng/
// khoảng trắng bị loại khỏi phạm vi và đích thao tác, fail-closed, không sao chép registry phòng
// của server; (3) bind lúc dashboard/cha đang ẩn vẫn ghi đúng trạng thái RIÊNG của nút và khi
// hiện lại các nút đủ điều kiện được tính lại ngay, không chờ tick freshness.
//
// Ngữ nghĩa tham số age (thống nhất với ticket 05, cùng host 07): age là thời gian monotonic
// kể từ lúc BẮT ĐẦU request, đã bao gồm request duration (transport) cộng display age.
// Dashboard áp dụng trực tiếp age vào SyncStatus.Live và không tự khởi tạo đồng hồ nào.
internal sealed class FleetDashboard : UserControl, ICsiWrap
{
    // contracts.md: hiển thị fleet tối đa 30 giây kể từ lúc bắt đầu request.
    private static readonly TimeSpan DisplayCap = TimeSpan.FromSeconds(30);
    private const string EmptyText = "Không có thiết bị trong phạm vi được cấp.";
    private const string ExpiredText = "Đã hết thời hạn hiển thị";

    private readonly Font headingFont = CsiDesign.Heading();
    private readonly TransparentFlowPanel header;
    private readonly Label heading;
    private readonly TransparentFlowPanel summaryFlow;
    private readonly MetricCard totalCard;
    private readonly MetricCard liveCard;
    private readonly MetricCard errorCard;
    private readonly StatusIndicator fleetFreshness;
    private readonly Panel body;
    private readonly StatePanel statePanel;
    private readonly KeyboardScrollPanel headerScroll;
    private readonly KeyboardScrollPanel scrollHost;
    private readonly TransparentFlowPanel cardsFlow;

    private readonly Dictionary<string, NodeView> views = new(StringComparer.Ordinal);
    private ConsoleAccess? currentAccess;
    private FleetSummary? currentFleet;
    private TimeSpan lastTotalAge;
    private int lastWrapWidth = -1;
    private int? lastCardWidth;
    // Vùng nội dung có đang được dashboard chọn hiển thị hay không (ShowContent/ShowStatus/
    // ClearView/ExpireView đặt). KHÔNG suy ra từ getter scrollHost.Visible: getter gộp cả
    // cha ẩn nên bind lúc dashboard đang ẩn sẽ hiểu sai và ẩn tường minh mọi nút (R2).
    private bool contentShown;
    private bool applyingHeaderViewport;

    // Chỉ assign, rotate và remap. Host 08 nhận sự kiện, sở hữu hộp thoại xác nhận và request.
    public event Action<NodeHealth, string>? ActionRequested;

    public FleetDashboard()
    {
        BackColor = CsiDesign.Stage;
        // Walk Tab của cha coi UserControl là MỘT điểm dừng và không đi sâu vào bên trong;
        // TabStop = true để cha Tab tới được dashboard, sau đó ContainerControl chuyển focus
        // xuống nút thao tác/vùng cuộn con. Selectable giữ để dashboard tự giữ focus an toàn
        // khi thẻ chứa focus bị gỡ khỏi khung nhìn.
        TabStop = true;
        SetStyle(ControlStyles.Selectable, true);
        DoubleBuffered = true;
        AccessibleName = "Bảng điều khiển thiết bị";

        heading = new Label
        {
            AutoSize = true,
            TabStop = false,
            Font = headingFont,
            ForeColor = CsiDesign.Navy,
            Text = "Danh sách thiết bị ESP32",
            AccessibleName = "Danh sách thiết bị ESP32"
        };
        totalCard = SummaryCard("Thiết bị");
        liveCard = SummaryCard("Đang đồng bộ");
        errorCard = SummaryCard("Lỗi gửi");
        summaryFlow = new TransparentFlowPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink
        };
        summaryFlow.Controls.Add(totalCard);
        summaryFlow.Controls.Add(liveCard);
        summaryFlow.Controls.Add(errorCard);
        fleetFreshness = new StatusIndicator();
        header = new TransparentFlowPanel
        {
            Dock = DockStyle.Top,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink
        };
        header.Controls.Add(heading);
        header.Controls.Add(summaryFlow);
        header.Controls.Add(fleetFreshness);

        cardsFlow = new TransparentFlowPanel
        {
            Dock = DockStyle.Top,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink
        };
        scrollHost = new KeyboardScrollPanel
        {
            Dock = DockStyle.Fill,
            AccessibleName = "Vùng cuộn danh sách thiết bị"
        };
        scrollHost.Controls.Add(cardsFlow);
        statePanel = new StatePanel { Dock = DockStyle.Fill };
        body = new Panel { Dock = DockStyle.Fill, BackColor = CsiDesign.Stage };
        body.Controls.Add(scrollHost);
        body.Controls.Add(statePanel);

        // R2: header nằm trong khung cuộn riêng. Ở viewport nhỏ, nội dung tiêu đề (thẻ chỉ số +
        // độ tươi) cao hơn trần thì khung cuộn hiện thanh cuộn dọc và nhận focus bàn phím để
        // mọi chỉ số vẫn tới được, thay vì bị cắt mất như trần MaximumSize trước đây.
        headerScroll = new KeyboardScrollPanel
        {
            Dock = DockStyle.Top,
            AccessibleName = "Vùng cuộn tiêu đề fleet"
        };
        headerScroll.Controls.Add(header);

        Controls.Add(body);
        Controls.Add(headerScroll);

        // Trạng thái ban đầu: thông báo tải của StatePanel, chưa có dữ liệu fleet.
        scrollHost.Visible = false;
        ResetSummary();
        ApplyMetrics();
        ApplyHeaderViewport();
        // Nội dung header đổi (giá trị thẻ chỉ số, văn bản độ tươi) thì dàn lại khung cuộn.
        header.Layout += (_, _) => ApplyHeaderViewport();
        CsiDesign.OnDpiSettled(this, () =>
        {
            ApplyMetrics();
            ApplyHeaderViewport();
            lastWrapWidth = -1;
            lastCardWidth = null;
            SetWrapWidth(AvailableWidth());
        });
        Resize += (_, _) =>
        {
            ApplyHeaderViewport();
            SetWrapWidth(AvailableWidth());
        };
    }

    // Gắn snapshot fleet mới. age = elapsed monotonic kể từ lúc bắt đầu request
    // (đã gồm request duration/transport), do host 07 đo và cung cấp.
    public void Bind(ConsoleAccess access, FleetSummary fleet, TimeSpan age)
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(fleet);
        if (age < TimeSpan.Zero) age = TimeSpan.Zero;

        // Đổi phạm vi ủy quyền: xóa dữ liệu cũ ngay lập tức trước khi hiển thị snapshot mới.
        if (currentAccess is not null && !SameScope(currentAccess, access))
            ClearView();

        currentAccess = access;
        currentFleet = fleet;

        if (age >= DisplayCap)
        {
            // Snapshot đã quá 30 giây kể từ lúc bắt đầu request thì không bao giờ được hiển
            // thị: xóa ngay mọi dữ liệu cũ và hiện thông báo hết hạn.
            lastTotalAge = age;
            ExpireView();
            return;
        }

        Point savedScroll = scrollHost.AutoScrollPosition;
        ReconcileViews(fleet);
        RefreshSummary();
        ApplyFreshness(age);
        // Giữ vị trí cuộn khi làm mới định kỳ; setter tự kẹp vào khoảng hợp lệ.
        if (scrollHost.IsHandleCreated)
            scrollHost.AutoScrollPosition = new Point(-savedScroll.X, -savedScroll.Y);
        ShowContent(views.Count != 0);
        ApplyHeaderViewport();
    }

    // Cập nhật độ tươi theo age = elapsed monotonic kể từ lúc bắt đầu request
    // (transport + display age) do host 07 cung cấp. Luôn áp dụng toàn bộ age này.
    public void UpdateFreshness(TimeSpan age)
    {
        if (currentFleet is null) return;
        if (age < TimeSpan.Zero) age = TimeSpan.Zero;
        // Cùng một thế hệ request, tuổi không được lùi (đồng hồ host là monotonic).
        if (age < lastTotalAge) age = lastTotalAge;
        ApplyFreshness(age);
    }

    // Xóa toàn bộ dữ liệu đang hiển thị ngay lập tức (đổi phạm vi, từ chối, lỗi, hết hạn).
    public void ClearView()
    {
        bool hadFocus = ContainsFocus;
        foreach (var device in views.Keys.ToList())
        {
            var view = views[device];
            cardsFlow.Controls.Remove(view.Card);
            view.Card.Dispose();
        }
        views.Clear();
        currentAccess = null;
        currentFleet = null;
        lastTotalAge = TimeSpan.Zero;
        contentShown = false;
        ResetSummary();
        scrollHost.Visible = false;
        statePanel.Visible = false;
        if (hadFocus) Focus();
    }

    // Hiển thị thông báo trạng thái (tải, trống, lỗi, từ chối, mất kết nối, hết hạn).
    // StatePanel tự giữ vị trí cuộn khi văn bản + tông giống hệt (hành vi R3 của 01).
    public void ShowStatus(string text, CsiTone tone)
    {
        ArgumentNullException.ThrowIfNull(text);
        bool focusInContent = scrollHost.ContainsFocus;
        statePanel.SetStatus(text, tone);
        scrollHost.Visible = false;
        contentShown = false;
        // Ẩn TƯỜNG MINH mọi nút thao tác khi vùng nội dung ẩn: trạng thái RIÊNG của nút
        // phải là false, không chỉ kế thừa cha ẩn, để không nút cũ nào hiện lại khi vùng
        // nội dung hiện lại hay nhận được click ẩn.
        foreach (var view in views.Values)
            HideActions(view);
        statePanel.Visible = true;
        if (focusInContent) Focus();
    }

    // ICsiWrap: chỉ dàn lại khi chiều rộng khả dụng thực sự thay đổi.
    public void SetWrapWidth(int deviceWidth)
    {
        if (deviceWidth <= 0 || deviceWidth == lastWrapWidth) return;
        lastWrapWidth = deviceWidth;
        int cardWidth = CardWidthFor(deviceWidth);
        if (cardWidth != lastCardWidth)
        {
            lastCardWidth = cardWidth;
            foreach (var view in views.Values)
                view.Card.SetWrapWidth(cardWidth);
        }
        statePanel.SetWrapWidth(deviceWidth);
    }

    private int AvailableWidth() => Math.Max(0, ClientSize.Width - Padding.Horizontal);

    // Đủ rộng cho hai cột thẻ mặc định thì giữ mặc định để flow tự wrap thành cột;
    // hẹp hơn thì một cột toàn chiều rộng (trừ lề thẻ và thanh cuộn dọc).
    private int CardWidthFor(int available)
    {
        int twoColumns = LogicalToDeviceUnits(2 * (CsiCard.DefaultWidthLogical + 20));
        if (available >= twoColumns) return 0;
        return Math.Max(LogicalToDeviceUnits(260), available - LogicalToDeviceUnits(44));
    }

    // Header co giãn theo viewport (R2, review 06-r2): thay vì CẮT nội dung bằng trần
    // MaximumSize (che mất thẻ "Lỗi gửi" và độ tươi ở 640x360 @96 DPI), header nằm trong khung
    // cuộn headerScroll. Khung cao bằng nội dung khi nội dung vừa trần; khi nội dung tràn, khung
    // giữ đúng trần (luôn chừa tối thiểu cho vùng body) và thanh cuộn dọc + focus bàn phím của
    // KeyboardScrollPanel làm mọi chỉ số vẫn tới được. Chiều cao nội dung đo bằng
    // GetPreferredSize ở chiều rộng hiện tại nên không phụ thuộc thứ tự layout; chỉ gán khi
    // giá trị đổi nên các lượt layout kế tiếp hội tụ (hẹp hơn chỉ làm nội dung cao hơn).
    private void ApplyHeaderViewport()
    {
        if (applyingHeaderViewport) return;
        applyingHeaderViewport = true;
        try
        {
            int minBody = LogicalToDeviceUnits(120);
            int cap = Math.Max(LogicalToDeviceUnits(64), ClientSize.Height - minBody);
            int width = Math.Max(1, headerScroll.ClientSize.Width);
            int content = header.GetPreferredSize(new Size(width, 0)).Height;
            int target = Math.Max(1, Math.Min(content, cap));
            if (headerScroll.Height != target)
                headerScroll.Height = target;
        }
        finally { applyingHeaderViewport = false; }
    }

    private void ApplyMetrics()
    {
        int pad = LogicalToDeviceUnits(12);
        Padding = new Padding(pad);
        heading.Margin = new Padding(0, 0, 0, LogicalToDeviceUnits(6));
        fleetFreshness.Margin = new Padding(0, LogicalToDeviceUnits(4), 0, 0);
        foreach (var view in views.Values)
            foreach (var button in ButtonsOf(view))
                ApplyButtonMetrics(button);
    }

    private void ApplyButtonMetrics(Button button)
    {
        button.Padding = new Padding(LogicalToDeviceUnits(10), LogicalToDeviceUnits(4),
            LogicalToDeviceUnits(10), LogicalToDeviceUnits(4));
        button.Margin = new Padding(0, LogicalToDeviceUnits(2), LogicalToDeviceUnits(8), LogicalToDeviceUnits(2));
    }

    private MetricCard SummaryCard(string title)
    {
        var card = new MetricCard();
        card.SetContentWidth(200);
        card.SetValue(title, "", "");
        return card;
    }

    private void ResetSummary()
    {
        totalCard.SetValue("Thiết bị", "", "");
        liveCard.SetValue("Đang đồng bộ", "", "");
        errorCard.SetValue("Lỗi gửi", "", "");
        fleetFreshness.SetStatus("Chưa có dữ liệu", CsiTone.Neutral);
    }

    private static bool SameScope(ConsoleAccess a, ConsoleAccess b) =>
        a.Appointment == b.Appointment &&
        string.Equals(a.Role, b.Role, StringComparison.Ordinal) &&
        string.Equals(a.Scope, b.Scope, StringComparison.Ordinal) &&
        a.Fleet == b.Fleet && a.Manage == b.Manage &&
        (a.Rooms ?? Array.Empty<string>()).SequenceEqual(b.Rooms ?? Array.Empty<string>(), StringComparer.Ordinal);

    // Fail-closed phạm vi fleet, soi theo server (src/API/CSI/Fleet.cs): server chỉ trả
    // fleet cho actor kỹ thuật phủ ít nhất một phòng. Dashboard áp dụng lại trên access
    // HIỆN TẠI trước khi hiển thị, đếm hoặc nâng sự kiện; không suy diễn quyền.
    // R2 (review 06-r2): mục phòng null/rỗng/chỉ khoảng trắng KHÔNG được tính là phòng được
    // cấp hay đích thao tác — trước đây Rooms=[" "] vẫn bật assign cho node chưa gán phòng
    // và Rooms=["WardA-101",""] vẫn bật remap với đích rỗng. Chỉ kiểm tra ĐỊNH DẠNG mục,
    // không sao chép registry phòng triển khai của server.
    private static bool IsUsableRoom(string? room) => !string.IsNullOrWhiteSpace(room);

    private static bool HasFleetScope(ConsoleAccess access) =>
        access.Fleet && (access.Rooms?.Any(IsUsableRoom) ?? false);

    // Node có phòng chỉ thuộc phạm vi khi phòng nằm trong danh sách được cấp. Node chưa
    // gán phòng là thiết bị chưa đăng ký; server chỉ gửi chúng khi actor phủ phòng gốc,
    // mà client không thể suy ra lại phòng gốc nếu không sao chép registry triển khai của
    // server, nên chúng hiển thị được khi chính phạm vi fleet hợp lệ. Node có phòng sai
    // định dạng (rỗng/khoảng trắng) thì fail-closed: không hiển thị, không đếm, không thao tác.
    private static bool NodeInScope(ConsoleAccess access, NodeHealth node)
    {
        if (!HasFleetScope(access)) return false;
        if (node.Room is null) return true;
        if (!IsUsableRoom(node.Room)) return false;
        return (access.Rooms ?? Array.Empty<string>()).Contains(node.Room, StringComparer.Ordinal);
    }

    // contracts.md: nút ghi chỉ khi Fleet và Manage và Role == DeviceTechnician và node đủ điều kiện.
    private static bool CanManage(ConsoleAccess access) =>
        access.Fleet && access.Manage && string.Equals(access.Role, "DeviceTechnician", StringComparison.Ordinal);

    // Assign cần đích đến hợp lệ: ít nhất một phòng được cấp DÙNG ĐƯỢC (không null/rỗng/trống).
    private static bool CanAssign(ConsoleAccess access, NodeHealth node) =>
        CanManage(access) && HasFleetScope(access) && !node.Retired && node.Room is null;

    private static bool CanRotate(ConsoleAccess access, NodeHealth node) =>
        CanManage(access) && NodeInScope(access, node) && !node.Retired && IsUsableRoom(node.Room);

    // Remap cần đích đến là một phòng được cấp dùng được KHÁC phòng hiện tại của node.
    private static bool CanRemap(ConsoleAccess access, NodeHealth node) =>
        CanManage(access) && NodeInScope(access, node) && !node.Retired && IsUsableRoom(node.Room) && !node.Pending &&
        (access.Rooms ?? Array.Empty<string>()).Any(room =>
            IsUsableRoom(room) && !string.Equals(room, node.Room, StringComparison.Ordinal));

    private void ReconcileViews(FleetSummary fleet)
    {
        var access = currentAccess;
        var present = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in fleet.Nodes ?? Array.Empty<NodeHealth>())
        {
            // Fail-closed: node ngoài phạm vi được cấp HIỆN TẠI không được hiển thị, không
            // được giữ lại từ snapshot trước và không được đếm.
            if (node is null || access is null || !NodeInScope(access, node)) continue;
            present.Add(node.Device);
            if (views.TryGetValue(node.Device, out var existing))
            {
                // Cập nhật tại chỗ: không tạo lại thẻ hay vùng Actions nên giữ nguyên focus.
                existing.Node = node;
                existing.Card.Bind(node);
            }
            else
            {
                views.Add(node.Device, CreateView(node));
            }
        }
        foreach (var device in views.Keys.Where(d => !present.Contains(d)).ToList())
            RemoveView(device);
        ApplyOrder(fleet);
    }

    private NodeView CreateView(NodeHealth node)
    {
        var card = new DeviceStatusCard();
        card.Bind(node);
        var view = new NodeView(card, node);
        view.Assign = CreateActionButton("Gán phòng", node.Device, view, "assign");
        view.Rotate = CreateActionButton("Đổi khóa", node.Device, view, "rotate");
        view.Remap = CreateActionButton("Đề xuất chuyển", node.Device, view, "remap");
        card.Actions.Controls.Add(view.Assign);
        card.Actions.Controls.Add(view.Rotate);
        card.Actions.Controls.Add(view.Remap);
        if (lastCardWidth is int width) card.SetWrapWidth(width);
        cardsFlow.Controls.Add(card);
        return view;
    }

    private Button CreateActionButton(string text, string device, NodeView view, string operation)
    {
        var button = CsiDesign.PrimaryAction(text);
        button.Visible = false;
        button.AccessibleName = $"{text} · {device}";
        ApplyButtonMetrics(button);
        button.Click += (_, _) => RaiseAction(view, operation);
        return button;
    }

    private static Button[] ButtonsOf(NodeView view) => [view.Assign, view.Rotate, view.Remap];

    private void ApplyOrder(FleetSummary fleet)
    {
        int index = 0;
        foreach (var node in fleet.Nodes ?? Array.Empty<NodeHealth>())
        {
            if (node is null || !views.TryGetValue(node.Device, out var view)) continue;
            if (cardsFlow.Controls.GetChildIndex(view.Card) != index)
                cardsFlow.Controls.SetChildIndex(view.Card, index);
            index++;
        }
    }

    private void RemoveView(string device)
    {
        if (!views.TryGetValue(device, out var view)) return;
        views.Remove(device);
        bool hadFocus = view.Card.ContainsFocus;
        cardsFlow.Controls.Remove(view.Card);
        view.Card.Dispose();
        if (hadFocus) FocusStableTarget();
    }

    // Đưa focus tới nút thao tác còn hiển thị; nếu không có, tới chính dashboard.
    private void FocusStableTarget(Control? excluding = null)
    {
        foreach (var view in views.Values)
            foreach (var button in ButtonsOf(view))
                if (!ReferenceEquals(button, excluding) && button.Visible && button.Enabled)
                {
                    button.Focus();
                    return;
                }
        Focus();
    }

    private void RaiseAction(NodeView view, string operation)
    {
        // Kiểm tra lại quyền truy cập HIỆN TẠI và node HIỆN TẠI trước khi nâng sự kiện:
        // trạng thái lúc nút được vẽ có thể đã cũ sau khi quyền hoặc fleet đổi.
        var access = currentAccess;
        if (access is null || currentFleet is null) return;
        if (!views.TryGetValue(view.Node.Device, out var current) || !ReferenceEquals(current, view)) return;

        Button? button = operation switch
        {
            "assign" => view.Assign,
            "rotate" => view.Rotate,
            "remap" => view.Remap,
            _ => null // chỉ assign, rotate và remap được phép
        };
        // Từ chối thao tác ẩn: nút không hiển thị hiệu lực (nút ẩn, dải Actions ẩn, thẻ
        // ẩn hoặc vùng cuộn ẩn do ShowStatus/hết hạn) không được nâng sự kiện, kể cả khi
        // được kích hoạt lập trình.
        if (button is null || !IsEffectivelyVisible(button))
        {
            UpdateActionVisibility(current);
            return;
        }
        if (lastTotalAge >= DisplayCap)
        {
            // Dữ liệu đã quá 30 giây kể từ lúc bắt đầu request: không nâng sự kiện trên dữ liệu hết hạn.
            ApplyFreshness(lastTotalAge);
            return;
        }
        var node = current.Node;
        bool allowed = operation switch
        {
            "assign" => CanAssign(access, node),
            "rotate" => CanRotate(access, node),
            "remap" => CanRemap(access, node),
            _ => false
        };
        if (!allowed)
        {
            // Quyền hoặc trạng thái node đã đổi: ẩn nút không còn hợp lệ thay vì nâng sự kiện.
            UpdateActionVisibility(current);
            return;
        }
        ActionRequested?.Invoke(node, operation);
    }

    // Hiển thị hiệu lực của nút trong cây dashboard: nút và mọi cha tới chính dashboard
    // đều phải hiển thị. Đi bộ tường minh để không phụ thuộc chi tiết getter Visible.
    private bool IsEffectivelyVisible(Control control)
    {
        for (Control? c = control; c is not null; c = c.Parent)
        {
            if (!c.Visible) return false;
            if (ReferenceEquals(c, this)) return true;
        }
        return false;
    }

    private void UpdateActionVisibility(NodeView view)
    {
        // Khi vùng nội dung đang ẩn (ShowStatus, chờ Bind), nút phải ẩn TƯỜNG MINH (trạng
        // thái riêng = false), không chỉ kế thừa cha ẩn; chỉ tính lại theo quyền và node
        // HIỆN TẠI khi vùng nội dung đang hiển thị. Dùng cờ contentShown do chính dashboard
        // theo dõi, KHÔNG dùng getter scrollHost.Visible: getter gộp cả cha ẩn nên bind lúc
        // dashboard đang ẩn sẽ hiểu nhầm "vùng nội dung ẩn", ẩn tường minh mọi nút và làm nút
        // đủ điều kiện không hiện lại khi cha hiện ra cho tới tick freshness sau (R2).
        if (!contentShown)
        {
            HideActions(view);
            return;
        }
        var access = currentAccess;
        bool any = false;
        any |= SetActionVisible(view.Assign, access is not null && CanAssign(access, view.Node));
        any |= SetActionVisible(view.Rotate, access is not null && CanRotate(access, view.Node));
        any |= SetActionVisible(view.Remap, access is not null && CanRemap(access, view.Node));
        view.Card.Actions.Visible = any;
    }

    private void HideActions(NodeView view)
    {
        SetActionVisible(view.Assign, false);
        SetActionVisible(view.Rotate, false);
        SetActionVisible(view.Remap, false);
        view.Card.Actions.Visible = false;
    }

    private bool SetActionVisible(Button button, bool visible)
    {
        // Getter Visible của WinForms gộp cả cha ẩn nên KHÔNG được dùng để quyết định có
        // gán hay không: so sánh qua getter sẽ bỏ qua việc cập nhật trạng thái RIÊNG của
        // nút khi cha đang ẩn, và nút cũ hiện lại khi cha hiện lại (rebind sau ShowStatus).
        // Luôn gán qua setter — setter ghi trạng thái riêng bất kể cha ẩn hay hiện.
        bool wasFocused = button.Focused;
        button.Visible = visible;
        if (wasFocused && !visible) FocusStableTarget(button);
        return visible;
    }

    private void RefreshSummary()
    {
        var fleet = currentFleet!;
        var access = currentAccess;
        int total = 0;
        long errors = 0;
        foreach (var node in fleet.Nodes ?? Array.Empty<NodeHealth>())
        {
            // Chỉ đếm node trong phạm vi được cấp HIỆN TẠI (fail-closed như khi hiển thị).
            if (node is null || access is null || !NodeInScope(access, node)) continue;
            total++;
            errors += node.Errors;
        }
        totalCard.SetValue("Thiết bị", total.ToString(), "trong phạm vi được cấp");
        errorCard.SetValue("Lỗi gửi", errors.ToString(), "tổng bộ đếm của fleet");
    }

    private FleetRadio? radio;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal FleetRadio? Radio
    {
        get => radio;
        set
        {
            if (radio == value) return;
            radio = value;
            if (radio == null && !IsDisposed && !Disposing) ApplyFreshness(lastTotalAge);
        }
    }

    private void ApplyFreshness(TimeSpan total)
    {
        var fleet = currentFleet;
        if (fleet is null) return;
        if (total < TimeSpan.Zero) total = TimeSpan.Zero;
        lastTotalAge = total;
        if (total >= DisplayCap)
        {
            // contracts.md: xóa dữ liệu cũ ngay khi hết hạn. Quá 30 giây kể từ lúc bắt đầu
            // request, snapshot không còn được hiển thị: thẻ, tổng hợp và thao tác bị xóa
            // ngay và khung trạng thái hiện thông báo hết hạn.
            ExpireView();
            return;
        }

        int live = 0, counted = 0, local = 0;
        foreach (var view in views.Values)
        {
            counted++;
            var (text, tone) = FreshnessText(view.Node, fleet.ServerUtc, total);
            var sample = view.Node is { Room: "WardA-101", Pending: false, Retired: false }
                ? Radio?.Current(view.Node.Device) : null;
            view.Card.ShowRadio(view.Node, sample);
            if (sample != null)
            {
                local++;
                text = $"Trực tiếp LAN · {sample.Packets:N0} gói";
                tone = CsiTone.Live;
            }
            view.Card.Freshness.SetStatus(text, tone);
            if (tone == CsiTone.Live) live++;
            UpdateActionVisibility(view);
        }

        liveCard.SetValue("Đang đồng bộ", live.ToString(), local > 0 ? $"{local} qua LAN" : "trong 30 giây");
        fleetFreshness.SetStatus(local > 0 ? $"Trực tiếp LAN · {local}/2 thiết bị" : FleetFreshnessText(live, counted),
            local > 0 ? (local == 2 ? CsiTone.Live : CsiTone.Warning) : FleetFreshnessTone(live, counted));
        ApplyHeaderViewport();
    }

    // Xóa toàn bộ nội dung fleet ngay khi snapshot chạm trần 30 giây (contracts.md: clear
    // prior data immediately on expiry): thẻ bị gỡ và dispose, tổng hợp bị xóa, thao tác
    // ẩn, khung trạng thái hiện thông báo hết hạn. Giữ currentAccess để theo dõi phạm vi;
    // currentFleet = null nên UpdateFreshness và RaiseAction không còn dữ liệu để áp dụng.
    private void ExpireView()
    {
        bool hadFocus = ContainsFocus;
        foreach (var device in views.Keys.ToList())
        {
            var view = views[device];
            cardsFlow.Controls.Remove(view.Card);
            view.Card.Dispose();
        }
        views.Clear();
        currentFleet = null;
        ResetSummary();
        fleetFreshness.SetStatus(ExpiredText, CsiTone.Warning);
        contentShown = false;
        scrollHost.Visible = false;
        statePanel.SetStatus(ExpiredText, CsiTone.Warning);
        statePanel.Visible = true;
        if (hadFocus) Focus();
    }

    // Phân biệt rõ: chưa có mẫu, mốc thời gian tương lai (dữ liệu lỗi), đang đồng bộ, dữ liệu cũ.
    private static (string Text, CsiTone Tone) FreshnessText(NodeHealth node, DateTimeOffset server, TimeSpan total)
    {
        if (node.SeenUtc is not DateTimeOffset seen)
            return ("Chưa có dữ liệu", CsiTone.Neutral);
        string stamp = seen.ToLocalTime().ToString("dd/MM HH:mm:ss");
        if (seen > server)
            return ($"Mốc thời gian không hợp lệ · {stamp}", CsiTone.Error);
        return SyncStatus.Live(seen, server, total)
            ? ($"Đang đồng bộ · {stamp}", CsiTone.Live)
            : ($"Dữ liệu cũ · {stamp}", CsiTone.Warning);
    }

    private static string FleetFreshnessText(int live, int counted)
    {
        if (counted == 0) return "Chưa có dữ liệu";
        if (live == counted) return $"Đang đồng bộ · {live}/{counted} thiết bị";
        if (live == 0) return $"Dữ liệu cũ · 0/{counted} thiết bị trong 30 giây";
        return $"Cập nhật một phần · {live}/{counted} thiết bị trong 30 giây";
    }

    private static CsiTone FleetFreshnessTone(int live, int counted)
    {
        if (counted == 0) return CsiTone.Neutral;
        return live == counted ? CsiTone.Live : CsiTone.Warning;
    }

    private void ShowContent(bool hasNodes)
    {
        bool focusInStatus = statePanel.ContainsFocus;
        bool focusInContent = scrollHost.ContainsFocus;
        contentShown = hasNodes;
        scrollHost.Visible = hasNodes;
        statePanel.Visible = !hasNodes;
        if (hasNodes)
        {
            // Vùng nội dung vừa hiện lại: tính lại trạng thái RIÊNG của các nút theo quyền
            // và node HIỆN TẠI (chúng đã được ẩn tường minh khi vùng nội dung ẩn).
            foreach (var view in views.Values)
                UpdateActionVisibility(view);
        }
        else
        {
            statePanel.SetStatus(EmptyText, CsiTone.Neutral);
        }
        if (focusInStatus && hasNodes) FocusStableTarget();
        else if (focusInContent && !hasNodes) Focus();
    }

    // R2 (review 06-r2): khi dashboard hoặc cha hiện lại, tính lại NGAY trạng thái RIÊNG của
    // các nút thao tác theo quyền truy cập và node HIỆN TẠI — không chờ tick freshness tiếp
    // theo. Từ chối click ẩn vẫn do RaiseAction + IsEffectivelyVisible (getter Visible đi hết
    // chuỗi cha) đảm nhiệm, nên nút đủ điều kiện chỉ nâng sự kiện khi thật sự nhìn thấy được.
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (IsDisposed || !Visible || !contentShown || views.Count == 0) return;
        foreach (var view in views.Values)
            UpdateActionVisibility(view);
    }

    // Vùng cuộn dùng chung cho danh sách thiết bị (scrollHost) và header (headerScroll).
    // Panel mặc định Selectable=false nên không thể nhận focus bàn phím; theo mẫu R3 đã duyệt
    // của 01 (StatePanel.ScrollHostPanel): vùng cuộn chỉ trở thành điểm dừng Tab khi đang hiển
    // thị và nội dung thật sự tràn khung nhìn, xử lý phím cuộn trong ProcessCmdKey và vẽ khung
    // focus nhìn thấy được. Nhờ vậy chế độ chỉ-đọc vẫn cuộn được bằng bàn phím mà không tạo
    // điểm dừng Tab thừa khi nội dung vừa khung nhìn. R2: header dùng cùng cơ chế để mọi thẻ
    // chỉ số + độ tươi vẫn tới được ở viewport nhỏ thay vì bị cắt mất.
    private sealed class KeyboardScrollPanel : Panel
    {
        private const int WM_KEYDOWN = 0x0100;
        private bool keyboardFocusable;
        private bool focusCueVisible;

        public KeyboardScrollPanel()
        {
            AutoScroll = true;
            BackColor = CsiDesign.Stage;
            TabStop = false;
        }

        // Bật/tắt khả năng nhận focus bàn phím (TabStop + Selectable) theo nhu cầu cuộn.
        internal void SetKeyboardFocusable(bool value)
        {
            TabStop = value;
            SetStyle(ControlStyles.Selectable, value);
        }

        // Bước cuộn một dòng quy đổi theo DPI; bước trang bằng chiều cao khung nhìn.
        private int LineStep => Math.Max(1, LogicalToDeviceUnits(16));
        private int PageStep => Math.Max(1, ClientSize.Height);

        // Vị trí cuộn dọc hiện tại tính bằng pixel từ đầu nội dung (dương = cuộn xuống).
        private int CurrentScrollY => -AutoScrollPosition.Y;

        // True khi nội dung cao hơn khung nhìn, tức là thật sự có gì đó để cuộn.
        private bool CanScroll => DisplayRectangle.Height > ClientSize.Height;

        // R3: chỉ là mục tiêu bàn phím khi đang hiển thị và thật sự có nội dung tràn.
        private void UpdateKeyboardTarget()
        {
            bool wanted = Visible && CanScroll;
            if (wanted == keyboardFocusable) return;
            keyboardFocusable = wanted;
            SetKeyboardFocusable(wanted);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            UpdateKeyboardTarget();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            UpdateKeyboardTarget();
        }

        // R3: xử lý phím cuộn trong ProcessCmdKey, trước khi phím biến thành sự kiện
        // KeyDown. ProcessCmdKey chỉ chạy trên điều khiển đang có focus; phím không liên
        // quan (Tab, ký tự...) được chuyển tiếp cho xử lý mặc định của cha.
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

        // AutoScrollPosition nhận giá trị dương để cuộn xuống và tự kẹp vào khoảng hợp lệ.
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
            if (focusCueVisible) DrawFocusCue(e.Graphics);
        }

        // R3: khung focus dày 2 px logic màu xanh design-system, vẽ trọn trong biên điều
        // khiển. Tách thành phương thức riêng để kiểm thử offscreen render trực tiếp.
        internal void DrawFocusCue(Graphics g)
        {
            int thickness = Math.Max(2, LogicalToDeviceUnits(2));
            int width = ClientSize.Width;
            int height = ClientSize.Height;
            if (width <= 0 || height <= 0) return;
            using var brush = new SolidBrush(CsiDesign.Blue);
            g.FillRectangle(brush, 0, 0, width, thickness);
            g.FillRectangle(brush, 0, height - thickness, width, thickness);
            g.FillRectangle(brush, 0, 0, thickness, height);
            g.FillRectangle(brush, width - thickness, 0, thickness, height);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) headingFont.Dispose();
        base.Dispose(disposing);
    }

    private sealed class NodeView
    {
        internal NodeView(DeviceStatusCard card, NodeHealth node)
        {
            Card = card;
            Node = node;
        }

        internal readonly DeviceStatusCard Card;
        internal NodeHealth Node;
        internal Button Assign = null!;
        internal Button Rotate = null!;
        internal Button Remap = null!;
    }
}
