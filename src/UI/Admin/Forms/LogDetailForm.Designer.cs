// Thiet ke giao dien cua so Chi tiet Log he thong (LogDetailForm) theo Design System HospitalUsers.UI.
#nullable enable
using HospitalUsers.UI;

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
    private HospitalCardPanel pnlMetaCard = null!;
    private TableLayoutPanel tblMeta = null!;
    private Label lblKey0 = null!, lblKey1 = null!, lblKey2 = null!, lblKey3 = null!, lblKey4 = null!, lblKey5 = null!, lblKey6 = null!, lblKey7 = null!, lblKey8 = null!;
    private Label lblVal0 = null!, lblVal1 = null!, lblVal2 = null!, lblVal3 = null!, lblVal4 = null!, lblVal5 = null!, lblVal6 = null!, lblVal7 = null!, lblVal8 = null!;
    private Panel pnlPayloadSpacer = null!;
    private HospitalCardPanel pnlPayloadCard = null!;
    private Label lblPayloadTitle = null!;
    private TextBox txtPayload = null!;
    private Panel pnlBottom = null!;
    private HospitalButton btnSaoChep = null!;
    private Label lblCopyStatus = null!;
    private HospitalButton btnDong = null!;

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
        pnlMetaCard = new HospitalCardPanel();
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
        pnlPayloadCard = new HospitalCardPanel();
        lblPayloadTitle = new Label();
        txtPayload = new TextBox();
        pnlBottom = new Panel();
        btnSaoChep = new HospitalButton();
        lblCopyStatus = new Label();
        btnDong = new HospitalButton();

        Content.SuspendLayout();
        pnlHeader.SuspendLayout();
        pnlBody.SuspendLayout();
        pnlMetaCard.SuspendLayout();
        tblMeta.SuspendLayout();
        pnlPayloadCard.SuspendLayout();
        pnlBottom.SuspendLayout();
        SuspendLayout();

        Content.BackColor = UiTheme.CanvasBg;

        // Phan dau trang: tieu de, ma su kien va huy hieu muc do / ket qua.
        pnlHeader.BackColor = UiTheme.CardBg;
        pnlHeader.Dock = DockStyle.Top;
        pnlHeader.Name = "pnlHeader";
        pnlHeader.Size = new Size(840, 96);

        lblPageTitle.AutoEllipsis = true;
        lblPageTitle.Font = UiTheme.PageTitle;
        lblPageTitle.ForeColor = UiTheme.TextPrimary;
        lblPageTitle.BackColor = Color.Transparent;
        lblPageTitle.Location = new Point(32, 16);
        lblPageTitle.Name = "lblPageTitle";
        lblPageTitle.Size = new Size(480, 36);
        lblPageTitle.TabStop = false;
        lblPageTitle.Text = "Chi tiết nhật ký hệ thống";

        lblPageSubtitle.AutoEllipsis = true;
        lblPageSubtitle.Font = UiTheme.Body;
        lblPageSubtitle.ForeColor = UiTheme.TextMuted;
        lblPageSubtitle.BackColor = Color.Transparent;
        lblPageSubtitle.Location = new Point(32, 56);
        lblPageSubtitle.Name = "lblPageSubtitle";
        lblPageSubtitle.Size = new Size(480, 24);
        lblPageSubtitle.TabStop = false;
        lblPageSubtitle.Text = "Mã sự kiện";

        lblSeverityBadge.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        lblSeverityBadge.BackColor = UiTheme.InfoBg;
        lblSeverityBadge.Font = UiTheme.BadgeFont;
        lblSeverityBadge.ForeColor = UiTheme.InfoText;
        lblSeverityBadge.Location = new Point(518, 22);
        lblSeverityBadge.Name = "lblSeverityBadge";
        lblSeverityBadge.Size = new Size(146, 30);
        lblSeverityBadge.TabStop = false;
        lblSeverityBadge.Text = "Mức độ";
        lblSeverityBadge.TextAlign = ContentAlignment.MiddleCenter;

        lblStatusBadge.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        lblStatusBadge.BackColor = UiTheme.SuccessBg;
        lblStatusBadge.Font = UiTheme.BadgeFont;
        lblStatusBadge.ForeColor = UiTheme.SuccessText;
        lblStatusBadge.Location = new Point(674, 22);
        lblStatusBadge.Name = "lblStatusBadge";
        lblStatusBadge.Size = new Size(134, 30);
        lblStatusBadge.TabStop = false;
        lblStatusBadge.Text = "Kết quả";
        lblStatusBadge.TextAlign = ContentAlignment.MiddleCenter;

        pnlHeaderDivider.BackColor = UiTheme.BorderSubtle;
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
        tblMeta.BackColor = Color.Transparent;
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
            k.Font = UiTheme.LabelBold;
            k.ForeColor = UiTheme.TextSecondary;
            k.BackColor = Color.Transparent;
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
                : UiTheme.Body;
            v.ForeColor = UiTheme.TextPrimary;
            v.BackColor = Color.Transparent;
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
            using var pen = new Pen(UiTheme.GridLineHorizontal);
            int y = e.CellBounds.Bottom - 1;
            e.Graphics.DrawLine(pen, e.CellBounds.Left, y, e.CellBounds.Right, y);
        };

        pnlMetaCard.CornerRadius = 10;
        pnlMetaCard.CardBackColor = UiTheme.CardBg;
        pnlMetaCard.BorderColor = UiTheme.BorderSubtle;
        pnlMetaCard.Dock = DockStyle.Top;
        pnlMetaCard.Name = "pnlMetaCard";
        pnlMetaCard.Padding = new Padding(18, 8, 18, 8);
        pnlMetaCard.Size = new Size(776, 318);
        pnlMetaCard.Controls.Add(tblMeta);

        pnlPayloadSpacer.BackColor = UiTheme.CanvasBg;
        pnlPayloadSpacer.Dock = DockStyle.Top;
        pnlPayloadSpacer.Name = "pnlPayloadSpacer";
        pnlPayloadSpacer.Size = new Size(776, 12);

        lblPayloadTitle.Dock = DockStyle.Top;
        lblPayloadTitle.Font = UiTheme.SectionTitle;
        lblPayloadTitle.ForeColor = UiTheme.TextPrimary;
        lblPayloadTitle.BackColor = Color.Transparent;
        lblPayloadTitle.Height = 30;
        lblPayloadTitle.Name = "lblPayloadTitle";
        lblPayloadTitle.TabStop = false;
        lblPayloadTitle.Text = "Dữ liệu chi tiết / Payload (đã lọc bỏ mật khẩu & khóa bí mật)";

        txtPayload.BackColor = UiTheme.SurfaceSubtle;
        txtPayload.BorderStyle = BorderStyle.FixedSingle;
        txtPayload.Dock = DockStyle.Fill;
        txtPayload.Font = new Font("Consolas", 9.5F, FontStyle.Regular);
        txtPayload.ForeColor = UiTheme.TextPrimary;
        txtPayload.Multiline = true;
        txtPayload.Name = "txtPayload";
        txtPayload.ReadOnly = true;
        txtPayload.ScrollBars = ScrollBars.Both;
        txtPayload.TabIndex = 0;
        txtPayload.WordWrap = false;

        pnlPayloadCard.CornerRadius = 10;
        pnlPayloadCard.CardBackColor = UiTheme.CardBg;
        pnlPayloadCard.BorderColor = UiTheme.BorderSubtle;
        pnlPayloadCard.Dock = DockStyle.Top;
        pnlPayloadCard.Name = "pnlPayloadCard";
        pnlPayloadCard.Padding = new Padding(16, 12, 16, 14);
        pnlPayloadCard.Size = new Size(776, 220);
        pnlPayloadCard.Controls.Add(txtPayload);
        pnlPayloadCard.Controls.Add(lblPayloadTitle);

        pnlBody.AutoScroll = true;
        pnlBody.BackColor = UiTheme.CanvasBg;
        pnlBody.Dock = DockStyle.Fill;
        pnlBody.Name = "pnlBody";
        pnlBody.Padding = new Padding(32, 14, 32, 14);
        pnlBody.Controls.Add(pnlPayloadCard);
        pnlBody.Controls.Add(pnlPayloadSpacer);
        pnlBody.Controls.Add(pnlMetaCard);

        pnlBottom.BackColor = UiTheme.CardBg;
        pnlBottom.Dock = DockStyle.Bottom;
        pnlBottom.Name = "pnlBottom";
        pnlBottom.Size = new Size(840, 68);
        pnlBottom.Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.BorderSubtle, 1f);
            e.Graphics.DrawLine(pen, 0, 0, pnlBottom.Width, 0);
        };

        btnSaoChep.Name = "btnSaoChep";
        btnSaoChep.Text = "Sao chép chi tiết";
        btnSaoChep.Variant = HospitalButtonVariant.Secondary;
        btnSaoChep.IconKind = HospitalIconKind.FileLog;
        btnSaoChep.IconSize = 15;
        btnSaoChep.Location = new Point(32, 14);
        btnSaoChep.Size = new Size(184, 40);
        btnSaoChep.TabIndex = 1;

        lblCopyStatus.AutoEllipsis = true;
        lblCopyStatus.Font = UiTheme.Body;
        lblCopyStatus.ForeColor = UiTheme.SuccessText;
        lblCopyStatus.BackColor = Color.Transparent;
        lblCopyStatus.Location = new Point(226, 22);
        lblCopyStatus.Name = "lblCopyStatus";
        lblCopyStatus.Size = new Size(420, 24);
        lblCopyStatus.TabStop = false;
        lblCopyStatus.Text = "";

        btnDong.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnDong.Name = "btnDong";
        btnDong.Text = "Đóng";
        btnDong.Variant = HospitalButtonVariant.Primary;
        btnDong.Location = new Point(676, 14);
        btnDong.Size = new Size(132, 40);
        btnDong.TabIndex = 2;

        pnlBottom.Controls.Add(btnSaoChep);
        pnlBottom.Controls.Add(lblCopyStatus);
        pnlBottom.Controls.Add(btnDong);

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
