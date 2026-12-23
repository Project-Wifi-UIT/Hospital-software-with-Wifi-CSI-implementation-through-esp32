using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text.Json;
using HospitalUsers.Forms;
using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalUsers.Diagnostics;

internal static partial class UiWorkflowTest
{
    // Independent contract for persisted values, including spelling and punctuation.
    private static readonly (string Code, string Name)[] Departments =
    [
        ("CAP_CUU", "Cấp cứu"), ("HOI_SUC", "Hồi sức"), ("NOI_TONG_HOP", "Nội tổng hợp"),
        ("NGOAI_TONG_HOP", "Ngoại tổng hợp"), ("CHAN_DOAN_HINH_ANH", "Chẩn đoán hình ảnh"),
        ("DA_LIEU", "Da liễu"), ("TIM_MACH", "Tim mạch"), ("HO_HAP", "Hô hấp"),
        ("TIEU_HOA", "Tiêu hóa"), ("THAN_KINH", "Thần kinh"), ("CO_XUONG_KHOP", "Cơ xương khớp"),
        ("TAI_MUI_HONG", "Tai Mũi Họng"), ("MAT", "Mắt"), ("RANG_HAM_MAT", "Răng Hàm Mặt"),
        ("NHI", "Nhi"), ("SAN_PHU_KHOA", "Sản phụ khoa"), ("THAN_TIET_NIEU", "Thận – Tiết niệu"),
        ("NOI_TIET", "Nội tiết"), ("PHUC_HOI_CHUC_NANG", "Phục hồi chức năng"),
        ("UNG_BUOU", "Ung bướu"), ("CNTT", "CNTT")
    ];

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }

    private static void CheckDepartmentWorkflows(User admin)
    {
        string password = Guid.NewGuid().ToString("N") + "Zz9!";
        var input = new Registration("BV-TEST", "Mô Phỏng", $"synthetic@{Validation.EmailDomain}",
            "Tim mạch", "Doctor", "0300000000", password, password, true);
        Task.Run(() => CheckRegistrationHttp(input)).GetAwaiter().GetResult();
        CheckDepartmentChoices(admin, input);
        // Keep a real UI message loop for continuations between delayed clicks.
        using var host = new Form { ShowInTaskbar = false, Opacity = 0 };
        Exception? failure = null;
        host.Shown += (_, _) =>
        {
            try { CheckPortal(); }
            catch (Exception ex) { failure = ex; }
            finally { host.Close(); }
        };
        Application.Run(host);
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
    }

    private static async Task CheckRegistrationHttp(Registration input)
    {
        // Reserve an unlistened loopback port for a deterministic connection failure.
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        string url = $"http://{socket.LocalEndPoint}/";
        using var client = new HospitalApiClient(url);
        var offline = await client.RegisterWithDepartmentCheckAsync(input);
        Require(!offline.Success && offline.Message.Contains("Không tải được danh mục"), "Offline catalog");
        socket.Close();

        using var server = new HttpListener();
        server.Prefixes.Add(url);
        server.Start();
        var accepted = new ApiResult(true, "OK");
        var rejected = new ApiResult(false, "Vui lòng kiểm tra thông tin đăng ký.",
            new Dictionary<string, string> { ["Department"] = "Vui lòng chọn khoa trong danh sách." });
        await Scenario(200, DepartmentCatalog.Public with { Version = "other" }, input, null);
        await Scenario(200, DepartmentCatalog.Public, input, accepted);
        await Scenario(404, null, input with { Department = "Nội tổng hợp" }, accepted);
        await Scenario(404, null, input with { Department = "Tim mạch" }, rejected);

        async Task Scenario(int status, DepartmentCatalogResponse? catalog, Registration registration, ApiResult? postReply)
        {
            var result = client.RegisterWithDepartmentCheckAsync(registration);
            var get = await server.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(6));
            Require(get.Request is { HttpMethod: "GET", Url.AbsolutePath: "/api/departments" }, "Catalog GET");
            get.Response.StatusCode = status;
            get.Response.ContentType = "application/json";
            get.Response.Close(JsonSerializer.SerializeToUtf8Bytes(catalog), false);

            if (postReply is not null)
            {
                var post = await server.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(6));
                Require(post.Request is { HttpMethod: "POST", Url.AbsolutePath: "/api/auth/register" }, "Registration POST");
                using var body = await JsonDocument.ParseAsync(post.Request.InputStream);
                Require(body.RootElement.GetProperty("department").GetString() == registration.Department, "Posted department");
                post.Response.StatusCode = postReply.Success ? 200 : 400;
                post.Response.ContentType = "application/json";
                post.Response.Close(JsonSerializer.SerializeToUtf8Bytes(postReply), false);
                var actual = await result.WaitAsync(TimeSpan.FromSeconds(6));
                Require(actual.Success == postReply.Success, $"Registration for {registration.Department} after HTTP {status}");
                if (!postReply.Success)
                    Require(actual.Message == postReply.Message &&
                        actual.Errors?.GetValueOrDefault("Department") == postReply.Errors!["Department"],
                        "Legacy registration must surface the department validation error");
            }
            else
            {
                // An unexpected POST cannot complete and would also precede the next scenario's GET.
                var blocked = await result.WaitAsync(TimeSpan.FromSeconds(6));
                Require(!blocked.Success && blocked.Message.Contains("Khác phiên bản"), "Catalog mismatch");
            }
        }
    }

    private sealed class PendingUsers(IReadOnlyList<User> users) : IAdminService
    {
        public Task<(IReadOnlyList<User>?, string?)> LoadPendingAsync(User admin) =>
            Task.FromResult<(IReadOnlyList<User>?, string?)>((users, null));
        public Task<(bool, string)> DecideAsync(User a, int id, string d, string? r) => throw new NotSupportedException();
        public Task<(bool, string)> RevokeSessionsAsync(User a, string id) => throw new NotSupportedException();
        public Task<(bool, string)> SuspendUserAsync(User a, string id) => throw new NotSupportedException();
        public Task<(bool, string)> UnsuspendUserAsync(User a, string id) => throw new NotSupportedException();
        public Task<(bool, string)> AssignNurseRoomAsync(User a, string id, string room) => throw new NotSupportedException();
    }

    private static void CheckDepartmentChoices(User admin, Registration input)
    {
        const string legacy = "Khoa cũ";
        var users = Departments.Select(d => (string?)d.Name).Append(null).Append(legacy)
            .Select((name, i) => admin with { UserId = 200 + i, StaffId = $"BV-{2000 + i}",
                IsAdmin = false, Department = name, RequestedRole = "Doctor" }).ToArray();
        using var api = new HospitalApiClient($"http://{IPAddress.Loopback}/");
        using var register = new RegisterForm(api);
        var choices = C<ComboBox>(register, "cboKhoaPhong");
        var read = typeof(RegisterForm).GetMethod("Read", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Require(DepartmentCatalog.All.Count == 21 && DepartmentCatalog.Public.Departments.Count == 21 &&
            choices.Items.Count == 22 && choices.SelectedItem is DepartmentChoice { Name: null }, "Registration choices");

        using var approval = new AdminForm(admin, new PendingUsers(users)) { ShowInTaskbar = false, Opacity = 0 };
        approval.Show();
        Application.DoEvents();
        var filter = C<ComboBox>(approval, "cboLocKhoa");
        var grid = C<DataGridView>(approval, "grdYeuCauChoDuyet");
        Require(grid.Rows.Count == users.Length, "All pending users");
        foreach (var user in users)
        {
            var name = user.Department;
            string label = name switch
            {
                null => "Không thuộc khoa",
                legacy => legacy,
                "CNTT" => "Phòng Công nghệ thông tin (CNTT) — Đơn vị hành chính kỹ thuật nội bộ",
                _ => $"Khoa {name}"
            };
            filter.SelectedItem = filter.Items.OfType<DepartmentChoice>().Single(d => d.Name == name);
            Require(filter.Text == label && grid.Rows.Count == 1 && Equals(grid.Rows[0].Cells[0].Value, user.UserId)
                && Equals(grid.Rows[0].Cells[4].Value, label), $"Approval filter {label}");
            var errors = Validation.Register(input with { Department = name });
            if (name == legacy)
            {
                Require(errors.ContainsKey("Department") && !choices.Items.OfType<DepartmentChoice>()
                    .Any(d => d.Name == legacy), "Legacy registration");
                continue;
            }
            choices.SelectedItem = choices.Items.OfType<DepartmentChoice>().Single(d => d.Name == name);
            Require(errors.Count == 0 && choices.Text == label &&
                ((Registration)read.Invoke(register, null)!).Department == name, $"Registration value {label}");
            if (name is null) continue;
            var code = Departments.Single(d => d.Name == name).Code;
            var definition = DepartmentCatalog.Find(code)!;
            Require(definition.Summary.Name == name && definition.Summary.DisplayName == label &&
                definition.ScopeEnabled == (code != "CNTT"), $"Catalog {code}");
        }

        var appointments = Departments.Where(d => d.Code != "CNTT")
            .Select(d => new AccountAppointment(Guid.NewGuid(), "Doctor", d.Code))
            .Append(new AccountAppointment(Guid.NewGuid(), "Doctor", "OTHER")).ToArray();
        using var picker = new ComboBox { BindingContext = new BindingContext(), DataSource = appointments,
            DropDownStyle = ComboBoxStyle.DropDownList };
        foreach (var appointment in appointments)
        {
            picker.SelectedItem = appointment;
            var expected = appointment.Scope == "OTHER" ? "Doctor (OTHER)" :
                $"Doctor — Khoa {Departments.Single(d => d.Code == appointment.Scope).Name} ({appointment.Scope})";
            Require(picker.Text == expected && ((AccountAppointment)picker.SelectedItem!).Id == appointment.Id,
                $"Appointment {appointment.Scope}");
        }
    }

    private sealed class Assistant : IPatientAssistantService
    {
        public List<(string Message, string? Conversation)> Calls { get; } = [];
        public TaskCompletionSource<PatientAssistantResponse> Pending { get; private set; } = new();

        public Task<PatientAssistantResponse> AskAsync(string message, string? conversationId,
            CancellationToken cancellationToken = default)
        {
            Calls.Add((message, conversationId));
            Pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
            return Pending.Task;
        }
    }

    private static string Rendered(Control root) => string.Join("\n", root.Controls.Cast<Control>()
        .Where(c => c.Visible).Select(c => c is Label or Button ? c.Text : Rendered(c)));

    private static void CheckPortal()
    {
        var portal = new PatientPortalService();
        var patient = Task.Run(() => portal.GetProfileAsync("BN-202601")).GetAwaiter().GetResult()!;
        var assistant = new Assistant();
        using var form = new PatientPortalForm(patient, portal, assistant) { ShowInTaskbar = false, Opacity = 0 };
        if (form.Controls.Find("btnXemFhirJson", true).Length != 0 || form.Text.Contains("FHIR"))
            throw new InvalidOperationException("Unexpected technical patient controls.");
        form.Show();
        Application.DoEvents();
        C<Button>(form, "btnTabAssistant").PerformClick();
        var send = C<Button>(form, "btnAssistantSend");
        var reset = C<Button>(form, "btnAssistantReset");
        var input = C<TextBox>(form, "txtAssistantInput");
        var feed = C<Panel>(form, "pnlAssistantMessages");

        void Submit(string text)
        {
            input.Text = text;
            send.PerformClick();
            send.PerformClick();
        }

        void Reply(int count, string message, string? conversation, PatientAssistantResponse response)
        {
            Require(assistant.Calls.Count == count && assistant.Calls.Last() == (message, conversation)
                && !send.Enabled && !reset.Enabled && !input.Enabled && C<Panel>(feed, "pnlAssistantLoading").Visible,
                $"Pending assistant request {count}");
            assistant.Pending.SetResult(response);
            var deadline = Environment.TickCount64 + 5000;
            while (!send.Enabled && Environment.TickCount64 < deadline) Application.DoEvents();
            Require(send.Enabled && reset.Enabled && input.Enabled && !feed.Controls.Find("pnlAssistantLoading", true).Any(),
                $"Completed assistant request {count}");
        }

        const string disclaimer = "Chỉ tham khảo.";
        var action = new AssistantQuickAction("**Tìm đường**", "Chỉ đường tới khoa Tim mạch");
        var question = new PatientAssistantResponse(200, true, "Bản lặp", "test", "first",
            PatientAssistantVerdicts.Allowed, PatientAssistantPromptTopics.Wayfinding, null, disclaimer, false,
            Clarification: new($"**Bạn cần gì?** {disclaimer}"), QuickActions: [action, new("Khác", "Câu khác")]);
        Submit("Tìm khoa");
        Reply(1, "Tìm khoa", null, question);
        var quick = C<Button>(feed, "btnAssistantQuickAction0");
        var other = C<Button>(feed, "btnAssistantQuickAction1");
        Require(C<Label>(feed, "lblAssistantClarification").Text == "Bạn cần gì?" && quick.Text == "Tìm đường"
            && C<Label>(feed, "lblAssistantReplyHint").Visible && !Rendered(feed).Contains("Bản lặp"), "Clarification");
        const string draft = "  Tôi còn một câu hỏi  ";
        input.Text = draft;
        quick.PerformClick();
        Require(input.Text == draft, "Pending quick action preserves draft");
        quick.PerformClick();
        other.PerformClick();
        Require(quick.IsDisposed && other.IsDisposed, "Retire all choices immediately");

        var card = DepartmentCatalog.Find("TIM_MACH")!.Card!;
        var guidance = question with { ConversationId = "second", Clarification = null,
            GuidanceCard = card with { Services = [card.Services[0], "Dịch vụ ngoài danh mục", card.Services[0]],
                Note = $"# [Hướng dẫn](x) {disclaimer}" } };
        Reply(2, action.Message, "first", guidance);
        Require(input.Text == draft, "Successful quick action preserves draft");
        var reply = C<Label>(feed, "lblGuidanceDepartment").Parent!;
        var rendered = Rendered(reply);
        Require(C<Label>(reply, "lblGuidanceServices").Text == "Dịch vụ đã xác minh:\n• " + card.Services[0]
            && !rendered.Contains("ngoài danh mục") && rendered.Contains("Dữ liệu mô phỏng")
            && rendered.Contains(card.DepartmentName) && rendered.Contains(card.Hours)
            && rendered.Contains(card.Location) && rendered.Contains(card.Directions)
            && rendered.Contains("Lưu ý: Hướng dẫn") && rendered.Split(disclaimer).Length == 2
            && !rendered.Contains("Bản lặp") && rendered.IndexOfAny(['*', '#', '[', '`']) < 0, "Guidance content");
        var layoutErrors = new List<string>();
        CheckPortalLayout(form, feed, reply, layoutErrors);

        var previous = C<Button>(feed, "btnAssistantQuickAction0");
        Submit("Câu trả lời tự nhập");
        Require(previous.IsDisposed, "Typed reply retires actions");
        Reply(3, "Câu trả lời tự nhập", "second", question);
        var suggested = C<Button>(feed, "btnAssistantQuickAction1");
        Submit("Tôi muốn tìm đường");
        Require(suggested.IsDisposed, "Typed clarification retires suggestions");
        Reply(4, "Tôi muốn tìm đường", "first", guidance);
        var stale = C<Button>(feed, "btnAssistantQuickAction0");
        input.Text = draft;
        reset.PerformClick();
        Require(input.Text.Length == 0, "Reset clears draft");
        stale.PerformClick();
        Require(stale.IsDisposed && assistant.Calls.Count == 4 && C<Panel>(feed, "pnlAssistantWelcomeCard").Visible
            && feed.Controls.Find("pnlAssistantReply", true).Length == 0, "Reset retires conversation");

        Submit("Khẩn cấp");
        Reply(5, "Khẩn cấp", null, guidance with { HttpStatus = 503, Success = false, IsEmergency = true,
            GuardVerdict = PatientAssistantVerdicts.EmergencyEscalated, Message = $"**Gọi ngay** {disclaimer}" });
        var emergency = Rendered(C<Panel>(feed, "pnlEmergency"));
        Require(emergency.Contains("HTTP 503") && emergency.Contains("115") && emergency.Contains("Gọi ngay")
            && emergency.Split(disclaimer).Length == 2 && !emergency.Contains('*')
            && new[] { "pnlAssistantError", "pnlAssistantActions", "lblGuidanceDepartment" }
                .All(name => feed.Controls.Find(name, true).Length == 0), "Emergency precedence");

        Submit("Thông tin");
        Reply(6, "Thông tin", null, question with { Message = $"**Nội dung cũ** {disclaimer}",
            Clarification = null, QuickActions = null });
        var legacy = C<Panel>(feed, "pnlAssistantReply");
        Require(C<Label>(legacy, "lblAssistantMessage").Text == "Nội dung cũ" &&
            Rendered(legacy).Split(disclaimer).Length == 2, "Legacy response");

        Submit("Tìm khoa");
        Reply(7, "Tìm khoa", "first", question);
        var limited = C<Button>(feed, "btnAssistantQuickAction0");
        input.Text = draft;
        limited.PerformClick();
        var rateLimit = question with { HttpStatus = 429, Success = false, ConversationId = null,
            Message = "Vui lòng thử lại sau.", QuickActions = null, Clarification = null };
        Reply(8, action.Message, "first", rateLimit);
        limited.PerformClick();
        Require(limited.IsDisposed && assistant.Calls.Count == 8 && input.Text == draft
            && C<Panel>(feed, "pnlAssistantWarning").Visible, "Rate-limited action preserves draft and stays retired");
        send.PerformClick();
        Require(input.Text.Length == 0, "Typed submission clears input");
        Reply(9, draft.Trim(), "first", rateLimit);
        Require(input.Text == draft, "Rate-limited typed submission restores exact draft");
        Require(layoutErrors.Count == 0, string.Join(Environment.NewLine, layoutErrors));
    }

    private static void CheckPortalLayout(Form form, Panel feed, Control reply, List<string> errors)
    {
        int original = form.DeviceDpi;
        CheckWidths(original);
        // Match the suggested rectangle to the current size, including the last width check.
        var bounds = form.Bounds;
        int target = original == 120 ? 96 : 120;
        try
        {
            Change(target, new Rectangle(bounds.Location, Size.Round(bounds.Size * ((float)target / original))));
            CheckWidths(target);
        }
        finally { Change(original, bounds); }
        CheckWidths(original);

        void Change(int dpi, Rectangle size)
        {
            var suggested = new WindowRect(size);
            SendMessageW(form.Handle, 0x02E0, (nuint)(dpi | dpi << 16), ref suggested);
            Application.DoEvents();
        }

        void CheckWidths(int dpi)
        {
            // Cap widths to working area — CI runners have smaller screens.
            var working = Screen.FromControl(form).WorkingArea;
            int maxW = (int)(working.Width / (dpi / 96f) * 0.90);
            int maxH = (int)(working.Height / (dpi / 96f) * 0.90);
            foreach (int width in new[] { Math.Min(680, maxW), Math.Min(1120, maxW) })
            {
                // Set size best-effort; verify layout at ACTUAL achieved size.
                var requested = Size.Round(new Size(width, Math.Min(740, maxH)) * (dpi / 96f));
                form.Size = requested + (form.Size - form.ClientSize);
                Application.DoEvents();
                var actual = form.ClientSize;
                var composer = C<TableLayoutPanel>(form, "tblComposerLayout");
                bool narrow = actual.Width < form.LogicalToDeviceUnits(800);
                if (form.DeviceDpi != dpi || composer.ColumnCount != (narrow ? 1 : 2)
                    || feed.Height <= 0 || feed.HorizontalScroll.Visible || reply.Width > feed.ClientSize.Width)
                    errors.Add($"Portal {width} at {dpi} DPI: actual {actual} at {form.DeviceDpi}, " +
                        $"threshold={form.LogicalToDeviceUnits(800)}, columns={composer.ColumnCount}, feed={feed.ClientSize}, " +
                        $"scroll={feed.HorizontalScroll.Visible}, reply={reply.Width}");
                foreach (Control container in new[] { reply, C<Panel>(reply, "pnlAssistantActions") })
                {
                    int bottom = 0;
                    foreach (var line in container.Controls.Cast<Control>().OrderBy(c => c.Top))
                    {
                        Require(line.Visible && line.Width > 0 && line.Height > 0 && line.Top >= bottom &&
                            container.ClientRectangle.Contains(line.Bounds), $"Clipped {line.Name} at {width}, {dpi} DPI");
                        bottom = line.Bottom;
                    }
                }
            }
        }
    }
}
