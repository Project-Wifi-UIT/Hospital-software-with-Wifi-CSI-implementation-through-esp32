// Cua so hien thi toan bo chi tiet cua mot ban ghi nhat ky he thong (Log ID, thoi gian, IP/Endpoint, Payload, Ket qua).
// Ke thua AppForm de dong bo giao dien xanh-trang, font Segoe UI va ho tro co gian responsive duoi 800px.
using System.Text;
using HospitalUsers.Models;

namespace HospitalUsers.Forms;

public partial class LogDetailForm : AppForm
{
    private readonly AdminSystemLogEntry entry;
    private readonly bool initialized;
    private bool applyingLayout;

    protected override bool StretchContent => true;

    public LogDetailForm(AdminSystemLogEntry entry) : this(entry, null, false) { }

    internal LogDetailForm(AdminSystemLogEntry entry, AssistantLogDisplay? display, bool session)
    {
        this.entry = entry ?? throw new ArgumentNullException(nameof(entry));
        InitializeComponent();
        initialized = true;

        BindEntry();
        if (display is not null)
        {
            string[] titles = ["Loại yêu cầu", "Hành động", "Khoa / Điểm đến", "Kiểm duyệt", "Lý do xử lý",
                "Mã HTTP", "Thời gian xử lý", "Mã yêu cầu", "Mã phản hồi Mistral"];
            Label[] keys = [lblKey0, lblKey1, lblKey2, lblKey3, lblKey4, lblKey5, lblKey6, lblKey7, lblKey8];
            Label[] values = [lblVal0, lblVal1, lblVal2, lblVal3, lblVal4, lblVal5, lblVal6, lblVal7, lblVal8];
            for (int i = 0; i < keys.Length; i++)
            {
                keys[i].Text = titles[i];
                values[i].Text = display.Values[i];
            }
            lblPayloadTitle.Text = "Xác thực nhật ký";
            txtPayload.Text = display.Verification;
        }
        if (session)
        {
            lblPayloadTitle.Text = "Thông tin phiên";
            txtPayload.Text = "Chỉ lưu trong bộ nhớ máy chủ. Không lưu thông tin định danh hoặc mã phiên.";
        }
        if (session || display is not null)
        {
            txtPayload.WordWrap = true;
            txtPayload.ScrollBars = ScrollBars.Vertical;
            txtPayload.Font = lblVal0.Font;
        }
        btnSaoChep.Click += (_, _) => CopyDetails();
        btnDong.Click += (_, _) => Close();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        FitToWorkingArea(this, 1020, 780, 600, 500, enlargeOnHiRes: false);
        ApplyResponsiveLayout();
    }

    protected override void ApplyDpiScale()
    {
        base.ApplyDpiScale();
        ApplyResponsiveLayout();
    }

    protected override void OnResponsiveLayoutChanged() => ApplyResponsiveLayout();

    // Do du lieu chi tiet tu ban ghi nhat ky vao bang thong tin va khung Payload.
    private void BindEntry()
    {
        string localTime = entry.Timestamp.LocalDateTime.ToString("dd/MM/yyyy HH:mm:ss.fff");
        string utcTime = entry.Timestamp.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
        string severityText = FormatSeverity(entry.Severity);
        string statusText = FormatStatus(entry.Status);

        lblPageSubtitle.Text = $"Mã sự kiện: {entry.LogId}  •  Ghi nhận lúc {localTime}";

        lblSeverityBadge.Text = $"Mức độ: {severityText}";
        ApplySeverityColors(entry.Severity);

        lblStatusBadge.Text = $"Kết quả: {statusText}";
        ApplyStatusColors(entry.Status);

        Label[] values = [lblVal0, lblVal1, lblVal2, lblVal3, lblVal4, lblVal5, lblVal6, lblVal7, lblVal8];
        string[] data =
        [
            entry.LogId,
            $"{localTime} (UTC: {utcTime})",
            $"{entry.ActorName} ({entry.ActorStaffId}) — {FormatActorRole(entry.ActorRole)}",
            entry.Action,
            FormatIpAddress(entry.IpAddress),
            entry.Endpoint,
            $"{severityText}  •  {statusText}",
            entry.Summary,
            entry.ExecutionResult
        ];
        for (int i = 0; i < values.Length; i++)
            values[i].Text = data[i];

        txtPayload.Text = string.IsNullOrWhiteSpace(entry.DetailPayload)
            ? "(Không có dữ liệu payload đính kèm)"
            : entry.DetailPayload.Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
        txtPayload.SelectionStart = 0;
        txtPayload.SelectionLength = 0;
    }

    // Dieu chinh bo cuc, le va chieu cao cac dong metadata theo DPI hien tai va chieu rong cua so.
    private void ApplyResponsiveLayout()
    {
        if (!initialized || applyingLayout) return;
        applyingLayout = true;

        bool narrow = IsNarrowWindow;
        int padX = ScalePx(narrow ? 14 : 32);
        int contentW = Math.Max(ScalePx(260), Content.ClientSize.Width - padX * 2);

        pnlHeader.SuspendLayout();
        pnlBody.SuspendLayout();
        pnlBottom.SuspendLayout();
        tblMeta.SuspendLayout();
        try
        {
            SizeBadgeToText(lblSeverityBadge, 140, 28);
            SizeBadgeToText(lblStatusBadge, 128, 28);
            int badgeGap = ScalePx(10);
            int totalBadgesW = lblSeverityBadge.Width + badgeGap + lblStatusBadge.Width;
            int titleW = narrow ? contentW : Math.Max(ScalePx(240), contentW - totalBadgesW - ScalePx(16));

            lblPageTitle.Location = new Point(padX, ScalePx(14));
            lblPageTitle.Size = new Size(titleW, MeasureTextHeight(lblPageTitle, titleW, ScalePx(34)));

            lblPageSubtitle.Location = new Point(padX, lblPageTitle.Bottom + ScalePx(4));
            lblPageSubtitle.Size = new Size(titleW, MeasureTextHeight(lblPageSubtitle, titleW, ScalePx(22), multiLine: true));

            if (narrow)
            {
                lblSeverityBadge.Anchor = AnchorStyles.Top | AnchorStyles.Left;
                lblStatusBadge.Anchor = AnchorStyles.Top | AnchorStyles.Left;
                int badgeY = lblPageSubtitle.Bottom + ScalePx(8);
                lblSeverityBadge.Location = new Point(padX, badgeY);
                lblStatusBadge.Location = new Point(padX + lblSeverityBadge.Width + badgeGap, badgeY);
                pnlHeader.Height = lblStatusBadge.Bottom + ScalePx(12);
            }
            else
            {
                lblSeverityBadge.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                lblStatusBadge.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                int badgeY = ScalePx(20);
                lblStatusBadge.Location = new Point(Content.ClientSize.Width - padX - lblStatusBadge.Width, badgeY);
                lblSeverityBadge.Location = new Point(lblStatusBadge.Left - lblSeverityBadge.Width - badgeGap, badgeY);
                pnlHeader.Height = Math.Max(lblPageSubtitle.Bottom, lblStatusBadge.Bottom) + ScalePx(12);
            }

            pnlHeaderDivider.Location = new Point(padX, pnlHeader.Height - ScalePx(4));
            pnlHeaderDivider.Size = new Size(contentW, Math.Max(1, ScalePx(1)));

            pnlBody.Padding = ScalePadding(narrow ? 14 : 32, 10, narrow ? 14 : 32, 10);

            float keyPct = narrow ? 38F : 28F;
            float valPct = 100F - keyPct;
            tblMeta.ColumnStyles[0].Width = keyPct;
            tblMeta.ColumnStyles[1].Width = valPct;

            pnlMetaCard.Padding = ScalePadding(16, 8, 16, 8);
            int tableInnerW = Math.Max(ScalePx(220), contentW - pnlMetaCard.Padding.Horizontal);
            int keyColW = (int)(tableInnerW * keyPct / 100F) - ScalePx(6);
            int valColW = (int)(tableInnerW * valPct / 100F) - ScalePx(12);

            Label[] keys = [lblKey0, lblKey1, lblKey2, lblKey3, lblKey4, lblKey5, lblKey6, lblKey7, lblKey8];
            Label[] vals = [lblVal0, lblVal1, lblVal2, lblVal3, lblVal4, lblVal5, lblVal6, lblVal7, lblVal8];

            int totalMetaH = 0;
            tblMeta.RowStyles.Clear();
            for (int i = 0; i < 9; i++)
            {
                int kH = MeasureTextHeight(keys[i], keyColW, ScalePx(26), multiLine: true);
                int vH = MeasureTextHeight(vals[i], valColW, ScalePx(26), multiLine: true);
                int rowH = Math.Max(ScalePx(30), Math.Max(kH, vH) + ScalePx(8));
                tblMeta.RowStyles.Add(new RowStyle(SizeType.Absolute, rowH));
                totalMetaH += rowH;
            }

            pnlMetaCard.Height = totalMetaH + pnlMetaCard.Padding.Vertical + ScalePx(4);
            pnlPayloadSpacer.Height = ScalePx(12);

            pnlPayloadCard.Padding = ScalePadding(14, 10, 14, 12);
            int payloadInnerW = Math.Max(ScalePx(200), contentW - pnlPayloadCard.Padding.Horizontal);
            lblPayloadTitle.Height = MeasureTextHeight(lblPayloadTitle, payloadInnerW, ScalePx(26));
            pnlPayloadCard.Height = Math.Max(
                ScalePx(210),
                pnlBody.ClientSize.Height - pnlMetaCard.Height - pnlPayloadSpacer.Height - pnlBody.Padding.Vertical);

            SizeButtonToText(btnSaoChep, 172, 40);
            SizeButtonToText(btnDong, 128, 40);
            int bottomPadY = ScalePx(14);
            pnlBottom.Height = Math.Max(btnSaoChep.Height, btnDong.Height) + bottomPadY * 2;
            btnSaoChep.Location = new Point(padX, bottomPadY);
            btnDong.Location = new Point(Content.ClientSize.Width - padX - btnDong.Width, bottomPadY);

            int copyH = MeasureTextHeight(lblCopyStatus, ScalePx(200), ScalePx(22));
            lblCopyStatus.Location = new Point(btnSaoChep.Right + ScalePx(14), bottomPadY + Math.Max(0, (btnSaoChep.Height - copyH) / 2));
            lblCopyStatus.Size = new Size(Math.Max(ScalePx(80), btnDong.Left - btnSaoChep.Right - ScalePx(24)), copyH);
        }
        finally
        {
            tblMeta.ResumeLayout(true);
            pnlBottom.ResumeLayout(true);
            pnlBody.ResumeLayout(true);
            pnlHeader.ResumeLayout(true);
            applyingLayout = false;
        }
    }

    private void SizeBadgeToText(Label badge, int minWidth96, int minHeight96)
    {
        var size = TextRenderer.MeasureText(
            badge.Text,
            badge.Font,
            new Size(int.MaxValue, int.MaxValue),
            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        badge.Size = new Size(
            Math.Max(ScalePx(minWidth96), size.Width + ScalePx(24)),
            Math.Max(ScalePx(minHeight96), size.Height + ScalePx(10)));
    }

    private void ApplySeverityColors(string severity)
    {
        if (string.Equals(severity, "CRITICAL", StringComparison.OrdinalIgnoreCase))
        {
            lblSeverityBadge.BackColor = Color.FromArgb(255, 236, 238);
            lblSeverityBadge.ForeColor = Red;
        }
        else if (string.Equals(severity, "WARNING", StringComparison.OrdinalIgnoreCase))
        {
            lblSeverityBadge.BackColor = Color.FromArgb(255, 245, 226);
            lblSeverityBadge.ForeColor = Color.FromArgb(169, 110, 22);
        }
        else
        {
            lblSeverityBadge.BackColor = Color.FromArgb(234, 244, 255);
            lblSeverityBadge.ForeColor = Color.FromArgb(14, 98, 214);
        }
    }

    private void ApplyStatusColors(string? status)
    {
        if (string.Equals(status, "SUCCESS", StringComparison.OrdinalIgnoreCase))
        {
            lblStatusBadge.BackColor = Color.FromArgb(232, 247, 239);
            lblStatusBadge.ForeColor = Green;
        }
        else if (string.Equals(status, "FAILED", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(status, "DENIED", StringComparison.OrdinalIgnoreCase))
        {
            lblStatusBadge.BackColor = Color.FromArgb(255, 236, 238);
            lblStatusBadge.ForeColor = Red;
        }
        else
        {
            lblStatusBadge.BackColor = Color.FromArgb(237, 241, 247);
            lblStatusBadge.ForeColor = Navy;
        }
    }

    // Sao chep toan bo noi dung chi tiet cua log vao Clipboard de phuc vu doi soat su co.
    private void CopyDetails()
    {
        var sb = new StringBuilder();
        Label[] keys = [lblKey0, lblKey1, lblKey2, lblKey3, lblKey4, lblKey5, lblKey6, lblKey7, lblKey8];
        Label[] values = [lblVal0, lblVal1, lblVal2, lblVal3, lblVal4, lblVal5, lblVal6, lblVal7, lblVal8];
        sb.AppendLine(lblSeverityBadge.Text + " • " + lblStatusBadge.Text);
        for (int i = 0; i < keys.Length; i++)
            sb.AppendLine($"{keys[i].Text.TrimEnd(':')}: {values[i].Text}");
        sb.AppendLine(lblPayloadTitle.Text);
        sb.AppendLine(txtPayload.Text);

        try
        {
            Clipboard.SetText(sb.ToString());
            lblCopyStatus.ForeColor = Green;
            lblCopyStatus.Text = "Đã sao chép chi tiết log vào khay nhớ tạm.";
        }
        catch (Exception)
        {
            lblCopyStatus.ForeColor = Red;
            lblCopyStatus.Text = "Không thể truy cập khay nhớ tạm trên hệ thống.";
        }
    }

    private static string FormatIpAddress(string? ipAddress) =>
        string.IsNullOrWhiteSpace(ipAddress) ? "Chưa ghi nhận" : ipAddress;

    internal static string FormatSeverity(string? severity) => severity?.ToUpperInvariant() switch
    {
        "CRITICAL" => "Nghiêm trọng",
        "WARNING" => "Cảnh báo",
        "INFO" => "Thông tin",
        _ => string.IsNullOrWhiteSpace(severity) ? "Chưa ghi nhận" : severity
    };

    internal static string FormatStatus(string? status) => status?.ToUpperInvariant() switch
    {
        "SUCCESS" => "Thành công",
        "DENIED" => "Từ chối",
        "FAILED" => "Thất bại",
        _ => string.IsNullOrWhiteSpace(status) ? "Chưa ghi nhận" : status
    };

    private static string FormatActorRole(string role) => role switch
    {
        "Admin" => "Quản trị viên",
        "Doctor" => "Bác sĩ",
        "Nurse" => "Điều dưỡng",
        "Edge_Device" => "Thiết bị biên ESP32",
        "Anonymous" => "Ẩn danh",
        _ => role
    };
}
