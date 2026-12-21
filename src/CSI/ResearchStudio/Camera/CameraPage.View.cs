using System.Globalization;

namespace Csi.Research.Studio;

public sealed partial class CameraPage
{
    private readonly TableLayoutPanel body = new()
    {
        Name = "body", ColumnCount = 1, Dock = DockStyle.Top, AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(4)
    };
    private readonly BadgeLabel backendBadge = new();
    private readonly Label message = Readout("status");
    private readonly CheckBox consent = new() { Name = "consent", AutoSize = true };
    private readonly Button start = Command("start"), emergency = Command("emergency");
    private readonly CheckBox guide = new() { Name = "guide", AutoSize = true };
    private readonly ComboBox cameraCombo = new StudioComboBox()
    {
        Name = "cameraCombo", DropDownStyle = ComboBoxStyle.DropDownList,
        FlatStyle = FlatStyle.Flat, TabStop = true
    };
    private readonly PreviewBox previewBox = new() { Name = "preview", Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
    private readonly Label calibSection = Section();
    private readonly Label calibMessage = Readout("calibrationStatus");
    private readonly Label help = Readout("help");

    // Measurement rows: every value comes from the adapter's PreviewStatus.
    private readonly Measurement cameraRow = new();
    private readonly Measurement statusRow = new();
    private readonly Measurement fpsRow = new();
    private readonly Measurement rateRow = new();
    private readonly Measurement sequenceRow = new();
    private readonly Measurement elapsedRow = new();
    private readonly Measurement droppedRow = new();

    // Calibration feedback rows, visible only when the adapter supplies feedback.
    private readonly Measurement phaseRow = new();
    private readonly Measurement cueRow = new();
    private readonly Measurement cameraReadyRow = new();
    private readonly Measurement radioReadyRow = new();
    private readonly Measurement differenceRow = new();
    private readonly Measurement qualityRow = new();

    private StudioPalette palette = StudioPalette.Dark;
    private CalibrationStatus? lastCalibration;
    private PreviewStatus? lastMeasurement;

    private CultureInfo Culture => StudioText.Culture(settings.Language);
    private string Na => T("na");

    private static Label Readout(string name) => new()
    {
        Name = name, AutoSize = true, Dock = DockStyle.Fill, UseMnemonic = false,
        Padding = new Padding(6), Margin = new Padding(3)
    };

    private static Label Section() => new()
    {
        AutoSize = true, Dock = DockStyle.Fill, UseMnemonic = false, Font = new Font("Segoe UI", 11f, FontStyle.Bold),
        Padding = new Padding(6, 10, 6, 4), Margin = new Padding(3)
    };

    private static Button Command(string name) => new()
    {
        Name = name, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Padding = new Padding(8, 2, 8, 2), FlatStyle = FlatStyle.Flat, TabStop = true
    };

    private void InitializeLayout()
    {
        AutoScroll = true;
        Name = "cameraPage";
        void MeasureContent(object? sender, EventArgs e)
        {
            int required = help.Bottom + help.Margin.Bottom + body.Padding.Bottom;
            if (required > 0 && AutoScrollMinSize.Height != required)
                AutoScrollMinSize = new Size(0, required);
        }
        help.LocationChanged += MeasureContent;
        help.SizeChanged += MeasureContent;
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
        emergency.Font = new Font(Font, FontStyle.Bold);
        Toolbar(backendBadge);
        Row(message);
        Row(consent);
        Row(cameraCombo);
        Toolbar(start, emergency);
        Row(guide);
        Row(previewBox);
        Row(cameraRow);
        Row(statusRow);
        Row(fpsRow);
        Row(rateRow);
        Row(sequenceRow);
        Row(elapsedRow);
        Row(droppedRow);
        Row(calibSection);
        Row(calibMessage);
        Row(phaseRow);
        Row(cueRow);
        Row(cameraReadyRow);
        Row(radioReadyRow);
        Row(differenceRow);
        Row(qualityRow);
        Row(help);
        Controls.Add(body);
        foreach (Control target in new Control[] { consent, cameraCombo, start, emergency, guide, previewBox })
            target.Enter += (_, _) => ScrollControlIntoView(target);
        // Long localized labels wrap instead of stretching the narrow layouts.
        void Wrap()
        {
            int width = Math.Max(1, body.ClientSize.Width - body.Padding.Horizontal);
            foreach (var label in new Control[] { message, consent, guide, calibMessage, help })
                label.MaximumSize = new Size(Math.Max(1, width - label.Margin.Horizontal), 0);
            foreach (var box in new[] { consent, guide })
            {
                int available = Math.Max(32, width - box.Margin.Horizontal);
                var text = TextRenderer.MeasureText(box.Text, box.Font, new Size(available - 24, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                box.AutoSize = false;
                box.Size = new Size(available, Math.Max(24, text.Height + 6));
            }
            foreach (var row in Rows()) row.MaximumSize = new Size(Math.Max(1, width - row.Margin.Horizontal), 0);
            cameraCombo.Width = Math.Max(120, Math.Min(240, width - cameraCombo.Margin.Horizontal));
        }
        consent.TextChanged += (_, _) => Wrap();
        guide.TextChanged += (_, _) => Wrap();
        // A height change during auto-sizing cannot change wrapping. Batch the
        // width-dependent work so each row does not relayout the whole page.
        int fittedWidth = -1;
        void FitBody()
        {
            int width = body.ClientSize.Width;
            if (width == fittedWidth) return;
            fittedWidth = width;
            body.SuspendLayout();
            try
            {
                Wrap();
                FitPreview();
            }
            finally { body.ResumeLayout(true); }
        }
        body.ClientSizeChanged += (_, _) => FitBody();
        FitBody();
    }

    // Smallest usable 16:9 viewport that still grows with the page width.
    private void FitPreview()
    {
        int width = Math.Max(previewBox.MinimumSize.Width, body.ClientSize.Width - body.Padding.Horizontal);
        previewBox.Width = Math.Min(PreviewSession.Width, Math.Max(160, width - previewBox.Margin.Horizontal));
        previewBox.Height = Math.Clamp(width * PreviewSession.Height / PreviewSession.Width,
            previewBox.MinimumSize.Height, PreviewSession.Height);
    }

    internal string? SelectedCameraId
    {
        get
        {
            if (adapter is not { } current || current.Cameras.Count == 0) return null;
            if (current.Cameras.Count == 1) return current.Cameras[0].Id;
            int index = cameraCombo.SelectedIndex;
            return (uint)index < (uint)current.Cameras.Count ? current.Cameras[index].Id : null;
        }
    }

    public void ApplySettings(StudioSettings value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!Enum.IsDefined(value.Theme) || !Enum.IsDefined(value.Language))
            throw new ArgumentException("Settings values must be defined enum members.", nameof(value));
        settings = value;
        palette = StudioPalette.For(value.Theme);
        ApplyPaletteCore(palette);
        ApplyLanguage();
        RefreshState();
    }

    private void ApplyPaletteCore(StudioPalette next)
    {
        palette = next;
        BackColor = next.Background;
        body.BackColor = next.Background;
        message.BackColor = next.Surface;
        calibSection.ForeColor = next.Accent;
        calibMessage.BackColor = next.Surface;
        calibMessage.ForeColor = next.TextMuted;
        help.BackColor = next.Surface;
        help.ForeColor = next.TextMuted;
        consent.ForeColor = next.Text;
        consent.BackColor = next.Background;
        guide.ForeColor = next.Text;
        guide.BackColor = next.Background;
        backendBadge.ApplyPalette(next);
        previewBox.ApplyPalette(next);
        start.BackColor = next.ButtonBack;
        start.ForeColor = next.ButtonFore;
        start.FlatAppearance.BorderColor = next.ButtonBorder;
        start.FlatAppearance.MouseOverBackColor = next.SurfaceAlt;
        // The emergency stop stays visually distinct in both themes.
        emergency.BackColor = next.Surface;
        emergency.ForeColor = next.ToneError;
        emergency.FlatAppearance.BorderColor = next.ToneError;
        emergency.FlatAppearance.MouseOverBackColor = next.SurfaceAlt;
        foreach (var row in Rows()) row.ApplyPalette(next);
    }

    private void ApplyLanguage()
    {
        AccessibleName = T("page");
        consent.AccessibleName = consent.Text = T("consent");
        start.AccessibleName = start.Text = T("start");
        emergency.AccessibleName = T("emergency");
        emergency.Text = T("emergency");
        emergency.AccessibleDescription = T("emergencyHelp");
        guide.AccessibleName = guide.Text = T("guide");
        cameraCombo.AccessibleName = T("camera");
        previewBox.AccessibleName = T("page");
        previewBox.SetCaption(T("noSignal"));
        message.AccessibleName = T("status");
        cameraRow.SetCaption(T("camera"));
        statusRow.SetCaption(T("status"));
        fpsRow.SetCaption(T("fps"));
        rateRow.SetCaption(T("rate"));
        sequenceRow.SetCaption(T("sequence"));
        elapsedRow.SetCaption(T("elapsed"));
        droppedRow.SetCaption(T("dropped"));
        calibSection.Text = T("calibration");
        calibMessage.AccessibleName = calibMessage.Text = T("noCalibration");
        phaseRow.SetCaption(T("phase"));
        cueRow.SetCaption(T("cue"));
        cameraReadyRow.SetCaption(T("cameraReady"));
        radioReadyRow.SetCaption(T("radioReady"));
        differenceRow.SetCaption(T("difference"));
        qualityRow.SetCaption(T("quality"));
        help.AccessibleName = help.Text = T("help");
        RefreshCameraSelection();
        ApplyCalibration(lastCalibration);
        if (lastMeasurement is { } latest) ApplyMeasurements(latest);
        else ResetMeasurements();
    }

    private void UpdateCommands()
    {
        bool available = adapter is { Cameras.Count: > 0 };
        bool idle = run == null && !pending && StopConfirmed;
        consent.Enabled = active && available && (idle || run != null);
        start.Enabled = CanStart;
        emergency.Enabled = active && run != null;
        guide.Enabled = active;
        cameraCombo.Enabled = active && available && idle;
    }

    private void RefreshState()
    {
        UpdateCommands();
        string shown = !stopping.IsCompleted ? "stopping" : !StopConfirmed ? "stopfailed" : status;
        var tone = shown switch
        {
            "starting" or "running" => StudioTone.Live,
            "busy" or "stalled" or "denied" => StudioTone.Warning,
            "failed" or "unavailable" or "stopfailed" => StudioTone.Error,
            _ => StudioTone.Neutral,
        };
        message.ForeColor = palette.ForTone(tone);
        // Without an adapter there is no live research session behind the page.
        message.Text = shown == "idle" && adapter is null ? T("offline") : T(shown);
        message.AccessibleName = message.Text;
    }

    private void RefreshCameraChoices()
    {
        cameraCombo.BeginUpdate();
        try
        {
            cameraCombo.Items.Clear();
            if (adapter is { } current)
                foreach (var choice in current.Cameras)
                    cameraCombo.Items.Add(choice.Label);
            if (cameraCombo.Items.Count > 0) cameraCombo.SelectedIndex = 0;
        }
        finally { cameraCombo.EndUpdate(); }
        // Selection appears only where the adapter supports a real choice.
        cameraCombo.Visible = adapter is { Cameras.Count: > 1 };
        RefreshCameraSelection();
    }

    private void RefreshCameraSelection()
    {
        if (adapter is not { } current || SelectedCameraId is not { } id)
        {
            cameraRow.SetValue(Na);
            return;
        }
        var choice = current.Cameras.FirstOrDefault(c => c.Id == id);
        cameraRow.SetValue(choice.Label);
    }

    private void ApplyMeasurements(PreviewStatus snapshot)
    {
        lastMeasurement = snapshot;
        statusRow.SetValue(StateText(snapshot.State), StateTone(snapshot.State));
        switch (snapshot.Backend)
        {
            case "cuda":
                backendBadge.SetTone(StudioTone.Live);
                backendBadge.AccessibleName = backendBadge.Text = T("gpu");
                break;
            case "cpu":
                backendBadge.SetTone(StudioTone.Neutral);
                backendBadge.AccessibleName = backendBadge.Text = T("cpu");
                break;
            default:
                backendBadge.SetTone(StudioTone.Warning);
                backendBadge.AccessibleName = backendBadge.Text = Na;
                break;
        }
        fpsRow.SetValue(snapshot.PreviewFps > 0
            ? snapshot.PreviewFps.ToString("0.0", Culture) + " fps" : Na);
        rateRow.SetValue(snapshot.ScoreHz > 0
            ? snapshot.ScoreHz.ToString("0.0", Culture) + " Hz" : Na);
        sequenceRow.SetValue(snapshot.Sequence > 0
            ? snapshot.Sequence.ToString("N0", Culture) : Na);
        elapsedRow.SetValue(snapshot.ElapsedUs >= 0
            ? (snapshot.ElapsedUs / 1_000_000d).ToString("0.000", Culture) + " s" : Na);
        droppedRow.SetValue(snapshot.Dropped.ToString("N0", Culture),
            snapshot.Dropped > 0 ? StudioTone.Warning : StudioTone.Neutral);
    }

    private void ResetMeasurements()
    {
        lastMeasurement = null;
        statusRow.SetValue(Na);
        backendBadge.SetTone(StudioTone.Warning);
        backendBadge.AccessibleName = backendBadge.Text = Na;
        foreach (var row in new[] { fpsRow, rateRow, sequenceRow, elapsedRow })
            row.SetValue(Na);
        droppedRow.SetValue(Na);
    }

    private void ApplyCalibration(CalibrationStatus? value)
    {
        lastCalibration = value;
        bool present = value != null;
        calibMessage.Visible = !present;
        foreach (var row in new[] { phaseRow, cueRow, cameraReadyRow, radioReadyRow, differenceRow, qualityRow })
            row.Visible = present;
        if (value is not { } feedback) return;
        phaseRow.SetValue(T("phase." + feedback.Phase));
        cueRow.SetValue(feedback.Cue switch
        {
            null => Na,
            "empty" => T("cue.empty"),
            "standing" or "sitting" or "walking" => T(feedback.Cue),
            _ => feedback.Cue,
        });
        cameraReadyRow.SetValue(feedback.CameraReady ? T("yes") : T("no"),
            feedback.CameraReady ? StudioTone.Live : StudioTone.Warning);
        radioReadyRow.SetValue(feedback.RadioReady ? T("yes") : T("no"),
            feedback.RadioReady ? StudioTone.Live : StudioTone.Warning);
        differenceRow.SetValue(feedback.Difference.HasValue
            ? feedback.Difference.Value.ToString("0.###", Culture) : Na);
        qualityRow.SetValue(feedback.Quality.HasValue
            ? feedback.Quality.Value.ToString("0.###", Culture) : Na);
    }

    // A single wrapping label keeps the value reachable even with the rail expanded.
    private sealed class Measurement : Label
    {
        private string caption = string.Empty;
        private StudioPalette palette = StudioPalette.Dark;
        private StudioTone tone;
        public string ValueText { get; private set; } = string.Empty;

        public Measurement()
        {
            AutoSize = true;
            UseMnemonic = false;
            Padding = new Padding(4);
        }

        internal void ApplyPalette(StudioPalette next)
        {
            palette = next;
            ForeColor = palette.ForTone(tone);
        }

        internal void SetCaption(string text)
        {
            caption = text;
            SetValue(ValueText, tone);
        }

        internal void SetValue(string text, StudioTone next = StudioTone.Neutral)
        {
            ValueText = text;
            tone = next;
            ForeColor = palette.ForTone(tone);
            AccessibleName = Text = $"{caption}: {text}";
        }
    }

    private IEnumerable<Measurement> Rows()
    {
        yield return cameraRow; yield return statusRow; yield return fpsRow; yield return rateRow;
        yield return sequenceRow; yield return elapsedRow; yield return droppedRow;
        yield return phaseRow; yield return cueRow; yield return cameraReadyRow;
        yield return radioReadyRow; yield return differenceRow; yield return qualityRow;
    }

    private string StateText(string state) => state switch
    {
        "off" => T("state.off"),
        "starting" => T("state.starting"),
        "running" => T("state.running"),
        "denied" => T("state.denied"),
        "unavailable" => T("state.unavailable"),
        "stalled" => T("state.stalled"),
        _ => Na,
    };

    private StudioTone StateTone(string state) => state switch
    {
        "running" => StudioTone.Live,
        "starting" => StudioTone.Neutral,
        "denied" or "unavailable" => StudioTone.Error,
        "stalled" => StudioTone.Warning,
        _ => StudioTone.Neutral,
    };

    // ---- Test hooks --------------------------------------------------------

    internal Control Body => body;
    internal Control Preview => previewBox;
    internal CheckBox Consent => consent;
    internal Button Start => start;
    internal Button Emergency => emergency;
    internal CheckBox Guide => guide;
    internal ComboBox CameraCombo => cameraCombo;
    internal bool PreviewHasImage => previewBox.HasImage;
    internal Color RenderedPixel(int x, int y) => previewBox.RenderedPixel(x, y);
    internal bool FrameBufferIsClear
    {
        get
        {
            foreach (var value in frame)
                if (value != 0) return false;
            return true;
        }
    }
    internal string MessageText => message.Text;
    internal string CameraRowText => cameraRow.ValueText;
    internal string StatusRowText => statusRow.ValueText;
    internal string BackendBadgeText => backendBadge.Text;
    internal string FpsText => fpsRow.ValueText;
    internal string RateText => rateRow.ValueText;
    internal string SequenceText => sequenceRow.ValueText;
    internal string ElapsedText => elapsedRow.ValueText;
    internal string DroppedText => droppedRow.ValueText;
    internal string CalibPhaseText => phaseRow.ValueText;
    internal string CalibCueText => cueRow.ValueText;
    internal string CalibCameraReadyText => cameraReadyRow.ValueText;
    internal string CalibRadioReadyText => radioReadyRow.ValueText;
    internal string CalibDifferenceText => differenceRow.ValueText;
    internal string CalibQualityText => qualityRow.ValueText;
    internal bool CalibrationRowsVisible => phaseRow.Visible;
    internal bool CalibMessageVisible => calibMessage.Visible;
    internal bool EscapeStopsPreview() => TryHandleEscape();
    internal bool IsActive => active;
    internal bool HasRun => run != null;
    internal ICameraPreviewAdapter? Adapter => adapter;

    private string T(string key)
    {
        var (en, vi) = key switch
        {
            "page" => ("Camera monitor", "Giám sát camera"),
            "status" => ("Camera status", "Trạng thái camera"),
            "consent" => ("I consent to live camera preview", "Tôi đồng ý xem trước camera trực tiếp"),
            "start" => ("Start preview", "Bắt đầu xem trước"),
            "emergency" => ("EMERGENCY STOP", "DỪNG KHẨN CẤP"),
            "emergencyHelp" => ("Immediately stops the live camera preview. Escape also stops it.",
                "Dừng ngay phiên xem trước camera. Phím Escape cũng dừng được."),
            "guide" => ("Framing guide (rule of thirds)", "Lưới khung hình (chia ba phần)"),
            "camera" => ("Camera", "Camera"),
            "backend" => ("Processing backend", "Bộ xử lý"),
            "fps" => ("Incoming preview rate", "Tốc độ khung hình nhận được"),
            "rate" => ("Scoring rate", "Tốc độ chấm điểm"),
            "sequence" => ("Frames captured", "Khung đã thu"),
            "elapsed" => ("Session time", "Thời gian phiên"),
            "dropped" => ("Dropped frames", "Khung bị rơi"),
            "calibration" => ("Calibration feedback", "Phản hồi hiệu chuẩn"),
            "phase" => ("Phase", "Giai đoạn"),
            "cue" => ("Cue", "Mệnh lệnh"),
            "cameraReady" => ("Camera ready", "Camera sẵn sàng"),
            "radioReady" => ("Radio ready", "Radio sẵn sàng"),
            "difference" => ("Reference difference", "Chênh lệch tham chiếu"),
            "quality" => ("Window quality", "Chất lượng cửa sổ"),
            "noCalibration" => ("No calibration feedback available", "Không có phản hồi hiệu chuẩn"),
            "noSignal" => ("No live frame", "Không có khung hình"),
            "help" => ("Escape stops the preview immediately.", "Phím Escape dừng xem trước ngay lập tức."),
            "yes" => ("Yes", "Có"),
            "no" => ("No", "Không"),
            "gpu" => ("GPU", "GPU"),
            "cpu" => ("CPU", "CPU"),
            "na" => ("n/a", "N/A"),
            "idle" => ("Preview off. Consent to start the live camera.",
                "Xem trước đang tắt. Hãy đồng ý để bắt đầu camera trực tiếp."),
            "starting" => ("Requesting live camera preview…", "Đang yêu cầu xem trước camera trực tiếp…"),
            "running" => ("Live preview running", "Đang chạy xem trước trực tiếp"),
            "stopped" => ("Preview stopped. Consent again to restart.",
                "Đã dừng xem trước. Đồng ý lại để khởi động lại."),
            "cancelled" => ("Start cancelled", "Đã hủy khởi động"),
            "denied" => ("The bridge denied this start (consent or mode).",
                "Cầu nối từ chối lần bắt đầu này (đồng ý hoặc chế độ)."),
            "busy" => ("Camera busy — calibration or another preview is using it.",
                "Camera đang bận — hiệu chuẩn hoặc phiên xem trước khác đang dùng."),
            "failed" => ("Camera preview failed.", "Xem trước camera thất bại."),
            "unavailable" => ("Camera unavailable.", "Camera không khả dụng."),
            "stalled" => ("Preview stalled — frames stopped arriving.",
                "Xem trước đình trệ — khung hình ngừng đến."),
            "offline" => ("Camera preview needs a live research session.",
                "Xem trước camera cần phiên nghiên cứu trực tiếp."),
            "stopping" => ("Stopping preview…", "Đang dừng xem trước…"),
            "stopfailed" => ("Stop failed — the preview may still be active.",
                "Dừng thất bại — xem trước có thể vẫn đang chạy."),
            "state.off" => ("Off", "Tắt"),
            "state.starting" => ("Starting…", "Đang khởi động…"),
            "state.running" => ("Running", "Đang chạy"),
            "state.denied" => ("Consent denied", "Bị từ chối đồng ý"),
            "state.unavailable" => ("Unavailable", "Không khả dụng"),
            "state.stalled" => ("Stalled — no frames", "Đình trệ — không có khung hình"),
            "phase.starting" => ("Starting", "Đang khởi động"),
            "phase.readiness" => ("Readiness", "Sẵn sàng"),
            "phase.countdown" => ("Countdown", "Đếm ngược"),
            "phase.reference" => ("Reference", "Tham chiếu"),
            "phase.trial" => ("Trial", "Thử nghiệm"),
            "phase.finishing" => ("Finishing", "Đang kết thúc"),
            "phase.review" => ("Review", "Duyệt"),
            "phase.approved" => ("Approved", "Đã duyệt"),
            "cue.empty" => ("None", "Không có"),
            "standing" => ("Standing", "Đứng"),
            "sitting" => ("Sitting", "Ngồi"),
            "walking" => ("Walking", "Đi bộ"),
            _ => throw new ArgumentOutOfRangeException(nameof(key)),
        };
        return settings.Language == StudioLanguage.Vietnamese ? vi : en;
    }
}
