// Dashboard cong thong tin benh nhan chuan HL7 FHIR R4.
// Hoan toan doc lap voi AdminForm/MainForm; khong chua chuc nang quan tri, duyet hoac chan tai khoan.
using HospitalUsers.Models;
using HospitalUsers.Services;

namespace HospitalUsers.Forms;

public partial class PatientPortalForm : AppForm
{
    private enum PortalSection
    {
        Profile,
        Care,
        Privacy,
        Assistant
    }

    private readonly IPatientPortalService portalService;
    private readonly IPatientAssistantService? assistantService;
    private readonly List<Label> assistantWrappableLabels = [];
    private string? activeConversationId;
    private int assistantScrollY;
    private PatientProfile currentPatient;
    private PortalSection activeSection = PortalSection.Profile;
    private bool busy;
    private bool isUpdatingLayout;
    private readonly List<Label> wrappableLabels = [];

    protected override bool StretchContent => true;

    // An sidebar khi cua so thu nho duoi 800 logical pixel de xep bo cuc 1 cot muot ma.
    protected override int SidebarCollapseWidth96 => 800;

    public PatientPortalForm(PatientProfile patient)
        : this(patient, new PatientPortalService())
    {
    }

    // Khoi tao Dashboard cong benh nhan voi ho so FHIR R4 va service tra cuu.
    public PatientPortalForm(PatientProfile patient, IPatientPortalService service)
        : this(patient, service, service as IPatientAssistantService)
    {
    }

    public PatientPortalForm(PatientProfile patient, IPatientPortalService service, IPatientAssistantService? assistantService = null)
    {
        this.assistantService = assistantService;
        currentPatient = patient ?? throw new ArgumentNullException(nameof(patient));
        portalService = service ?? throw new ArgumentNullException(nameof(service));

        InitializeComponent();

        btnTabProfile.Click += (_, _) => SelectSection(PortalSection.Profile);
        btnTabCare.Click += (_, _) => SelectSection(PortalSection.Care);
        btnTabPrivacy.Click += (_, _) => SelectSection(PortalSection.Privacy);

        btnTabAssistant.Click += (_, _) => SelectSection(PortalSection.Assistant);
        btnAssistantSend.Click += async (_, _) => await SendCurrentAssistantInputAsync();
        btnAssistantReset.Click += async (_, _) => await ResetAssistantConversationAsync();
        txtAssistantInput.TextChanged += (_, _) =>
        {
            lblAssistantCharCount.Text = $"{txtAssistantInput.TextLength} / 1000 ký tự";
            lblAssistantCharCount.ForeColor = txtAssistantInput.TextLength >= 950 ? Red : Muted;
            if (!string.IsNullOrWhiteSpace(txtAssistantInput.Text)) lblAssistantInputError.Visible = false;
        };
        txtAssistantInput.KeyDown += async (_, e) =>
        {
            if (e.KeyCode != Keys.Enter || e.Shift) return;
            e.SuppressKeyPress = true;
            await SendCurrentAssistantInputAsync();
        };
        ResetAssistantConversation();
        SetBusy(false);

        btnLamMoi.Click += async (_, _) => await RefreshPatientDataAsync();
        btnXemFhirJson.Click += (_, _) => ShowFhirJsonPopup();
        btnDangXuat.Click += (_, _) => ConfirmAndLogout();

        pnlSecAssistant.SizeChanged += (_, _) => UpdateAssistantViewport();
        Content.Resize += (_, _) => ApplyResponsiveLayout();
        Resize += (_, _) => ApplyResponsiveLayout();
        FormClosing += (_, e) => { if (busy) e.Cancel = true; };
        FormClosed += (_, _) => RetireAssistantActions();

        BindPatient(currentPatient);
        SelectSection(PortalSection.Profile);
    }

    // Can kich thuoc cua so theo man hinh hien tai, cho phep thu hep duoi 800px de kiem tra responsive.
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        FitToWorkingArea(this, 1220, 840, 620, 520, enlargeOnHiRes: true);
        ApplyDpiScale();
        ApplyResponsiveLayout();
    }

    // Cap nhat chieu cao bang va nhan khi thay doi DPI man hinh.
    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ApplyDpiScale();
        ApplyResponsiveLayout();
    }

    // Scale DataGridView va cac nut thao tac theo DeviceDpi hien tai.
    protected override void ApplyDpiScale()
    {
        base.ApplyDpiScale();
        float scale = Math.Max(1f, DeviceDpi / 96f);
        ScaleDataGridView(grdLichSuTruyCap, scale, header96: 40, row96: 38);
        grdLichSuTruyCap.Height = LogicalToDeviceUnits(240);
        txtAssistantInput.MinimumSize = new Size(0, ScalePx(64));
        txtAssistantInput.Height = ScalePx(68);
        SizeButtonToText(btnAssistantSend, 118, 36, 24, 12);
        SizeButtonToText(btnAssistantReset, 148, 34, 22, 10);
        btnTabAssistant.Margin = ScalePadding(0, 2, 8, 2);
    }

    // Do du lieu ho so HL7 FHIR R4 vao toan bo 3 khu vuc cua Dashboard.
    private void BindPatient(PatientProfile patient)
    {
        currentPatient = patient;
        wrappableLabels.Clear();

        lblGreeting.Text = $"Xin chào, {patient.FullName}";
        lblIdentifierBadge.Text = $"Mã định danh: {patient.PrimaryIdentifier}";
        lblSecondaryIdBadge.Text = $"Định danh phụ: {patient.SecondaryIdentifier}";

        lblActiveBadge.Text = patient.Active ? "● Hồ sơ đang hoạt động" : "● Hồ sơ tạm ngưng";
        if (patient.Active)
        {
            lblActiveBadge.BackColor = Color.FromArgb(232, 246, 239);
            lblActiveBadge.ForeColor = Green;
        }
        else
        {
            lblActiveBadge.BackColor = Color.FromArgb(238, 241, 246);
            lblActiveBadge.ForeColor = Muted;
        }

        BuildFhirCoreCard(patient);
        BuildEmergencyContactCard(patient);
        BuildOrgSummaryCard(patient);
        BuildTreatmentCard(patient);
        BuildSensorOverviewCard(patient);
        BuildPrivacySection(patient);

        lblStatusInfo.Text =
            $"Đã đồng bộ lúc {DateTime.Now:HH:mm:ss} • Chuẩn tài nguyên: HL7 FHIR R4 Patient • Dữ liệu giả lập minh họa.";

        ApplyResponsiveLayout();
    }

    // Dung Khu vuc 1 (trai): Thong tin ca nhan chuan HL7 FHIR R4.
    private void BuildFhirCoreCard(PatientProfile patient)
    {
        pnlFhirCoreCard.SuspendLayout();
        pnlFhirCoreCard.Controls.Clear();

        var tblRows = CreateKeyValueTable("tblFhirCoreRows",
        [
            ("Mã định danh chính (Identifier)", $"{patient.PrimaryIdentifier} (hệ thống bệnh viện)"),
            ("Mã định danh phụ (Identifier)", patient.SecondaryIdentifier),
            ("Họ và tên đầy đủ (Name)", patient.FullName),
            ("Trạng thái hồ sơ (Active)", $"{patient.ActiveDisplayVi} (active = {(patient.Active ? "true" : "false")})"),
            ("Giới tính (Gender)", $"{patient.GenderDisplayVi} ({patient.Gender})"),
            ("Ngày sinh & Tuổi (BirthDate)", $"{patient.BirthDate:dd/MM/yyyy} • {patient.CalculateAge()} tuổi"),
            ("Số điện thoại (Telecom)", patient.Phone),
            ("Email thông báo (Telecom)", patient.Email),
            ("Địa chỉ cư trú (Address)", patient.Address.ToDisplayString()),
            ("Ngôn ngữ giao tiếp (Communication)", $"{patient.Communication.LanguageDisplay} ({patient.Communication.LanguageCode})")
        ]);

        var header = CreateCardTitle("Thông tin cá nhân chuẩn HL7 FHIR R4 (Patient)",
            "Các trường định danh, liên hệ và nhân khẩu học đồng bộ theo chuẩn FHIR R4.");
        pnlFhirCoreCard.Controls.Add(tblRows);
        pnlFhirCoreCard.Controls.Add(header);
        pnlFhirCoreCard.ResumeLayout(true);
    }

    // Dung khoi noi bat rieng cho Nguoi lien he khan cap (Patient.contact).
    private void BuildEmergencyContactCard(PatientProfile patient)
    {
        pnlEmergencyCard.SuspendLayout();
        pnlEmergencyCard.Controls.Clear();

        var badge = CreateBadgeLabel("lblEmergencyTag", Red, Color.White);
        badge.Text = "LIÊN HỆ KHẨN CẤP (FHIR Patient.contact)";
        badge.Dock = DockStyle.Top;
        badge.Margin = new Padding(0, 0, 0, 8);

        var tblContact = CreateKeyValueTable("tblEmergencyRows",
        [
            ("Họ và tên", patient.EmergencyContact.FullName),
            ("Mối quan hệ", patient.EmergencyContact.RelationshipDisplay),
            ("Số điện thoại khẩn cấp", patient.EmergencyContact.Phone),
            ("Ghi chú địa chỉ", string.IsNullOrWhiteSpace(patient.EmergencyContact.Address)
                ? "Chưa cập nhật"
                : patient.EmergencyContact.Address!)
        ], highlightValueRowIndex: 2, highlightColor: Red);

        pnlEmergencyCard.Controls.Add(tblContact);
        pnlEmergencyCard.Controls.Add(badge);
        pnlEmergencyCard.ResumeLayout(true);
    }

    // Dung khoi tom tat Don vi quan ly & Bac si phu trach o cot phai Khu vuc 1.
    private void BuildOrgSummaryCard(PatientProfile patient)
    {
        pnlOrgSummaryCard.SuspendLayout();
        pnlOrgSummaryCard.Controls.Clear();

        var header = CreateCardTitle("Đơn vị điều trị & Phụ trách",
            "Thông tin tham chiếu tới ManagingOrganization và GeneralPractitioner.");
        var tblOrg = CreateKeyValueTable("tblOrgSummaryRows",
        [
            ("Đơn vị quản lý", patient.ManagingOrganization),
            ("Bác sĩ phụ trách", patient.GeneralPractitioner),
            ("Trạng thái hiện tại", patient.AdmissionStatus)
        ]);

        pnlOrgSummaryCard.Controls.Add(tblOrg);
        pnlOrgSummaryCard.Controls.Add(header);
        pnlOrgSummaryCard.ResumeLayout(true);
    }

    // Dung Khu vuc 2 (trai): Ho so dieu tri & Lich tai kham.
    private void BuildTreatmentCard(PatientProfile patient)
    {
        pnlTreatmentCard.SuspendLayout();
        pnlTreatmentCard.Controls.Clear();

        var header = CreateCardTitle("Hồ sơ điều trị & Lịch tái khám",
            "Theo dõi đơn vị quản lý, bác sĩ phụ trách, trạng thái điều trị và lịch hẹn sắp tới.");
        var tblTreatment = CreateKeyValueTable("tblTreatmentRows",
        [
            ("Khoa / Đơn vị quản lý (ManagingOrganization)", patient.ManagingOrganization),
            ("Bác sĩ phụ trách (GeneralPractitioner)", patient.GeneralPractitioner),
            ("Phòng bệnh (RoomId)", $"{patient.RoomId} — {patient.Department}"),
            ("Trạng thái điều trị", patient.AdmissionStatus),
            ("Lịch tái khám dự kiến", patient.NextAppointment.ToString("dd/MM/yyyy HH:mm")),
            ("Ghi chú chăm sóc", patient.CareNotes)
        ], highlightValueRowIndex: 4, highlightColor: Blue);

        pnlTreatmentCard.Controls.Add(tblTreatment);
        pnlTreatmentCard.Controls.Add(header);
        pnlTreatmentCard.ResumeLayout(true);
    }

    // Dung Khu vuc 2 (phai): Tong quan trang thai thiet bi ho tro tai phong benh (khong du lieu CSI tho).
    private void BuildSensorOverviewCard(PatientProfile patient)
    {
        pnlSensorCard.SuspendLayout();
        pnlSensorCard.Controls.Clear();

        var header = CreateCardTitle("Trạng thái thiết bị hỗ trợ phòng bệnh",
            "Thông tin tổng quan về thiết bị hỗ trợ an toàn tại phòng lưu trú.");

        var tblSensor = CreateKeyValueTable("tblSensorRows",
        [
            ("Phòng áp dụng", patient.RoomSensorOverview.RoomId),
            ("Trạng thái thiết bị", patient.RoomSensorOverview.DeviceStatusLabel),
            ("Kiểm tra gần nhất", patient.RoomSensorOverview.LastCheckedAt.ToString("dd/MM/yyyy HH:mm"))
        ], highlightValueRowIndex: 1, highlightColor: patient.Active ? Green : Muted);

        var pnlDisclaimer = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.FromArgb(234, 244, 255),
            Padding = new Padding(12, 10, 12, 10),
            Margin = new Padding(0, 10, 0, 0)
        };
        pnlDisclaimer.Paint += (_, e) =>
        {
            using var pen = new Pen(CardBorder);
            e.Graphics.DrawRectangle(pen, 0, 0, pnlDisclaimer.Width - 1, pnlDisclaimer.Height - 1);
        };

        var lblDisclaimer = CreateWrappableLabel(
            patient.RoomSensorOverview.SupportSummary,
            new Font("Segoe UI", 9.5F, FontStyle.Italic),
            Navy);
        lblDisclaimer.Dock = DockStyle.Top;
        pnlDisclaimer.Controls.Add(lblDisclaimer);

        pnlSensorCard.Controls.Add(pnlDisclaimer);
        pnlSensorCard.Controls.Add(tblSensor);
        pnlSensorCard.Controls.Add(header);
        pnlSensorCard.ResumeLayout(true);
    }

    // Dung Khu vuc 3: Quyen dong thuan (Consent) va bang Lich su truy cap (Access History).
    private void BuildPrivacySection(PatientProfile patient)
    {
        pnlConsentCard.SuspendLayout();
        pnlConsentCard.Controls.Clear();
        tblConsents.SuspendLayout();
        tblConsents.Controls.Clear();
        tblConsents.RowStyles.Clear();
        tblConsents.RowCount = Math.Max(1, patient.Consents.Count);

        var consentHeader = CreateCardTitle("Quyền đồng thuận chia sẻ & giám sát (Consent)",
            "Bệnh nhân có thể xem và điều chỉnh các tùy chọn đồng thuận dưới đây (mô phỏng có xác nhận).");

        for (int i = 0; i < patient.Consents.Count; i++)
        {
            tblConsents.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var itemPanel = CreateConsentItemPanel(patient.Consents[i]);
            tblConsents.Controls.Add(itemPanel, 0, i);
        }

        tblConsents.ResumeLayout(true);
        pnlConsentCard.Controls.Add(tblConsents);
        pnlConsentCard.Controls.Add(consentHeader);
        pnlConsentCard.ResumeLayout(true);

        pnlAccessHistoryCard.SuspendLayout();
        pnlAccessHistoryCard.Controls.Clear();

        var auditHeader = CreateCardTitle("Lịch sử truy cập hồ sơ gần đây (Privacy & Audit)",
            "Danh sách các lượt xem và kiểm tra quyền truy cập gần đây đối với hồ sơ của bạn.");

        grdLichSuTruyCap.Rows.Clear();
        foreach (var entry in patient.AccessHistory)
        {
            grdLichSuTruyCap.Rows.Add(
                entry.AccessedAt.ToString("dd/MM/yyyy HH:mm"),
                entry.ActorDisplay,
                entry.ActorRole,
                entry.Purpose,
                entry.Scope,
                entry.Decision);
        }

        pnlAccessHistoryCard.Controls.Add(grdLichSuTruyCap);
        pnlAccessHistoryCard.Controls.Add(auditHeader);
        pnlAccessHistoryCard.ResumeLayout(true);
    }

    // Tao the hien thi mot muc quyen dong thuan kem nut Bat/Tat co hop thoai xac nhan.
    private Panel CreateConsentItemPanel(PatientConsentItem item)
    {
        var card = new Panel
        {
            Name = "pnlConsent_" + item.ConsentId,
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.White,
            Padding = new Padding(14, 12, 14, 12),
            Margin = new Padding(0, 0, 0, 10)
        };
        card.Paint += (_, e) =>
        {
            using var pen = new Pen(CardBorder);
            e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
        };

        var tbl = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0)
        };
        tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        tbl.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var left = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(0, 0, 12, 0)
        };

        var lblTitle = CreateWrappableLabel(item.Title, new Font("Segoe UI", 10.5F, FontStyle.Bold), Navy);
        lblTitle.Dock = DockStyle.Top;
        lblTitle.Margin = new Padding(0, 0, 0, 4);

        var lblDesc = CreateWrappableLabel(item.Description, new Font("Segoe UI", 9.5F, FontStyle.Regular), Muted);
        lblDesc.Dock = DockStyle.Top;
        lblDesc.Margin = new Padding(0, 2, 0, 4);

        var lblMeta = CreateWrappableLabel(
            $"Danh mục: {item.Category}  •  Chính sách: {item.PolicyVersion}  •  Cập nhật: {item.UpdatedAt:dd/MM/yyyy HH:mm}",
            new Font("Segoe UI", 8.5F, FontStyle.Italic),
            Muted);
        lblMeta.Dock = DockStyle.Top;

        left.Controls.Add(lblMeta);
        left.Controls.Add(lblDesc);
        left.Controls.Add(lblTitle);

        var right = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Margin = new Padding(0)
        };

        var lblState = CreateBadgeLabel(
            "lblConsentState_" + item.ConsentId,
            item.Granted ? Color.FromArgb(232, 246, 239) : Color.FromArgb(238, 241, 246),
            item.Granted ? Green : Muted);
        lblState.Text = item.Granted ? "● Đã đồng ý" : "● Đang tắt";
        lblState.Margin = new Padding(0, 0, 0, 8);

        var btnToggle = new Button
        {
            Name = "btnToggleConsent_" + item.ConsentId,
            Text = item.Granted ? "Tắt đồng ý" : "Bật đồng ý",
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(LogicalToDeviceUnits(116), LogicalToDeviceUnits(34)),
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            FlatStyle = FlatStyle.Flat,
            BackColor = item.Granted ? Color.White : Blue,
            ForeColor = item.Granted ? Red : Color.White,
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            UseMnemonic = false,
            Padding = new Padding(12, 6, 12, 6),
            Margin = new Padding(0)
        };
        btnToggle.FlatAppearance.BorderSize = item.Granted ? 1 : 0;
        btnToggle.FlatAppearance.BorderColor = Color.FromArgb(236, 196, 200);
        btnToggle.Click += async (_, _) => await ToggleConsentAsync(item);

        right.Controls.Add(lblState);
        right.Controls.Add(btnToggle);

        tbl.Controls.Add(left, 0, 0);
        tbl.Controls.Add(right, 1, 0);
        card.Controls.Add(tbl);
        return card;
    }

    // Tao tieu de + phu de dung chung cho tung card noi dung.
    private Panel CreateCardTitle(string title, string subtitle)
    {
        var pnl = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(0, 0, 0, 10)
        };

        var lblTitle = CreateWrappableLabel(title, new Font("Segoe UI", 12F, FontStyle.Bold), Navy);
        lblTitle.Dock = DockStyle.Top;

        var lblSub = CreateWrappableLabel(subtitle, new Font("Segoe UI", 9F, FontStyle.Regular), Muted);
        lblSub.Dock = DockStyle.Top;
        lblSub.Padding = new Padding(0, 2, 0, 6);

        var divider = new Panel
        {
            Dock = DockStyle.Top,
            Height = 1,
            BackColor = CardBorder
        };

        pnl.Controls.Add(divider);
        pnl.Controls.Add(lblSub);
        pnl.Controls.Add(lblTitle);
        return pnl;
    }

    // Tao bang Key-Value co dong tu co gian chieu cao de khong bi cat chu o moi muc DPI.
    private TableLayoutPanel CreateKeyValueTable(
        string name,
        (string Key, string Value)[] rows,
        int highlightValueRowIndex = -1,
        Color? highlightColor = null)
    {
        var tbl = new TableLayoutPanel
        {
            Name = name,
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = rows.Length,
            Margin = new Padding(0)
        };
        tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38F));
        tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62F));
        tbl.CellPaint += (_, e) =>
        {
            if (e.Row >= rows.Length - 1) return;
            using var pen = new Pen(Color.FromArgb(236, 241, 248));
            int y = e.CellBounds.Bottom - 1;
            e.Graphics.DrawLine(pen, e.CellBounds.Left, y, e.CellBounds.Right, y);
        };

        for (int i = 0; i < rows.Length; i++)
        {
            tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var lblKey = CreateWrappableLabel(rows[i].Key, new Font("Segoe UI", 9.5F, FontStyle.Bold), Muted);
            lblKey.Dock = DockStyle.Fill;
            lblKey.Padding = new Padding(0, 7, 10, 7);

            Color valColor = i == highlightValueRowIndex && highlightColor.HasValue
                ? highlightColor.Value
                : Navy;
            var lblVal = CreateWrappableLabel(rows[i].Value, new Font("Segoe UI", 10F, FontStyle.Bold), valColor);
            lblVal.Dock = DockStyle.Fill;
            lblVal.Padding = new Padding(0, 7, 0, 7);

            tbl.Controls.Add(lblKey, 0, i);
            tbl.Controls.Add(lblVal, 1, i);
        }

        return tbl;
    }

    // Tao Label ho tro tu dong xuong dong an toan trong TableLayoutPanel theo DPI.
    private Label CreateWrappableLabel(string text, Font font, Color color)
    {
        var lbl = new Label
        {
            AutoSize = true,
            Font = font,
            ForeColor = color,
            Text = text,
            UseMnemonic = false
        };
        wrappableLabels.Add(lbl);
        return lbl;
    }

    // Chuyen doi giua 3 khu vuc Dashboard va cap nhat trang thai nut dieu huong.
    private void SelectSection(PortalSection section)
    {
        if (activeSection == PortalSection.Assistant)
            assistantScrollY = -pnlAssistantMessages.AutoScrollPosition.Y;
        activeSection = section;
        pnlSecAssistant.Visible = section == PortalSection.Assistant;
        StyleNavButton(btnTabAssistant, section == PortalSection.Assistant);
        pnlSecProfile.Visible = section == PortalSection.Profile;
        pnlSecCare.Visible = section == PortalSection.Care;
        pnlSecPrivacy.Visible = section == PortalSection.Privacy;

        pnlSecProfile.AutoScrollPosition = Point.Empty;
        pnlSecCare.AutoScrollPosition = Point.Empty;
        pnlSecPrivacy.AutoScrollPosition = Point.Empty;

        StyleNavButton(btnTabProfile, section == PortalSection.Profile);
        StyleNavButton(btnTabCare, section == PortalSection.Care);
        StyleNavButton(btnTabPrivacy, section == PortalSection.Privacy);

        ApplyResponsiveLayout();
        if (section == PortalSection.Assistant)
        {
            UpdateAssistantViewport();
            pnlAssistantMessages.AutoScrollPosition = new Point(0, assistantScrollY);
        }
    }

    private static void StyleNavButton(Button btn, bool active)
    {
        btn.BackColor = active ? Blue : Color.White;
        btn.ForeColor = active ? Color.White : Navy;
        btn.FlatAppearance.BorderSize = active ? 0 : 1;
        btn.FlatAppearance.BorderColor = CardBorder;
    }

    // Tai lai du lieu ho so tu IPatientPortalService.
    private async Task RefreshPatientDataAsync()
    {
        if (busy) return;
        SetBusy(true, "Đang làm mới dữ liệu hồ sơ bệnh nhân...");
        try
        {
            var latest = await portalService.GetProfileAsync(currentPatient.PatientId);
            if (latest is null)
            {
                lblStatusInfo.Text = "Không thể tải hồ sơ. Hãy kiểm tra kết nối hoặc đăng nhập lại.";
                return;
            }
            BindPatient(latest);
            lblStatusInfo.Text = $"Đã làm mới dữ liệu lúc {DateTime.Now:HH:mm:ss} • Nguồn: Cổng bệnh nhân (mô phỏng HL7 FHIR R4).";
        }
        finally
        {
            SetBusy(false);
        }
    }

    // Cap nhat trang thai mot muc dong thuan sau khi xac nhan voi benh nhan.
    private async Task ToggleConsentAsync(PatientConsentItem item)
    {
        if (busy) return;
        bool nextState = !item.Granted;
        string actionLabel = nextState ? "BẬT" : "TẮT";

        var confirm = MessageBox.Show(
            this,
            $"Bạn có chắc chắn muốn {actionLabel} quyền đồng thuận:\n\"{item.Title}\"?\n\nThay đổi sẽ được ghi nhận vào lịch sử truy cập hồ sơ.",
            "Xác nhận thay đổi quyền đồng thuận",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);

        if (confirm != DialogResult.Yes) return;

        SetBusy(true, "Đang cập nhật quyền đồng thuận...");
        try
        {
            var updated = await portalService.UpdateConsentAsync(currentPatient.PatientId, item.ConsentId, nextState);
            if (updated is null)
                lblStatusInfo.Text = "Không thể cập nhật quyền đồng thuận. Hãy làm mới hồ sơ hoặc đăng nhập lại.";
            else
            {
                BindPatient(updated);
                SelectSection(PortalSection.Privacy);
                lblStatusInfo.Text = $"Đã {actionLabel.ToLowerInvariant()} quyền đồng thuận \"{item.Title}\" lúc {DateTime.Now:HH:mm:ss}.";
            }
        }
        finally
        {
            SetBusy(false);
        }
    }

    // Mo popup chi doc hien thi JSON chuan HL7 FHIR R4 Patient cua ho so hien tai.
    private void ShowFhirJsonPopup()
    {
        string json = FhirPatientJsonSerializer.ToFhirR4Json(currentPatient);

        using var dialog = new Form
        {
            Text = $"Tài nguyên HL7 FHIR R4 Patient — {currentPatient.PatientId}",
            AutoScaleDimensions = new SizeF(96F, 96F),
            AutoScaleMode = AutoScaleMode.Dpi,
            StartPosition = FormStartPosition.CenterParent,
            BackColor = Color.White,
            Font = new Font("Segoe UI", 10F, FontStyle.Regular),
            MinimizeBox = false,
            MaximizeBox = true
        };

        var lblHeader = new Label
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            Font = new Font("Segoe UI", 10F, FontStyle.Bold),
            ForeColor = Navy,
            Text = $"Cấu trúc JSON chuẩn HL7 FHIR R4 (Patient/{currentPatient.PatientId}) — Chế độ chỉ đọc:",
            Padding = new Padding(16, 14, 16, 8),
            UseMnemonic = false
        };

        var txtJson = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Font = new Font("Consolas", 10F, FontStyle.Regular),
            BackColor = Color.FromArgb(248, 251, 255),
            ForeColor = Navy,
            BorderStyle = BorderStyle.FixedSingle,
            Text = json
        };

        var pnlBody = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(16, 4, 16, 8)
        };
        pnlBody.Controls.Add(txtJson);

        var pnlButtons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(16, 8, 16, 14)
        };

        var btnClose = new Button
        {
            Text = "Đóng",
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.White,
            ForeColor = Navy,
            Padding = new Padding(14, 6, 14, 6),
            Cursor = Cursors.Hand
        };
        btnClose.FlatAppearance.BorderSize = 1;
        btnClose.FlatAppearance.BorderColor = CardBorder;
        btnClose.Click += (_, _) => dialog.Close();

        var btnCopy = new Button
        {
            Text = "Sao chép JSON",
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            FlatStyle = FlatStyle.Flat,
            BackColor = Blue,
            ForeColor = Color.White,
            Padding = new Padding(14, 6, 14, 6),
            Margin = new Padding(0, 0, 8, 0),
            Cursor = Cursors.Hand
        };
        btnCopy.FlatAppearance.BorderSize = 0;
        btnCopy.Click += (_, _) =>
        {
            Clipboard.SetText(json);
            MessageBox.Show(dialog, "Đã sao chép chuỗi JSON FHIR R4 vào clipboard.", "Thông báo",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        };

        pnlButtons.Controls.AddRange([btnClose, btnCopy]);
        dialog.Controls.Add(pnlBody);
        dialog.Controls.Add(pnlButtons);
        dialog.Controls.Add(lblHeader);
        dialog.CancelButton = btnClose;

        dialog.Load += (_, _) => FitToWorkingArea(dialog, 820, 660, 520, 420, enlargeOnHiRes: true);
        dialog.ShowDialog(this);
    }

    // Xac nhan truoc khi dang xuat ve PatientLoginForm.
    private void ConfirmAndLogout()
    {
        if (busy) return;
        var result = MessageBox.Show(
            this,
            "Bạn có chắc chắn muốn đăng xuất khỏi cổng thông tin bệnh nhân?",
            "Xác nhận đăng xuất",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);

        if (result == DialogResult.Yes)
            Close();
    }

    private void SetBusy(bool value, string? statusText = null)
    {
        busy = value;
        if (activeAssistantActions is not null) activeAssistantActions.Enabled = !value;
        btnLamMoi.Enabled = !value;
        btnXemFhirJson.Enabled = !value;
        btnDangXuat.Enabled = !value;
        btnTabProfile.Enabled = !value;
        btnTabCare.Enabled = !value;
        btnTabPrivacy.Enabled = !value;
        btnTabAssistant.Enabled = !value;
        flpAssistantPrompts.Enabled = txtAssistantInput.Enabled = btnAssistantSend.Enabled =
            btnAssistantReset.Enabled = !value && assistantService is not null;
        UseWaitCursor = value;
        if (!string.IsNullOrWhiteSpace(statusText))
            lblStatusInfo.Text = statusText;
    }

    // Dieu chinh bo cuc 2 cot -> 1 cot khi ClientSize.Width < LogicalToDeviceUnits(800) va cap nhat wrap width theo DPI.
    private void ApplyResponsiveLayout()
    {
        if (isUpdatingLayout || IsDisposed) return;
        isUpdatingLayout = true;
        try
        {
            bool isNarrow = ClientSize.Width < LogicalToDeviceUnits(800);
            int hostPad = LogicalToDeviceUnits(isNarrow ? 12 : 20);
            int cardGap = LogicalToDeviceUnits(14);
            int headerPadX = LogicalToDeviceUnits(isNarrow ? 14 : 24);
            int headerPadY = LogicalToDeviceUnits(12);

            SuspendLayout();
            Content.SuspendLayout();

            pnlHeader.Padding = new Padding(headerPadX, headerPadY, headerPadX, headerPadY);
            pnlNavBar.Padding = new Padding(headerPadX, LogicalToDeviceUnits(8), headerPadX, LogicalToDeviceUnits(8));
            pnlFooter.Padding = new Padding(headerPadX, LogicalToDeviceUnits(6), headerPadX, LogicalToDeviceUnits(8));
            pnlSectionHost.Padding = new Padding(hostPad, LogicalToDeviceUnits(12), hostPad, LogicalToDeviceUnits(12));

            pnlHeaderLeft.Visible = activeSection != PortalSection.Assistant;
            ConfigureResponsiveHeader(isNarrow || activeSection == PortalSection.Assistant);
            ConfigureTwoColumnPair(tblProfileLayout, pnlFhirCoreCard, tblProfileRight, isNarrow, 58F, 42F, cardGap);
            ConfigureTwoColumnPair(tblCareLayout, pnlTreatmentCard, pnlSensorCard, isNarrow, 58F, 42F, cardGap);

            int hostInnerW = Math.Max(LogicalToDeviceUnits(240), Content.ClientSize.Width - hostPad * 2);

            ConfigureAssistantLayout(isNarrow, hostInnerW);

            int navAvailW = Math.Max(LogicalToDeviceUnits(200), Content.ClientSize.Width - pnlNavBar.Padding.Horizontal);
            flpNavTabs.MaximumSize = new Size(navAvailW, 0);

            int headerLeftW = pnlHeaderLeft.ClientSize.Width > LogicalToDeviceUnits(80)
                ? pnlHeaderLeft.ClientSize.Width - LogicalToDeviceUnits(8)
                : (isNarrow ? hostInnerW : (int)(hostInnerW * 0.56));
            lblPortalSubtitle.MaximumSize = new Size(Math.Max(LogicalToDeviceUnits(160), headerLeftW), 0);
            lblStatusInfo.MaximumSize = new Size(Math.Max(LogicalToDeviceUnits(200), hostInnerW), 0);

            int fallbackCardW = isNarrow
                ? Math.Max(LogicalToDeviceUnits(200), hostInnerW - LogicalToDeviceUnits(44))
                : Math.Max(LogicalToDeviceUnits(180), (int)(hostInnerW * 0.56) - LogicalToDeviceUnits(44));
            int fallbackConsentTextW = Math.Max(LogicalToDeviceUnits(160),
                hostInnerW - LogicalToDeviceUnits(isNarrow ? 180 : 210));

            // Batch the label changes so each nested profile table reflows once.
            var containers = wrappableLabels.Select(label => label.Parent!).Distinct().ToArray();
            foreach (var container in containers) container.SuspendLayout();
            foreach (var lbl in wrappableLabels)
            {
                if (lbl.IsDisposed) continue;
                int maxW = fallbackCardW;
                if (lbl.Parent is TableLayoutPanel parentTbl && parentTbl.ColumnCount > 1 && parentTbl.ClientSize.Width > LogicalToDeviceUnits(80))
                {
                    int col = parentTbl.GetColumn(lbl);
                    float pct = col >= 0 && col < parentTbl.ColumnStyles.Count && parentTbl.ColumnStyles[col].SizeType == SizeType.Percent
                        ? parentTbl.ColumnStyles[col].Width / 100F
                        : 1F / parentTbl.ColumnCount;
                    maxW = (int)(parentTbl.ClientSize.Width * pct) - lbl.Padding.Horizontal - LogicalToDeviceUnits(8);
                }
                else if (lbl.Parent is not null && lbl.Parent.ClientSize.Width > LogicalToDeviceUnits(80))
                {
                    maxW = lbl.Parent.ClientSize.Width - lbl.Parent.Padding.Horizontal - LogicalToDeviceUnits(8);
                }
                else if (lbl.Parent?.Parent is TableLayoutPanel consentTbl && consentTbl.ColumnCount == 2 && consentTbl.ColumnStyles[1].SizeType == SizeType.AutoSize)
                {
                    maxW = fallbackConsentTextW;
                }
                lbl.MaximumSize = new Size(Math.Max(LogicalToDeviceUnits(90), maxW), 0);
            }

            foreach (var container in containers) container.ResumeLayout(true);
            Content.ResumeLayout(true);
            ResumeLayout(true);
            PerformLayout();
        }
        finally
        {
            isUpdatingLayout = false;
        }
    }

    private void AddPrompt(string name, string caption, string prompt)
    {
        var button = CreateNavButton(name, caption, flpAssistantPrompts.Controls.Count);
        button.Padding = new Padding(6, 2, 6, 2);
        button.Click += (_, _) =>
        {
            txtAssistantInput.Text = prompt;
            txtAssistantInput.SelectionStart = prompt.Length;
            txtAssistantInput.Focus();
        };
        flpAssistantPrompts.Controls.Add(button);
    }

    private void UpdateAssistantViewport()
    {
        if (activeSection != PortalSection.Assistant || pnlSecAssistant.Width <= 0) return;
        int width = pnlSecAssistant.ClientSize.Width;
        ConfigureAssistantLayout(IsNarrowWindow, width);
        int remaining = pnlSecAssistant.ClientSize.Height - pnlAssistantBanner.Height - pnlAssistantComposer.Height;
        pnlAssistantQuickBar.Visible = remaining >= pnlAssistantQuickBar.GetPreferredSize(new Size(width, 0)).Height + ScalePx(115);
    }

    private void ConfigureAssistantLayout(bool narrow, int hostWidth)
    {
        bool assistant = activeSection == PortalSection.Assistant;
        bool compact = assistant && ClientSize.Height < ScalePx(650);
        pnlHeader.Visible = pnlFooter.Visible = !compact;
        pnlAssistantComposer.Padding = ScalePadding(8, 3, 8, 3);
        flpComposerActions.Margin = Padding.Empty;
        btnAssistantSend.Padding = btnAssistantReset.Padding = ScalePadding(8, 2, 8, 2);
        if (assistant) pnlHeader.Padding = ScalePadding(8, 0, 8, 0);
        foreach (Button tab in flpNavTabs.Controls)
            tab.Padding = assistant ? ScalePadding(7, 2, 7, 2) : ScalePadding(14, 7, 14, 7);
        if (compact)
        {
            pnlSectionHost.Padding = ScalePadding(12, 2, 12, 2);
            pnlNavBar.Padding = ScalePadding(12, 2, 12, 2);
        }
        flpAssistantPrompts.MaximumSize = new Size(hostWidth, 0);
        if (tblComposerLayout.ColumnCount != (narrow ? 1 : 2))
        {
            tblComposerLayout.SuspendLayout();
            tblComposerLayout.ColumnCount = narrow ? 1 : 2;
            tblComposerLayout.RowCount = narrow ? 2 : 1;
            tblComposerLayout.ColumnStyles.Clear();
            tblComposerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            if (!narrow) tblComposerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            tblComposerLayout.RowStyles.Clear();
            tblComposerLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            if (narrow) tblComposerLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tblComposerLayout.SetCellPosition(flpComposerActions, narrow ? new(0, 1) : new(1, 0));
            flpComposerActions.FlowDirection = narrow ? FlowDirection.LeftToRight : FlowDirection.TopDown;
            flpComposerActions.WrapContents = narrow;
            tblComposerLayout.ResumeLayout(true);
        }

        int width = Math.Max(ScalePx(220), hostWidth - SystemInformation.VerticalScrollBarWidth - ScalePx(8));
        tlpAssistantFeed.SuspendLayout();
        tlpAssistantFeed.MaximumSize = new Size(width, 0);
        tlpAssistantFeed.Width = width;
        foreach (TableLayoutPanel row in tlpAssistantFeed.Controls)
        {
            bool user = row.GetColumn(row.Controls[0]) == 1;
            float percent = narrow ? (user ? 96 : 98) : (float)row.Tag!;
            row.ColumnStyles[user ? 1 : 0].Width = percent;
            row.ColumnStyles[user ? 0 : 1].Width = 100 - percent;
        }
        foreach (var label in assistantWrappableLabels)
        {
            int available = label.Parent == pnlAssistantBanner
                ? hostWidth - pnlAssistantBanner.Padding.Horizontal
                : (int)(width * (narrow ? .94 : .75)) - ScalePx(56);
            label.MaximumSize = new Size(Math.Max(ScalePx(120), available), 0);
        }
        SizeAssistantActions((int)(width * (narrow ? .98 : .84)) - ScalePx(30));
        tlpAssistantFeed.ResumeLayout(true);
    }

    private Label AssistantLabel(string text, Color color, bool bold = false)
    {
        var label = new Label
        {
            Text = text, ForeColor = color, AutoSize = true, Dock = DockStyle.Top,
            Font = new Font("Segoe UI", 9.5F, bold ? FontStyle.Bold : FontStyle.Regular),
            Padding = ScalePadding(3, 3, 3, 3), UseMnemonic = false
        };
        assistantWrappableLabels.Add(label);
        label.Disposed += (_, _) => assistantWrappableLabels.Remove(label);
        return label;
    }

    private void AddStripe(Panel panel, Color accent, bool right = false, bool emergency = false)
    {
        panel.Paint += (_, e) =>
        {
            int stripe = ScalePx(emergency ? 6 : 4);
            using var brush = new SolidBrush(accent);
            e.Graphics.FillRectangle(brush, right ? panel.Width - stripe : 0, 0, stripe, panel.Height);
            if (!emergency) return;
            using var pen = new Pen(Red, ScalePx(2)) { Alignment = System.Drawing.Drawing2D.PenAlignment.Inset };
            e.Graphics.DrawRectangle(pen, 0, 0, panel.Width - 1, panel.Height - 1);
        };
    }

    private Panel MessageCard(string name, Color fill, Color border, Color accent, params Control[] lines)
    {
        var card = CreateCardPanel(name, fill, border);
        card.Padding = ScalePadding(14, 9, 14, 9);
        AddStripe(card, accent, right: name == "pnlUserBubble", emergency: name == "pnlEmergency");
        foreach (var line in lines.Reverse()) card.Controls.Add(line);
        return card;
    }

    private Panel DisclaimerStrip(string text)
    {
        Color amber = Color.FromArgb(217, 119, 6);
        return MessageCard("pnlDisclaimerStrip", Color.FromArgb(255, 248, 235), Color.FromArgb(232, 194, 122),
            amber, AssistantLabel(text, Navy));
    }

    private Panel CreateWelcomeCard() =>
        MessageCard("pnlAssistantWelcomeCard", Color.White, CardBorder, Blue,
            AssistantLabel("Tôi có thể hướng dẫn gì cho bạn?", Navy, true),
            AssistantLabel("Bạn có thể hỏi về lịch khám, đường đi, khoa phù hợp hoặc thông tin trong hồ sơ của mình.", Muted));

    private Panel CreateUserBubbleCard(string text, DateTimeOffset at) =>
        MessageCard("pnlUserBubble", Color.FromArgb(234, 244, 255), Color.FromArgb(185, 212, 246), Blue,
            AssistantLabel($"Bạn ({currentPatient.PatientId}) • {at:HH:mm}", Blue, true), AssistantLabel(text, Navy));

    private Panel CreateAssistantReplyCard(PatientAssistantResponse result)
    {
        var topic = AssistantLabel($"Trợ lý hướng dẫn • {result.PromptTopicClass}", Blue, true);
        topic.BackColor = Color.FromArgb(234, 244, 255);
        var lines = new List<Control> { topic };
        AddAssistantContent(lines, result);
        string id = result.RequestId ?? "";
        lines.Add(AssistantLabel($"{result.GuardVerdict} • {result.PromptTopicClass} • {id[..Math.Min(id.Length, 8)]}", Muted));
        return MessageCard("pnlAssistantReply", Color.FromArgb(249, 251, 255), CardBorder, Blue, lines.ToArray());
    }

    private Panel CreateRefusalCard(PatientAssistantResponse result) =>
        MessageCard("pnlRefusal", Color.FromArgb(246, 248, 251), Color.FromArgb(203, 216, 234), Muted,
            AssistantLabel("Ngoài phạm vi • off_topic", Muted, true), AssistantLabel(AssistantPlainText(result.Message), Navy),
            AssistantLabel("Hãy hỏi về lịch khám, đường đi, lựa chọn khoa hoặc hồ sơ của bạn.", Muted));

    private Label AlertBadge(string text)
    {
        var badge = AssistantLabel(text, Color.White, true);
        badge.BackColor = Red;
        return badge;
    }

    private Panel CreateEmergencyCard(PatientAssistantResponse result, bool isAuditDegraded503)
    {
        var location = AssistantLabel("Khoa Cấp cứu — Tầng 1, Khu A, room-101, 24/7", Navy, true);
        location.BackColor = Color.White;
        string disclaimer = string.IsNullOrWhiteSpace(result.Disclaimer)
            ? "Trợ lý không chẩn đoán và không thay thế nhân viên y tế." : AssistantPlainText(result.Disclaimer);
        return MessageCard("pnlEmergency", Color.FromArgb(255, 248, 248), Red, Red,
            AlertBadge(isAuditDegraded503 ? "HTTP 503 • KHẨN CẤP 115" : "KHẨN CẤP • GỌI 115 NGAY"),
            AssistantLabel("CẢNH BÁO KHẨN CẤP — GỌI NGAY 115 HOẶC ĐẾN KHOA CẤP CỨU", Red, true),
            location, AssistantLabel(WithoutDisclaimer(result.Message, disclaimer), Navy),
            DisclaimerStrip(disclaimer),
            AssistantLabel($"X-Request-ID: {result.RequestId}", Muted));
    }

    private Panel CreateServiceErrorCard(PatientAssistantResponse result) =>
        result.IsEmergency ? CreateEmergencyCard(result, true) :
        MessageCard("pnlAssistantError", Color.FromArgb(255, 248, 248), Color.FromArgb(236, 196, 200), Red,
            AlertBadge($"HTTP {result.HttpStatus} • Dịch vụ gián đoạn"), AssistantLabel(AssistantPlainText(result.Message), Navy),
            AssistantLabel("Vui lòng liên hệ Quầy Tiếp nhận (Tầng 1, Khu A).", Navy),
            AssistantLabel($"X-Request-ID: {result.RequestId}", Muted));

    private Panel CreateLoadingPlaceholderCard() =>
        MessageCard("pnlAssistantLoading", Color.FromArgb(245, 249, 255), CardBorder, Blue,
            AssistantLabel("Đang xử lý câu hỏi... Đang kiểm tra an toàn và đối chiếu hướng dẫn bệnh viện.", Muted));

    private void AppendCard(Panel card, float percent = 84, bool user = false)
    {
        var row = CreateTwoColumnLayout("tblAssistantRow", user ? 100 - percent : percent, user ? percent : 100 - percent);
        row.Tag = percent;
        row.Margin = ScalePadding(0, 4, 0, 4);
        row.Controls.Add(card, user ? 1 : 0, 0);
        tlpAssistantFeed.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        tlpAssistantFeed.Controls.Add(row, 0, tlpAssistantFeed.RowCount++);
        UpdateAssistantViewport();
        int bottom = pnlAssistantMessages.DisplayRectangle.Height;
        pnlAssistantMessages.AutoScrollPosition = new Point(0, bottom);
        if (!user && row.Height > pnlAssistantMessages.ClientSize.Height)
            pnlAssistantMessages.AutoScrollPosition = new Point(0, row.Top);
    }

    private void RemoveLastCard()
    {
        int index = tlpAssistantFeed.RowCount - 1;
        tlpAssistantFeed.Controls[index].Dispose();
        tlpAssistantFeed.RowStyles.RemoveAt(index);
        tlpAssistantFeed.RowCount = index;
    }

    private async Task ResetAssistantConversationAsync()
    {
        if (busy || IsDisposed || Disposing) return;
        var conversationId = activeConversationId;
        ResetAssistantConversation();
        if (conversationId is null || assistantService is not IPatientAssistantResetService reset) return;

        SetBusy(true, "Đang xóa cuộc trò chuyện...");
        int status;
        try
        {
            status = await reset.ResetConversationAsync(conversationId);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or ObjectDisposedException)
        {
            status = 503;
        }
        finally
        {
            if (!IsDisposed && !Disposing) SetBusy(false);
        }

        if (IsDisposed || Disposing) return;
        if (status == 401)
        {
            MessageBox.Show(this, "Phiên đã hết hạn. Vui lòng đăng nhập lại.", "Cổng bệnh nhân",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            Close();
            return;
        }
        lblStatusInfo.Text = status switch
        {
            204 => "Đã xóa cuộc trò chuyện.",
            404 => "Đã bắt đầu cuộc trò chuyện mới trên thiết bị này.",
            _ => "Đã xóa trên thiết bị này. Chưa xác nhận được việc xóa trên máy chủ."
        };
        txtAssistantInput.Focus();
    }

    private void ResetAssistantConversation()
    {
        if (busy) return;
        RetireAssistantActions();
        activeConversationId = null;
        assistantScrollY = 0;
        txtAssistantInput.Clear();
        lblAssistantInputError.Visible = false;
        while (tlpAssistantFeed.RowCount > 0) RemoveLastCard();
        AppendCard(CreateWelcomeCard());
        if (activeSection == PortalSection.Assistant) txtAssistantInput.Focus();
    }

    private Task SendCurrentAssistantInputAsync() => SendAssistantMessageAsync(txtAssistantInput.Text, fromInput: true);

    private async Task SendAssistantMessageAsync(string draft, bool fromInput)
    {
        if (busy || IsDisposed || Disposing || assistantService is null) return;
        string message = draft.Trim();
        if (message.Length is 0 or > 1000 || draft.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t')))
        {
            lblAssistantInputError.Text = "Nhập 1–1000 ký tự hợp lệ.";
            lblAssistantInputError.Visible = true;
            txtAssistantInput.Focus();
            return;
        }

        SetBusy(true, "Đang xử lý câu hỏi với Trợ lý hướng dẫn...");
        RetireAssistantActions();
        if (tlpAssistantFeed.Controls[0].Controls[0].Name == "pnlAssistantWelcomeCard") RemoveLastCard();
        AppendCard(CreateUserBubbleCard(message, DateTimeOffset.Now), 80, user: true);
        if (fromInput) txtAssistantInput.Clear();
        AppendCard(CreateLoadingPlaceholderCard(), 75);
        PatientAssistantResponse result;
        try
        {
            result = await assistantService.AskAsync(message, activeConversationId);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
        {
            result = new(503, false, HospitalApiClient.Unavailable, null, null,
                PatientAssistantVerdicts.NotEvaluated, PatientAssistantPromptTopics.Unclassified, null, null, false);
        }
        finally
        {
            if (!IsDisposed && !Disposing)
            {
                RemoveLastCard();
                SetBusy(false);
            }
        }

        if (IsDisposed || Disposing) return;
        if (result.HttpStatus == 200 && !string.IsNullOrWhiteSpace(result.ConversationId))
            activeConversationId = result.ConversationId;
        lblStatusInfo.Text = $"Trợ lý hướng dẫn • HTTP {result.HttpStatus} • {DateTime.Now:HH:mm:ss}";
        txtAssistantInput.Focus();
        if (result.IsEmergency || result.GuardVerdict == PatientAssistantVerdicts.EmergencyEscalated)
        {
            AppendCard(CreateEmergencyCard(result, result.HttpStatus == 503), 88);
        }
        else if (result.HttpStatus is 400 or 401 or 429)
        {
            AppendCard(MessageCard("pnlAssistantWarning", Color.White, CardBorder, Red,
                AssistantLabel(AssistantPlainText(result.Message), Red, true), AssistantLabel($"X-Request-ID: {result.RequestId}", Muted)));
            if (result.HttpStatus == 401)
            {
                MessageBox.Show(this, "Phiên đã hết hạn. Vui lòng đăng nhập lại.", "Cổng bệnh nhân",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                Close();
                return;
            }
            if (fromInput)
            {
                txtAssistantInput.Text = draft;
                txtAssistantInput.SelectionStart = draft.Length;
            }
        }
        else if (result.HttpStatus == 200 && result.GuardVerdict == PatientAssistantVerdicts.Refused)
            AppendCard(CreateRefusalCard(result));
        else if (result.HttpStatus == 200 && result.Success && result.GuardVerdict == PatientAssistantVerdicts.Allowed)
            AppendCard(CreateAssistantReplyCard(result));
        else
            AppendCard(CreateServiceErrorCard(result));
    }

    private void ConfigureResponsiveHeader(bool isNarrow)
    {
        tblHeader.SuspendLayout();
        if (isNarrow)
        {
            tblHeader.ColumnCount = 1;
            tblHeader.RowCount = 2;
            tblHeader.ColumnStyles.Clear();
            tblHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            tblHeader.RowStyles.Clear();
            tblHeader.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tblHeader.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tblHeader.SetCellPosition(pnlHeaderLeft, new TableLayoutPanelCellPosition(0, 0));
            tblHeader.SetCellPosition(flpHeaderActions, new TableLayoutPanelCellPosition(0, 1));
            flpHeaderActions.FlowDirection = FlowDirection.LeftToRight;
            flpHeaderActions.Margin = new Padding(0, LogicalToDeviceUnits(8), 0, 0);
        }
        else
        {
            tblHeader.ColumnCount = 2;
            tblHeader.RowCount = 1;
            tblHeader.ColumnStyles.Clear();
            tblHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60F));
            tblHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40F));
            tblHeader.RowStyles.Clear();
            tblHeader.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tblHeader.SetCellPosition(pnlHeaderLeft, new TableLayoutPanelCellPosition(0, 0));
            tblHeader.SetCellPosition(flpHeaderActions, new TableLayoutPanelCellPosition(1, 0));
            flpHeaderActions.FlowDirection = FlowDirection.RightToLeft;
            flpHeaderActions.Margin = new Padding(0, LogicalToDeviceUnits(4), 0, 0);
        }
        tblHeader.ResumeLayout(true);
    }

    private static void ConfigureTwoColumnPair(
        TableLayoutPanel tbl,
        Control leftCtrl,
        Control rightCtrl,
        bool isNarrow,
        float leftPct,
        float rightPct,
        int gapPx)
    {
        tbl.SuspendLayout();
        if (isNarrow)
        {
            tbl.ColumnCount = 1;
            tbl.RowCount = 2;
            tbl.ColumnStyles.Clear();
            tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            tbl.RowStyles.Clear();
            tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tbl.SetCellPosition(leftCtrl, new TableLayoutPanelCellPosition(0, 0));
            tbl.SetCellPosition(rightCtrl, new TableLayoutPanelCellPosition(0, 1));
            leftCtrl.Margin = new Padding(0, 0, 0, gapPx);
            rightCtrl.Margin = new Padding(0);
        }
        else
        {
            tbl.ColumnCount = 2;
            tbl.RowCount = 1;
            tbl.ColumnStyles.Clear();
            tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, leftPct));
            tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, rightPct));
            tbl.RowStyles.Clear();
            tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tbl.SetCellPosition(leftCtrl, new TableLayoutPanelCellPosition(0, 0));
            tbl.SetCellPosition(rightCtrl, new TableLayoutPanelCellPosition(1, 0));
            leftCtrl.Margin = new Padding(0, 0, gapPx, 0);
            rightCtrl.Margin = new Padding(0);
        }
        tbl.ResumeLayout(true);
    }
}
