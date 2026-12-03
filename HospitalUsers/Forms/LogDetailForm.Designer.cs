// Thiet ke giao dien cua so Chi tiet Log he thong (LogDetailForm).
// Hien thi thong tin metadata 9 dong, khung Payload doc de va nut sao chep/dong theo bang mau xanh-trang.
#nullable enable
namespace HospitalUsers.Forms;

partial class LogDetailForm
{
    private System.ComponentModel.IContainer? components;
    private Panel pnlHeader = null!;
    private Panel pnlHeaderDivider = null!;
    private Label lblPageTitle = null!;
    private Label lblPageSubtitle = null!;
    private Label lblSeverityBadge = null!;
    private Label lblStatusBadge = null!;
    private Panel pnlBody = null!;
    private Panel pnlMetaCard = null!;
    private TableLayoutPanel tblMeta = null!;
    private Label lblKey0 = null!, lblKey1 = null!, lblKey2 = null!, lblKey3 = null!, lblKey4 = null!, lblKey5 = null!, lblKey6 = null!, lblKey7 = null!, lblKey8 = null!;
    private Label lblVal0 = null!, lblVal1 = null!, lblVal2 = null!, lblVal3 = null!, lblVal4 = null!, lblVal5 = null!, lblVal6 = null!, lblVal7 = null!, lblVal8 = null!;
    private Panel pnlPayloadSpacer = null!;
    private Panel pnlPayloadCard = null!;
    private Label lblPayloadTitle = null!;
    private TextBox txtPayload = null!;
    private Panel pnlBottom = null!;
    private Button btnSaoChep = null!;
    private Label lblCopyStatus = null!;
    private Button btnDong = null!;

    protected override void Dispose(bool disposing)
    {
        if (disposing) components?.Dispose();
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        pnlHeader = new Panel();
        pnlHeaderDivider = new Panel();
        lblPageTitle = new Label();
        lblPageSubtitle = new Label();
        lblSeverityBadge = new Label();
        lblStatusBadge = new Label();
        pnlBody = new Panel();
        pnlMetaCard = new Panel();
        tblMeta = new TableLayoutPanel();
        lblKey0 = new Label();
        lblKey1 = new Label();
        lblKey2 = new Label();
        lblKey3 = new Label();
        lblKey4 = new Label();
        lblKey5 = new Label();
        lblKey6 = new Label();
        lblKey7 = new Label();
        lblKey8 = new Label();
        lblVal0 = new Label();
        lblVal1 = new Label();
        lblVal2 = new Label();
        lblVal3 = new Label();
        lblVal4 = new Label();
        lblVal5 = new Label();
        lblVal6 = new Label();
        lblVal7 = new Label();
        lblVal8 = new Label();
        pnlPayloadSpacer = new Panel();
        pnlPayloadCard = new Panel();
        lblPayloadTitle = new Label();
        txtPayload = new TextBox();
        pnlBottom = new Panel();
        btnSaoChep = new Button();
        lblCopyStatus = new Label();
        btnDong = new Button();

        Content.SuspendLayout();
        pnlHeader.SuspendLayout();
        pnlBody.SuspendLayout();
        pnlMetaCard.SuspendLayout();
        tblMeta.SuspendLayout();
        pnlPayloadCard.SuspendLayout();
        pnlBottom.SuspendLayout();
        SuspendLayout();

        // Phan dau trang: tieu de, ma su kien va huy hieu muc do / ket qua.
        pnlHeader.BackColor = Color.White;
        pnlHeader.Dock = DockStyle.Top;
        pnlHeader.Name = "pnlHeader";
        pnlHeader.Size = new Size(840, 96);

        lblPageTitle.AutoEllipsis = true;
        lblPageTitle.Font = new Font("Segoe UI", 18F, FontStyle.Bold);
        lblPageTitle.ForeColor = Color.FromArgb(21, 49, 89);
        lblPageTitle.Location = new Point(32, 16);
        lblPageTitle.Name = "lblPageTitle";
        lblPageTitle.Size = new Size(480, 36);
        lblPageTitle.TabStop = false;
        lblPageTitle.Text = "Chi tiết nhật ký hệ thống";

        lblPageSubtitle.AutoEllipsis = true;
        lblPageSubtitle.Font = new Font("Segoe UI", 9.5F, FontStyle.Regular);
        lblPageSubtitle.ForeColor = Color.FromArgb(104, 123, 150);
        lblPageSubtitle.Location = new Point(32, 56);
        lblPageSubtitle.Name = "lblPageSubtitle";
        lblPageSubtitle.Size = new Size(480, 24);
        lblPageSubtitle.TabStop = false;
        lblPageSubtitle.Text = "Mã sự kiện";

        lblSeverityBadge.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        lblSeverityBadge.BackColor = Color.FromArgb(234, 244, 255);
        lblSeverityBadge.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        lblSeverityBadge.ForeColor = Color.FromArgb(14, 98, 214);
        lblSeverityBadge.Location = new Point(518, 22);
        lblSeverityBadge.Name = "lblSeverityBadge";
        lblSeverityBadge.Size = new Size(146, 30);
        lblSeverityBadge.TabStop = false;
        lblSeverityBadge.Text = "Mức độ";
        lblSeverityBadge.TextAlign = ContentAlignment.MiddleCenter;

        lblStatusBadge.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        lblStatusBadge.BackColor = Color.FromArgb(232, 247, 239);
        lblStatusBadge.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        lblStatusBadge.ForeColor = Color.FromArgb(24, 114, 76);
        lblStatusBadge.Location = new Point(674, 22);
        lblStatusBadge.Name = "lblStatusBadge";
        lblStatusBadge.Size = new Size(134, 30);
        lblStatusBadge.TabStop = false;
        lblStatusBadge.Text = "Kết quả";
        lblStatusBadge.TextAlign = ContentAlignment.MiddleCenter;

        pnlHeaderDivider.BackColor = Color.FromArgb(224, 232, 243);
        pnlHeaderDivider.Location = new Point(32, 92);
        pnlHeaderDivider.Name = "pnlHeaderDivider";
        pnlHeaderDivider.Size = new Size(776, 1);

        pnlHeader.Controls.Add(lblPageTitle);
        pnlHeader.Controls.Add(lblPageSubtitle);
        pnlHeader.Controls.Add(lblSeverityBadge);
        pnlHeader.Controls.Add(lblStatusBadge);
        pnlHeader.Controls.Add(pnlHeaderDivider);

        // The thong tin chi tiet 9 truong.
        tblMeta.ColumnCount = 2;
        tblMeta.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28F));
        tblMeta.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 72F));
        tblMeta.Dock = DockStyle.Fill;
        tblMeta.Name = "tblMeta";
        tblMeta.RowCount = 9;

        Label[] keys = [lblKey0, lblKey1, lblKey2, lblKey3, lblKey4, lblKey5, lblKey6, lblKey7, lblKey8];
        Label[] vals = [lblVal0, lblVal1, lblVal2, lblVal3, lblVal4, lblVal5, lblVal6, lblVal7, lblVal8];
        string[] keyTitles =
        [
            "Mã Log / Sự kiện",
            "Mốc thời gian chính xác",
            "Tài khoản thực hiện",
            "Hành động",
            "Địa chỉ IP nguồn",
            "Endpoint / Tuyến API",
            "Mức độ & Trạng thái",
            "Mô tả tóm tắt",
            "Kết quả thực thi"
        ];

        for (int i = 0; i < 9; i++)
        {
            tblMeta.RowStyles.Add(new RowStyle(SizeType.Percent, 100F / 9F));

            var k = keys[i];
            k.Dock = DockStyle.Fill;
            k.Font = new Font("Segoe UI", 9.25F, FontStyle.Bold);
            k.ForeColor = Color.FromArgb(88, 102, 122);
            k.Margin = new Padding(0);
            k.Name = "lblKey" + i;
            k.TabStop = false;
            k.Text = keyTitles[i];
            k.TextAlign = ContentAlignment.MiddleLeft;

            var v = vals[i];
            v.AutoEllipsis = true;
            v.Dock = DockStyle.Fill;
            v.Font = i is 0 or 5
                ? new Font("Consolas", 9.5F, FontStyle.Bold)
                : new Font("Segoe UI", 9.5F, FontStyle.Regular);
            v.ForeColor = Color.FromArgb(21, 49, 89);
            v.Margin = new Padding(8, 0, 0, 0);
            v.Name = "lblVal" + i;
            v.TabStop = false;
            v.Text = "-";
            v.TextAlign = ContentAlignment.MiddleLeft;

            tblMeta.Controls.Add(k, 0, i);
            tblMeta.Controls.Add(v, 1, i);
        }

        tblMeta.CellPaint += (_, e) =>
        {
            if (e.Row >= 8) return;
            using var pen = new Pen(Color.FromArgb(236, 241, 248));
            int y = e.CellBounds.Bottom - 1;
            e.Graphics.DrawLine(pen, e.CellBounds.Left, y, e.CellBounds.Right, y);
        };

        pnlMetaCard.BackColor = Color.FromArgb(249, 251, 255);
        pnlMetaCard.Dock = DockStyle.Top;
        pnlMetaCard.Name = "pnlMetaCard";
        pnlMetaCard.Padding = new Padding(16, 6, 16, 6);
        pnlMetaCard.Size = new Size(776, 318);
        pnlMetaCard.Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(214, 229, 247));
            e.Graphics.DrawRectangle(pen, 0, 0, pnlMetaCard.Width - 1, pnlMetaCard.Height - 1);
        };
        pnlMetaCard.Controls.Add(tblMeta);

        pnlPayloadSpacer.BackColor = Color.White;
        pnlPayloadSpacer.Dock = DockStyle.Top;
        pnlPayloadSpacer.Name = "pnlPayloadSpacer";
        pnlPayloadSpacer.Size = new Size(776, 12);

        // Khung du lieu Payload dang doc de.
        lblPayloadTitle.Dock = DockStyle.Top;
        lblPayloadTitle.Font = new Font("Segoe UI", 9.75F, FontStyle.Bold);
        lblPayloadTitle.ForeColor = Color.FromArgb(21, 49, 89);
        lblPayloadTitle.Height = 28;
        lblPayloadTitle.Name = "lblPayloadTitle";
        lblPayloadTitle.TabStop = false;
        lblPayloadTitle.Text = "Dữ liệu chi tiết / Payload (đã lọc bỏ mật khẩu & khóa bí mật)";

        txtPayload.BackColor = Color.FromArgb(248, 251, 255);
        txtPayload.BorderStyle = BorderStyle.FixedSingle;
        txtPayload.Dock = DockStyle.Fill;
        txtPayload.Font = new Font("Consolas", 9.5F, FontStyle.Regular);
        txtPayload.ForeColor = Color.FromArgb(21, 49, 89);
        txtPayload.Multiline = true;
        txtPayload.Name = "txtPayload";
        txtPayload.ReadOnly = true;
        txtPayload.ScrollBars = ScrollBars.Both;
        txtPayload.TabIndex = 0;
        txtPayload.WordWrap = false;

        pnlPayloadCard.BackColor = Color.White;
        pnlPayloadCard.Dock = DockStyle.Top;
        pnlPayloadCard.Name = "pnlPayloadCard";
        pnlPayloadCard.Padding = new Padding(14, 10, 14, 12);
        pnlPayloadCard.Size = new Size(776, 220);
        pnlPayloadCard.Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(214, 229, 247));
            e.Graphics.DrawRectangle(pen, 0, 0, pnlPayloadCard.Width - 1, pnlPayloadCard.Height - 1);
        };
        pnlPayloadCard.Controls.Add(txtPayload);
        pnlPayloadCard.Controls.Add(lblPayloadTitle);

        pnlBody.AutoScroll = true;
        pnlBody.BackColor = Color.White;
        pnlBody.Dock = DockStyle.Fill;
        pnlBody.Name = "pnlBody";
        pnlBody.Padding = new Padding(32, 10, 32, 10);
        // Thu tu Add: Payload duoi -> Spacer -> MetaCard tren cung.
        pnlBody.Controls.Add(pnlPayloadCard);
        pnlBody.Controls.Add(pnlPayloadSpacer);
        pnlBody.Controls.Add(pnlMetaCard);

        // Chan trang voi nut Sao chep va Dong.
        pnlBottom.BackColor = Color.White;
        pnlBottom.Dock = DockStyle.Bottom;
        pnlBottom.Name = "pnlBottom";
        pnlBottom.Size = new Size(840, 68);

        btnSaoChep.BackColor = Color.FromArgb(241, 246, 255);
        btnSaoChep.Cursor = Cursors.Hand;
        btnSaoChep.FlatAppearance.BorderColor = Color.FromArgb(176, 204, 244);
        btnSaoChep.FlatStyle = FlatStyle.Flat;
        btnSaoChep.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        btnSaoChep.ForeColor = Color.FromArgb(14, 98, 214);
        btnSaoChep.Location = new Point(32, 14);
        btnSaoChep.Name = "btnSaoChep";
        btnSaoChep.Size = new Size(176, 40);
        btnSaoChep.TabIndex = 1;
        btnSaoChep.Text = "Sao chép chi tiết";
        btnSaoChep.UseVisualStyleBackColor = false;

        lblCopyStatus.AutoEllipsis = true;
        lblCopyStatus.Font = new Font("Segoe UI", 9.25F, FontStyle.Regular);
        lblCopyStatus.ForeColor = Color.FromArgb(24, 114, 76);
        lblCopyStatus.Location = new Point(222, 22);
        lblCopyStatus.Name = "lblCopyStatus";
        lblCopyStatus.Size = new Size(420, 24);
        lblCopyStatus.TabStop = false;
        lblCopyStatus.Text = "";

        btnDong.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnDong.BackColor = Color.FromArgb(0, 108, 239);
        btnDong.Cursor = Cursors.Hand;
        btnDong.FlatAppearance.BorderSize = 0;
        btnDong.FlatStyle = FlatStyle.Flat;
        btnDong.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        btnDong.ForeColor = Color.White;
        btnDong.Location = new Point(676, 14);
        btnDong.Name = "btnDong";
        btnDong.Size = new Size(132, 40);
        btnDong.TabIndex = 2;
        btnDong.Text = "Đóng";
        btnDong.UseVisualStyleBackColor = false;

        pnlBottom.Controls.Add(btnSaoChep);
        pnlBottom.Controls.Add(lblCopyStatus);
        pnlBottom.Controls.Add(btnDong);

        // Thu tu Add: Fill truoc, sau do Bottom va Top.
        Content.Controls.Add(pnlBody);
        Content.Controls.Add(pnlBottom);
        Content.Controls.Add(pnlHeader);

        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        AcceptButton = btnDong;
        CancelButton = btnDong;
        Name = "LogDetailForm";
        Text = "Chi tiết nhật ký hệ thống | Quản trị bệnh viện";

        pnlBottom.ResumeLayout(false);
        pnlPayloadCard.ResumeLayout(false);
        pnlPayloadCard.PerformLayout();
        tblMeta.ResumeLayout(false);
        pnlMetaCard.ResumeLayout(false);
        pnlBody.ResumeLayout(false);
        pnlHeader.ResumeLayout(false);
        Content.ResumeLayout(false);
        ResumeLayout(false);
    }
}
