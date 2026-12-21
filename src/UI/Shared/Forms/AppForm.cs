// Tao khung cua so va mau sac dung chung cho cac man hinh.
// Ho tro tu dieu chinh theo do phan giai man hinh va ty le DPI tren Windows.
using System.Drawing.Drawing2D;
using System.Reflection;
using HospitalUsers.UI;

namespace HospitalUsers.Forms;

// Lop Form co so cung cap bang mau chu dao, sidebar y te nen #0F2942 va bo cuc co gian dap ung moi man hinh.
public partial class AppForm : Form
{
    protected static readonly Color Navy = UiTheme.TextPrimary;
    protected static readonly Color Blue = UiTheme.Primary;
    protected static readonly Color Muted = UiTheme.TextMuted;
    protected static readonly Color Red = UiTheme.DangerText;
    protected static readonly Color Green = UiTheme.SuccessText;
    protected static readonly Color CardBorder = UiTheme.BorderSubtle;

    private static readonly PropertyInfo? DoubleBufferedProp =
        typeof(Control).GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic);

    private bool layoutReady;

    // Cho phep man hinh con (AdminForm/MainForm) gian rong het vung san khau thay vi can giua co dinh.
    protected virtual bool StretchContent => false;

    // Nguong chieu rong logic (96 DPI) de an sidebar khi cua so thu hep (< 800px).
    protected virtual int SidebarCollapseWidth96 => 800;

    // Khoi tao bo cuc khung co so va gan su kien ve sidebar y te va card noi dung.
    public AppForm()
    {
        InitializeComponent();
        DoubleBuffered = true;
        DoubleBufferedProp?.SetValue(pnlSidebar, true);
        DoubleBufferedProp?.SetValue(pnlStage, true);
        DoubleBufferedProp?.SetValue(Content, true);

        pnlSidebar.Paint += OnSidebarPaint;
        pnlStage.Paint += (_, e) =>
        {
            if (StretchContent) return;
            using var pen = new Pen(UiTheme.BorderSubtle, 1f);
            e.Graphics.DrawRectangle(pen, Content.Left - 1, Content.Top - 1, Content.Width + 1, Content.Height + 1);
        };
        pnlStage.Resize += (_, _) =>
        {
            if (layoutReady) UpdateResponsiveLayout();
        };
        pnlSidebar.Resize += (_, _) =>
        {
            if (layoutReady) LayoutSidebarItems();
        };
    }

    // Sau khi WinForms tu dong scale theo DPI khi Load, dieu chinh kich thuoc vua man hinh lam viec.
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Content.BackColor = StretchContent ? UiTheme.CanvasBg : UiTheme.CardBg;
        FitToWorkingArea(this, 1180, 824, 860, 620, enlargeOnHiRes: true);
        ApplyDpiScale();
        layoutReady = true;
        LayoutSidebarItems();
        UpdateResponsiveLayout();
    }

    // Cap nhat lai bo cuc va kich thuoc toi thieu khi cua so duoc keo sang man hinh co DPI khac.
    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ApplyDpiScale();
        LayoutSidebarItems();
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
        int sidebarW = (int)Math.Round(296 * scale);
        int maxSidebar = (int)(ClientSize.Width * 0.30);
        pnlSidebar.Width = Math.Max((int)Math.Round(240 * scale), Math.Min(sidebarW, maxSidebar));
    }

    // Bo tri cac nhan va vi tri icon tren sidebar nen #0F2942 theo DPI hien tai.
    private void LayoutSidebarItems()
    {
        int w = pnlSidebar.ClientSize.Width;
        int padX = ScalePx(28);
        int contentW = Math.Max(ScalePx(160), w - padX * 2);

        int emblemSize = ScalePx(44);
        int emblemY = ScalePx(32);

        lblBrandMark.Visible = false;

        int brandY = emblemY + emblemSize + ScalePx(20);
        lblBrand.SetBounds(padX, brandY, contentW, MeasureTextHeight(lblBrand, contentW, ScalePx(54), multiLine: true));

        // Khoang trong cho vach nhan TealAccent #0D7A72
        int taglineY = lblBrand.Bottom + ScalePx(18);
        lblTagline.SetBounds(padX, taglineY, contentW, MeasureTextHeight(lblTagline, contentW, ScalePx(64), multiLine: true));

        int iconBox = ScalePx(32);
        int textLeft = padX + iconBox + ScalePx(12);
        int featTextW = Math.Max(ScalePx(100), w - padX - textLeft);

        Label[] titles = [lblFeature0, lblFeature1, lblFeature2];
        Label[] details = [lblFeatureDetail0, lblFeatureDetail1, lblFeatureDetail2];

        int y = lblTagline.Bottom + ScalePx(32);
        for (int i = 0; i < 3; i++)
        {
            int titleH = MeasureTextHeight(titles[i], featTextW, ScalePx(22));
            titles[i].SetBounds(textLeft, y, featTextW, titleH);

            int detailH = MeasureTextHeight(details[i], featTextW, ScalePx(36), multiLine: true);
            details[i].SetBounds(textLeft, titles[i].Bottom + ScalePx(3), featTextW, detailH);

            y = Math.Max(y + iconBox, details[i].Bottom) + ScalePx(24);
        }

        int minFooterTop = y + ScalePx(12);
        int footerH = MeasureTextHeight(lblProject, contentW, ScalePx(42), multiLine: true);
        int bottomAlignedTop = pnlSidebar.ClientSize.Height - footerH - ScalePx(22);
        lblProject.SetBounds(padX, Math.Max(minFooterTop, bottomAlignedTop), contentW, footerH);

        pnlSidebar.Invalidate();
    }

    private void OnSidebarPaint(object? sender, PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        int w = pnlSidebar.ClientSize.Width;
        int h = pnlSidebar.ClientSize.Height;
        int padX = ScalePx(28);

        // Right separator edge.
        using (var edgePen = new Pen(UiTheme.SidebarActiveBg, 1f))
        {
            g.DrawLine(edgePen, w - 1, 0, w - 1, h);
        }

        // Top hospital cross emblem badge.
        int emblemSize = ScalePx(44);
        int emblemY = ScalePx(32);
        var emblemRect = new RectangleF(padX, emblemY, emblemSize, emblemSize);
        using (var path = UiTheme.CreateRoundedRectPath(emblemRect, UiTheme.ScaleF(this, 10f)))
        using (var fill = new SolidBrush(UiTheme.SidebarActiveBg))
        using (var border = new Pen(Color.FromArgb(0x2D, 0x5E, 0x8C), 1f))
        {
            g.FillPath(fill, path);
            g.DrawPath(border, path);
        }

        float crossInset = UiTheme.ScaleF(this, 10f);
        HospitalIcons.Draw(
            g,
            HospitalIconKind.HospitalCross,
            new RectangleF(emblemRect.X + crossInset, emblemRect.Y + crossInset, emblemRect.Width - crossInset * 2f, emblemRect.Height - crossInset * 2f),
            Color.White,
            1.8f);

        // Brand eyebrow beside emblem.
        using var eyebrowFont = new Font("Segoe UI", 8.25f, FontStyle.Bold, GraphicsUnit.Point);
        int eyebrowX = padX + emblemSize + ScalePx(12);
        int eyebrowW = Math.Max(60, w - padX - eyebrowX);
        TextRenderer.DrawText(
            g,
            "HOSPITAL PORTAL",
            eyebrowFont,
            new Rectangle(eyebrowX, emblemY + ScalePx(6), eyebrowW, ScalePx(16)),
            Color.FromArgb(0x93, 0xC5, 0xFD),
            TextFormatFlags.Left | TextFormatFlags.NoPadding);

        using var subFont = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
        TextRenderer.DrawText(
            g,
            "Chăm sóc Số • CSI",
            subFont,
            new Rectangle(eyebrowX, emblemY + ScalePx(22), eyebrowW, ScalePx(18)),
            UiTheme.SidebarText,
            TextFormatFlags.Left | TextFormatFlags.NoPadding);

        // Teal accent bar beneath brand title.
        using (var accentBrush = new SolidBrush(UiTheme.TealAccent))
        {
            g.FillRectangle(accentBrush, padX, lblBrand.Bottom + ScalePx(6), ScalePx(44), Math.Max(3, ScalePx(3)));
        }

        // Vector icon boxes for features 01, 02, 03.
        int iconBox = ScalePx(32);
        float iconPad = UiTheme.ScaleF(this, 7f);
        Label[] titles = [lblFeature0, lblFeature1, lblFeature2];
        HospitalIconKind[] icons = [HospitalIconKind.Users, HospitalIconKind.ShieldCheck, HospitalIconKind.Dashboard];

        for (int i = 0; i < 3; i++)
        {
            var boxRect = new RectangleF(padX, titles[i].Top + ScalePx(2), iconBox, iconBox);
            using (var boxPath = UiTheme.CreateRoundedRectPath(boxRect, UiTheme.ScaleF(this, 7f)))
            using (var boxFill = new SolidBrush(UiTheme.SidebarHover))
            {
                g.FillPath(boxFill, boxPath);
            }

            HospitalIcons.Draw(
                g,
                icons[i],
                new RectangleF(boxRect.X + iconPad, boxRect.Y + iconPad, boxRect.Width - iconPad * 2f, boxRect.Height - iconPad * 2f),
                Color.FromArgb(0x93, 0xC5, 0xFD),
                1.6f);
        }

        // Subtle divider above footer.
        int footerLineY = lblProject.Top - ScalePx(12);
        if (footerLineY > lblFeatureDetail2.Bottom + ScalePx(4))
        {
            using var sepPen = new Pen(UiTheme.SidebarActiveBg, 1f);
            g.DrawLine(sepPen, padX, footerLineY, w - padX, footerLineY);
        }
    }

    // Can giua card Content hoac gian day vung san khau, dong thoi an bot sidebar khi cua so qua hep.
    protected void UpdateResponsiveLayout()
    {
        float scale = Math.Max(1f, DeviceDpi / 96f);
        bool showSidebar = ClientSize.Width >= LogicalToDeviceUnits(SidebarCollapseWidth96);
        if (pnlSidebar.Visible != showSidebar)
        {
            pnlSidebar.Visible = showSidebar;
            PerformLayout();
        }

        int pad = (int)Math.Round((StretchContent ? (showSidebar ? 18 : 10) : (showSidebar ? 24 : 12)) * scale);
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
    protected void SizeButtonToText(Button button, int minWidth96, int minHeight96, int horizontalPad96 = 32, int verticalPad96 = 14)
    {
        var textSize = TextRenderer.MeasureText(
            button.Text,
            button.Font,
            new Size(int.MaxValue, int.MaxValue),
            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        int iconExtra = button is HospitalButton { IconKind: not null } hb
            ? ScalePx(hb.IconSize + hb.IconGap)
            : 0;
        int width = Math.Max(ScalePx(minWidth96), textSize.Width + iconExtra + ScalePx(horizontalPad96));
        int height = Math.Max(ScalePx(minHeight96), textSize.Height + ScalePx(verticalPad96));
        button.Size = new Size(width, height);
    }

    // Scale chieu cao tieu de va dong cua DataGridView theo DPI hien tai va chieu cao chu thuc te.
    protected static void ScaleDataGridView(DataGridView grid, float scale, int header96 = 42, int row96 = 40)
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
