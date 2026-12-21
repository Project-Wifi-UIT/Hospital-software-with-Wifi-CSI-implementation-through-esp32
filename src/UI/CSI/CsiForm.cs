using System.Diagnostics;
using System.Text.Json;
using Hospital.Csi;
using HospitalUsers.Services;
using HospitalUsers.UI;

namespace HospitalUsers.Forms;

internal sealed class CsiForm : Form
{
    private static readonly Color Navy = UiTheme.TextPrimary;
    private static readonly Color Teal = UiTheme.TealAccent;
    private static readonly Color Amber = UiTheme.WarningText;
    private readonly HospitalApiClient api;
    private readonly ComboBox appointments = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 375 };
    private readonly Label badge = TextLine("Đang đồng bộ…", Navy);
    private readonly FlowLayoutPanel cards = new() { Dock = DockStyle.Fill, AutoScroll = true, Padding = new(12) };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 1000 };
    private readonly CancellationTokenSource lifetime = new();
    private readonly Stopwatch elapsed = new();
    private readonly Font headingFont = new("Segoe UI", 14, FontStyle.Bold);
    private TimeSpan requestAge;
    private readonly List<(Label Label, DateTimeOffset? Seen, DateTimeOffset Server)> samples = [];
    private bool busy;
    private TimeSpan expires;
    private readonly Button refresh = ActionButton("Làm mới");

    internal CsiForm(HospitalApiClient client, ConsoleAccess[] choices)
    {
        api = client;
        Text = "Bảng CSI  |  Bệnh viện";
        StartPosition = FormStartPosition.CenterParent;
        Font = UiTheme.Body;
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new Size(720, 500);
        ClientSize = new Size(1020, 690);
        BackColor = UiTheme.CanvasBg;
        var header = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new(16), BackColor = UiTheme.CardBg };
        UiTheme.StyleComboBox(appointments);
        appointments.DataSource = choices;
        header.Controls.AddRange([appointments, refresh, badge]);
        Controls.Add(cards);
        Controls.Add(header);
        Shown += async (_, _) => await Sync();
        appointments.SelectionChangeCommitted += async (_, _) => { Clear(); await Sync(); };
        refresh.Click += async (_, _) => await Sync();
        timer.Tick += async (_, _) =>
        {
            if (samples.Count != 0 && elapsed.Elapsed >= expires)
            {
                Clear();
                badge.ForeColor = Amber;
                badge.Text = "Đã hết thời hạn hiển thị";
            }
            UpdateBadge();
            if (!busy && elapsed.Elapsed >= TimeSpan.FromSeconds(10)) await Sync();
        };
        FormClosed += (_, _) => { timer.Dispose(); lifetime.Cancel(); lifetime.Dispose(); headingFont.Dispose(); };
    }

    private static Label TextLine(string text, Color color) => new()
    {
        Text = text, ForeColor = color, AutoSize = true, Margin = new(6, 5, 6, 5), MaximumSize = new Size(405, 0)
    };

    private static Button ActionButton(string text)
    {
        var button = new Button
        {
            AutoSize = true,
            Text = text,
            Padding = new(10, 4, 10, 4),
            Margin = new(5, 2, 5, 2)
        };
        UiTheme.StyleFlatButton(button, HospitalButtonVariant.Primary);
        return button;
    }

    private void Clear()
    {
        samples.Clear();
        while (cards.Controls.Count != 0) cards.Controls[0].Dispose();
    }

    private void UpdateBadge()
    {
        if (samples.Count == 0) return;
        int live = 0;
        foreach (var (label, seen, server) in samples)
        {
            bool fresh = SyncStatus.Live(seen, server, requestAge + elapsed.Elapsed);
            if (fresh) live++;
            label.ForeColor = fresh ? Teal : Amber;
            label.Text = seen == null ? "Chưa có dữ liệu" :
                $"{(fresh ? "Đang đồng bộ" : "Dữ liệu cũ")}  ·  {seen.Value.ToLocalTime():dd/MM HH:mm:ss}";
        }
        badge.ForeColor = live == samples.Count ? Teal : Amber;
        badge.Text = $"{live}/{samples.Count} cập nhật trong 30 giây";
    }

    private void Busy(bool value)
    {
        busy = value;
        cards.Enabled = refresh.Enabled = appointments.Enabled = !value;
    }

    private async Task Sync()
    {
        if (busy || appointments.SelectedItem is not ConsoleAccess access) return;
        var ct = lifetime.Token;
        Busy(true);
        badge.Text = "Đang đồng bộ…";
        var started = Stopwatch.StartNew();
        try
        {
            if (access.Fleet)
            {
                var fleet = await api.ConsoleRequestAsync<FleetSummary>(access.Appointment, "api/admin/devices/fleet", ct);
                if (ct.IsCancellationRequested) return;
                Clear();
                expires = TimeSpan.FromSeconds(30);
                foreach (var node in fleet.Nodes) ShowNode(access, fleet.ServerUtc, node);
            }
            else
            {
                var rooms = new List<RoomSummary>();
                foreach (var room in access.Rooms)
                    rooms.Add(await api.ConsoleRequestAsync<RoomSummary>(access.Appointment,
                        $"api/csi/rooms/{Uri.EscapeDataString(room)}?summary=true&limit=12", ct));
                if (ct.IsCancellationRequested) return;
                Clear();
                expires = rooms.Min(r => r.UntilUtc - r.ServerUtc) - started.Elapsed;
                if (expires > TimeSpan.Zero)
                    foreach (var room in rooms) ShowRoom(room);
            }
            badge.Text = "Không có dữ liệu trong phạm vi";
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            if (ct.IsCancellationRequested) return;
            Clear();
            badge.ForeColor = Amber;
            badge.Text = "Không thể đồng bộ. Hãy kiểm tra kết nối và quyền truy cập.";
        }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                Busy(false);
                requestAge = started.Elapsed;
                elapsed.Restart();
                UpdateBadge();
                timer.Start();
            }
        }
    }

    private FlowLayoutPanel Card(string title, DateTimeOffset? at, DateTimeOffset server)
    {
        var card = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, BackColor = Color.White,
            Padding = new(16), Margin = new(10), MinimumSize = new(445, 200)
        };
        var sync = TextLine("", Teal);
        samples.Add((sync, at, server));
        var heading = TextLine(title, Navy);
        heading.Font = headingFont;
        card.Controls.AddRange([heading, sync]);
        cards.Controls.Add(card);
        return card;
    }

    private static string State(string? code) => code switch
    {
        "quiet" => "Yên tĩnh", "motion" => "Chuyển động", "ambiguous" => "Chưa rõ",
        "offline" => "Mất tín hiệu", _ => "Chưa có đánh giá"
    };

    private void ShowRoom(RoomSummary room)
    {
        var latest = room.History.FirstOrDefault();
        var card = Card($"Phòng {room.Room}  ·  {State(latest?.State)}", latest?.EffectiveUtc, room.ServerUtc);
        card.Controls.Add(TextLine("Tín hiệu theo phòng · Không xác định sự hiện diện", Color.DimGray));
        card.Controls.Add(TextLine($"Lịch sử ca  {room.FromUtc.ToLocalTime():HH:mm} – {room.UntilUtc.ToLocalTime():HH:mm}", Teal));
        foreach (var row in room.History)
            card.Controls.Add(TextLine($"{row.EffectiveUtc.ToLocalTime():HH:mm:ss}     {State(row.State)}", Navy));
    }

    private void ShowNode(ConsoleAccess access, DateTimeOffset server, NodeHealth node)
    {
        var card = Card($"{node.Device}  ·  {node.Model}", node.SeenUtc, server);
        var rate = node.RateHz is double hz ? $"{hz:0.0} Hz" : "Chưa có số đo";
        card.Controls.Add(TextLine($"{node.Room ?? "Chưa gán phòng"}   ·   Tốc độ liên kết: {rate}", Navy));
        card.Controls.Add(TextLine($"Lượt gửi: {node.Uploads}   ·   Lỗi: {node.Errors}   ·   " +
            (node.Retired ? "Đã ngừng" : node.Pending ? "Đang chuyển phòng" : node.Room == null ? "Chưa đăng ký" : "Khóa SHA-256"), Navy));
        if (!access.Manage || node.Retired) return;
        var actions = new FlowLayoutPanel { AutoSize = true };
        card.Controls.Add(actions);
        void Add(string label, string operation)
        {
            var button = ActionButton(label);
            actions.Controls.Add(button);
            button.Click += async (_, _) => await Execute(access, node, operation, label);
        }
        if (node.Room == null) Add("Gán phòng", "assign");
        else
        {
            Add("Đổi khóa", "rotate");
            if (!node.Pending && access.Rooms.Any(r => r != node.Room)) Add("Đề xuất chuyển", "remap");
        }
    }

    private async Task Execute(ConsoleAccess access, NodeHealth node, string operation, string label)
    {
        if (busy) return;
        Busy(true);
        var ct = lifetime.Token;
        try
        {
            using var dialog = new Form { Text = $"{label} · {node.Device}", StartPosition = FormStartPosition.CenterParent,
                ClientSize = new Size(530, 220), Font = Font, FormBorderStyle = FormBorderStyle.FixedDialog };
            var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, Padding = new(16) };
            var rooms = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300,
                DataSource = access.Rooms.Where(r => r != node.Room).ToArray(), Visible = operation != "rotate" };
            var hash = new TextBox { Width = 475, MaxLength = 65, Visible = operation != "remap" };
            var confirm = ActionButton(label);
            confirm.DialogResult = DialogResult.OK;
            panel.Controls.AddRange([rooms, TextLine(operation == "remap" ?
                "Cần xác nhận độc lập. Có hiệu lực sau 15 phút nếu được duyệt." :
                "Nhập SHA-256 của khóa API mới (64 ký tự hex).", Navy), hash, confirm]);
            dialog.Controls.Add(panel);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            if (operation != "remap" && (hash.Text.Length != 64 || !hash.Text.All(Uri.IsHexDigit)))
            {
                MessageBox.Show(this, "Giá trị SHA-256 không hợp lệ.");
                return;
            }
            var response = await api.ConsoleRequestAsync<JsonElement>(access.Appointment,
                $"api/admin/devices/{Uri.EscapeDataString(node.Device)}/console/{operation}", ct,
                new { room = operation == "rotate" ? null : rooms.SelectedItem, sha256 = operation == "remap" ? null : hash.Text });
            if (!ct.IsCancellationRequested)
                MessageBox.Show(this, operation == "remap" ? $"Mã đề xuất cần xác nhận độc lập: {response.GetProperty("id").GetGuid()}" :
                    "Đã cập nhật thiết bị.", label);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException)
        {
            if (!ct.IsCancellationRequested) MessageBox.Show(this, "Không thể xác nhận thay đổi. Hãy kiểm tra lại thiết bị và quyền truy cập.");
        }
        finally
        {
            if (!ct.IsCancellationRequested) { Busy(false); await Sync(); }
        }
    }
}
