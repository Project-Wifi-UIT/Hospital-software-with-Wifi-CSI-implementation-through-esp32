using System.Drawing.Drawing2D;
using HospitalUsers.UI;

namespace HospitalUsers.Forms;

/// <summary>
/// Reusable split-screen layout base form for Patient Portal authentication screens.
/// Displays a calm clinical branding panel on the left (collapsing below 800px logical width)
/// and a centered <see cref="HospitalCardPanel"/> on a soft <c>#F4F7FA</c> canvas on the right.
/// </summary>
public class PatientAuthSplitForm : Form
{
    private readonly Panel brandPanel;
    private readonly Panel stagePanel;
    private readonly Panel narrowHeaderPanel;
    private bool layoutReady;

    protected HospitalCardPanel CardPanel { get; }

    protected virtual int CardMaxWidth96 => 460;

    protected virtual int CollapseBrandWidth96 => 800;

    public PatientAuthSplitForm()
    {
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        BackColor = UiTheme.CanvasBg;
        Font = UiTheme.Body;
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1100, 740);
        MinimumSize = new Size(540, 600);

        brandPanel = new DoubleBufferedPanel
        {
            BackColor = UiTheme.SidebarBg,
            TabStop = false
        };
        brandPanel.Paint += OnBrandPanelPaint;

        stagePanel = new DoubleBufferedPanel
        {
            BackColor = UiTheme.CanvasBg,
            AutoScroll = true,
            TabStop = false
        };

        narrowHeaderPanel = new DoubleBufferedPanel
        {
            BackColor = Color.Transparent,
            Visible = false,
            TabStop = false
        };
        narrowHeaderPanel.Paint += OnNarrowHeaderPaint;

        CardPanel = new HospitalCardPanel
        {
            CornerRadius = 10,
            CardBackColor = UiTheme.CardBg,
            BorderColor = UiTheme.BorderSubtle,
            BorderThickness = 1f,
            Padding = new Padding(32)
        };

        stagePanel.Controls.Add(narrowHeaderPanel);
        stagePanel.Controls.Add(CardPanel);

        Controls.Add(stagePanel);
        Controls.Add(brandPanel);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        FitInitialWindow();
        layoutReady = true;
        UpdateSplitLayout();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (layoutReady)
        {
            UpdateSplitLayout();
        }
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        if (layoutReady)
        {
            UpdateSplitLayout();
        }
    }

    /// <summary>
    /// Recomputes left brand panel visibility, card width, vertical centering, and calls
    /// <see cref="LayoutCardContent"/> so subclasses reflow neatly across DPIs and window sizes.
    /// </summary>
    protected void UpdateSplitLayout()
    {
        int clientW = ClientSize.Width;
        int clientH = ClientSize.Height;
        if (clientW <= 0 || clientH <= 0)
        {
            return;
        }

        int collapseThreshold = UiTheme.Scale(this, CollapseBrandWidth96);
        bool showBrand = clientW >= collapseThreshold;

        brandPanel.Visible = showBrand;
        if (showBrand)
        {
            int brandW = Math.Clamp((int)Math.Round(clientW * 0.39), UiTheme.Scale(this, 340), UiTheme.Scale(this, 470));
            brandPanel.SetBounds(0, 0, brandW, clientH);
            stagePanel.SetBounds(brandW, 0, clientW - brandW, clientH);
        }
        else
        {
            stagePanel.SetBounds(0, 0, clientW, clientH);
        }

        int stageW = stagePanel.ClientSize.Width;
        int stageH = stagePanel.ClientSize.Height;
        int outerPadX = UiTheme.Scale(this, 24);
        int outerPadY = UiTheme.Scale(this, 24);
        int maxCardW = UiTheme.Scale(this, CardMaxWidth96);
        int minCardW = UiTheme.Scale(this, 320);
        int cardW = Math.Min(maxCardW, Math.Max(minCardW, stageW - outerPadX * 2));

        int headerH = showBrand ? 0 : UiTheme.Scale(this, 46);
        int headerGap = showBrand ? 0 : UiTheme.Scale(this, 12);

        narrowHeaderPanel.Visible = !showBrand;
        CardPanel.Width = cardW;

        int cardPadX = UiTheme.Scale(this, showBrand ? 32 : 24);
        int cardPadY = UiTheme.Scale(this, 28);
        int innerWidth = Math.Max(200, cardW - cardPadX * 2);

        int contentBottomY = LayoutCardContent(innerWidth, cardPadX, cardPadY);
        int cardH = contentBottomY + cardPadY;
        CardPanel.Height = cardH;

        int totalBlockH = headerH + headerGap + cardH;
        int topY = Math.Max(outerPadY, (stageH - totalBlockH) / 2);
        int leftX = Math.Max(outerPadX, (stageW - cardW) / 2);

        // Account for AutoScroll offset so layout stays stable while scrolled.
        int scrollX = stagePanel.AutoScrollPosition.X;
        int scrollY = stagePanel.AutoScrollPosition.Y;

        if (!showBrand)
        {
            narrowHeaderPanel.SetBounds(leftX + scrollX, topY + scrollY, cardW, headerH);
            CardPanel.SetBounds(leftX + scrollX, topY + headerH + headerGap + scrollY, cardW, cardH);
        }
        else
        {
            CardPanel.SetBounds(leftX + scrollX, topY + scrollY, cardW, cardH);
        }

        stagePanel.AutoScrollMinSize = new Size(0, totalBlockH + outerPadY * 2);
        brandPanel.Invalidate();
        narrowHeaderPanel.Invalidate();
        CardPanel.Invalidate();
    }

    /// <summary>
    /// Subclasses position controls inside <see cref="CardPanel"/> and return the bottom Y coordinate
    /// of the last element (before bottom card padding).
    /// </summary>
    protected virtual int LayoutCardContent(int innerWidth, int startX, int startY) => startY;

    protected void FitInitialWindow()
    {
        Screen screen = Screen.FromControl(this);
        Rectangle work = screen.WorkingArea;
        int targetW = Math.Min(work.Width - 40, UiTheme.Scale(this, 1100));
        int targetH = Math.Min(work.Height - 40, UiTheme.Scale(this, 740));
        targetW = Math.Max(UiTheme.Scale(this, 560), targetW);
        targetH = Math.Max(UiTheme.Scale(this, 600), targetH);

        MinimumSize = new Size(UiTheme.Scale(this, 520), UiTheme.Scale(this, 560));
        Bounds = new Rectangle(
            work.Left + (work.Width - targetW) / 2,
            work.Top + (work.Height - targetH) / 2,
            targetW,
            targetH);
    }

    protected static void CopyWindowBounds(Form source, Form target)
    {
        if (source.WindowState == FormWindowState.Maximized)
        {
            target.StartPosition = FormStartPosition.CenterScreen;
            target.WindowState = FormWindowState.Maximized;
        }
        else
        {
            target.StartPosition = FormStartPosition.Manual;
            target.Bounds = source.Bounds;
        }
    }

    protected static Label CreateFieldLabel(string text)
        => new()
        {
            Text = text,
            Font = UiTheme.LabelBold,
            ForeColor = UiTheme.TextPrimary,
            BackColor = Color.Transparent,
            AutoSize = false,
            TabStop = false
        };

    protected static Label CreateErrorLabel()
        => new()
        {
            Text = string.Empty,
            Font = UiTheme.Caption,
            ForeColor = UiTheme.DangerText,
            BackColor = Color.Transparent,
            AutoSize = false,
            TabStop = false,
            Visible = false
        };

    protected static LinkLabel CreateActionLink(string text)
        => new()
        {
            Text = text,
            Font = UiTheme.LabelBold,
            LinkColor = UiTheme.Primary,
            ActiveLinkColor = UiTheme.PrimaryPressed,
            VisitedLinkColor = UiTheme.Primary,
            LinkBehavior = LinkBehavior.HoverUnderline,
            BackColor = Color.Transparent,
            AutoSize = true,
            Cursor = Cursors.Hand
        };

    protected static Panel CreateDivider()
        => new()
        {
            BackColor = UiTheme.BorderSubtle,
            Height = 1,
            TabStop = false
        };

    protected static int MeasureWrappedHeight(Control context, string text, Font font, int width)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        Size measured = TextRenderer.MeasureText(
            text,
            font,
            new Size(Math.Max(40, width), int.MaxValue),
            TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
        return measured.Height;
    }

    protected static void SetBanner(Label banner, string? message, bool isError)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            banner.Text = string.Empty;
            banner.Visible = false;
            return;
        }

        banner.Text = message;
        banner.BackColor = isError ? UiTheme.DangerBg : UiTheme.SuccessBg;
        banner.ForeColor = isError ? UiTheme.DangerText : UiTheme.SuccessText;
        banner.Visible = true;
    }

    protected void BindErrorText(Label errorLabel, HospitalTextBox? input, string? message)
    {
        string text = message ?? string.Empty;
        errorLabel.Text = text;
        errorLabel.Visible = text.Length > 0;
        if (input is not null)
        {
            input.HasError = text.Length > 0;
        }
    }

    private void OnBrandPanelPaint(object? sender, PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(UiTheme.SidebarBg);

        int w = brandPanel.ClientSize.Width;
        int h = brandPanel.ClientSize.Height;
        int padX = UiTheme.Scale(this, 36);
        int contentW = Math.Max(160, w - padX * 2);

        // Subtle right divider line separating dark clinical panel from light canvas.
        using (var edgePen = new Pen(Color.FromArgb(0x1E, 0x49, 0x76), 1f))
        {
            g.DrawLine(edgePen, w - 1, 0, w - 1, h);
        }

        int y = UiTheme.Scale(this, 44);

        // Hospital cross emblem badge.
        int emblemSize = UiTheme.Scale(this, 44);
        var emblemRect = new RectangleF(padX, y, emblemSize, emblemSize);
        using (var emblemPath = UiTheme.CreateRoundedRectPath(emblemRect, UiTheme.ScaleF(this, 10f)))
        using (var emblemFill = new SolidBrush(UiTheme.SidebarActiveBg))
        using (var emblemBorder = new Pen(Color.FromArgb(0x2D, 0x5E, 0x8C), 1f))
        {
            g.FillPath(emblemFill, emblemPath);
            g.DrawPath(emblemBorder, emblemPath);
        }
        float crossInset = UiTheme.ScaleF(this, 10f);
        HospitalIcons.Draw(
            g,
            HospitalIconKind.HospitalCross,
            new RectangleF(emblemRect.X + crossInset, emblemRect.Y + crossInset, emblemRect.Width - crossInset * 2f, emblemRect.Height - crossInset * 2f),
            Color.White,
            1.8f);

        using var eyebrowFont = new Font("Segoe UI", 8.5f, FontStyle.Bold, GraphicsUnit.Point);
        var eyebrowRect = new Rectangle(padX + emblemSize + UiTheme.Scale(this, 12), y + UiTheme.Scale(this, 6), contentW - emblemSize, UiTheme.Scale(this, 18));
        TextRenderer.DrawText(g, "BỆNH VIỆN ĐA KHOA", eyebrowFont, eyebrowRect, Color.FromArgb(0x93, 0xC5, 0xFD), TextFormatFlags.Left | TextFormatFlags.NoPadding);

        using var subBrandFont = new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);
        var subBrandRect = new Rectangle(padX + emblemSize + UiTheme.Scale(this, 12), y + UiTheme.Scale(this, 23), contentW - emblemSize, UiTheme.Scale(this, 18));
        TextRenderer.DrawText(g, "Hệ thống Chăm sóc Số", subBrandFont, subBrandRect, UiTheme.SidebarText, TextFormatFlags.Left | TextFormatFlags.NoPadding);

        y += emblemSize + UiTheme.Scale(this, 42);

        // Main title & calm teal accent bar.
        using var heroFont = new Font("Segoe UI", 20f, FontStyle.Bold, GraphicsUnit.Point);
        var titleBounds = new Rectangle(padX, y, contentW, UiTheme.Scale(this, 82));
        Size titleMeasured = TextRenderer.MeasureText(g, "Cổng Thông Tin\nBệnh Nhân", heroFont, new Size(contentW, 200), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, "Cổng Thông Tin\nBệnh Nhân", heroFont, titleBounds, Color.White, TextFormatFlags.WordBreak | TextFormatFlags.Left | TextFormatFlags.NoPadding);
        y += titleMeasured.Height + UiTheme.Scale(this, 16);

        using (var accentBrush = new SolidBrush(UiTheme.TealAccent))
        {
            g.FillRectangle(accentBrush, padX, y, UiTheme.Scale(this, 48), UiTheme.Scale(this, 4));
        }
        y += UiTheme.Scale(this, 20);

        using var taglineFont = new Font("Segoe UI", 10f, FontStyle.Regular, GraphicsUnit.Point);
        string tagline = "Tra cứu thông tin khám chữa bệnh, quản lý lịch hẹn và bảo vệ hồ sơ y tế cá nhân trên một nền tảng thống nhất.";
        Size taglineSize = TextRenderer.MeasureText(g, tagline, taglineFont, new Size(contentW, 120), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(
            g,
            tagline,
            taglineFont,
            new Rectangle(padX, y, contentW, taglineSize.Height + 6),
            Color.FromArgb(0xCB, 0xD5, 0xE1),
            TextFormatFlags.WordBreak | TextFormatFlags.Left | TextFormatFlags.NoPadding);

        y += taglineSize.Height + UiTheme.Scale(this, 36);

        // Three clinical portal feature items with vector icons.
        (HospitalIconKind Icon, string Title, string Desc)[] features =
        [
            (HospitalIconKind.FileLog, "Tra cứu hồ sơ khám chữa bệnh", "Xem kết quả xét nghiệm, đơn thuốc và lịch sử điều trị."),
            (HospitalIconKind.Dashboard, "Theo dõi lịch tái khám", "Chủ động xem lịch hẹn bác sĩ và nhận nhắc lịch kịp thời."),
            (HospitalIconKind.ShieldCheck, "Bảo mật dữ liệu y tế chuẩn bệnh viện", "Kiểm soát quyền truy cập và bảo vệ thông tin cá nhân.")
        ];

        int iconBox = UiTheme.Scale(this, 38);
        int textOffset = iconBox + UiTheme.Scale(this, 14);
        using var featTitleFont = new Font("Segoe UI", 9.75f, FontStyle.Bold, GraphicsUnit.Point);
        using var featDescFont = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);

        int footerReserve = UiTheme.Scale(this, 108);
        foreach (var feat in features)
        {
            if (y + UiTheme.Scale(this, 48) > h - footerReserve)
            {
                break;
            }

            var boxRect = new RectangleF(padX, y + UiTheme.Scale(this, 2), iconBox, iconBox);
            using (var boxPath = UiTheme.CreateRoundedRectPath(boxRect, UiTheme.ScaleF(this, 8f)))
            using (var boxFill = new SolidBrush(UiTheme.SidebarHover))
            {
                g.FillPath(boxFill, boxPath);
            }

            float iPad = UiTheme.ScaleF(this, 9f);
            HospitalIcons.Draw(
                g,
                feat.Icon,
                new RectangleF(boxRect.X + iPad, boxRect.Y + iPad, boxRect.Width - iPad * 2f, boxRect.Height - iPad * 2f),
                Color.FromArgb(0x93, 0xC5, 0xFD),
                1.6f);

            int textW = Math.Max(100, contentW - textOffset);
            TextRenderer.DrawText(
                g,
                feat.Title,
                featTitleFont,
                new Rectangle(padX + textOffset, y, textW, UiTheme.Scale(this, 22)),
                Color.White,
                TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);

            Size descSize = TextRenderer.MeasureText(g, feat.Desc, featDescFont, new Size(textW, 64), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(
                g,
                feat.Desc,
                featDescFont,
                new Rectangle(padX + textOffset, y + UiTheme.Scale(this, 22), textW, descSize.Height + 4),
                Color.FromArgb(0x94, 0xA3, 0xB8),
                TextFormatFlags.WordBreak | TextFormatFlags.Left | TextFormatFlags.NoPadding);

            y += Math.Max(iconBox, UiTheme.Scale(this, 22) + descSize.Height) + UiTheme.Scale(this, 22);
        }

        // Bottom hotline support footer.
        int footerY = h - UiTheme.Scale(this, 88);
        using (var sepPen = new Pen(UiTheme.SidebarActiveBg, 1f))
        {
            g.DrawLine(sepPen, padX, footerY, w - padX, footerY);
        }

        int phoneY = footerY + UiTheme.Scale(this, 18);
        int phoneIconSize = UiTheme.Scale(this, 18);
        HospitalIcons.Draw(
            g,
            HospitalIconKind.Phone,
            new RectangleF(padX, phoneY + UiTheme.ScaleF(this, 2f), phoneIconSize, phoneIconSize),
            Color.FromArgb(0x5E, 0xEA, 0xD4),
            1.6f);

        using var hotlineFont = new Font("Segoe UI", 9.5f, FontStyle.Bold, GraphicsUnit.Point);
        TextRenderer.DrawText(
            g,
            "Hotline hỗ trợ bệnh nhân: 1900 1234 (24/7)",
            hotlineFont,
            new Rectangle(padX + phoneIconSize + UiTheme.Scale(this, 10), phoneY, contentW - phoneIconSize - 10, UiTheme.Scale(this, 22)),
            Color.White,
            TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);

        using var mailFont = new Font("Segoe UI", 8.75f, FontStyle.Regular, GraphicsUnit.Point);
        TextRenderer.DrawText(
            g,
            "Email: hotro@benhvien.vn  •  Bảo mật thông tin y tế",
            mailFont,
            new Rectangle(padX + phoneIconSize + UiTheme.Scale(this, 10), phoneY + UiTheme.Scale(this, 22), contentW - phoneIconSize - 10, UiTheme.Scale(this, 20)),
            Color.FromArgb(0x94, 0xA3, 0xB8),
            TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
    }

    private void OnNarrowHeaderPaint(object? sender, PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        int emblemSize = UiTheme.Scale(this, 34);
        int y = (narrowHeaderPanel.Height - emblemSize) / 2;
        var rect = new RectangleF(0, y, emblemSize, emblemSize);
        using (var path = UiTheme.CreateRoundedRectPath(rect, UiTheme.ScaleF(this, 8f)))
        using (var fill = new SolidBrush(UiTheme.SidebarBg))
        {
            g.FillPath(fill, path);
        }

        float inset = UiTheme.ScaleF(this, 8f);
        HospitalIcons.Draw(
            g,
            HospitalIconKind.HospitalCross,
            new RectangleF(rect.X + inset, rect.Y + inset, rect.Width - inset * 2f, rect.Height - inset * 2f),
            Color.White,
            1.7f);

        using var titleFont = new Font("Segoe UI", 12f, FontStyle.Bold, GraphicsUnit.Point);
        TextRenderer.DrawText(
            g,
            "Cổng Thông Tin Bệnh Nhân",
            titleFont,
            new Rectangle(emblemSize + UiTheme.Scale(this, 12), 0, narrowHeaderPanel.Width - emblemSize - 12, narrowHeaderPanel.Height),
            UiTheme.SidebarBg,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
    }

    private sealed class DoubleBufferedPanel : Panel
    {
        public DoubleBufferedPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);
        }
    }
}
