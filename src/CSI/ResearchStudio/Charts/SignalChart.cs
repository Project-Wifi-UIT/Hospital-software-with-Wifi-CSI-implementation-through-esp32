using System.Globalization;
using Csi.Research.Charts;

namespace Csi.Research.Studio.Charts;

/// <summary>UI-thread view of the host's single snapshot feed. Reset before replacing a session.</summary>
public sealed partial class SignalChart : UserControl
{
    private readonly ChartWindow window = new();
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 30 };
    private readonly FlowLayoutPanel toolbar = new()
    {
        Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink
    };
    private readonly Button pause, follow;
    private readonly Button[] commands;
    private readonly Button[] ranges;
    private static readonly int[] Seconds = [5, 10, 30, 60];
    private StudioSettings settings = new();
    private bool dirty;
    private bool invalid;
    private StudioState state;
    private Rectangle plot;
    private int? dragX;

    public SignalChart()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        TabStop = true;
        Size = new(800, 520);
        Controls.Add(toolbar);

        Button Command(string text, Action action)
        {
            var button = new Button
            {
                AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Text = text, FlatStyle = FlatStyle.Flat, TabIndex = toolbar.Controls.Count
            };
            button.Click += (_, _) => { action(); RefreshView(); };
            toolbar.Controls.Add(button);
            return button;
        }

        ranges = Seconds.Select(s => Command($"{s} s", () => window.SelectSeconds(s))).ToArray();
        commands = [
            Command("−", () => window.Zoom(false)),
            Command("+", () => window.Zoom(true)),
            Command("←", () => window.Pan(-.25)),
            Command("→", () => window.Pan(.25)),
            follow = Command("", window.Follow),
            pause = Command("", window.TogglePause)
        ];
        // Leave room for message-loop jitter, but never build up a backlog of paints.
        long period = System.Diagnostics.Stopwatch.Frequency / 30;
        long nextPaint = 0;
        timer.Tick += (_, _) =>
        {
            if (!dirty || window.Paused)
            {
                timer.Stop();
                dirty = false;
                nextPaint = 0;
                return;
            }
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (now < nextPaint) return;
            nextPaint = Math.Max(now + period / 2, nextPaint + period);
            dirty = false;
            Invalidate();
        };
        ApplySettings(settings);
    }

    public void Append(StudioSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (IsDisposed) return;
        if (snapshot.State != StudioState.Running)
        {
            ResetSeries();
            state = snapshot.State;
            return;
        }

        state = snapshot.State;
        if (!snapshot.Signals.IsDefaultOrEmpty)
        {
            foreach (var signal in snapshot.Signals)
            {
                if (signal == null || signal.Links.IsDefault ||
                    !window.Incoming.Append(signal.Session, signal.Sequence, signal.ElapsedUs,
                        signal.Links.AsSpan(), signal.Threshold))
                    invalid = true;
            }
        }
        if (window.Paused) return;
        dirty = true;
        if (!timer.Enabled) timer.Start();
    }

    public void ResetSeries()
    {
        if (IsDisposed) return;
        timer.Stop();
        dirty = invalid = false;
        state = StudioState.Idle;
        dragX = null;
        Capture = false;
        window.Reset();
        RefreshView();
    }

    public void ApplySettings(StudioSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        this.settings = settings;
        BackColor = Palette.Background;
        ForeColor = Palette.Text;
        foreach (var button in ranges.Concat(commands))
        {
            button.BackColor = Surface;
            button.ForeColor = ForeColor;
            button.Cursor = Cursors.Hand;
            button.FlatAppearance.BorderColor = Dark ? Primary : Palette.ButtonBorder;
            button.FlatAppearance.MouseOverBackColor = Dark ? Color.FromArgb(35, 61, 87) : Palette.SurfaceAlt;
            button.FlatAppearance.MouseDownBackColor = button.FlatAppearance.MouseOverBackColor;
        }
        AccessibleName = T("Chart");
        AccessibleDescription = T("Help");
        foreach (var button in ranges)
            button.AccessibleName = $"{T("Range")} {button.Text}";
        commands[0].AccessibleName = T("Out");
        commands[1].AccessibleName = T("In");
        commands[2].AccessibleName = T("Earlier");
        commands[3].AccessibleName = T("Later");
        follow.Text = T("Follow");
        RefreshView();
    }

    private void RefreshView()
    {
        pause.Text = window.Paused ? T("Resume") : T("Pause");
        for (int i = 0; i < ranges.Length; ++i)
        {
            bool selected = Seconds[i] * 1_000_000L == window.WidthUs;
            ranges[i].BackColor = selected ? Palette.Accent : Surface;
            ranges[i].ForeColor = selected ? (Dark ? BackColor : Color.White) : ForeColor;
            ranges[i].FlatAppearance.MouseOverBackColor = selected ? Palette.Accent : Surface;
            ranges[i].FlatAppearance.MouseDownBackColor = selected ? Palette.Accent : Surface;
        }
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (plot.Contains(e.Location) && e.Delta != 0)
        {
            window.Zoom(e.Delta > 0, (e.X - plot.Left) / (double)plot.Width);
            RefreshView();
            if (e is HandledMouseEventArgs handled) handled.Handled = true;
        }
        else base.OnMouseWheel(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || !plot.Contains(e.Location)) return;
        Capture = true;
        dragX = e.X;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragX is not int x || !Capture || plot.Width <= 0) return;
        window.Pan((x - e.X) / (double)plot.Width);
        dragX = e.X;
        RefreshView();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        dragX = null;
        base.OnMouseCaptureChanged(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) timer.Dispose();
        base.Dispose(disposing);
    }

    private bool Dark => settings.Theme == StudioTheme.Dark;
    private bool Vietnamese => settings.Language == StudioLanguage.Vietnamese;
    private CultureInfo Culture => CultureInfo.GetCultureInfo(Vietnamese ? "vi-VN" : "en-US");
    private StudioPalette Palette => StudioPalette.For(settings.Theme);
    private Color Surface => Palette.Surface;
    private Color Primary => Dark ? Color.FromArgb(80, 217, 239) : Color.FromArgb(0, 112, 98);
    private Color Secondary => Dark ? Color.FromArgb(255, 202, 114) : Color.FromArgb(148, 82, 8);

    private string T(string key)
    {
        var (en, vi) = key switch
        {
            "Chart" => ("Directional CSI signals", "Tín hiệu CSI hai chiều"),
            "Help" => ("Wheel to zoom, drag to pan or use the buttons.", "Cuộn để thu phóng, kéo để di chuyển hoặc dùng các nút."),
            "Range" => ("Time range in seconds", "Khoảng thời gian tính bằng giây"),
            "In" => ("Zoom in", "Phóng to"),
            "Out" => ("Zoom out", "Thu nhỏ"),
            "Earlier" => ("Earlier", "Trước"),
            "Later" => ("Later", "Sau"),
            "Follow" => ("Latest", "Mới nhất"),
            "Pause" => ("Pause plot", "Dừng vẽ"),
            "Resume" => ("Resume plot", "Tiếp tục vẽ"),
            "Paused" => ("Plot paused", "Đã dừng vẽ"),
            "History" => ("History", "Lịch sử"),
            "Amplitude" => ("Amplitude (norm.)", "Biên độ (chuẩn hóa)"),
            "Phase" => ("Phase (rad)", "Pha (rad)"),
            "RSSI" => ("RSSI (dBm)", "RSSI (dBm)"),
            "Spread" => ("Spread (norm.)", "Độ phân tán (chuẩn hóa)"),
            "Threshold" => ("Threshold", "Ngưỡng"),
            "Elapsed" => ("Elapsed (s)", "Thời gian (s)"),
            "Missing" => ("No samples", "Không có mẫu"),
            "Gaps" => ("Gaps", "Gián đoạn"),
            "Invalid" => ("Rejected data", "Dữ liệu bị từ chối"),
            "Resize" => ("Enlarge chart", "Mở rộng biểu đồ"),
            "Forward" => ("Forward", "Chiều đi"),
            "Reverse" => ("Reverse", "Chiều về"),
            "Starting" => ("Starting", "Đang khởi động"),
            "Stopped" => ("Stopped", "Đã dừng"),
            "Disconnected" => ("Disconnected", "Mất kết nối"),
            "Unavailable" => ("Unavailable", "Không khả dụng"),
            "Failed" => ("Session error", "Lỗi phiên"),
            _ => throw new ArgumentOutOfRangeException(nameof(key))
        };
        return Vietnamese ? vi : en;
    }
}
