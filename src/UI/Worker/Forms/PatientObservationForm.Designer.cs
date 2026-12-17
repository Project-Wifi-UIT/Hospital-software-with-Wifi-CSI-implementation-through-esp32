// Thiet ke giao dien gui thong tin va quan sat benh nhan theo chuan FHIR R4 danh cho Bac si
namespace HospitalUsers.Forms;

partial class PatientObservationForm
{
    private System.ComponentModel.IContainer components = null;
    private Panel pnlHeader = null!;
    private Panel pnlHeaderLine = null!;
    private Label lblBadge = null!;
    private Label lblTitle = null!;
    private Label lblDoctorInfo = null!;
    private Panel pnlMain = null!;
    private TableLayoutPanel tblFields = null!;
    private Label lblPatientId = null!;
    private TextBox txtPatientId = null!;
    private Label lblPatientName = null!;
    private TextBox txtPatientName = null!;
    private Label lblRoomNumber = null!;
    private TextBox txtRoomNumber = null!;
    private Label lblObservationType = null!;
    private ComboBox cboObservationType = null!;
    private TableLayoutPanel tblDataAndOutput = null!;
    private Panel pnlObservationHeader = null!;
    private Label lblObservationData = null!;
    private Label lblByteCount = null!;
    private TextBox txtObservationData = null!;
    private Label lblFhirResult = null!;
    private TextBox txtFhirResult = null!;
    private Panel pnlFooter = null!;
    private Panel pnlFooterLine = null!;
    private Label lblThongBao = null!;
    private Panel pnlFooterButtons = null!;
    private FlowLayoutPanel flpLeftButtons = null!;
    private FlowLayoutPanel flpRightButtons = null!;
    private Button btnGuiQuanSat = null!;
    private Button btnXemCsiPhong = null!;
    private Button btnLamMoi = null!;
    private Button btnSaoChepJson = null!;
    private Button btnDong = null!;

    // Giai phong tai nguyen control khi dong cua so
    protected override void Dispose(bool disposing)
    {
        if (disposing && components != null) components.Dispose();
        base.Dispose(disposing);
    }

    // Khoi tao bo cuc tu thich nghi DPI cho bieu mau gui quan sat benh nhan
    private void InitializeComponent()
    {
        pnlHeader = new Panel();
        pnlHeaderLine = new Panel();
        lblBadge = new Label();
        lblTitle = new Label();
        lblDoctorInfo = new Label();
        pnlMain = new Panel();
        tblFields = new TableLayoutPanel();
        lblPatientId = new Label();
        txtPatientId = new TextBox();
        lblPatientName = new Label();
        txtPatientName = new TextBox();
        lblRoomNumber = new Label();
        txtRoomNumber = new TextBox();
        lblObservationType = new Label();
        cboObservationType = new ComboBox();
        tblDataAndOutput = new TableLayoutPanel();
        pnlObservationHeader = new Panel();
        lblObservationData = new Label();
        lblByteCount = new Label();
        txtObservationData = new TextBox();
        lblFhirResult = new Label();
        txtFhirResult = new TextBox();
        pnlFooter = new Panel();
        pnlFooterLine = new Panel();
        lblThongBao = new Label();
        pnlFooterButtons = new Panel();
        flpLeftButtons = new FlowLayoutPanel();
        flpRightButtons = new FlowLayoutPanel();
        btnGuiQuanSat = new Button();
        btnXemCsiPhong = new Button();
        btnLamMoi = new Button();
        btnSaoChepJson = new Button();
        btnDong = new Button();

        pnlHeader.SuspendLayout();
        pnlMain.SuspendLayout();
        tblFields.SuspendLayout();
        tblDataAndOutput.SuspendLayout();
        pnlObservationHeader.SuspendLayout();
        pnlFooter.SuspendLayout();
        pnlFooterButtons.SuspendLayout();
        flpLeftButtons.SuspendLayout();
        flpRightButtons.SuspendLayout();
        SuspendLayout();

        // Phan dau cua so hien thi thong tin Bac si dang thao tac
        pnlHeader.BackColor = Color.FromArgb(241, 246, 255);
        pnlHeader.Dock = DockStyle.Top;
        pnlHeader.Location = new Point(0, 0);
        pnlHeader.Name = "pnlHeader";
        pnlHeader.Padding = new Padding(28, 18, 28, 12);
        pnlHeader.Size = new Size(880, 102);

        lblBadge.AutoSize = true;
        lblBadge.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        lblBadge.ForeColor = Color.FromArgb(14, 98, 214);
        lblBadge.Location = new Point(28, 14);
        lblBadge.Name = "lblBadge";
        lblBadge.Size = new Size(216, 20);
        lblBadge.Text = "BÁC SĨ • CHUẨN FHIR R4 OBSERVATION";

        lblTitle.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        lblTitle.AutoEllipsis = true;
        lblTitle.Font = new Font("Segoe UI", 16.5F, FontStyle.Bold);
        lblTitle.ForeColor = Color.FromArgb(19, 41, 75);
        lblTitle.Location = new Point(28, 36);
        lblTitle.Name = "lblTitle";
        lblTitle.Size = new Size(824, 34);
        lblTitle.Text = "Gửi thông tin & quan sát bệnh nhân";
        lblTitle.UseMnemonic = false;

        lblDoctorInfo.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        lblDoctorInfo.AutoEllipsis = true;
        lblDoctorInfo.Font = new Font("Segoe UI", 9.5F);
        lblDoctorInfo.ForeColor = Color.FromArgb(74, 88, 108);
        lblDoctorInfo.Location = new Point(28, 72);
        lblDoctorInfo.Name = "lblDoctorInfo";
        lblDoctorInfo.Size = new Size(824, 22);
        lblDoctorInfo.Text = "Bác sĩ thực hiện: -";

        pnlHeaderLine.BackColor = Color.FromArgb(214, 226, 245);
        pnlHeaderLine.Dock = DockStyle.Bottom;
        pnlHeaderLine.Location = new Point(28, 101);
        pnlHeaderLine.Name = "pnlHeaderLine";
        pnlHeaderLine.Size = new Size(824, 1);

        pnlHeader.Controls.Add(lblBadge);
        pnlHeader.Controls.Add(lblTitle);
        pnlHeader.Controls.Add(lblDoctorInfo);
        pnlHeader.Controls.Add(pnlHeaderLine);

        // Bang nhap thong tin hanh chinh benh nhan gom 2 cot linh hoat
        tblFields.ColumnCount = 2;
        tblFields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        tblFields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        tblFields.Dock = DockStyle.Top;
        tblFields.Location = new Point(28, 16);
        tblFields.Name = "tblFields";
        tblFields.RowCount = 4;
        tblFields.RowStyles.Add(new RowStyle(SizeType.Absolute, 26F));
        tblFields.RowStyles.Add(new RowStyle(SizeType.Absolute, 42F));
        tblFields.RowStyles.Add(new RowStyle(SizeType.Absolute, 26F));
        tblFields.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));
        tblFields.Size = new Size(824, 142);

        lblPatientId.Dock = DockStyle.Fill;
        lblPatientId.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        lblPatientId.ForeColor = Color.FromArgb(46, 68, 98);
        lblPatientId.Margin = new Padding(0, 0, 12, 0);
        lblPatientId.Name = "lblPatientId";
        lblPatientId.Text = "Mã bệnh nhân *";
        lblPatientId.TextAlign = ContentAlignment.BottomLeft;

        lblPatientName.Dock = DockStyle.Fill;
        lblPatientName.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        lblPatientName.ForeColor = Color.FromArgb(46, 68, 98);
        lblPatientName.Margin = new Padding(12, 0, 0, 0);
        lblPatientName.Name = "lblPatientName";
        lblPatientName.Text = "Họ tên bệnh nhân (tùy chọn)";
        lblPatientName.TextAlign = ContentAlignment.BottomLeft;

        txtPatientId.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        txtPatientId.BorderStyle = BorderStyle.FixedSingle;
        txtPatientId.Font = new Font("Segoe UI", 10.5F);
        txtPatientId.Margin = new Padding(0, 4, 12, 4);
        txtPatientId.MaxLength = 64;
        txtPatientId.Name = "txtPatientId";
        txtPatientId.PlaceholderText = "Ví dụ: BN-2026-001";
        txtPatientId.TabIndex = 0;

        txtPatientName.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        txtPatientName.BorderStyle = BorderStyle.FixedSingle;
        txtPatientName.Font = new Font("Segoe UI", 10.5F);
        txtPatientName.Margin = new Padding(12, 4, 0, 4);
        txtPatientName.MaxLength = 120;
        txtPatientName.Name = "txtPatientName";
        txtPatientName.PlaceholderText = "Ví dụ: Nguyễn Văn An";
        txtPatientName.TabIndex = 1;

        lblRoomNumber.Dock = DockStyle.Fill;
        lblRoomNumber.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        lblRoomNumber.ForeColor = Color.FromArgb(46, 68, 98);
        lblRoomNumber.Margin = new Padding(0, 0, 12, 0);
        lblRoomNumber.Name = "lblRoomNumber";
        lblRoomNumber.Text = "Phòng / Buồng bệnh (tùy chọn)";
        lblRoomNumber.TextAlign = ContentAlignment.BottomLeft;

        lblObservationType.Dock = DockStyle.Fill;
        lblObservationType.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        lblObservationType.ForeColor = Color.FromArgb(46, 68, 98);
        lblObservationType.Margin = new Padding(12, 0, 0, 0);
        lblObservationType.Name = "lblObservationType";
        lblObservationType.Text = "Loại thông tin / quan sát";
        lblObservationType.TextAlign = ContentAlignment.BottomLeft;

        txtRoomNumber.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        txtRoomNumber.BorderStyle = BorderStyle.FixedSingle;
        txtRoomNumber.Font = new Font("Segoe UI", 10.5F);
        txtRoomNumber.Margin = new Padding(0, 4, 12, 4);
        txtRoomNumber.MaxLength = 32;
        txtRoomNumber.Name = "txtRoomNumber";
        txtRoomNumber.PlaceholderText = "Ví dụ: P-302 hoặc R1";
        txtRoomNumber.TabIndex = 2;

        cboObservationType.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        cboObservationType.DropDownStyle = ComboBoxStyle.DropDown;
        cboObservationType.Font = new Font("Segoe UI", 10F);
        cboObservationType.FormattingEnabled = true;
        cboObservationType.Items.AddRange(new object[]
        {
            "Quan sát lâm sàng (Clinical Observation)",
            "Chỉ số sinh tồn (Vital Signs)",
            "Theo dõi tín hiệu Wi-Fi CSI",
            "Triệu chứng hô hấp / nhịp thở"
        });
        cboObservationType.Margin = new Padding(12, 4, 0, 4);
        cboObservationType.Name = "cboObservationType";
        cboObservationType.SelectedIndex = 0;
        cboObservationType.TabIndex = 3;

        tblFields.Controls.Add(lblPatientId, 0, 0);
        tblFields.Controls.Add(lblPatientName, 1, 0);
        tblFields.Controls.Add(txtPatientId, 0, 1);
        tblFields.Controls.Add(txtPatientName, 1, 1);
        tblFields.Controls.Add(lblRoomNumber, 0, 2);
        tblFields.Controls.Add(lblObservationType, 1, 2);
        tblFields.Controls.Add(txtRoomNumber, 0, 3);
        tblFields.Controls.Add(cboObservationType, 1, 3);

        // Vung nhap noi dung quan sat va khung xem truoc ket qua FHIR R4 JSON
        tblDataAndOutput.ColumnCount = 1;
        tblDataAndOutput.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        tblDataAndOutput.Dock = DockStyle.Fill;
        tblDataAndOutput.Location = new Point(28, 158);
        tblDataAndOutput.Name = "tblDataAndOutput";
        tblDataAndOutput.RowCount = 4;
        tblDataAndOutput.RowStyles.Add(new RowStyle(SizeType.Absolute, 28F));
        tblDataAndOutput.RowStyles.Add(new RowStyle(SizeType.Percent, 44F));
        tblDataAndOutput.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));
        tblDataAndOutput.RowStyles.Add(new RowStyle(SizeType.Percent, 56F));
        tblDataAndOutput.Size = new Size(824, 412);

        pnlObservationHeader.Dock = DockStyle.Fill;
        pnlObservationHeader.Margin = new Padding(0, 4, 0, 0);
        pnlObservationHeader.Name = "pnlObservationHeader";
        pnlObservationHeader.Size = new Size(824, 24);

        lblObservationData.AutoSize = true;
        lblObservationData.Dock = DockStyle.Left;
        lblObservationData.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        lblObservationData.ForeColor = Color.FromArgb(46, 68, 98);
        lblObservationData.Name = "lblObservationData";
        lblObservationData.Padding = new Padding(0, 3, 0, 0);
        lblObservationData.Text = "Nội dung quan sát / dữ liệu lâm sàng hoặc CSI *";
        lblObservationData.TextAlign = ContentAlignment.MiddleLeft;

        lblByteCount.AutoSize = true;
        lblByteCount.Dock = DockStyle.Right;
        lblByteCount.Font = new Font("Segoe UI", 8.75F);
        lblByteCount.ForeColor = Color.FromArgb(88, 102, 122);
        lblByteCount.Name = "lblByteCount";
        lblByteCount.Padding = new Padding(0, 4, 0, 0);
        lblByteCount.Text = "0 / 65536 bytes UTF-8";
        lblByteCount.TextAlign = ContentAlignment.MiddleRight;

        pnlObservationHeader.Controls.Add(lblObservationData);
        pnlObservationHeader.Controls.Add(lblByteCount);

        txtObservationData.AcceptsReturn = true;
        txtObservationData.BorderStyle = BorderStyle.FixedSingle;
        txtObservationData.Dock = DockStyle.Fill;
        txtObservationData.Font = new Font("Segoe UI", 10F);
        txtObservationData.Margin = new Padding(0, 4, 0, 6);
        txtObservationData.Multiline = true;
        txtObservationData.Name = "txtObservationData";
        txtObservationData.PlaceholderText = "Nhập nhận định lâm sàng, chỉ số sinh tồn (mạch, SpO2, nhịp thở) hoặc mẫu dữ liệu CSI...";
        txtObservationData.ScrollBars = ScrollBars.Vertical;
        txtObservationData.TabIndex = 4;

        lblFhirResult.Dock = DockStyle.Fill;
        lblFhirResult.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        lblFhirResult.ForeColor = Color.FromArgb(46, 68, 98);
        lblFhirResult.Margin = new Padding(0, 4, 0, 0);
        lblFhirResult.Name = "lblFhirResult";
        lblFhirResult.Text = "Kết quả chuẩn hóa FHIR R4 Observation (JSON)";
        lblFhirResult.TextAlign = ContentAlignment.BottomLeft;

        txtFhirResult.BackColor = Color.FromArgb(248, 250, 253);
        txtFhirResult.BorderStyle = BorderStyle.FixedSingle;
        txtFhirResult.Dock = DockStyle.Fill;
        txtFhirResult.Font = new Font("Consolas", 9.5F);
        txtFhirResult.ForeColor = Color.FromArgb(19, 41, 75);
        txtFhirResult.Margin = new Padding(0, 4, 0, 4);
        txtFhirResult.Multiline = true;
        txtFhirResult.Name = "txtFhirResult";
        txtFhirResult.ReadOnly = true;
        txtFhirResult.ScrollBars = ScrollBars.Both;
        txtFhirResult.TabIndex = 5;
        txtFhirResult.Text = "// Kết quả FHIR R4 JSON sau khi gửi sẽ hiển thị tại đây.";

        tblDataAndOutput.Controls.Add(pnlObservationHeader, 0, 0);
        tblDataAndOutput.Controls.Add(txtObservationData, 0, 1);
        tblDataAndOutput.Controls.Add(lblFhirResult, 0, 2);
        tblDataAndOutput.Controls.Add(txtFhirResult, 0, 3);

        pnlMain.AutoScroll = true;
        pnlMain.BackColor = Color.White;
        pnlMain.Dock = DockStyle.Fill;
        pnlMain.Location = new Point(0, 102);
        pnlMain.Name = "pnlMain";
        pnlMain.Padding = new Padding(28, 12, 28, 10);
        pnlMain.Size = new Size(880, 580);
        pnlMain.Controls.Add(tblDataAndOutput);
        pnlMain.Controls.Add(tblFields);

        // Thanh thong bao va nhom nut chuc nang chan trang dung FlowLayoutPanel tranh chong cheo khi co gian DPI
        pnlFooter.BackColor = Color.FromArgb(249, 251, 255);
        pnlFooter.Dock = DockStyle.Bottom;
        pnlFooter.Location = new Point(0, 682);
        pnlFooter.Name = "pnlFooter";
        pnlFooter.Padding = new Padding(28, 10, 28, 14);
        pnlFooter.Size = new Size(880, 98);

        pnlFooterLine.BackColor = Color.FromArgb(222, 230, 242);
        pnlFooterLine.Dock = DockStyle.Top;
        pnlFooterLine.Location = new Point(28, 10);
        pnlFooterLine.Name = "pnlFooterLine";
        pnlFooterLine.Size = new Size(824, 1);

        lblThongBao.Dock = DockStyle.Top;
        lblThongBao.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        lblThongBao.ForeColor = Color.FromArgb(74, 88, 108);
        lblThongBao.Location = new Point(28, 11);
        lblThongBao.Name = "lblThongBao";
        lblThongBao.Padding = new Padding(0, 4, 0, 4);
        lblThongBao.Size = new Size(824, 28);
        lblThongBao.Text = "Sẵn sàng gửi quan sát bệnh nhân.";

        pnlFooterButtons.Dock = DockStyle.Fill;
        pnlFooterButtons.Location = new Point(28, 39);
        pnlFooterButtons.Name = "pnlFooterButtons";
        pnlFooterButtons.Padding = new Padding(0, 4, 0, 0);
        pnlFooterButtons.Size = new Size(824, 45);

        btnGuiQuanSat.AutoSize = true;
        btnGuiQuanSat.BackColor = Color.FromArgb(14, 98, 214);
        btnGuiQuanSat.Cursor = Cursors.Hand;
        btnGuiQuanSat.FlatAppearance.BorderSize = 0;
        btnGuiQuanSat.FlatAppearance.MouseOverBackColor = Color.FromArgb(10, 82, 184);
        btnGuiQuanSat.FlatStyle = FlatStyle.Flat;
        btnGuiQuanSat.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        btnGuiQuanSat.ForeColor = Color.White;
        btnGuiQuanSat.Margin = new Padding(0, 0, 10, 0);
        btnGuiQuanSat.MinimumSize = new Size(164, 38);
        btnGuiQuanSat.Name = "btnGuiQuanSat";
        btnGuiQuanSat.Padding = new Padding(14, 0, 14, 0);
        btnGuiQuanSat.TabIndex = 6;
        btnGuiQuanSat.Text = "Gửi quan sát FHIR";
        btnGuiQuanSat.UseVisualStyleBackColor = false;

        btnXemCsiPhong.AutoSize = true;
        btnXemCsiPhong.BackColor = Color.White;
        btnXemCsiPhong.Cursor = Cursors.Hand;
        btnXemCsiPhong.FlatAppearance.BorderColor = Color.FromArgb(176, 204, 244);
        btnXemCsiPhong.FlatAppearance.MouseOverBackColor = Color.FromArgb(241, 246, 255);
        btnXemCsiPhong.FlatStyle = FlatStyle.Flat;
        btnXemCsiPhong.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        btnXemCsiPhong.ForeColor = Color.FromArgb(14, 98, 214);
        btnXemCsiPhong.Margin = new Padding(0, 0, 10, 0);
        btnXemCsiPhong.MinimumSize = new Size(134, 38);
        btnXemCsiPhong.Name = "btnXemCsiPhong";
        btnXemCsiPhong.Padding = new Padding(12, 0, 12, 0);
        btnXemCsiPhong.TabIndex = 7;
        btnXemCsiPhong.Text = "Tải CSI phòng";
        btnXemCsiPhong.UseVisualStyleBackColor = false;
        btnXemCsiPhong.Visible = false;

        btnLamMoi.AutoSize = true;
        btnLamMoi.BackColor = Color.White;
        btnLamMoi.Cursor = Cursors.Hand;
        btnLamMoi.FlatAppearance.BorderColor = Color.FromArgb(205, 215, 230);
        btnLamMoi.FlatAppearance.MouseOverBackColor = Color.FromArgb(245, 248, 253);
        btnLamMoi.FlatStyle = FlatStyle.Flat;
        btnLamMoi.Font = new Font("Segoe UI", 9.5F);
        btnLamMoi.ForeColor = Color.FromArgb(60, 74, 94);
        btnLamMoi.Margin = new Padding(0, 0, 10, 0);
        btnLamMoi.MinimumSize = new Size(112, 38);
        btnLamMoi.Name = "btnLamMoi";
        btnLamMoi.Padding = new Padding(12, 0, 12, 0);
        btnLamMoi.TabIndex = 8;
        btnLamMoi.Text = "Xóa biểu mẫu";
        btnLamMoi.UseVisualStyleBackColor = false;

        flpLeftButtons.AutoSize = true;
        flpLeftButtons.Dock = DockStyle.Left;
        flpLeftButtons.FlowDirection = FlowDirection.LeftToRight;
        flpLeftButtons.Margin = new Padding(0);
        flpLeftButtons.Name = "flpLeftButtons";
        flpLeftButtons.WrapContents = false;
        flpLeftButtons.Controls.Add(btnGuiQuanSat);
        flpLeftButtons.Controls.Add(btnXemCsiPhong);
        flpLeftButtons.Controls.Add(btnLamMoi);

        btnDong.AutoSize = true;
        btnDong.BackColor = Color.White;
        btnDong.Cursor = Cursors.Hand;
        btnDong.FlatAppearance.BorderColor = Color.FromArgb(205, 215, 230);
        btnDong.FlatAppearance.MouseOverBackColor = Color.FromArgb(245, 248, 253);
        btnDong.FlatStyle = FlatStyle.Flat;
        btnDong.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        btnDong.ForeColor = Color.FromArgb(60, 74, 94);
        btnDong.Margin = new Padding(10, 0, 0, 0);
        btnDong.MinimumSize = new Size(92, 38);
        btnDong.Name = "btnDong";
        btnDong.Padding = new Padding(14, 0, 14, 0);
        btnDong.TabIndex = 10;
        btnDong.Text = "Đóng";
        btnDong.UseVisualStyleBackColor = false;

        btnSaoChepJson.AutoSize = true;
        btnSaoChepJson.BackColor = Color.White;
        btnSaoChepJson.Cursor = Cursors.Hand;
        btnSaoChepJson.Enabled = false;
        btnSaoChepJson.FlatAppearance.BorderColor = Color.FromArgb(205, 215, 230);
        btnSaoChepJson.FlatAppearance.MouseOverBackColor = Color.FromArgb(245, 248, 253);
        btnSaoChepJson.FlatStyle = FlatStyle.Flat;
        btnSaoChepJson.Font = new Font("Segoe UI", 9.5F);
        btnSaoChepJson.ForeColor = Color.FromArgb(46, 68, 98);
        btnSaoChepJson.Margin = new Padding(10, 0, 0, 0);
        btnSaoChepJson.MinimumSize = new Size(132, 38);
        btnSaoChepJson.Name = "btnSaoChepJson";
        btnSaoChepJson.Padding = new Padding(12, 0, 12, 0);
        btnSaoChepJson.TabIndex = 9;
        btnSaoChepJson.Text = "Sao chép JSON";
        btnSaoChepJson.UseVisualStyleBackColor = false;

        flpRightButtons.AutoSize = true;
        flpRightButtons.Dock = DockStyle.Right;
        flpRightButtons.FlowDirection = FlowDirection.RightToLeft;
        flpRightButtons.Margin = new Padding(0);
        flpRightButtons.Name = "flpRightButtons";
        flpRightButtons.WrapContents = false;
        flpRightButtons.Controls.Add(btnDong);
        flpRightButtons.Controls.Add(btnSaoChepJson);

        pnlFooterButtons.Controls.Add(flpLeftButtons);
        pnlFooterButtons.Controls.Add(flpRightButtons);

        // Thu tu Add: Fill truoc, sau do Top de thong bao o tren nut bam
        pnlFooter.Controls.Add(pnlFooterButtons);
        pnlFooter.Controls.Add(lblThongBao);
        pnlFooter.Controls.Add(pnlFooterLine);

        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Color.White;
        ClientSize = new Size(880, 780);
        Controls.Add(pnlMain);
        Controls.Add(pnlFooter);
        Controls.Add(pnlHeader);
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        MinimizeBox = false;
        Name = "PatientObservationForm";
        StartPosition = FormStartPosition.CenterParent;
        Text = "Gửi thông tin / quan sát bệnh nhân (FHIR R4)";

        pnlHeader.ResumeLayout(false);
        pnlHeader.PerformLayout();
        tblFields.ResumeLayout(false);
        tblFields.PerformLayout();
        pnlObservationHeader.ResumeLayout(false);
        pnlObservationHeader.PerformLayout();
        tblDataAndOutput.ResumeLayout(false);
        tblDataAndOutput.PerformLayout();
        pnlMain.ResumeLayout(false);
        flpLeftButtons.ResumeLayout(false);
        flpLeftButtons.PerformLayout();
        flpRightButtons.ResumeLayout(false);
        flpRightButtons.PerformLayout();
        pnlFooterButtons.ResumeLayout(false);
        pnlFooterButtons.PerformLayout();
        pnlFooter.ResumeLayout(false);
        ResumeLayout(false);
    }
}
