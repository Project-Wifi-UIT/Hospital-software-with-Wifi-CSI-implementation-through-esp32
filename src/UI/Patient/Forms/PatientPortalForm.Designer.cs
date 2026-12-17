// Thiet ke khung bo cuc Dashboard cong benh nhan chuan HL7 FHIR R4 ho tro High-DPI va responsive < 800px.
// Du lieu va xu ly tuong tac nam trong PatientPortalForm.cs.
#nullable enable
namespace HospitalUsers.Forms;

partial class PatientPortalForm
{
    private System.ComponentModel.IContainer? components;

    private Panel pnlHeader = null!;
    private TableLayoutPanel tblHeader = null!;
    private Panel pnlHeaderLeft = null!;
    private Label lblGreeting = null!;
    private FlowLayoutPanel flpHeaderBadges = null!;
    private Label lblIdentifierBadge = null!;
    private Label lblSecondaryIdBadge = null!;
    private Label lblActiveBadge = null!;
    private Label lblPortalSubtitle = null!;
    private FlowLayoutPanel flpHeaderActions = null!;
    private Button btnLamMoi = null!;
    private Button btnXemFhirJson = null!;
    private Button btnDangXuat = null!;
    private Panel pnlHeaderDivider = null!;

    private Panel pnlNavBar = null!;
    private FlowLayoutPanel flpNavTabs = null!;
    private Button btnTabProfile = null!;
    private Button btnTabCare = null!;
    private Button btnTabPrivacy = null!;
    private Panel pnlNavDivider = null!;

    private Button btnTabAssistant = null!;
    private Panel pnlSecAssistant = null!;
    private Panel pnlAssistantMessages = null!;
    private TableLayoutPanel tlpAssistantFeed = null!;
    private Panel pnlAssistantComposer = null!;
    private TableLayoutPanel tblComposerLayout = null!;
    private Panel pnlComposerInputCol = null!;
    private FlowLayoutPanel flpComposerActions = null!;
    private TextBox txtAssistantInput = null!;
    private Label lblAssistantCharCount = null!;
    private Label lblAssistantInputError = null!;
    private Button btnAssistantSend = null!;
    private Button btnAssistantReset = null!;
    private Panel pnlAssistantQuickBar = null!;
    private FlowLayoutPanel flpAssistantPrompts = null!;
    private Panel pnlAssistantBanner = null!;

    private Panel pnlSectionHost = null!;
    private Panel pnlSecProfile = null!;
    private TableLayoutPanel tblProfileLayout = null!;
    private Panel pnlFhirCoreCard = null!;
    private TableLayoutPanel tblProfileRight = null!;
    private Panel pnlEmergencyCard = null!;
    private Panel pnlOrgSummaryCard = null!;

    private Panel pnlSecCare = null!;
    private TableLayoutPanel tblCareLayout = null!;
    private Panel pnlTreatmentCard = null!;
    private Panel pnlSensorCard = null!;

    private Panel pnlSecPrivacy = null!;
    private TableLayoutPanel tblPrivacyLayout = null!;
    private Panel pnlConsentCard = null!;
    private TableLayoutPanel tblConsents = null!;
    private Panel pnlAccessHistoryCard = null!;
    private DataGridView grdLichSuTruyCap = null!;
    private DataGridViewTextBoxColumn colAccessTime = null!;
    private DataGridViewTextBoxColumn colActor = null!;
    private DataGridViewTextBoxColumn colActorRole = null!;
    private DataGridViewTextBoxColumn colPurpose = null!;
    private DataGridViewTextBoxColumn colScope = null!;
    private DataGridViewTextBoxColumn colDecision = null!;

    private Panel pnlFooter = null!;
    private Panel pnlFooterDivider = null!;
    private Label lblStatusInfo = null!;

    // Giai phong container components khi dong cua so.
    protected override void Dispose(bool disposing)
    {
        if (disposing) components?.Dispose();
        base.Dispose(disposing);
    }

    // Khoi tao cac thanh phan giao dien chinh cua Dashboard cong benh nhan theo chuan DPI.
    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        SuspendLayout();
        Content.SuspendLayout();

        Content.AutoScroll = false;
        Content.BackColor = Color.White;

        // 1. Header
        pnlHeader = new Panel
        {
            Name = "pnlHeader",
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.White,
            Padding = new Padding(24, 16, 24, 12)
        };

        tblHeader = new TableLayoutPanel
        {
            Name = "tblHeader",
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        tblHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62F));
        tblHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38F));
        tblHeader.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        pnlHeaderLeft = new Panel
        {
            Name = "pnlHeaderLeft",
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(0, 0, 12, 0)
        };

        lblGreeting = new Label
        {
            Name = "lblGreeting",
            Dock = DockStyle.Top,
            AutoSize = true,
            Font = new Font("Segoe UI", 18F, FontStyle.Bold),
            ForeColor = Navy,
            Text = "Xin chào",
            UseMnemonic = false,
            Margin = new Padding(0, 0, 0, 6)
        };

        flpHeaderBadges = new FlowLayoutPanel
        {
            Name = "flpHeaderBadges",
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = new Padding(0, 4, 0, 4),
            Padding = new Padding(0, 4, 0, 4)
        };

        lblIdentifierBadge = CreateBadgeLabel("lblIdentifierBadge", Color.FromArgb(234, 244, 255), Navy);
        lblSecondaryIdBadge = CreateBadgeLabel("lblSecondaryIdBadge", Color.FromArgb(244, 247, 252), Muted);
        lblActiveBadge = CreateBadgeLabel("lblActiveBadge", Color.FromArgb(232, 246, 239), Green);
        flpHeaderBadges.Controls.AddRange([lblIdentifierBadge, lblSecondaryIdBadge, lblActiveBadge]);

        lblPortalSubtitle = new Label
        {
            Name = "lblPortalSubtitle",
            Dock = DockStyle.Top,
            AutoSize = true,
            Font = new Font("Segoe UI", 9.5F, FontStyle.Regular),
            ForeColor = Muted,
            Text = "Cổng thông tin bệnh nhân chuẩn HL7 FHIR R4 • Tra cứu hồ sơ, đồng thuận & lịch sử truy cập",
            UseMnemonic = false,
            Padding = new Padding(0, 2, 0, 0)
        };

        pnlHeaderLeft.Controls.Add(lblPortalSubtitle);
        pnlHeaderLeft.Controls.Add(flpHeaderBadges);
        pnlHeaderLeft.Controls.Add(lblGreeting);

        flpHeaderActions = new FlowLayoutPanel
        {
            Name = "flpHeaderActions",
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            FlowDirection = FlowDirection.RightToLeft,
            Margin = new Padding(0, 4, 0, 0)
        };

        btnDangXuat = new Button
        {
            Name = "btnDangXuat",
            Text = "Đăng xuất",
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.White,
            ForeColor = Red,
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            UseMnemonic = false,
            Padding = new Padding(12, 6, 12, 6),
            Margin = new Padding(6, 4, 0, 4),
            TabIndex = 2
        };
        btnDangXuat.FlatAppearance.BorderSize = 1;
        btnDangXuat.FlatAppearance.BorderColor = Color.FromArgb(236, 196, 200);

        btnXemFhirJson = new Button
        {
            Name = "btnXemFhirJson",
            Text = "Xem JSON chuẩn FHIR R4",
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(234, 244, 255),
            ForeColor = Blue,
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            UseMnemonic = false,
            Padding = new Padding(12, 6, 12, 6),
            Margin = new Padding(6, 4, 6, 4),
            TabIndex = 1
        };
        btnXemFhirJson.FlatAppearance.BorderSize = 1;
        btnXemFhirJson.FlatAppearance.BorderColor = CardBorder;

        btnLamMoi = new Button
        {
            Name = "btnLamMoi",
            Text = "Làm mới dữ liệu",
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            FlatStyle = FlatStyle.Flat,
            BackColor = Blue,
            ForeColor = Color.White,
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            UseMnemonic = false,
            Padding = new Padding(12, 6, 12, 6),
            Margin = new Padding(0, 4, 6, 4),
            TabIndex = 0
        };
        btnLamMoi.FlatAppearance.BorderSize = 0;

        // RightToLeft: add theo thu tu tu phai sang trai.
        flpHeaderActions.Controls.AddRange([btnDangXuat, btnXemFhirJson, btnLamMoi]);

        tblHeader.Controls.Add(pnlHeaderLeft, 0, 0);
        tblHeader.Controls.Add(flpHeaderActions, 1, 0);
        pnlHeader.Controls.Add(tblHeader);

        pnlHeaderDivider = new Panel
        {
            Name = "pnlHeaderDivider",
            Dock = DockStyle.Top,
            Height = 1,
            BackColor = CardBorder
        };

        // 2. Navigation Bar
        pnlNavBar = new Panel
        {
            Name = "pnlNavBar",
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.FromArgb(248, 251, 255),
            Padding = new Padding(24, 10, 24, 10)
        };

        flpNavTabs = new FlowLayoutPanel
        {
            Name = "flpNavTabs",
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = new Padding(0)
        };

        btnTabProfile = CreateNavButton("btnTabProfile", "1. Thông tin cá nhân (FHIR R4)", 3);
        btnTabCare = CreateNavButton("btnTabCare", "2. Hồ sơ điều trị & Lịch tái khám", 4);
        btnTabPrivacy = CreateNavButton("btnTabPrivacy", "3. Quyền đồng thuận & Lịch sử truy cập", 5);
        btnTabAssistant = CreateNavButton("btnTabAssistant", "4. Trợ lý hướng dẫn", 6);
        flpNavTabs.Controls.AddRange([btnTabProfile, btnTabCare, btnTabPrivacy, btnTabAssistant]);
        pnlNavBar.Controls.Add(flpNavTabs);

        pnlNavDivider = new Panel
        {
            Name = "pnlNavDivider",
            Dock = DockStyle.Top,
            Height = 1,
            BackColor = CardBorder
        };

        // 3. Footer
        pnlFooter = new Panel
        {
            Name = "pnlFooter",
            Dock = DockStyle.Bottom,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.FromArgb(248, 251, 255),
            Padding = new Padding(24, 8, 24, 10)
        };

        pnlFooterDivider = new Panel
        {
            Name = "pnlFooterDivider",
            Dock = DockStyle.Top,
            Height = 1,
            BackColor = CardBorder
        };

        lblStatusInfo = new Label
        {
            Name = "lblStatusInfo",
            Dock = DockStyle.Top,
            AutoSize = true,
            Font = new Font("Segoe UI", 9F, FontStyle.Regular),
            ForeColor = Muted,
            Text = "Cổng thông tin bệnh nhân (dữ liệu giả lập minh họa chuẩn HL7 FHIR R4, độc lập với phân hệ nhân viên/quản trị).",
            UseMnemonic = false,
            Padding = new Padding(0, 6, 0, 0)
        };
        pnlFooter.Controls.Add(lblStatusInfo);
        pnlFooter.Controls.Add(pnlFooterDivider);

        // 4. Section Host & 3 Khu vuc noi dung
        pnlSectionHost = new Panel
        {
            Name = "pnlSectionHost",
            Dock = DockStyle.Fill,
            BackColor = Color.White,
            Padding = new Padding(20, 14, 20, 14)
        };

        // Khu vuc 1: Thong tin ca nhan chuan FHIR R4
        pnlSecProfile = CreateSectionScrollPanel("pnlSecProfile");
        tblProfileLayout = CreateTwoColumnLayout("tblProfileLayout", 58F, 42F);

        pnlFhirCoreCard = CreateCardPanel("pnlFhirCoreCard", Color.FromArgb(249, 251, 255), CardBorder);
        tblProfileRight = new TableLayoutPanel
        {
            Name = "tblProfileRight",
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0)
        };
        tblProfileRight.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        tblProfileRight.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        tblProfileRight.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        pnlEmergencyCard = CreateCardPanel("pnlEmergencyCard", Color.FromArgb(255, 248, 248), Color.FromArgb(236, 196, 200));
        pnlEmergencyCard.Margin = new Padding(0, 0, 0, 14);
        pnlOrgSummaryCard = CreateCardPanel("pnlOrgSummaryCard", Color.FromArgb(245, 249, 255), CardBorder);
        tblProfileRight.Controls.Add(pnlEmergencyCard, 0, 0);
        tblProfileRight.Controls.Add(pnlOrgSummaryCard, 0, 1);

        tblProfileLayout.Controls.Add(pnlFhirCoreCard, 0, 0);
        tblProfileLayout.Controls.Add(tblProfileRight, 1, 0);
        pnlSecProfile.Controls.Add(tblProfileLayout);

        // Khu vuc 2: Ho so dieu tri & Cam bien phong benh
        pnlSecCare = CreateSectionScrollPanel("pnlSecCare");
        tblCareLayout = CreateTwoColumnLayout("tblCareLayout", 58F, 42F);
        pnlTreatmentCard = CreateCardPanel("pnlTreatmentCard", Color.FromArgb(249, 251, 255), CardBorder);
        pnlSensorCard = CreateCardPanel("pnlSensorCard", Color.FromArgb(245, 249, 255), CardBorder);
        tblCareLayout.Controls.Add(pnlTreatmentCard, 0, 0);
        tblCareLayout.Controls.Add(pnlSensorCard, 1, 0);
        pnlSecCare.Controls.Add(tblCareLayout);

        // Khu vuc 3: Quyen dong thuan & Lich su truy cap
        pnlSecPrivacy = CreateSectionScrollPanel("pnlSecPrivacy");
        tblPrivacyLayout = new TableLayoutPanel
        {
            Name = "tblPrivacyLayout",
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0)
        };
        tblPrivacyLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        tblPrivacyLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        tblPrivacyLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        pnlConsentCard = CreateCardPanel("pnlConsentCard", Color.FromArgb(249, 251, 255), CardBorder);
        pnlConsentCard.Margin = new Padding(0, 0, 0, 14);
        tblConsents = new TableLayoutPanel
        {
            Name = "tblConsents",
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 0,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        tblConsents.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

        pnlAccessHistoryCard = CreateCardPanel("pnlAccessHistoryCard", Color.White, CardBorder);
        grdLichSuTruyCap = new DataGridView
        {
            Name = "grdLichSuTruyCap",
            Dock = DockStyle.Top,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            ReadOnly = true,
            MultiSelect = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells,
            BackgroundColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            GridColor = CardBorder,
            EnableHeadersVisualStyles = false,
            TabIndex = 7
        };
        grdLichSuTruyCap.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(234, 244, 255);
        grdLichSuTruyCap.ColumnHeadersDefaultCellStyle.ForeColor = Navy;
        grdLichSuTruyCap.ColumnHeadersDefaultCellStyle.SelectionBackColor = Color.FromArgb(234, 244, 255);
        grdLichSuTruyCap.ColumnHeadersDefaultCellStyle.SelectionForeColor = Navy;
        grdLichSuTruyCap.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        grdLichSuTruyCap.DefaultCellStyle.Font = new Font("Segoe UI", 9.5F, FontStyle.Regular);
        grdLichSuTruyCap.DefaultCellStyle.ForeColor = Navy;
        grdLichSuTruyCap.DefaultCellStyle.SelectionBackColor = Color.FromArgb(234, 244, 255);
        grdLichSuTruyCap.DefaultCellStyle.SelectionForeColor = Navy;
        grdLichSuTruyCap.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
        grdLichSuTruyCap.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(250, 252, 255);

        colAccessTime = new DataGridViewTextBoxColumn { Name = "colAccessTime", HeaderText = "Thời gian", FillWeight = 16F };
        colActor = new DataGridViewTextBoxColumn { Name = "colActor", HeaderText = "Người / Hệ thống truy cập", FillWeight = 22F };
        colActorRole = new DataGridViewTextBoxColumn { Name = "colActorRole", HeaderText = "Vai trò", FillWeight = 15F };
        colPurpose = new DataGridViewTextBoxColumn { Name = "colPurpose", HeaderText = "Mục đích truy cập", FillWeight = 22F };
        colScope = new DataGridViewTextBoxColumn { Name = "colScope", HeaderText = "Phạm vi", FillWeight = 14F };
        colDecision = new DataGridViewTextBoxColumn { Name = "colDecision", HeaderText = "Kết quả", FillWeight = 11F };
        grdLichSuTruyCap.Columns.AddRange([colAccessTime, colActor, colActorRole, colPurpose, colScope, colDecision]);

        tblPrivacyLayout.Controls.Add(pnlConsentCard, 0, 0);
        tblPrivacyLayout.Controls.Add(pnlAccessHistoryCard, 0, 1);
        pnlSecPrivacy.Controls.Add(tblPrivacyLayout);

        InitializeAssistantSection();
        pnlSectionHost.Controls.Add(pnlSecAssistant);
        pnlSectionHost.Controls.Add(pnlSecPrivacy);
        pnlSectionHost.Controls.Add(pnlSecCare);
        pnlSectionHost.Controls.Add(pnlSecProfile);

        // Thu tu dock chuan trong Content: Fill truoc, Bottom, Top nguoc tu duoi len tren.
        Content.Controls.Add(pnlSectionHost);
        Content.Controls.Add(pnlFooter);
        Content.Controls.Add(pnlNavDivider);
        Content.Controls.Add(pnlNavBar);
        Content.Controls.Add(pnlHeaderDivider);
        Content.Controls.Add(pnlHeader);

        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "Cổng thông tin bệnh nhân (HL7 FHIR R4) | Hệ thống quản lý bệnh viện";
        Name = "PatientPortalForm";

        Content.ResumeLayout(false);
        Content.PerformLayout();
        ResumeLayout(false);
        PerformLayout();
    }

    private void InitializeAssistantSection()
    {
        pnlSecAssistant = new Panel
        {
            Name = nameof(pnlSecAssistant), Dock = DockStyle.Fill, BackColor = Color.White, Visible = false
        };
        pnlAssistantMessages = new Panel
        {
            Name = nameof(pnlAssistantMessages), Dock = DockStyle.Fill, AutoScroll = true, BorderStyle = BorderStyle.FixedSingle
        };
        tlpAssistantFeed = new TableLayoutPanel
        {
            Name = nameof(tlpAssistantFeed), Dock = DockStyle.Top, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, RowCount = 0
        };
        tlpAssistantFeed.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        pnlAssistantMessages.Controls.Add(tlpAssistantFeed);

        pnlAssistantComposer = new Panel
        {
            Name = nameof(pnlAssistantComposer), Dock = DockStyle.Bottom, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Color.FromArgb(248, 251, 255),
            Padding = new Padding(12, 10, 12, 10)
        };
        tblComposerLayout = CreateTwoColumnLayout(nameof(tblComposerLayout), 100, 0);
        tblComposerLayout.ColumnStyles[1].SizeType = SizeType.AutoSize;
        pnlComposerInputCol = new Panel
        {
            Name = nameof(pnlComposerInputCol), Dock = DockStyle.Top, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink
        };
        txtAssistantInput = new TextBox
        {
            Name = nameof(txtAssistantInput), Dock = DockStyle.Top, Multiline = true, AcceptsReturn = true,
            MaxLength = 1000, ScrollBars = ScrollBars.Vertical, WordWrap = true, Font = new Font("Segoe UI", 10F),
            TabIndex = 8, AccessibleName = "Câu hỏi", PlaceholderText = "Enter để gửi, Shift+Enter để xuống dòng"
        };
        var meta = new FlowLayoutPanel { Name = "pnlComposerMetaRow", Dock = DockStyle.Top, AutoSize = true };
        lblAssistantCharCount = new Label
        {
            Name = nameof(lblAssistantCharCount), Text = "0 / 1000 ký tự", ForeColor = Muted, AutoSize = true, UseMnemonic = false
        };
        lblAssistantInputError = new Label
        {
            Name = nameof(lblAssistantInputError), ForeColor = Red, AutoSize = true, UseMnemonic = false, Visible = false
        };
        meta.Controls.AddRange([lblAssistantCharCount, lblAssistantInputError]);
        pnlComposerInputCol.Controls.AddRange([meta, txtAssistantInput]);
        flpComposerActions = new FlowLayoutPanel
        {
            Name = nameof(flpComposerActions), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown, WrapContents = false
        };
        btnAssistantSend = CreateNavButton(nameof(btnAssistantSend), "Gửi câu hỏi", 9);
        StyleNavButton(btnAssistantSend, true);
        btnAssistantReset = CreateNavButton(nameof(btnAssistantReset), "Cuộc trò chuyện mới", 10);
        flpComposerActions.Controls.AddRange([btnAssistantSend, btnAssistantReset]);
        tblComposerLayout.Controls.Add(pnlComposerInputCol, 0, 0);
        tblComposerLayout.Controls.Add(flpComposerActions, 1, 0);
        pnlAssistantComposer.Controls.Add(tblComposerLayout);

        pnlAssistantQuickBar = new Panel
        {
            Name = nameof(pnlAssistantQuickBar), Dock = DockStyle.Top, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(0, 8, 0, 8)
        };
        flpAssistantPrompts = new FlowLayoutPanel
        {
            Name = nameof(flpAssistantPrompts), Dock = DockStyle.Top, AutoSize = true, WrapContents = true
        };
        AddPrompt("btnChipBooking", "Đặt lịch & tái khám", "Tôi cần làm gì để đặt lịch tái khám?");
        AddPrompt("btnChipInfoChange", "Đổi thông tin / Đồng thuận", "Tôi cập nhật thông tin và quyền đồng thuận ở đâu?");
        AddPrompt("btnChipWayfinding", "Chỉ đường Nội tổng hợp", "Xin chỉ đường đến khoa Nội tổng hợp.");
        AddPrompt("btnChipSymptoms", "Triệu chứng nhẹ khám khoa nào?", "Tôi có triệu chứng nhẹ, nên đến khoa nào?");
        AddPrompt("btnChipOwnDataQa", "Hỏi đáp hồ sơ của tôi", "Lịch tái khám tiếp theo trong hồ sơ của tôi là khi nào?");
        pnlAssistantQuickBar.Controls.Add(flpAssistantPrompts);
        pnlAssistantQuickBar.Controls.Add(new Label
        {
            Name = "lblQuickPromptHint", Text = "Gợi ý câu hỏi nhanh", Dock = DockStyle.Top,
            UseMnemonic = false, AutoSize = true, ForeColor = Muted
        });

        pnlAssistantBanner = CreateCardPanel(nameof(pnlAssistantBanner), Color.FromArgb(234, 244, 255), CardBorder);
        pnlAssistantBanner.Padding = new Padding(12, 6, 12, 6);
        AddStripe(pnlAssistantBanner, Blue);
        var body = AssistantLabel(assistantService is null
            ? "Trợ lý chỉ khả dụng khi máy chủ API bật PatientAssistant:Enabled. Khẩn cấp, gọi 115."
            : "Không thể đặt lịch hay sửa hồ sơ thay bạn. Khẩn cấp, gọi 115 hoặc đến Khoa Cấp cứu (24/7).", Navy);
        body.Name = "lblAssistantBannerBody";
        var title = AssistantLabel("Trợ lý hướng dẫn bệnh nhân (Chỉ đọc — Không chẩn đoán)", Navy, true);
        title.Name = "lblAssistantBannerTitle";
        pnlAssistantBanner.Controls.AddRange([body, title]);
        pnlSecAssistant.Controls.AddRange([pnlAssistantMessages, pnlAssistantComposer, pnlAssistantQuickBar, pnlAssistantBanner]);
    }

    private static Label CreateBadgeLabel(string name, Color backColor, Color foreColor) => new()
    {
        Name = name,
        AutoSize = true,
        Font = new Font("Segoe UI", 9F, FontStyle.Bold),
        BackColor = backColor,
        ForeColor = foreColor,
        Padding = new Padding(10, 4, 10, 4),
        Margin = new Padding(0, 2, 8, 2),
        UseMnemonic = false
    };

    private static Button CreateNavButton(string name, string text, int tabIndex)
    {
        var btn = new Button
        {
            Name = name,
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.White,
            ForeColor = Navy,
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            UseMnemonic = false,
            Padding = new Padding(14, 7, 14, 7),
            Margin = new Padding(0, 2, 8, 2),
            TabIndex = tabIndex
        };
        btn.FlatAppearance.BorderSize = 1;
        btn.FlatAppearance.BorderColor = CardBorder;
        return btn;
    }

    private static Panel CreateSectionScrollPanel(string name) => new()
    {
        Name = name,
        Dock = DockStyle.Fill,
        AutoScroll = true,
        BackColor = Color.White,
        Visible = false
    };

    private static TableLayoutPanel CreateTwoColumnLayout(string name, float leftPct, float rightPct)
    {
        var tbl = new TableLayoutPanel
        {
            Name = name,
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, leftPct));
        tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, rightPct));
        tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        return tbl;
    }

    private static Panel CreateCardPanel(string name, Color backColor, Color borderColor)
    {
        var panel = new Panel
        {
            Name = name,
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = backColor,
            Padding = new Padding(18, 14, 18, 16)
        };
        panel.Paint += (_, e) =>
        {
            using var pen = new Pen(borderColor);
            e.Graphics.DrawRectangle(pen, 0, 0, panel.Width - 1, panel.Height - 1);
        };
        return panel;
    }
}
