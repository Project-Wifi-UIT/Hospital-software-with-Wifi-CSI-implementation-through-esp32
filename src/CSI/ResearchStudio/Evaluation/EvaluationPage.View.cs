namespace Csi.Research.Studio;

public sealed partial class EvaluationPage
{
    private readonly Label message = new() { Name = "status", AutoSize = true, UseMnemonic = false };
    private readonly CheckBox consent = new() { Name = "consent", AutoSize = true };
    private readonly Button first = Command("v1"), second = Command("v2"), clear = Command("clear");
    private readonly ComboBox section = new StudioComboBox()
    {
        Name = "section", DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat
    };
    private readonly TextBox report = new()
    {
        Name = "report", ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical,
        WordWrap = true, BorderStyle = BorderStyle.FixedSingle, MaxLength = 0
    };
    private EvaluationReport copy = new(StudioLanguage.English);
    private readonly List<(TaskEvaluation? Row, bool History)> sections = [];
    private string T(string en, string vi) => copy.T(en, vi);

    private static Button Command(string name) => new()
    {
        Name = name, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        FlatStyle = FlatStyle.Flat, Padding = new Padding(4, 1, 4, 1)
    };

    private void InitializeView()
    {
        AutoScroll = true;
        var body = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1, Padding = new Padding(4)
        };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var commands = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty };
        commands.Controls.AddRange([first, second, clear]);
        foreach (var control in new Control[] { message, consent, commands, section, report })
        {
            control.Dock = DockStyle.Fill;
            control.TabIndex = body.RowCount;
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            body.Controls.Add(control, 0, body.RowCount++);
        }
        Controls.Add(body);
        foreach (var control in new Control[] { consent, first, second, clear, section, report })
            control.Enter += (_, _) => ScrollControlIntoView(control);

        void Fit()
        {
            int width = Math.Max(1, body.ClientSize.Width - body.Padding.Horizontal - consent.Margin.Horizontal);
            consent.MaximumSize = message.MaximumSize = new Size(width, 0);
            report.Height = Math.Max(Font.Height * 3 + 6, ClientSize.Height -
                Math.Min(ClientSize.Height / 3, LogicalToDeviceUnits(180)) - 14);
        }
        body.ClientSizeChanged += (_, _) => Fit();
        ClientSizeChanged += (_, _) => Fit();
        FontChanged += (_, _) => Fit();
        Fit();

        consent.CheckedChanged += (_, _) => UpdateCommands();
        first.Click += async (_, _) => await RunAsync("v1");
        second.Click += async (_, _) => await RunAsync("v2");
        clear.Click += (_, _) => Clear("cancelled");
        section.SelectedIndexChanged += (_, _) => ShowSection();
    }

    public void ApplySettings(StudioSettings settings)
    {
        copy = new(settings.Language);
        AccessibleName = T("Evaluation", "Đánh giá");
        var palette = StudioPalette.For(settings.Theme);
        BackColor = palette.Background;
        ForeColor = palette.Text;
        report.BackColor = section.BackColor = palette.Surface;
        report.ForeColor = section.ForeColor = palette.Text;
        message.ForeColor = palette.Accent;
        foreach (var button in new[] { first, second, clear })
        {
            button.BackColor = palette.ButtonBack;
            button.ForeColor = palette.ButtonFore;
            button.FlatAppearance.BorderColor = palette.ButtonBorder;
            button.FlatAppearance.MouseOverBackColor = palette.SurfaceAlt;
        }
        consent.AccessibleName = consent.Text = T("I consent to one run", "Tôi đồng ý chạy một lần");
        first.AccessibleName = first.Text = T("Run V1", "Chạy V1");
        second.AccessibleName = second.Text = T("Run V2", "Chạy V2");
        section.AccessibleName = T("Evaluation section", "Mục đánh giá");
        int index = section.SelectedIndex;
        RefreshView();
        if (index > 0 && index < section.Items.Count) section.SelectedIndex = index;
    }

    private void UpdateCommands()
    {
        bool available = Current();
        consent.Enabled = available && request == null;
        first.Enabled = consent.Enabled && consent.Checked && access!.Split != "check-v2";
        second.Enabled = consent.Enabled && consent.Checked;
        clear.Enabled = available && (request != null || consent.Checked || v1 != null || v2 != null);
    }

    private void RefreshView(TaskEvaluation? selected = null)
    {
        if (active && access != null && !Current()) { Forget("revoked"); return; }
        var scope = active && !Scoring ? access : null;
        string state = status switch
        {
            "loading" => T("Evaluating…", "Đang đánh giá…"),
            "ready" when v2?.PostureEnabled == false => T("Ready · posture unavailable", "Đã xong · không có tư thế"),
            "ready" => T("Results ready", "Đã có kết quả"),
            "cancelled" => T("Cleared", "Đã xóa"),
            "revoked" => T("Access ended. Reselect dataset.", "Hết quyền. Chọn lại dữ liệu."),
            "busy" => T("Dataset busy", "Dữ liệu đang bận"),
            "invalid" => T("Invalid result", "Kết quả không hợp lệ"),
            "failed" => T("Evaluation unavailable", "Không thể đánh giá"),
            _ => scope != null ? T("Verified", "Đã xác minh") :
                T("Select a verified Offline split.", "Chọn phần dữ liệu ngoại tuyến đã xác minh.")
        };
        message.AccessibleName = message.Text = scope == null ? state :
            $"{state} · {scope.Details.Selection.Id[..8]} · {copy.Label(scope.Split)}";
        clear.AccessibleName = clear.Text = request == null ? T("Clear", "Xóa") : T("Cancel", "Hủy");
        UpdateCommands();

        section.BeginUpdate();
        try
        {
            section.Items.Clear();
            sections.Clear();
            section.Items.Add(T("Comparison", "So sánh"));
            sections.Add((null, false));
            int index = 0;
            foreach (var model in new[] { v1, v2 })
            {
                if (model == null) continue;
                foreach (var row in model.Evaluations)
                {
                    if (ReferenceEquals(row, selected)) index = sections.Count;
                    section.Items.Add(copy.Label(row.Task));
                    sections.Add((row, false));
                    section.Items.Add(copy.Label(row.Task) + T(" · History", " · Lịch sử"));
                    sections.Add((row, true));
                }
            }
            section.Enabled = sections.Count > 1;
            section.SelectedIndex = index;
        }
        finally { section.EndUpdate(); }
    }

    private void ShowSection()
    {
        if (section.SelectedIndex < 0) return;
        var (row, history) = sections[section.SelectedIndex];
        report.AccessibleName = section.Text;
        report.Text = Scoring || !Current() ? message.Text : row == null ? copy.Comparison(access!, v1, v2)
            : history ? copy.History(row) : copy.Scores(row);
        report.Select(0, 0);
        if (report.IsHandleCreated) report.ScrollToCaret();
    }
}
