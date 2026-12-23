using System.Globalization;
using Csi.Research.Studio.Charts;

namespace Csi.Research.Studio;

public sealed partial class ReplayPage
{
    private readonly Label scope = Readout("scope");
    private readonly Label message = Readout("status");
    private readonly Label position = Readout("position");
    private readonly Label predictions = new PredictionLabel();
    private readonly CheckBox consent = new() { Name = "consent", AutoSize = true };
    private readonly Button open = Command("open"), close = Command("close"), play = Command("play"),
        rewind = Command("rewind"), previous = Command("previous"), next = Command("next");
    private readonly TrackBar scrub = new()
    {
        Name = "timeline", Margin = new Padding(3, 8, 3, 8), TickStyle = TickStyle.None, Dock = DockStyle.Fill, LargeChange = 10
    };
    private readonly SignalChart chart = new() { Name = "chart" };
    private readonly Panel chartViewport = new() { Dock = DockStyle.Fill, AutoScroll = true };
    private StudioSettings settings = new();
    private CultureInfo Culture => CultureInfo.GetCultureInfo(
        settings.Language == StudioLanguage.Vietnamese ? "vi-VN" : "en-US");

    private static Label Readout(string name) => new()
    {
        Name = name, AutoSize = true, Dock = DockStyle.Fill, UseMnemonic = false,
        Padding = new Padding(6), Margin = new Padding(3)
    };

    private static Button Command(string name) => new()
    {
        Name = name, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Padding = new Padding(6, 2, 6, 2), FlatStyle = FlatStyle.Flat
    };

    private void InitializeLayout()
    {
        AutoScroll = true;
        var body = new TableLayoutPanel
        {
            ColumnCount = 1, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(8)
        };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        void Row(Control item)
        {
            item.TabIndex = body.RowCount;
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            body.Controls.Add(item, 0, body.RowCount++);
        }
        void Toolbar(params Control[] items)
        {
            var bar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Margin = Padding.Empty };
            for (int i = 0; i < items.Length; ++i) items[i].TabIndex = i;
            bar.Controls.AddRange(items);
            Row(bar);
        }
        Row(scope);
        Toolbar(consent, open, close);
        Row(message);
        Toolbar(rewind, previous, play, next);
        Row(scrub);
        Row(position);
        Row(predictions);
        chartViewport.Controls.Add(chart);
        Row(chartViewport);
        Controls.Add(body);
        foreach (Control target in new Control[] { consent, open, close, rewind, previous, play, next, scrub, predictions })
            target.Enter += (_, _) => ScrollControlIntoView(target);
        // The chart is a nested focus container. Bring its toolbar buttons into
        // both viewports as the user tabs across a horizontally scrolled plot.
        foreach (Control toolbar in chart.Controls)
        foreach (Control target in toolbar.Controls)
            target.Enter += (_, _) =>
            {
                chartViewport.ScrollControlIntoView(target);
                ScrollControlIntoView(target);
            };
        void WrapConsent()
        {
            int width = Math.Max(32, body.ClientSize.Width - body.Padding.Horizontal - consent.Margin.Horizontal);
            var text = TextRenderer.MeasureText(consent.Text, consent.Font, new Size(width - 24, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            consent.MaximumSize = new Size(width, 0);
            consent.MinimumSize = new Size(0, Math.Max(24, text.Height + 6));
        }
        consent.TextChanged += (_, _) => WrapConsent();
        body.ClientSizeChanged += (_, _) => WrapConsent();
        WrapConsent();

        // Only the plot needs a minimum width for its axes and legend. Let the
        // transport, timeline and readouts use the full available client width.
        void FitChart()
        {
            chart.Height = Math.Max(LogicalToDeviceUnits(550), Font.Height * 33);
            chartViewport.Height = chart.Height + SystemInformation.HorizontalScrollBarHeight;
            chart.Width = Math.Max(LogicalToDeviceUnits(400), chartViewport.ClientSize.Width);
        }
        chartViewport.ClientSizeChanged += (_, _) => FitChart();
        FontChanged += (_, _) => FitChart();
        FitChart();
    }

    public void ApplySettings(StudioSettings value)
    {
        settings = value;
        var palette = StudioPalette.For(value.Theme);
        BackColor = palette.Background;
        ForeColor = palette.Text;
        foreach (var label in new[] { scope, message, position, predictions })
            label.BackColor = palette.Surface;
        foreach (var button in new[] { open, close, rewind, previous, play, next })
        {
            button.BackColor = palette.ButtonBack;
            button.ForeColor = palette.ButtonFore;
            button.FlatAppearance.BorderColor = palette.ButtonBorder;
            button.FlatAppearance.MouseOverBackColor = palette.SurfaceAlt;
            button.AccessibleName = button.Text = T(button.Name);
        }
        consent.AccessibleName = consent.Text = T("consent");
        scrub.AccessibleName = T("timeline");
        scrub.AccessibleDescription = T("help");
        chart.ApplySettings(settings);
        if (active) CheckAccess();
        RefreshState();
    }

    private void UpdateCommands()
    {
        bool available = Current();
        consent.Enabled = available && (!pending || lifetime != null);
        open.Enabled = available && !pending && lifetime == null && consent.Checked;
        close.Enabled = lifetime != null;
        scrub.Enabled = play.Enabled = available && timeline != null;
        previous.Enabled = rewind.Enabled = scrub.Enabled && scrub.Value > 0;
        next.Enabled = scrub.Enabled && scrub.Value < scrub.Maximum;
    }

    private void RefreshState()
    {
        UpdateCommands();
        play.AccessibleName = play.Text = T(clock.IsRunning ? "pause" : "play");
        var palette = StudioPalette.For(settings.Theme);
        bool available = Current();
        scope.Text = available && access != null
            ? $"{T("mode")}   ·   {T(access.Split)}   ·   ID {access.Selection.Id[..12]}…   ·   {T("version")} {access.Selection.Version[..12]}…"
            : T("offline");
        message.ForeColor = status is "ready" or "playing" or "paused" or "ended"
            ? palette.ToneLive : palette.ToneWarning;
        message.Text = T(status);
        position.Visible = predictions.Visible = chartViewport.Visible = available && timeline != null;
        if (!available || timeline == null)
        {
            position.Text = predictions.Text = "";
            return;
        }
        int i = timeline.Find(scrub.Value);
        var point = i < 0 ? null : timeline.Points[i];
        string stamp = $"{scrub.Value.ToString("N0", Culture)} / {timeline.LastSecond.ToString("N0", Culture)} s";
        string truth = point == null ? T("gap") : !point.Measured ? T("missing") :
            $"{T("actual")}  {T(point.Actual ?? "unlabelled")}";
        if (i > 0 && (point!.Second - timeline.Points[i - 1].Second > 1 ||
            point.Sequence - timeline.Points[i - 1].Sequence > 1)) truth += $"   ·   {T("break")}";
        position.Text = $"{stamp}   ·   {truth}";
        var lines = new List<string> { T("history") };
        foreach (var track in timeline.Tracks.OrderBy(t => t.Model, StringComparer.Ordinal))
        {
            string pair = i < 0 ? T("gap") :
                $"{T(track.History[i].State)} / {T(track.History[i].Actual ?? "none")}";
            lines.Add($"{track.Model.ToUpperInvariant()} {track.Version}   ·   {T(track.Task)}   ·   {pair}   ·   " +
                $"{T("abstained")} {track.Abstained.ToString(Culture)}/{track.Eligible.ToString(Culture)}");
        }
        if (!timeline.Tracks.Any(t => t.Model == "v1")) lines.Add(T("noV1"));
        if (!timeline.Tracks.Any(t => t.Model == "v2")) lines.Add(T("noV2"));
        else if (!timeline.Tracks.Any(t => t.Task == "posture")) lines.Add(T("disabled"));
        predictions.Text = string.Join(Environment.NewLine, lines);
    }

    // Long translated histories can occupy more than one viewport. Keep a tab
    // stop here so keyboard users can read the entire comparison before the plot.
    private sealed class PredictionLabel : Label
    {
        public PredictionLabel()
        {
            Name = "predictions";
            AutoSize = true;
            Dock = DockStyle.Fill;
            Padding = new Padding(6);
            Margin = new Padding(3);
            UseMnemonic = false;
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Focused) ControlPaint.DrawFocusRectangle(e.Graphics, ClientRectangle, ForeColor, BackColor);
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData is not (Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown) ||
                Parent?.Parent is not ReplayPage page) return base.ProcessCmdKey(ref msg, keyData);
            int amount = keyData is Keys.Up or Keys.Down ? Font.Height : Math.Max(1, page.ClientSize.Height - Font.Height);
            if (keyData is Keys.Up or Keys.PageUp) amount = -amount;
            page.AutoScrollPosition = new Point(0, Math.Max(0, amount - page.AutoScrollPosition.Y));
            return true;
        }
    }

    private string T(string key)
    {
        var (en, vi) = key switch
        {
            "offline" => ("Select a reviewed session in Offline mode.", "Chọn phiên đã duyệt ở chế độ ngoại tuyến."),
            "mode" => ("Offline", "Ngoại tuyến"),
            "version" => ("Version", "Phiên bản"),
            "train" => ("Training", "Huấn luyện"),
            "validation" => ("Validation", "Xác thực"),
            "test" => ("Held-out test", "Kiểm thử độc lập"),
            "check-v2" => ("Fresh check V2", "Kiểm tra mới V2"),
            "consent" => ("I consent to replay this session", "Tôi đồng ý phát lại phiên này"),
            "open" => ("Open replay", "Mở bản phát lại"),
            "close" => ("Cancel / clear", "Hủy / xóa hiển thị"),
            "rewind" => ("Start over", "Về đầu"),
            "previous" => ("Previous window", "Khoảng trước"),
            "play" => ("Play", "Phát"),
            "pause" => ("Pause", "Tạm dừng"),
            "next" => ("Next window", "Khoảng sau"),
            "timeline" => ("Elapsed seconds", "Số giây đã qua"),
            "help" => ("Arrows seek by one second. Home and End jump to the limits.",
                "Phím mũi tên tua từng giây. Home và End chuyển đến đầu và cuối."),
            "idle" => ("No replay loaded", "Chưa tải phiên"),
            "loading" => ("Checking access and loading…", "Đang kiểm tra quyền và tải…"),
            "ready" => ("Ready", "Sẵn sàng"),
            "closed" => ("Replay cleared", "Đã xóa hiển thị"),
            "playing" => ("Playing at recorded speed", "Đang phát theo tốc độ ghi"),
            "paused" => ("Paused", "Đã tạm dừng"),
            "ended" => ("End of session", "Hết phiên"),
            "cancelled" => ("Load cancelled", "Đã hủy tải"),
            "revoked" => ("Access ended. Select the session again.", "Đã hết quyền. Chọn lại phiên."),
            "busy" => ("Study busy", "Nghiên cứu đang bận"),
            "invalid" => ("Invalid or mismatched replay", "Dữ liệu không hợp lệ hoặc không khớp"),
            "failed" => ("Replay unavailable", "Không thể phát lại"),
            "actual" => ("Reviewed action", "Hành động đã duyệt"),
            "unlabelled" => ("Unlabelled", "Chưa có nhãn"),
            "gap" => ("Gap · no recorded window", "Gián đoạn · không có khoảng ghi"),
            "missing" => ("Missing CSI", "Thiếu CSI"),
            "break" => ("Gap before window", "Gián đoạn trước khoảng này"),
            "history" => ("Saved predictions / ground truth   ·   Abstentions per eligible windows",
                "Dự đoán đã lưu / nhãn thực   ·   Số lần không kết luận trên các khoảng đủ điều kiện"),
            "abstained" => ("Abstained", "Không kết luận"),
            "noV1" => ("V1 activity history unavailable", "Không có lịch sử hoạt động V1"),
            "noV2" => ("V2 history unavailable", "Không có lịch sử V2"),
            "disabled" => ("V2 posture disabled", "Đã tắt tư thế V2"),
            "activity" => ("Activity", "Hoạt động"),
            "motion" => ("Motion", "Chuyển động"),
            "posture" => ("Posture", "Tư thế"),
            "standing" => ("Standing", "Đứng"),
            "sitting" => ("Sitting", "Ngồi"),
            "walking" => ("Walking", "Đi bộ"),
            "moving" => ("Moving", "Đang di chuyển"),
            "stationary" => ("Stationary", "Đứng yên"),
            "uncertain" => ("Uncertain", "Chưa chắc chắn"),
            "unavailable" => ("Unavailable", "Không khả dụng"),
            "none" => ("No eligible label", "Không có nhãn đủ điều kiện"),
            _ => throw new ArgumentOutOfRangeException(nameof(key))
        };
        return settings.Language == StudioLanguage.Vietnamese ? vi : en;
    }
}
