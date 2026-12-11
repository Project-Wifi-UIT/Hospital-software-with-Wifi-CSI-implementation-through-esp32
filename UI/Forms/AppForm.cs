// Tao khung cua so va mau sac dung chung cho cac man hinh.
// Ho tro tu dieu chinh theo do phan giai man hinh va ty le DPI tren Windows.
namespace HospitalUsers.Forms;

// Lop Form co so cung cap bang mau chu dao, khung ben trai va bo cuc co gian dap ung moi man hinh.
public partial class AppForm : Form
{
    protected static readonly Color Navy = Color.FromArgb(21, 49, 89);
    protected static readonly Color Blue = Color.FromArgb(0, 108, 239);
    protected static readonly Color Muted = Color.FromArgb(104, 123, 150);
    protected static readonly Color Red = Color.FromArgb(184, 48, 62);
    protected static readonly Color Green = Color.FromArgb(24, 114, 76);
    protected static readonly Color CardBorder = Color.FromArgb(214, 229, 247);

    private bool layoutReady;

    // Cho phep man hinh con (AdminForm/MainForm) gian rong het vung san khau thay vi can giua co dinh.
    protected virtual bool StretchContent => false;

    // Nguong chieu rong logic (96 DPI) de an sidebar khi cua so thu hep.
    protected virtual int SidebarCollapseWidth96 => 780;

    // Khoi tao bo cuc khung co so va gan su kien ve vien mem cho sidebar va card noi dung.
    public AppForm()
    {
        InitializeComponent();
        DoubleBuffered = true;
        pnlSidebar.Paint += (_, e) =>
        {
            using var pen = new Pen(CardBorder, 1);
            e.Graphics.DrawLine(pen, pnlSidebar.ClientSize.Width - 1, 0, pnlSidebar.ClientSize.Width - 1, pnlSidebar.ClientSize.Height);
        };
        pnlStage.Paint += (_, e) =>
        {
            using var pen = new Pen(CardBorder, 1);
            e.Graphics.DrawRectangle(pen, Content.Left - 1, Content.Top - 1, Content.Width + 1, Content.Height + 1);
        };
        pnlStage.Resize += (_, _) =>
        {
            if (layoutReady) UpdateResponsiveLayout();
        };
        pnlSidebar.Resize += (_, _) =>
        {
            if (layoutReady) UpdateSidebarFooter();
        };
    }

    // Sau khi WinForms tu dong scale theo DPI khi Load, dieu chinh kich thuoc vua man hinh lam viec.
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        FitToWorkingArea(this, 1180, 824, 860, 620, enlargeOnHiRes: true);
        ApplyDpiScale();
        layoutReady = true;
        UpdateSidebarFooter();
        UpdateResponsiveLayout();
    }

    // Cap nhat lai bo cuc va kich thuoc toi thieu khi cua so duoc keo sang man hinh co DPI khac.
    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ApplyDpiScale();
        UpdateSidebarFooter();
        UpdateResponsiveLayout();
    }

    // Can lai kich thuoc va vi tri form sao cho khong vuot qua man hinh nho (768p/150%) va thoang tren man hinh lon.
    public static void FitToWorkingArea(
        Form form, int designWidth96, int designHeight96,
        int minWidth96 = 520, int minHeight96 = 400, bool enlargeOnHiRes = false)
    {
        float scale = Math.Max(1f, form.DeviceDpi / 96f);
        Rectangle working = Screen.FromControl(form).WorkingArea;

        int scaledMinW = (int)Math.Round(minWidth96 * scale);
        int scaledMinH = (int)Math.Round(minHeight96 * scale);
        form.MinimumSize = new Size(
            Math.Min(scaledMinW, (int)(working.Width * 0.92)),
            Math.Min(scaledMinH, (int)(working.Height * 0.92)));

        int targetW = (int)Math.Round(designWidth96 * scale) + (form.Width - form.ClientSize.Width);
        int targetH = (int)Math.Round(designHeight96 * scale) + (form.Height - form.ClientSize.Height);

        if (enlargeOnHiRes && working.Width >= (int)(1680 * scale) && working.Height >= (int)(980 * scale))
        {
            targetW = Math.Max(targetW, Math.Min((int)(working.Width * 0.72), (int)(1340 * scale)));
            targetH = Math.Max(targetH, Math.Min((int)(working.Height * 0.80), (int)(880 * scale)));
        }

        int finalW = Math.Min(targetW, (int)(working.Width * 0.94));
        int finalH = Math.Min(targetH, (int)(working.Height * 0.94));
        finalW = Math.Max(finalW, form.MinimumSize.Width);
        finalH = Math.Max(finalH, form.MinimumSize.Height);

        int x = working.Left + Math.Max(0, (working.Width - finalW) / 2);
        int y = working.Top + Math.Max(0, (working.Height - finalH) / 2);
        form.Bounds = new Rectangle(x, y, finalW, finalH);
    }

    // Hook cho form con cap nhat cac thuoc tinh khong tu scale boi WinForms (vi du chieu cao dong DataGridView).
    protected virtual void ApplyDpiScale()
    {
        float scale = Math.Max(1f, DeviceDpi / 96f);
        int sidebarW = (int)Math.Round(304 * scale);
        int maxSidebar = (int)(ClientSize.Width * 0.34);
        pnlSidebar.Width = Math.Max((int)Math.Round(240 * scale), Math.Min(sidebarW, maxSidebar));
    }

    // Dieu chinh vi tri nhan thong tin nhom o chan sidebar tranh de len muc 03 tren man hinh thap.
    private void UpdateSidebarFooter()
    {
        float scale = Math.Max(1f, DeviceDpi / 96f);
        int gap = (int)Math.Round(24 * scale);
        int minTop = lblFeatureDetail2.Bottom + gap;
        int bottomAlignedTop = pnlSidebar.ClientSize.Height - lblProject.Height - (int)Math.Round(20 * scale);
        lblProject.Top = Math.Max(minTop, bottomAlignedTop);
    }

    // Can giua card Content hoac gian day vung san khau, dong thoi an bot sidebar khi cua so qua hep.
    protected void UpdateResponsiveLayout()
    {
        float scale = Math.Max(1f, DeviceDpi / 96f);
        bool showSidebar = ClientSize.Width >= LogicalToDeviceUnits(SidebarCollapseWidth96);
        if (pnlSidebar.Visible != showSidebar)
            pnlSidebar.Visible = showSidebar;

        int pad = (int)Math.Round((showSidebar ? 24 : 12) * scale);
        int stageW = pnlStage.ClientSize.Width;
        int stageH = pnlStage.ClientSize.Height;
        int availW = Math.Max(160, stageW - pad * 2);
        int availH = Math.Max(160, stageH - pad * 2);

        if (StretchContent)
        {
            Content.Location = new Point(pad, pad);
            Content.Size = new Size(availW, availH);
        }
        else
        {
            int idealW = (int)Math.Round(806 * scale);
            int idealH = (int)Math.Round(772 * scale);
            int cardW = Math.Min(availW, idealW);
            int cardH = Math.Min(availH, idealH);
            int left = pad + Math.Max(0, (availW - cardW) / 2);
            int top = pad + Math.Max(0, (availH - cardH) / 2);
            Content.Location = new Point(left, top);
            Content.Size = new Size(cardW, cardH);
        }

        pnlStage.Invalidate();
        OnResponsiveLayoutChanged();
    }

    // Hook cho form con cap nhat bo cuc noi bo moi khi kich thuoc vung Content hoac DPI thay doi.
    protected virtual void OnResponsiveLayoutChanged() { }

    // Quy doi pixel thiet ke (96 DPI) sang pixel thuc te theo muc Windows Display Scaling hien tai.
    protected int ScalePx(int logicalPx) =>
        logicalPx == 0 ? 0 : LogicalToDeviceUnits(logicalPx);

    // Quy doi Padding thiet ke (96 DPI) sang Padding thuc te theo DPI hien tai.
    protected Padding ScalePadding(int left, int top, int right, int bottom) =>
        new(ScalePx(left), ScalePx(top), ScalePx(right), ScalePx(bottom));

    // Kiem tra cua so co dang thu hep duoi nguong 800px logic (96 DPI) hay khong.
    protected bool IsNarrowWindow => ClientSize.Width < ScalePx(800);

    // Do chieu cao chu thuc te bang TextRenderer theo font va DPI hien tai de tranh cat dau tieng Viet.
    protected static int MeasureTextHeight(Control control, int maxWidth, int minHeight, bool multiLine = false)
    {
        string sample = string.IsNullOrEmpty(control.Text) ? "Ág" : control.Text;
        var flags = TextFormatFlags.NoPrefix | (multiLine ? TextFormatFlags.WordBreak : TextFormatFlags.SingleLine);
        int width = Math.Max(40, maxWidth);
        int measured = TextRenderer.MeasureText(sample, control.Font, new Size(width, int.MaxValue), flags).Height;
        return Math.Max(minHeight, measured + 4);
    }

    // Tu dong tinh kich thuoc nut bam theo do dai chu thuc te + le scale theo DPI.
    protected void SizeButtonToText(Button button, int minWidth96, int minHeight96, int horizontalPad96 = 28, int verticalPad96 = 14)
    {
        var textSize = TextRenderer.MeasureText(
            button.Text,
            button.Font,
            new Size(int.MaxValue, int.MaxValue),
            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        int width = Math.Max(ScalePx(minWidth96), textSize.Width + ScalePx(horizontalPad96));
        int height = Math.Max(ScalePx(minHeight96), textSize.Height + ScalePx(verticalPad96));
        button.Size = new Size(width, height);
    }

    // Scale chieu cao tieu de va dong cua DataGridView theo DPI hien tai va chieu cao chu thuc te.
    protected static void ScaleDataGridView(DataGridView grid, float scale, int header96 = 46, int row96 = 42)
    {
        var headerFont = grid.ColumnHeadersDefaultCellStyle.Font ?? grid.Font;
        var rowFont = grid.DefaultCellStyle.Font ?? grid.Font;
        int headerTextH = TextRenderer.MeasureText("Ág", headerFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.SingleLine).Height;
        int rowTextH = TextRenderer.MeasureText("Ág", rowFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.SingleLine).Height;

        grid.ColumnHeadersHeight = Math.Max((int)Math.Round(header96 * scale), headerTextH + (int)Math.Round(16 * scale));
        grid.RowTemplate.Height = Math.Max((int)Math.Round(row96 * scale), rowTextH + (int)Math.Round(14 * scale));
        foreach (DataGridViewRow row in grid.Rows)
            row.Height = grid.RowTemplate.Height;
    }
}
