using System.Globalization;

namespace Csi.Research.Studio;

public sealed partial class DiagnosticsPage
{
    private readonly Panel body = new() { Tag = StudioRoles.Background };
    private readonly Label status = new();
    private readonly Button refresh = new(), save = new(), theme = new(), language = new();
    private readonly Label modeTitle = new();
    private readonly Dictionary<ResearchMode, Button> modes = [];
    private readonly Dictionary<string, Label> readings = [];
    private bool arranging;

    private void InitializeView()
    {
        AutoScaleMode = AutoScaleMode.Inherit;
        AutoScroll = true;
        Tag = StudioRoles.Background;
        Controls.Add(body);
        void Add(Control control, string key)
        {
            control.Name = key;
            control.TabIndex = body.Controls.Count;
            control.Tag = control is Button ? StudioRoles.Button : StudioRoles.Surface;
            if (control is Label label)
            {
                label.TextAlign = ContentAlignment.MiddleLeft;
                label.UseMnemonic = false;
            }
            body.Controls.Add(control);
        }

        Add(status, "notice");
        Add(refresh, "refresh");
        Add(save, "export");
        foreach (string key in new[] { "backend", "mode", "collector", "camera", "dropped",
                     "compute", "storage", "errors", "packets" })
        {
            var field = readings[key] = new Label();
            Add(field, key);
        }
        Add(theme, "theme");
        Add(language, "language");
        Add(modeTitle, "request");
        foreach (var mode in Enum.GetValues<ResearchMode>())
        {
            var choice = modes[mode] = new Button();
            Add(choice, mode.ToString());
            choice.Click += (_, _) =>
            {
                if (!CanRequest(mode)) return;
                Reset();
                Request(() => requestMode!(mode));
            };
        }

        refresh.Click += async (_, _) => await RunAsync(false);
        save.Click += async (_, _) => await RunAsync(true);
        theme.Click += (_, _) => Request(() => requestSettings!(settings with
        {
            Theme = settings.Theme == StudioTheme.Dark ? StudioTheme.Light : StudioTheme.Dark
        }));
        language.Click += (_, _) => Request(() => requestSettings!(settings with
        {
            Language = settings.Language == StudioLanguage.English ? StudioLanguage.Vietnamese : StudioLanguage.English
        }));
        FontChanged += (_, _) => Arrange();
        DpiChangedAfterParent += (_, _) => Arrange();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        // AutoScroll computes its range in base.OnLayout. Reflow first so a
        // dock resize cannot leave the old row heights or horizontal extent.
        if (body?.Parent == this) Arrange();
        base.OnLayout(e);
    }

    private void Render()
    {
        var lang = settings.Language;
        bool vi = lang == StudioLanguage.Vietnamese;
        var culture = CultureInfo.GetCultureInfo(vi ? "vi-VN" : "en-US");
        var sample = Connected ? report : null;
        string Number(long? n) => n?.ToString("N0", culture).Replace(culture.NumberFormat.NumberGroupSeparator, " ") ?? T("unknown");
        static void Set(Control item, string text) => item.AccessibleName = item.Text = text;
        void Field(string key, string value) => Set(readings[key], T(key) + " · " + value);

        Set(status, T(notice == "idle" ? Connected ? "prompt" : "disconnected" : notice));
        status.ForeColor = StudioPalette.For(settings.Theme).Accent;
        Set(refresh, T("refresh"));
        Set(save, T("export"));
        refresh.Enabled = Connected && operation == null;
        save.Enabled = sample != null && operation == null && export != null;

        Field("backend", T(sample?.Code));
        Field("mode", sample == null ? T("unknown") : StudioText.Mode(lang, sample.Mode));
        Field("collector", T(sample?.Collector));
        Field("camera", T(sample?.Camera));
        Field("dropped", Number(sample?.Dropped));
        Field("compute", T(sample?.Compute));
        Field("storage", T("unknown"));
        Field("errors", T("unknown"));
        Field("packets", Number(sample?.Packets));

        Set(theme, T(settings.Theme == StudioTheme.Dark ? "light" : "dark"));
        Set(language, vi ? "English" : "Tiếng Việt");
        theme.Enabled = language.Enabled = Active && requestSettings != null;
        Set(modeTitle, T("request"));
        foreach (var (mode, button) in modes)
        {
            Set(button, StudioText.Mode(lang, mode));
            button.AccessibleName = modeTitle.Text + " " + button.Text;
            button.Enabled = CanRequest(mode);
        }
        Arrange();
    }

    // The expanded rail can leave just 196 px. Reserve scrollbar width even before
    // the first layout, wrap each row to measured height and keep native tab focus.
    private void Arrange()
    {
        if (arranging || ClientSize.Width <= 0 || IsDisposed || Disposing) return;
        arranging = true;
        body.SuspendLayout();
        try
        {
            int gap = Math.Max(4, Font.Height / 3);
            // Before handle creation VerticalScroll.Visible can already be true
            // while ClientSize still includes the scrollbar. Reserve it once.
            int width = Math.Max(1, Math.Min(ClientSize.Width, Width - SystemInformation.VerticalScrollBarWidth));
            int y = gap;
            void Rows(Control[] items, int limit)
            {
                int columns = Math.Clamp(width / (Font.Height * 11), 1, limit);
                for (int start = 0; start < items.Length; start += columns)
                {
                    int count = Math.Min(columns, items.Length - start);
                    int cell = Math.Max(1, (width - gap) / count - gap);
                    int height = Font.Height + 3 * gap;
                    for (int i = 0; i < count; i++)
                    {
                        var item = items[start + i];
                        item.Padding = item is Label ? new Padding(gap, 0, gap, 0) : Padding.Empty;
                        var size = TextRenderer.MeasureText(item.Text, Font,
                            new Size(Math.Max(1, cell - 2 * gap - 8), int.MaxValue),
                            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                        height = Math.Max(height, size.Height + 2 * gap + 4);
                    }
                    for (int i = 0; i < count; i++)
                        items[start + i].SetBounds(gap + (cell + gap) * i, y, cell, height);
                    y += height + gap;
                }
            }

            Rows([status], 1);
            Rows([refresh, save], 2);
            Rows([.. readings.Values], 3);
            Rows([theme, language], 2);
            Rows([modeTitle], 1);
            Rows([.. modes.Values], 3);
            body.Size = new Size(width, y);
        }
        finally
        {
            body.ResumeLayout();
            arranging = false;
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData is Keys.PageDown or Keys.PageUp or Keys.Home or Keys.End)
        {
            int step = Math.Max(Font.Height, ClientSize.Height - 2 * Font.Height);
            int next = keyData switch
            {
                Keys.Home => 0,
                Keys.End => body.Height,
                Keys.PageUp => -AutoScrollPosition.Y - step,
                _ => -AutoScrollPosition.Y + step
            };
            AutoScrollPosition = new Point(0, Math.Max(0, next));
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private string T(string? key)
    {
        (string en, string vi) = key switch
        {
            "idle" => ("Idle", "Đang nghỉ"),
            "prompt" => ("Refresh for a snapshot", "Làm mới để xem trạng thái"),
            "snapshot" => ("Last snapshot", "Lần cập nhật gần nhất"),
            "disconnected" => ("Disconnected", "Đã ngắt kết nối"),
            "loading" => ("Checking…", "Đang kiểm tra…"),
            "saving" => ("Exporting…", "Đang xuất…"),
            "saved" => ("Export complete", "Đã xuất"),
            "exportFailed" => ("Export failed", "Xuất thất bại"),
            "requestFailed" => ("Request failed", "Yêu cầu thất bại"),
            "refresh" => ("Refresh", "Làm mới"),
            "export" => ("Export summary", "Xuất tóm tắt"),
            "backend" => ("Backend", "Dịch vụ"),
            "mode" => ("Mode", "Chế độ"),
            "collector" => ("Collector", "Bộ thu"),
            "camera" => ("Camera", "Camera"),
            "dropped" => ("Queue drops", "Mục bị loại khỏi hàng đợi"),
            "compute" => ("Preview CPU/GPU", "CPU/GPU xem trước"),
            "storage" => ("Storage", "Lưu trữ"),
            "errors" => ("Device errors", "Lỗi thiết bị"),
            "packets" => ("Network packets · latest sample", "Gói mạng · mẫu mới nhất"),
            "light" => ("Use light theme", "Giao diện sáng"),
            "dark" => ("Use dark theme", "Giao diện tối"),
            "request" => ("Request mode", "Yêu cầu chế độ"),
            "ok" => ("Responding", "Đang phản hồi"),
            "active" => ("Active", "Đang thu"),
            "off" => ("Off", "Tắt"),
            "running" => ("Running", "Đang chạy"),
            "cuda" => ("GPU (CUDA)", "GPU (CUDA)"),
            "cpu" => ("CPU", "CPU"),
            "invalid_request" => ("Invalid request", "Yêu cầu không hợp lệ"),
            "unsupported" => ("Unsupported", "Không hỗ trợ"),
            "busy" => ("Busy", "Đang bận"),
            "denied" => ("Denied", "Bị từ chối"),
            "study_busy" => ("Study busy", "Nghiên cứu đang bận"),
            "expired" => ("Expired", "Đã hết hạn"),
            "withdrawn" => ("Withdrawn", "Đã rút lại"),
            "cancelled" => ("Cancelled", "Đã hủy"),
            "already_done" => ("Already complete", "Đã hoàn tất"),
            "timeout" => ("Timed out", "Hết thời gian chờ"),
            "protocol_error" => ("Invalid reply", "Phản hồi không hợp lệ"),
            "internal_error" => ("Internal error", "Lỗi nội bộ"),
            _ => ("Unknown", "Chưa rõ")
        };
        return settings.Language == StudioLanguage.Vietnamese ? vi : en;
    }
}
